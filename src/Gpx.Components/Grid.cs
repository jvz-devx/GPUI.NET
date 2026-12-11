// Keyboard grid navigation and range selection keyed by row identity, plus TSV copy to the app clipboard
// (Gpx.Kit's DataGrid builds on these). Not an upstream GPUI API: Zed's tables build this per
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
    /// <param name="index">A display index from 0 to <see cref="Count"/> - 1.</param>
    /// <returns>The key of the row shown at <paramref name="index"/>.</returns>
    TKey KeyAt(int index);
    /// <summary>Display index of a key, or -1 when the row no longer exists.</summary>
    /// <param name="key">The row key to look up.</param>
    /// <returns>The row's display index, or -1 when no row has this key.</returns>
    int IndexOf(TKey key);
}

/// <summary>Factory for <see cref="IGridRows{TKey}"/>.</summary>
public static class GridRows
{
    /// <summary>Rows from a list of keys (indexed once; build a new one after each data refresh).</summary>
    /// <typeparam name="TKey">The row key type, compared with the default equality comparer.</typeparam>
    /// <param name="keys">The row keys in display order. The list is kept, not copied, and the index is built once, so
    /// changing the list afterwards leaves <see cref="IGridRows{TKey}.IndexOf"/> stale.</param>
    /// <returns>Rows over <paramref name="keys"/> with dictionary-backed <see cref="IGridRows{TKey}.IndexOf"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="keys"/> contains the same key twice.</exception>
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
/// <param name="Row">The key of the cell's row (see <see cref="IGridRows{TKey}"/>).</param>
/// <param name="Column">The 0-based column index.</param>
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

    /// <summary>Creates an empty selection: no rows, no cursor or anchor, and an empty column span.</summary>
    public GridSelection() { }

    /// <summary>The active cell (keyboard cursor), or null when nothing is selected.</summary>
    public GridCell<TKey>? Cursor { get; private set; }
    /// <summary>Where shift-extension starts from.</summary>
    public GridCell<TKey>? Anchor { get; private set; }
    /// <summary>Selected column span (inclusive start, exclusive end).</summary>
    public (int Start, int End) Columns { get; private set; }
    /// <summary>True after <see cref="SelectAll"/> (stays true across refreshes until the selection changes).</summary>
    public bool AllRows => _all;

    /// <summary>Number of selected rows given the current rows.</summary>
    /// <param name="rows">The current rows; used only after <see cref="SelectAll"/>.</param>
    /// <returns>The row count after <see cref="SelectAll"/>, otherwise the number of selected keys (which can include rows
    /// gone from <paramref name="rows"/> until <see cref="Reconcile"/> runs).</returns>
    public int SelectedCount(IGridRows<TKey> rows) => _all ? rows.Count : _rows.Count;

    /// <summary>True when the row (any column) is selected.</summary>
    /// <param name="row">The row key.</param>
    /// <returns>True when the row is selected, or every row is after <see cref="SelectAll"/>.</returns>
    public bool IsRowSelected(TKey row) => _all || _rows.Contains(row);
    /// <summary>True when the cell is inside the selection.</summary>
    /// <param name="row">The row key.</param>
    /// <param name="column">The column index.</param>
    /// <returns>True when the row is selected and <paramref name="column"/> lies in <see cref="Columns"/>.</returns>
    public bool IsSelected(TKey row, int column) => IsRowSelected(row) && column >= Columns.Start && column < Columns.End;

    /// <summary>Selected row keys in current display order.</summary>
    /// <param name="rows">The current rows, which give the order; selected keys not in them are skipped.</param>
    /// <returns>A lazy sequence: it reads the selection and <paramref name="rows"/> when enumerated, not when this method is
    /// called.</returns>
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
    public void Clear() { _rows.Clear(); _all = false; Cursor = Anchor = null; Columns = (0, 0); }

    /// <summary>Selects every row and the given column count; the cursor stays where it was (first cell if none).</summary>
    /// <remarks>The anchor moves to the first cell. With no rows, or a <paramref name="columnCount"/> of 0 or less, it clears
    /// the selection like <see cref="Clear"/> instead.</remarks>
    /// <param name="rows">The current rows.</param>
    /// <param name="columnCount">The number of columns; the selected span becomes [0, columnCount).</param>
    public void SelectAll(IGridRows<TKey> rows, int columnCount)
    {
        if (rows.Count == 0 || columnCount <= 0) { Clear(); return; }
        _rows.Clear(); _all = true;
        if (Cursor is null) SetCursor(rows, new GridCell<TKey>(rows.KeyAt(0), 0));
        Anchor = new GridCell<TKey>(rows.KeyAt(0), 0);
        Columns = (0, columnCount);
    }

    /// <summary>
    /// Mouse selection. Plain click selects the cell and makes it the anchor; extend (shift) selects the rectangle from the anchor;
    /// toggle (cmd on macOS, ctrl elsewhere) adds or removes the row and moves the cursor there without moving the anchor's span.
    /// </summary>
    /// <remarks>A toggle click makes the clicked cell the new anchor but keeps the selected column span (it becomes the
    /// clicked column only when no span was selected). After <see cref="SelectAll"/> it first turns the all-rows selection
    /// into an explicit set, so the clicked row is deselected.</remarks>
    /// <param name="rows">The current rows.</param>
    /// <param name="cell">The clicked cell; its row must be in <paramref name="rows"/>.</param>
    /// <param name="extend">True for a shift-click; with no anchor yet it acts as a plain click (or a toggle click when
    /// <paramref name="toggle"/> is also true). It wins over <paramref name="toggle"/> when there is an anchor.</param>
    /// <param name="toggle">True for a cmd/ctrl-click.</param>
    /// <exception cref="ArgumentException"><paramref name="cell"/>'s row is not in <paramref name="rows"/>.</exception>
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
    }

    /// <summary>
    /// Keyboard movement. Without extend the cursor moves and the selection collapses to it; with extend (shift) the selection
    /// becomes the rectangle between the anchor and the new cursor. pageRows is the number of fully visible rows.
    /// Returns false when nothing could move (empty grid).
    /// </summary>
    /// <remarks>Movement stops at the grid edges (no wrapping). Without a cursor in <paramref name="rows"/>, any move lands on
    /// the first cell and selects it.</remarks>
    /// <param name="rows">The current rows.</param>
    /// <param name="move">The movement.</param>
    /// <param name="extend">True to extend the selection from the anchor (shift); when the anchor's row is gone the new
    /// cursor becomes the anchor.</param>
    /// <param name="columnCount">The number of columns; the cursor column is clamped to it.</param>
    /// <param name="pageRows">Rows per page for <see cref="GridMove.PageUp"/> and <see cref="GridMove.PageDown"/>; values
    /// below 1 count as 1.</param>
    /// <returns>True when the cursor was placed (even at an edge where it stayed put); false when <paramref name="rows"/>
    /// is empty or <paramref name="columnCount"/> is 0 or less, and nothing changed.</returns>
    public bool Move(IGridRows<TKey> rows, GridMove move, bool extend, int columnCount, int pageRows)
    {
        if (rows.Count == 0 || columnCount <= 0) return false;
        var cur = Cursor is { } c && rows.IndexOf(c.Row) is var ci && ci >= 0 ? (Row: ci, Col: Math.Clamp(c.Column, 0, columnCount - 1)) : (Row: -1, Col: 0);
        if (cur.Row < 0)
        {
            // No cursor yet: any movement lands on the first cell (spreadsheets do the same when focus enters the grid).
            var first = new GridCell<TKey>(rows.KeyAt(0), 0);
            SetCursor(rows, first); Anchor = first; SelectRange(rows);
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
        return true;
    }

    /// <summary>
    /// Call after the data changed (sort, filter, insert, delete, reload) with the new rows. Selected rows keep their selection
    /// by key; rows that are gone are dropped. When the cursor's row is gone the cursor moves to the row now at its last index
    /// (clamped), keeping its column; a missing anchor becomes the cursor.
    /// </summary>
    /// <remarks>When the moved cursor leaves no row selected, its new row is selected. With no rows it clears the selection
    /// like <see cref="Clear"/>.</remarks>
    /// <param name="rows">The rows after the change.</param>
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
    /// doubled (Excel-compatible). A last row of one empty cell is written as <c>""</c>, so <see cref="Parse"/> does not read
    /// it as a trailing newline.
    /// </summary>
    public static string Format<TKey>(IEnumerable<TKey> rows, (int Start, int End) columns, Func<TKey, int, string?> cell)
    {
        var sb = new System.Text.StringBuilder();
        bool firstRow = true;
        int rowStart = 0;
        foreach (var row in rows)
        {
            if (!firstRow) sb.Append('\n');
            firstRow = false;
            rowStart = sb.Length;
            for (int c = columns.Start; c < columns.End; c++)
            {
                if (c > columns.Start) sb.Append('\t');
                AppendCell(sb, cell(row, c) ?? "");
            }
        }
        if (!firstRow && sb.Length == rowStart && columns.End - columns.Start == 1) sb.Append("\"\"");
        return sb.ToString();
    }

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
        // A quote, a tab or a character since the last line end sets any; text in the cell or the row implies it.
        if (any) { row.Add(cell.ToString()); rows.Add([.. row]); }
        return rows;
    }
}

/// <summary>Grid keyboard actions (names <c>grid::MoveDown</c> etc.), bound in the <c>Grid</c> key context by
/// <see cref="GridActions.DefaultBindings"/>.</summary>
public interface IGridAction : IAction
{
    string IAction.Name => "grid::" + GetType().Name;
}

/// <summary>Grid actions and their default bindings.</summary>
public static class GridActions
{
    /// <summary>The key context the default bindings use. Put <c>.KeyContext(GridActions.KeyContext)</c> on the focused grid element.</summary>
    public const string KeyContext = "Grid";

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

    static KeyBinding B(string keys, IAction a) => new(keys, a, KeyContext);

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

    /// <summary>Always binds <paramref name="bindings"/> (e.g. <see cref="MacBindings"/> to test them on another OS), registers the
    /// actions by name and marks the defaults as installed, so <see cref="EnsureBindings"/> does not add the OS defaults on top.</summary>
    public static void UseBindings(App cx, IReadOnlyList<KeyBinding> bindings)
    {
        cx.SetGlobal(new Marker());
        cx.BindKeys(bindings);
        foreach (var b in bindings) if (!cx.ActionRegistry.Contains(b.Action.Name)) cx.ActionRegistry.Register(b.Action);
    }

    /// <summary>Binds <see cref="DefaultBindings"/> once per app and registers the actions by name.</summary>
    public static void EnsureBindings(App cx)
    {
        if (cx.HasGlobal<Marker>()) return;
        UseBindings(cx, DefaultBindings);
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static Div Wire<TKey, TTask>(Div grid, GridSelection<TKey> selection, Func<IGridRows<TKey>> rows, int columnCount,
        Func<int> pageRows, Func<TKey, int, string?> cell, Func<TTask> changed) where TKey : notnull where TTask : Task
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>
    /// Wires the grid actions on a focusable grid element: movement and selection update <paramref name="selection"/>, select-all
    /// selects every cell, copy writes the selection as TSV to the app clipboard (<see cref="App.WriteClipboardText"/>; the headless
    /// platform's private clipboard in tests). Call it in render on the element that tracks the grid's focus handle and has
    /// <c>.KeyContext(GridActions.KeyContext)</c>:
    /// <code>
    /// GridActions.Wire(Div().Id("grid").KeyContext(GridActions.KeyContext).TrackFocus(focus), sel, () =&gt; rows, columnCount: 4,
    ///     pageRows: () =&gt; 20, cell: (row, col) =&gt; data[row][col])
    /// </code>
    /// An explicitly typed call with an async lambda is not rejected at compile time; use <c>cx.Spawn</c>.
    /// </summary>
    public static Div Wire<TKey>(Div grid, GridSelection<TKey> selection, Func<IGridRows<TKey>> rows, int columnCount,
        Func<int> pageRows, Func<TKey, int, string?> cell, Action? changed = null) where TKey : notnull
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
            .OnAction<CopyCells>((_, _, app) =>
            {
                var r = rows();
                // The span may name columns of an earlier render with more of them: copy only the columns the grid has now.
                var (start, end) = (Math.Min(selection.Columns.Start, columnCount), Math.Min(selection.Columns.End, columnCount));
                if (selection.SelectedCount(r) == 0 || end <= start) return;
                app.WriteClipboardText(Tsv.Format(selection.SelectedRows(r), (start, end), cell));
            });
    }
}
