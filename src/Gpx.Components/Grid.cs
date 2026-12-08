// Keyboard grid navigation and range selection keyed by row identity, plus TSV copy through an app clipboard
// adapter (PARITY-PLAN DX12, C part; Gpx.Kit's DataGrid builds on these). Not an upstream GPUI API: Zed's tables build this per
// view. Behavior follows spreadsheet conventions (Excel/Numbers): arrows move the active cell, shift extends from the anchor,
// page keys move by the visible row count, home/end go to the row edges, ctrl/cmd + home/end (or cmd-up/down on macOS) go to
// the first/last row. Rows are identified by key, so selection survives sorting, filtering, inserts and deletes.
namespace Gpx.Components;

/// <summary>The rows of a grid in their current display order, with key lookup. Implement it over your data source, or use
/// <see cref="GridRows.From{TKey}(IReadOnlyList{TKey})"/>. <see cref="IndexOf"/> must be fast (a dictionary), since selection
/// operations call it for anchor and cursor.</summary>
public interface IGridRows<TKey> where TKey : notnull
{
    /// <summary>Number of rows in display order.</summary>
    int Count { get; }
    /// <summary>Key of the row at a display index.</summary>
    TKey KeyAt(int index);
    /// <summary>Display index of a key, or -1 when the row no longer exists.</summary>
    int IndexOf(TKey key);
}

/// <summary>Factory for <see cref="IGridRows{TKey}"/>.</summary>
public static class GridRows
{
    /// <summary>Rows from a list of keys (indexed once; build a new one after each data refresh).</summary>
    public static IGridRows<TKey> From<TKey>(IReadOnlyList<TKey> keys) where TKey : notnull => new ListRows<TKey>(keys);

    sealed class ListRows<TKey> : IGridRows<TKey> where TKey : notnull
    {
        readonly IReadOnlyList<TKey> _keys;
        readonly Dictionary<TKey, int> _index;
        public ListRows(IReadOnlyList<TKey> keys)
        {
            _keys = keys;
            _index = new Dictionary<TKey, int>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
                if (!_index.TryAdd(keys[i], i)) throw new ArgumentException($"duplicate row key '{keys[i]}' at index {i}: grid rows need unique keys (selection is keyed by row identity)");
        }
        public int Count => _keys.Count;
        public TKey KeyAt(int index) => _keys[index];
        public int IndexOf(TKey key) => _index.TryGetValue(key, out var i) ? i : -1;
    }
}

/// <summary>A cell addressed by row identity and column index.</summary>
public readonly record struct GridCell<TKey>(TKey Row, int Column) where TKey : notnull;

/// <summary>Cursor movements (see <see cref="GridSelection{TKey}.Move"/>).</summary>
public enum GridMove
{
    /** <summary>One row up.</summary> */ Up, /** <summary>One row down.</summary> */ Down,
    /** <summary>One column left.</summary> */ Left, /** <summary>One column right.</summary> */ Right,
    /** <summary>One page up.</summary> */ PageUp, /** <summary>One page down.</summary> */ PageDown,
    /** <summary>First column of the row.</summary> */ RowStart, /** <summary>Last column of the row.</summary> */ RowEnd,
    /** <summary>First row.</summary> */ First, /** <summary>Last row.</summary> */ Last,
}

/// <summary>
/// Active cell, anchor and selected range of a grid, keyed by row identity. The selection is a set of rows times a column span
/// (a rectangle in display order, or several rows added with toggle clicks). After a data refresh call <see cref="Reconcile"/>
/// with the new rows: selected rows that still exist stay selected wherever they moved; removed rows drop out; a removed active
/// row moves the cursor to the row now at its old position.
/// <code>
/// var sel = new GridSelection&lt;int&gt;();
/// sel.Click(rows, new GridCell&lt;int&gt;(rows.KeyAt(0), 0));
/// sel.Move(rows, GridMove.Down, extend: true, columnCount: 4, pageRows: 20);   // shift-down
/// var tsv = Tsv.Format(sel.SelectedRows(rows), sel.Columns, (row, col) =&gt; data[row][col]);
/// </code>
/// </summary>
public sealed class GridSelection<TKey> where TKey : notnull
{
    readonly HashSet<TKey> _rows = [];
    bool _all;
    int _lastCursorIndex;

    /// <summary>The active cell (keyboard cursor), or null when nothing is selected.</summary>
    public GridCell<TKey>? Cursor { get; private set; }
    /// <summary>Where shift-extension starts from.</summary>
    public GridCell<TKey>? Anchor { get; private set; }
    /// <summary>Selected column span (inclusive start, exclusive end).</summary>
    public (int Start, int End) Columns { get; private set; }
    /// <summary>True after <see cref="SelectAll"/> (stays true across refreshes until the selection changes).</summary>
    public bool AllRows => _all;
    /// <summary>Raised after every change.</summary>
    public event Action? Changed;

    /// <summary>Number of selected rows given the current rows.</summary>
    public int SelectedCount(IGridRows<TKey> rows) => _all ? rows.Count : _rows.Count;

    /// <summary>True when the row (any column) is selected.</summary>
    public bool IsRowSelected(TKey row) => _all || _rows.Contains(row);
    /// <summary>True when the cell is inside the selection.</summary>
    public bool IsSelected(TKey row, int column) => IsRowSelected(row) && column >= Columns.Start && column < Columns.End;

    /// <summary>Selected row keys in current display order.</summary>
    public IEnumerable<TKey> SelectedRows(IGridRows<TKey> rows)
    {
        if (_all) { for (int i = 0; i < rows.Count; i++) yield return rows.KeyAt(i); yield break; }
        if (_rows.Count * 8 < rows.Count)
        {
            var idx = new List<int>(_rows.Count);
            foreach (var k in _rows) if (rows.IndexOf(k) is var i && i >= 0) idx.Add(i);
            idx.Sort();
            foreach (var i in idx) yield return rows.KeyAt(i);
        }
        else
            for (int i = 0; i < rows.Count; i++) if (_rows.Contains(rows.KeyAt(i))) yield return rows.KeyAt(i);
    }

    /// <summary>Clears the selection and the cursor.</summary>
    public void Clear() { _rows.Clear(); _all = false; Cursor = Anchor = null; Columns = (0, 0); Changed?.Invoke(); }

    /// <summary>Selects every row and the given column count; the cursor stays where it was (first cell if none).</summary>
    public void SelectAll(IGridRows<TKey> rows, int columnCount)
    {
        if (rows.Count == 0 || columnCount <= 0) { Clear(); return; }
        _rows.Clear(); _all = true;
        Cursor ??= new GridCell<TKey>(rows.KeyAt(0), 0);
        Anchor = new GridCell<TKey>(rows.KeyAt(0), 0);
        Columns = (0, columnCount);
        Changed?.Invoke();
    }

    /// <summary>
    /// Mouse selection. Plain click selects the cell and makes it the anchor; extend (shift) selects the rectangle from the anchor;
    /// toggle (cmd on macOS, ctrl elsewhere) adds or removes the row and moves the cursor there without moving the anchor's span.
    /// </summary>
    public void Click(IGridRows<TKey> rows, GridCell<TKey> cell, bool extend = false, bool toggle = false)
    {
        if (rows.IndexOf(cell.Row) < 0) throw new ArgumentException($"row '{cell.Row}' is not in the grid rows; pass the current rows");
        if (extend && Anchor is not null) { SetCursor(rows, cell); SelectRange(rows); }
        else if (toggle)
        {
            if (_all) { _all = false; for (int i = 0; i < rows.Count; i++) _rows.Add(rows.KeyAt(i)); }
            if (!_rows.Remove(cell.Row)) _rows.Add(cell.Row);
            SetCursor(rows, cell);
            Anchor = cell;
            if (Columns.End <= Columns.Start) Columns = (cell.Column, cell.Column + 1);
        }
        else { SetCursor(rows, cell); Anchor = cell; SelectRange(rows); }
        Changed?.Invoke();
    }

    /// <summary>
    /// Keyboard movement. Without extend the cursor moves and the selection collapses to it; with extend (shift) the selection
    /// becomes the rectangle between the anchor and the new cursor. pageRows is the number of fully visible rows.
    /// Returns false when nothing could move (empty grid).
    /// </summary>
    public bool Move(IGridRows<TKey> rows, GridMove move, bool extend, int columnCount, int pageRows)
    {
        if (rows.Count == 0 || columnCount <= 0) return false;
        var cur = Cursor is { } c && rows.IndexOf(c.Row) is var ci && ci >= 0 ? (Row: ci, Col: Math.Clamp(c.Column, 0, columnCount - 1)) : (Row: -1, Col: 0);
        if (cur.Row < 0)
        {
            // No cursor yet: any movement lands on the first cell (spreadsheets do the same when focus enters the grid).
            var first = new GridCell<TKey>(rows.KeyAt(0), 0);
            SetCursor(rows, first); Anchor = first; SelectRange(rows); Changed?.Invoke();
            return true;
        }
        int page = Math.Max(1, pageRows);
        var (r, col) = move switch
        {
            GridMove.Up => (cur.Row - 1, cur.Col),
            GridMove.Down => (cur.Row + 1, cur.Col),
            GridMove.Left => (cur.Row, cur.Col - 1),
            GridMove.Right => (cur.Row, cur.Col + 1),
            GridMove.PageUp => (cur.Row - page, cur.Col),
            GridMove.PageDown => (cur.Row + page, cur.Col),
            GridMove.RowStart => (cur.Row, 0),
            GridMove.RowEnd => (cur.Row, columnCount - 1),
            GridMove.First => (0, cur.Col),
            GridMove.Last => (rows.Count - 1, cur.Col),
            _ => cur,
        };
        r = Math.Clamp(r, 0, rows.Count - 1); col = Math.Clamp(col, 0, columnCount - 1);
        var cell = new GridCell<TKey>(rows.KeyAt(r), col);
        SetCursor(rows, cell);
        if (!extend || Anchor is null || rows.IndexOf(Anchor.Value.Row) < 0) Anchor = cell;
        SelectRange(rows);
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Call after the data changed (sort, filter, insert, delete, reload) with the new rows. Selected rows keep their selection
    /// by key; rows that are gone are dropped. When the cursor's row is gone the cursor moves to the row now at its last index
    /// (clamped), keeping its column; a missing anchor becomes the cursor.
    /// </summary>
    public void Reconcile(IGridRows<TKey> rows)
    {
        if (rows.Count == 0) { Clear(); return; }
        if (!_all) _rows.RemoveWhere(k => rows.IndexOf(k) < 0);
        if (Cursor is { } c)
        {
            int i = rows.IndexOf(c.Row);
            if (i < 0)
            {
                var moved = new GridCell<TKey>(rows.KeyAt(Math.Clamp(_lastCursorIndex, 0, rows.Count - 1)), c.Column);
                Cursor = moved;
                if (!_all && _rows.Count == 0) _rows.Add(moved.Row);
            }
            _lastCursorIndex = rows.IndexOf(Cursor!.Value.Row);
        }
        if (Anchor is { } a && rows.IndexOf(a.Row) < 0) Anchor = Cursor;
        Changed?.Invoke();
    }

    void SetCursor(IGridRows<TKey> rows, GridCell<TKey> cell) { Cursor = cell; _lastCursorIndex = rows.IndexOf(cell.Row); }

    void SelectRange(IGridRows<TKey> rows)
    {
        _all = false;
        _rows.Clear();
        var a = Anchor!.Value; var c = Cursor!.Value;
        int ai = rows.IndexOf(a.Row), ci = rows.IndexOf(c.Row);
        if (ai < 0) ai = ci;
        for (int i = Math.Min(ai, ci); i <= Math.Max(ai, ci); i++) _rows.Add(rows.KeyAt(i));
        Columns = (Math.Min(a.Column, c.Column), Math.Max(a.Column, c.Column) + 1);
    }
}

/// <summary>Tab-separated values as Excel, Numbers and Google Sheets read and write them on the clipboard.</summary>
public static class Tsv
{
    /// <summary>
    /// Formats rows × columns [columns.Start, columns.End) as TSV: cells separated by tabs, rows by "\n" (no trailing newline).
    /// A cell containing a tab, newline, carriage return or double quote is wrapped in double quotes with inner quotes
    /// doubled (Excel-compatible).
    /// </summary>
    public static string Format<TKey>(IEnumerable<TKey> rows, (int Start, int End) columns, Func<TKey, int, string?> cell)
    {
        var sb = new System.Text.StringBuilder();
        bool firstRow = true;
        foreach (var row in rows)
        {
            if (!firstRow) sb.Append('\n');
            firstRow = false;
            for (int c = columns.Start; c < columns.End; c++)
            {
                if (c > columns.Start) sb.Append('\t');
                AppendCell(sb, cell(row, c) ?? "");
            }
        }
        return sb.ToString();
    }

    /// <summary>Quotes one cell value if needed.</summary>
    public static string QuoteCell(string value) { var sb = new System.Text.StringBuilder(); AppendCell(sb, value); return sb.ToString(); }

    static void AppendCell(System.Text.StringBuilder sb, string v)
    {
        if (v.AsSpan().IndexOfAny('\t', '\n', '\r') < 0 && !v.Contains('"')) { sb.Append(v); return; }
        sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
    }

    /// <summary>Parses TSV (as pasted from a spreadsheet) into rows of cells. Handles quoted cells with tabs, newlines and
    /// doubled quotes, "\r\n" line ends and a trailing newline.</summary>
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new System.Text.StringBuilder();
        int i = 0;
        bool any = false;
        while (i < text.Length)
        {
            char ch = text[i];
            if (ch == '"' && cell.Length == 0)
            {
                i++;
                while (i < text.Length)
                {
                    if (text[i] == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i += 2; continue; } i++; break; }
                    cell.Append(text[i++]);
                }
                any = true;
                continue;
            }
            if (ch == '\t') { row.Add(cell.ToString()); cell.Clear(); i++; any = true; continue; }
            if (ch == '\r' || ch == '\n')
            {
                row.Add(cell.ToString()); cell.Clear(); rows.Add([.. row]); row.Clear(); any = false;
                i += ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                continue;
            }
            cell.Append(ch); i++; any = true;
        }
        if (any || cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add([.. row]); }
        return rows;
    }
}

/// <summary>
/// The clipboard a component writes to and reads from. Apps use <see cref="AppClipboard"/> (the platform clipboard through
/// <see cref="App.WriteClipboardText"/>; in tests that is the headless platform's private clipboard). Tests can also pass
/// <see cref="MemoryClipboard"/>. Never write to the user's general pasteboard from tests.
/// </summary>
public interface IClipboardAdapter
{
    /// <summary>Current text, or null.</summary>
    string? ReadText();
    /// <summary>Replaces the clipboard text.</summary>
    void WriteText(string text);
}

/// <summary>Clipboard adapter over the app's platform (IPlatform.ReadClipboardText/WriteClipboardText).</summary>
public sealed class AppClipboard(App app) : IClipboardAdapter
{
    /// <inheritdoc/>
    public string? ReadText() => app.ReadClipboardText();
    /// <inheritdoc/>
    public void WriteText(string text) => app.WriteClipboardText(text);
}

/// <summary>In-memory clipboard adapter (tests, previews).</summary>
public sealed class MemoryClipboard : IClipboardAdapter
{
    /// <summary>The stored text.</summary>
    public string? Text { get; set; }
    /// <inheritdoc/>
    public string? ReadText() => Text;
    /// <inheritdoc/>
    public void WriteText(string text) => Text = text;
}

/// <summary>Grid keyboard actions (names <c>grid::MoveDown</c> etc.), bound in the <c>Grid</c> key context by
/// <see cref="GridKeys.DefaultBindings"/>.</summary>
public interface IGridAction : IAction
{
    string IAction.Name => "grid::" + GetType().Name;
}

/// <summary>Grid actions and their default bindings.</summary>
public static class GridKeys
{
    /// <summary>The key context the default bindings use. Put <c>.KeyContext(GridKeys.Context)</c> on the focused grid element.</summary>
    public const string Context = "Grid";

    /// <summary>Cursor one row up (up).</summary>
    public sealed record MoveUp : IGridAction;
    /// <summary>Cursor one row down (down).</summary>
    public sealed record MoveDown : IGridAction;
    /// <summary>Cursor one column left (left).</summary>
    public sealed record MoveLeft : IGridAction;
    /// <summary>Cursor one column right (right).</summary>
    public sealed record MoveRight : IGridAction;
    /// <summary>Cursor one page up (pageup).</summary>
    public sealed record PageUp : IGridAction;
    /// <summary>Cursor one page down (pagedown).</summary>
    public sealed record PageDown : IGridAction;
    /// <summary>Cursor to the first column (home).</summary>
    public sealed record RowStart : IGridAction;
    /// <summary>Cursor to the last column (end).</summary>
    public sealed record RowEnd : IGridAction;
    /// <summary>Cursor to the first row (cmd-up / ctrl-home).</summary>
    public sealed record First : IGridAction;
    /// <summary>Cursor to the last row (cmd-down / ctrl-end).</summary>
    public sealed record Last : IGridAction;
    /// <summary>Extend the selection one row up (shift-up).</summary>
    public sealed record SelectUp : IGridAction;
    /// <summary>Extend the selection one row down (shift-down).</summary>
    public sealed record SelectDown : IGridAction;
    /// <summary>Extend the selection one column left.</summary>
    public sealed record SelectLeft : IGridAction;
    /// <summary>Extend the selection one column right.</summary>
    public sealed record SelectRight : IGridAction;
    /// <summary>Extend the selection one page up.</summary>
    public sealed record SelectPageUp : IGridAction;
    /// <summary>Extend the selection one page down.</summary>
    public sealed record SelectPageDown : IGridAction;
    /// <summary>Extend the selection to the first column.</summary>
    public sealed record SelectToRowStart : IGridAction;
    /// <summary>Extend the selection to the last column.</summary>
    public sealed record SelectToRowEnd : IGridAction;
    /// <summary>Extend the selection to the first row.</summary>
    public sealed record SelectToFirst : IGridAction;
    /// <summary>Extend the selection to the last row.</summary>
    public sealed record SelectToLast : IGridAction;
    /// <summary>Select every cell (cmd-a / ctrl-a).</summary>
    public sealed record SelectAllCells : IGridAction;
    /// <summary>Copy the selection as TSV (cmd-c / ctrl-c).</summary>
    public sealed record CopyCells : IGridAction;

    /// <summary>Maps an action to (movement, extend), or null for SelectAll/Copy.</summary>
    public static (GridMove Move, bool Extend)? MoveFor(IAction action) => action switch
    {
        MoveUp => (GridMove.Up, false), MoveDown => (GridMove.Down, false), MoveLeft => (GridMove.Left, false), MoveRight => (GridMove.Right, false),
        PageUp => (GridMove.PageUp, false), PageDown => (GridMove.PageDown, false), RowStart => (GridMove.RowStart, false), RowEnd => (GridMove.RowEnd, false),
        First => (GridMove.First, false), Last => (GridMove.Last, false),
        SelectUp => (GridMove.Up, true), SelectDown => (GridMove.Down, true), SelectLeft => (GridMove.Left, true), SelectRight => (GridMove.Right, true),
        SelectPageUp => (GridMove.PageUp, true), SelectPageDown => (GridMove.PageDown, true), SelectToRowStart => (GridMove.RowStart, true),
        SelectToRowEnd => (GridMove.RowEnd, true), SelectToFirst => (GridMove.First, true), SelectToLast => (GridMove.Last, true),
        _ => null,
    };

    static KeyBinding B(string keys, IAction a) => new(keys, a, Context);

    static IEnumerable<KeyBinding> Common() =>
    [
        B("up", new MoveUp()), B("down", new MoveDown()), B("left", new MoveLeft()), B("right", new MoveRight()),
        B("pageup", new PageUp()), B("pagedown", new PageDown()), B("home", new RowStart()), B("end", new RowEnd()),
        B("shift-up", new SelectUp()), B("shift-down", new SelectDown()), B("shift-left", new SelectLeft()), B("shift-right", new SelectRight()),
        B("shift-pageup", new SelectPageUp()), B("shift-pagedown", new SelectPageDown()),
        B("shift-home", new SelectToRowStart()), B("shift-end", new SelectToRowEnd()),
    ];

    /// <summary>macOS: cmd-up/down and cmd-home/end to the first/last row, cmd-a, cmd-c.</summary>
    public static IReadOnlyList<KeyBinding> MacBindings { get; } =
    [
        .. Common(),
        B("cmd-up", new First()), B("cmd-down", new Last()), B("cmd-home", new First()), B("cmd-end", new Last()),
        B("cmd-shift-up", new SelectToFirst()), B("cmd-shift-down", new SelectToLast()),
        B("cmd-left", new RowStart()), B("cmd-right", new RowEnd()),
        B("cmd-a", new SelectAllCells()), B("cmd-c", new CopyCells()),
    ];

    /// <summary>Windows/Linux: ctrl-home/end (and ctrl-up/down) to the first/last row, ctrl-a, ctrl-c, ctrl-insert.</summary>
    public static IReadOnlyList<KeyBinding> WindowsLinuxBindings { get; } =
    [
        .. Common(),
        B("ctrl-home", new First()), B("ctrl-end", new Last()), B("ctrl-up", new First()), B("ctrl-down", new Last()),
        B("ctrl-shift-home", new SelectToFirst()), B("ctrl-shift-end", new SelectToLast()),
        B("ctrl-a", new SelectAllCells()), B("ctrl-c", new CopyCells()), B("ctrl-insert", new CopyCells()),
    ];

    /// <summary>The bindings for the current OS.</summary>
    public static IReadOnlyList<KeyBinding> DefaultBindings => OperatingSystem.IsMacOS() ? MacBindings : WindowsLinuxBindings;

    sealed class Marker;

    /// <summary>Binds <see cref="DefaultBindings"/> once per app (or the given set) and registers the actions by name.</summary>
    public static void EnsureBindings(App cx, IReadOnlyList<KeyBinding>? bindings = null)
    {
        if (cx.HasGlobal<Marker>()) return;
        cx.SetGlobal(new Marker());
        var set = bindings ?? DefaultBindings;
        cx.BindKeys(set);
        foreach (var b in set) if (!cx.ActionRegistry.Contains(b.Action.Name)) cx.ActionRegistry.Register(b.Action);
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static Div Wire<TKey, TTask>(Div grid, GridSelection<TKey> selection, Func<IGridRows<TKey>> rows, int columnCount,
        Func<int> pageRows, Func<TKey, int, string?> cell, IClipboardAdapter clipboard, Func<TTask> changed) where TKey : notnull where TTask : Task
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>
    /// Wires the grid actions on a focusable grid element: movement and selection update <paramref name="selection"/>, select-all
    /// selects every cell, copy writes the selection as TSV through <paramref name="clipboard"/>. Call it in render on the element
    /// that tracks the grid's focus handle and has <c>.KeyContext(GridKeys.Context)</c>:
    /// <code>
    /// GridKeys.Wire(Div().Id("grid").KeyContext(GridKeys.Context).TrackFocus(focus), sel, () =&gt; rows, columnCount: 4,
    ///     pageRows: () =&gt; 20, cell: (row, col) =&gt; data[row][col], clipboard: new AppClipboard(app))
    /// </code>
    /// An explicitly typed call with an async lambda is not rejected at compile time; use <c>cx.Spawn</c>.
    /// </summary>
    public static Div Wire<TKey>(Div grid, GridSelection<TKey> selection, Func<IGridRows<TKey>> rows, int columnCount,
        Func<int> pageRows, Func<TKey, int, string?> cell, IClipboardAdapter clipboard, Action? changed = null) where TKey : notnull
    {
        void Move(IAction a, Window w)
        {
            if (MoveFor(a) is not { } m) return;
            if (selection.Move(rows(), m.Move, m.Extend, columnCount, pageRows())) { changed?.Invoke(); w.Refresh(); }
        }
        return grid
            .OnAction<MoveUp>((a, w, _) => Move(a, w)).OnAction<MoveDown>((a, w, _) => Move(a, w))
            .OnAction<MoveLeft>((a, w, _) => Move(a, w)).OnAction<MoveRight>((a, w, _) => Move(a, w))
            .OnAction<PageUp>((a, w, _) => Move(a, w)).OnAction<PageDown>((a, w, _) => Move(a, w))
            .OnAction<RowStart>((a, w, _) => Move(a, w)).OnAction<RowEnd>((a, w, _) => Move(a, w))
            .OnAction<First>((a, w, _) => Move(a, w)).OnAction<Last>((a, w, _) => Move(a, w))
            .OnAction<SelectUp>((a, w, _) => Move(a, w)).OnAction<SelectDown>((a, w, _) => Move(a, w))
            .OnAction<SelectLeft>((a, w, _) => Move(a, w)).OnAction<SelectRight>((a, w, _) => Move(a, w))
            .OnAction<SelectPageUp>((a, w, _) => Move(a, w)).OnAction<SelectPageDown>((a, w, _) => Move(a, w))
            .OnAction<SelectToRowStart>((a, w, _) => Move(a, w)).OnAction<SelectToRowEnd>((a, w, _) => Move(a, w))
            .OnAction<SelectToFirst>((a, w, _) => Move(a, w)).OnAction<SelectToLast>((a, w, _) => Move(a, w))
            .OnAction<SelectAllCells>((_, w, _) => { selection.SelectAll(rows(), columnCount); changed?.Invoke(); w.Refresh(); })
            .OnAction<CopyCells>((_, _, _) =>
            {
                var r = rows();
                if (selection.SelectedCount(r) == 0) return;
                clipboard.WriteText(Tsv.Format(selection.SelectedRows(r), selection.Columns, cell));
            });
    }
}
