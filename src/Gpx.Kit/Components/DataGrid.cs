// DataGrid. Built on grid primitives in Gpx.Components/Grid.cs (GridSelection keyed by
// row identity, GridActions bindings + Wire, Tsv) and UniformList (only the visible rows become elements;
// they are rebuilt each frame from the row index, so the element tree never holds all rows). Kit adds the styled surface,
// header with column resize, inline editing on TextInput (Enter commits, Escape cancels, focus returns to the grid),
// scroll-to-cursor and automatic selection reconcile when the app passes new rows.
using Gpx.ComponentKit.Base;
using Gpx.Components;

namespace Gpx.ComponentKit;

/// <summary>A DataGrid column: header, width, text accessor and optional commit handler for inline edits.</summary>
public sealed class DataGridColumn<TKey> where TKey : notnull
{
    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="header">The header text, also the column header's accessible name.</param>
    /// <param name="text">The cell text of a row: called for each visible row on every frame, for the editor's initial text and
    /// for copied cells, so keep it cheap.</param>
    public DataGridColumn(string header, Func<TKey, string> text) { Header = header; Text = text; }
    // Read back by the grid only. InitialWidth: the grid state keeps resized widths.
    internal string Header { get; }
    internal Func<TKey, string> Text { get; }
    internal float InitialWidth { get; private set; } = 140;
    internal float MinWidth { get; private set; } = 40;
    internal bool AlignRight { get; private set; }
    internal Action<TKey, string, Window, App>? Commit;

    /// <summary>Initial width in px.</summary>
    /// <param name="px">Width in pixels (default 140) until the user resizes the column; the grid state then keeps the
    /// resized width.</param>
    /// <returns>This column, for chaining.</returns>
    public DataGridColumn<TKey> Width(float px) { InitialWidth = px; return this; }
    /// <summary>Minimum width in px when the user resizes.</summary>
    /// <param name="px">Pixels (default 40). It limits drag-resizing only; the initial <see cref="Width"/> is not clamped.</param>
    /// <returns>This column, for chaining.</returns>
    public DataGridColumn<TKey> MinimumWidth(float px) { MinWidth = px; return this; }
    /// <summary>Right-align cells.</summary>
    /// <param name="right">True to right-align the header and cells (numbers); false left-aligns.</param>
    /// <returns>This column, for chaining.</returns>
    public DataGridColumn<TKey> RightAligned(bool right = true) { AlignRight = right; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public DataGridColumn<TKey> Editable(Func<TKey, string, Window, App, ValueTask> onCommit) => throw new NotSupportedException();

    /// <summary>Makes cells editable: Enter, F2 or double-click edits; Enter commits by calling onCommit(row, newText); Escape cancels.</summary>
    /// <param name="onCommit">Runs on the UI thread when Enter commits an edit, with the row key, the edited text, the window
    /// and the app. Store the text in your data; the grid shows whatever <c>text</c> returns next frame. Focus returns to the
    /// grid after it runs.</param>
    /// <returns>This column, for chaining.</returns>
    public DataGridColumn<TKey> Editable(Action<TKey, string, Window, App> onCommit) { Commit = onCommit; return this; }
    internal bool IsEditable => Commit is not null;
}

/// <summary>
/// App-owned state of a <see cref="DataGrid{TKey}"/>: selection (<see cref="GridSelection{TKey}"/>, keyed by row identity),
/// editing cell, scroll position and column widths. Keep one per grid in your view, like a scroll handle.
/// </summary>
public sealed class DataGridState<TKey> where TKey : notnull
{
    internal readonly UniformListScrollHandle Scroll = new();
    internal readonly Dictionary<int, float> Widths = [];
    internal GridCell<TKey>? Editing;
    internal Entity<TextInput>? Editor;
    internal (int Column, float StartX, float StartWidth)? Resizing;
    internal IGridRows<TKey>? LastRows;
    internal FocusHandle? GridFocus;

    /// <summary>Cursor, anchor and selected range. Survives data refreshes: rows are matched by key.</summary>
    public GridSelection<TKey> Selection { get; } = new();
    /// <summary>The cell being edited, or null.</summary>
    public GridCell<TKey>? EditingCell => Editing;
    /// <summary>The rows' scroll handle (ScrollToItem, VisibleRange).</summary>
    public UniformListScrollHandle ScrollHandle => Scroll;
    /// <summary>The grid's focus handle (null until the grid rendered once), e.g. to check <c>FocusHandle.IsFocused(window)</c>.</summary>
    public FocusHandle? FocusHandle => GridFocus;
    /// <summary>Moves keyboard focus to the grid (after a filter field's Enter, after a dialog). False before the first render.</summary>
    /// <param name="window">The window the grid renders in.</param>
    /// <returns>True when focus was requested; false when the grid has not rendered yet and has no focus handle.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or the grid's focus handle belongs to another
    /// application than <paramref name="window"/> (<see cref="Window.Focus(FocusHandle)"/>).</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="window"/> is closed.</exception>
    public bool Focus(Window window) { if (GridFocus is not { } h) return false; window.Focus(h); return true; }
    // A column's width after user resizing, or null while it has its initial width (tests).
    internal float? ColumnWidth(int column) => Widths.TryGetValue(column, out var w) ? w : null;
}

/// <summary>
/// A virtualized, keyboard-driven data grid over app-owned rows:
/// <code>
/// Kit.DataGrid("people", _grid, GridRows.From(ids))
///    .Column("Name", id =&gt; people[id].Name, c =&gt; c.Width(200).Editable((id, text, w, cx) =&gt; people[id].Name = text))
///    .Column("Age", id =&gt; people[id].Age.ToString(), c =&gt; c.RightAligned())
/// </code>
/// Keys (<see cref="GridActions"/> bindings): arrows move, Shift extends, Home/End, Cmd+Up/Down, Page Up/Down, Cmd+A, Cmd+C copies
/// TSV; Kit adds Enter/F2 to edit. Mouse: click selects, Shift+click extends, Cmd+click toggles rows, double-click edits, drag a
/// header edge to resize. Pass a new <see cref="IGridRows{TKey}"/> after sorting/filtering/reloading and the selection follows
/// the same records. Only visible rows are built, so 100,000 rows cost about the same as 30.
/// </summary>
public sealed class DataGrid<TKey> : IRenderOnce where TKey : notnull
{
    readonly ElementId _id;
    readonly DataGridState<TKey> _state;
    readonly IGridRows<TKey> _rows;
    readonly List<DataGridColumn<TKey>> _columns = [];
    float _rowHeight = 32;
    Length _height = Length.Rems(20);
    bool _fill;
    Action<GridCell<TKey>, Window, App>? _onActivate;
    string? _ariaLabel;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">The grid's element id; it also keys the grid's focus handle, so it must be unique among the Kit controls
    /// of the rendering view (a duplicate makes the render throw <see cref="InvalidOperationException"/>), and it is the default
    /// accessible name.</param>
    /// <param name="state">The grid's state, kept by the app across renders (one per grid).</param>
    /// <param name="rows">The rows to show. The selection is reconciled with them when this is a different instance from the last
    /// render, so pass a new <see cref="IGridRows{TKey}"/> after sorting, filtering or reloading rather than changing a list in
    /// place.</param>
    public DataGrid(ElementId id, DataGridState<TKey> state, IGridRows<TKey> rows) { _id = id; _state = state; _rows = rows; }

    /// <summary>Adds a column; configure sets width, alignment and editing.</summary>
    /// <param name="header">The header text.</param>
    /// <param name="text">The cell text of a row (see <see cref="DataGridColumn{TKey}(string, Func{TKey, string})"/>).</param>
    /// <param name="configure">Receives the new column and returns the column to add (normally the same one, configured), or
    /// null to keep the defaults. A null result also keeps the new column.</param>
    /// <returns>This grid, for chaining.</returns>
    public DataGrid<TKey> Column(string header, Func<TKey, string> text, Func<DataGridColumn<TKey>, DataGridColumn<TKey>>? configure = null)
    {
        var col = new DataGridColumn<TKey>(header, text);
        _columns.Add(configure?.Invoke(col) ?? col);
        return this;
    }
    /// <summary>Row height in px (default 32).</summary>
    /// <param name="px">Height of every row in pixels; rows are virtualized at this uniform height.</param>
    /// <returns>This grid, for chaining.</returns>
    public DataGrid<TKey> RowHeight(float px) { _rowHeight = px; return this; }
    /// <summary>Fills the remaining height of a flex-column parent (Flex1, MinH 0) instead of a fixed height, e.g. inside <c>Tabs.Fill()</c>.</summary>
    /// <param name="fill">True to fill (the <see cref="Height"/> is then ignored); false uses the fixed height.</param>
    /// <returns>This grid, for chaining.</returns>
    public DataGrid<TKey> Fill(bool fill = true) { _fill = fill; return this; }
    /// <summary>Grid height (default 20rem); rows scroll inside it.</summary>
    /// <param name="height">The grid's height, header included; ignored while <see cref="Fill"/> is on.</param>
    /// <returns>This grid, for chaining.</returns>
    public DataGrid<TKey> Height(Length height) { _height = height; return this; }
    /// <summary>Name read by screen readers ("People"); default: the grid id.</summary>
    /// <param name="label">The grid's accessible name.</param>
    /// <returns>This grid, for chaining.</returns>
    public DataGrid<TKey> AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public DataGrid<TKey> OnActivate(Func<GridCell<TKey>, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called on Enter, F2 or double-click on a cell of a non-editable column.</summary>
    /// <param name="handler">Runs on the UI thread with the cursor cell when Enter or F2 (no modifiers) is pressed, or a cell is
    /// double-clicked, and the cell's column is not <see cref="DataGridColumn{TKey}.Editable(Action{TKey, string, Window, App})"/>.
    /// A later call replaces it.</param>
    /// <returns>This grid, for chaining.</returns>
    public DataGrid<TKey> OnActivate(Action<GridCell<TKey>, Window, App> handler) { _onActivate = handler; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        GridActions.EnsureBindings(cx);
        var t = cx.KitTheme();
        var c = t.Colors;
        var st = _state;
        var sel = st.Selection;
        var rows = _rows;
        if (st.LastRows is not null && !ReferenceEquals(st.LastRows, rows)) sel.Reconcile(rows);
        st.LastRows = rows;
        var cols = _columns.ToArray();
        // The edited cell and the cursor come from an earlier render, which may have had more columns (columns are declared per render).
        if (st.Editing is { } ed0 && (rows.IndexOf(ed0.Row) < 0 || ed0.Column >= cols.Length)) st.Editing = null;
        float rowH = _rowHeight;
        var onActivate = _onActivate;
        var gridFocus = KitState.FocusHandle(window, cx, _id, "data grid");
        st.GridFocus = gridFocus;
        float W(int ci) => st.Widths.TryGetValue(ci, out var w) ? w : cols[ci].InitialWidth;
        var cursor = sel.Cursor;

        void ScrollToCursor()
        {
            if (sel.Cursor is { } cur && rows.IndexOf(cur.Row) is var ix and >= 0) st.Scroll.ScrollToItem(ix, ScrollStrategy.Nearest);
        }
        void BeginEdit(Window w, App app)
        {
            if (sel.Cursor is not { } a || a.Column >= cols.Length) return;
            if (!cols[a.Column].IsEditable) { onActivate?.Invoke(a, w, app); return; }
            st.Editor ??= TextInput.New(app);
            var editor = st.Editor;
            st.Editing = a;
            var text = cols[a.Column].Text(a.Row);
            editor.Update(app, (ti, c2) =>
            {
                ti.SetText(text, c2);
                ti.SetOnSubmit((value, w2, app2) =>
                {
                    if (st.Editing is not { } e) return;
                    st.Editing = null;
                    cols[e.Column].Commit?.Invoke(e.Row, value, w2, app2);
                    w2.Focus(gridFocus);
                    w2.Refresh();
                });
            });
            w.Focus(editor.Read(app).FocusHandle);
            w.Refresh();
        }
        void CancelEdit(Window w)
        {
            if (st.Editing is null) return;
            st.Editing = null;
            w.Focus(gridFocus);
            w.Refresh();
        }

        // Header. Accessibility: the header is row 0 of the grid (ColumnHeader cells); data row r is grid row r + 1, and the grid
        // reports rows.Count + 1 rows in total, including the virtualized ones that have no elements.
        var header = Ui.Div().Id("header").Role(AccessibilityRole.Row).AriaGridPosition(row: 0).Flex().FlexRow().H(Length.Rems(2.25f)).FlexShrink0().Bg(c.Muted).BorderB(1).BorderColor(c.Border)
            .TextColor(c.MutedForeground).FontWeight(t.Typography.Medium);
        for (int ci = 0; ci < cols.Length; ci++)
        {
            int colIx = ci;
            var cell = Ui.Div().Id(("header-cell", ci)).Role(AccessibilityRole.ColumnHeader).AriaLabel(cols[ci].Header).AriaGridPosition(0, ci)
                .Relative().Flex().ItemsCenter().W(W(ci)).FlexShrink0().Px(8).OverflowHidden().WhitespaceNowrap().Child(cols[ci].Header);
            if (cols[ci].AlignRight) cell.JustifyEnd();
            cell.Child(Ui.Div().Id(("resize", ci)).Absolute().Top(0).Right(0).W(5).H(Length.Full).CursorEwResize()
                .OnMouseDown(MouseButton.Left, (e, _, app) => { st.Resizing = (colIx, e.Position.X, W(colIx)); app.StopPropagation(); }));
            header.Child(cell);
        }

        // Body: only the visible range is turned into elements.
        var list = Ui.UniformList("rows", rows.Count, (range, w, app) =>
        {
            var items = new List<IIntoElement>(range.Count);
            for (int r = range.Start; r < range.End; r++)
            {
                var key = rows.KeyAt(r);
                bool rowSel = sel.IsRowSelected(key);
                // MinW(Full): the row (and its separator line) spans the whole grid even when the columns are narrower than it.
                var row = Ui.Div().Id(r).Flex().FlexRow().H(rowH).MinW(Length.Full).BorderB(1).BorderColor(c.Border)
                    .Role(AccessibilityRole.Row).AriaGridPosition(row: r + 1).AriaSelected(rowSel);
                for (int ci = 0; ci < cols.Length; ci++)
                {
                    int colIx = ci;
                    bool isActive = cursor is { } a && a.Column == ci && EqualityComparer<TKey>.Default.Equals(a.Row, key);
                    var cell = Ui.Div().Id(ci).Flex().ItemsCenter().W(W(ci)).FlexShrink0().H(Length.Full).Px(8)
                        .OverflowHidden().WhitespaceNowrap().Border(1).BorderColor(Rgba.Transparent);
                    if (cols[ci].AlignRight) cell.JustifyEnd();
                    bool cellSel = rowSel && sel.IsSelected(key, ci);
                    cell.Role(AccessibilityRole.Cell).AriaGridPosition(r + 1, ci).AriaSelected(cellSel).AriaActiveDescendant(isActive)
                        .OnAccessibilityAction(AccessibilityAction.Click, (w2, _) =>
                        {
                            if (st.Editing is not null) CancelEdit(w2);
                            sel.Click(rows, new GridCell<TKey>(key, colIx), extend: false, toggle: false);
                            w2.Focus(gridFocus);
                            w2.Refresh();
                        });
                    if (cellSel) cell.Bg(KitColor.Fade(c.Primary, 0.12f));
                    if (isActive) cell.BorderColor(c.Ring);
                    if (st.Editing is { } ed && ed.Column == ci && EqualityComparer<TKey>.Default.Equals(ed.Row, key) && st.Editor is { } editor)
                    {
                        cell.Px(4).Bg(c.Background).Child(Ui.Div().Id("editor").W(Length.Full)
                            .OnKeyDown((e, w2, a2) => { if (e.Keystroke.Key == "escape") { a2.StopPropagation(); CancelEdit(w2); } })
                            .Child(editor));
                    }
                    else
                    {
                        var text = cols[ci].Text(key);
                        cell.AriaLabel(text).Child(text);
                        cell.OnMouseDown(MouseButton.Left, (e, w2, a2) =>
                        {
                            if (st.Editing is not null) CancelEdit(w2);
                            sel.Click(rows, new GridCell<TKey>(key, colIx), extend: e.Modifiers.Shift, toggle: e.Modifiers.Platform);
                            w2.Focus(gridFocus);
                            if (e.ClickCount == 2) BeginEdit(w2, a2);
                            // The grid's own TrackFocus handler bubbles after this one and would take focus back from the editor;
                            // this handler already focused what it wants (grid or editor), so mark the default as handled.
                            w2.PreventDefault();
                            w2.Refresh();
                        });
                    }
                    row.Child(cell);
                }
                items.Add(row);
            }
            return items;
        }).TrackScroll(st.Scroll).Flex1();

        var grid = Ui.Div().Id(_id).TrackFocus(gridFocus)
            .Role(AccessibilityRole.Grid).AriaLabel(_ariaLabel ?? _id.ToString()).AriaGridSize(rows.Count + 1, cols.Length)
            // While a cell is edited the grid context is dropped, so grid bindings (arrows, page keys, cmd-a/c) go to the editor.
            .KeyContext(st.Editing is null ? GridActions.KeyContext : "KitDataGridEditing")
            .Flex().FlexCol().Border(1).BorderColor(c.Border).Rounded(t.Radius.Md).OverflowHidden()
            .Bg(c.Background).TextSize(t.Typography.Sm)
            .FocusVisible(KitStyle.FocusRing(t))
            .Child(header).Child(list)
            .OnAnyMouseMove((e, w, _) =>
            {
                if (st.Resizing is not { } rz) return;
                // A drag that began on a column this render no longer has ends here (columns are declared per render).
                if (e.PressedButton != MouseButton.Left || rz.Column >= cols.Length) { st.Resizing = null; return; }
                st.Widths[rz.Column] = Math.Max(cols[rz.Column].MinWidth, rz.StartWidth + e.Position.X - rz.StartX);
                w.Refresh();
            })
            .OnAnyMouseUp((_, _, _) => st.Resizing = null)
            .OnKeyDown((e, w, app) =>
            {
                if (st.Editing is not null) return;
                var k = e.Keystroke;
                if ((k.Key == "enter" || k.Key == "f2") && !k.Modifiers.Any) { BeginEdit(w, app); app.StopPropagation(); }
            });
        if (_fill) grid.Flex1().MinH(Length.Px(0)); else grid.H(_height);
        return GridActions.Wire(grid, sel, () => rows, cols.Length,
            pageRows: () => Math.Max(1, st.Scroll.VisibleRange.Count - 1),
            cell: (key, col) => cols[col].Text(key),
            changed: ScrollToCursor);
    }
}
