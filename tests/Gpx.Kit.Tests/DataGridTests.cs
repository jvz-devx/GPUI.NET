namespace Gpx.ComponentKit.Tests;

/// <summary>Rows 0..n-1 keyed by their index, without materializing anything (synthetic data for 100k-row tests).</summary>
sealed class IndexRows(int count) : IGridRows<int>
{
    public int Count => count;
    public int KeyAt(int index) => index;
    public int IndexOf(int key) => key >= 0 && key < count ? key : -1;
}

static class DataGridTests
{
    const float Header = 36, RowH = 32, ColW = 140;

    /// <summary>Center of cell (visible row index, column) of a grid laid out at bounds g (1px border).</summary>
    internal static Point Cell(Bounds g, int row, int col) => new(g.Left + 1 + col * ColW + ColW / 2, g.Top + 1 + Header + row * RowH + RowH / 2);

    // Measure complete headless frames, including Kit, layout, handlers and the scene copy. Use preformatted labels
    // so the budget covers the grid, not the application's formatting or the size of its data source.
    static void WholeGridAllocations()
    {
        const int steps = 24, visible = 16, columns = 7;
        var state = new DataGridState<int>();
        var rows = new IndexRows(100_000);
        var labels = Enumerable.Range(0, 128).Select(k => $"Row {k:D3}").ToArray();
        int cells = 0;
        string Text(int k) { cells++; return labels[k % labels.Length]; }
        using var cx = H.Open((_, _) =>
        {
            var grid = Kit.DataGrid("orders", state, rows).Height(Length.Px(2 + Header + visible * RowH));
            for (int i = 0; i < columns; i++) grid.Column($"Column {i}", Text);
            return grid;
        }, new Size(1024, 600));
        var window = cx.Window!;

        // Linux x64, .NET 11: ~267 KB on refresh. Reintroducing the extra mouse button closure on each cell raised a full
        // build to ~287 KB. A one-row scroll builds one row and lays out, prepaints and paints the rest: ~76 KB.
        void Check(bool scroll)
        {
            int budget = scroll ? 90_000 : 286_000;
            int row = 0;
            void Run()
            {
                for (int i = 0; i < steps; i++)
                {
                    if (scroll) state.ScrollHandle.Offset = new Point(0, -RowH * ++row);
                    else cx.Update(_ => window.Refresh());
                    cx.RunUntilParked();
                }
            }
            Run();
            long start = 0;
            long bytes = Alloc.Measure(Run, setup: () => { start = window.FrameCount; cells = 0; });
            Assert.Equal((long)steps, window.FrameCount - start);
            Assert.Equal(new ItemRange(row, row + visible), state.ScrollHandle.VisibleRange);
            // A refresh renders the grid again and builds every visible cell; a one-row scroll keeps the rows still in view
            // and builds the row that came into view.
            if (scroll) Assert.Equal(steps * columns, cells, "cells built while scrolling one row a frame");
            else Assert.True(cells >= steps * visible * columns, $"built only {cells} cells");
            long perFrame = bytes / steps;
            string mode = scroll ? "scroll" : "refresh";
            Console.WriteLine($"whole grid ({mode}): {perFrame} B/frame (budget {budget})");
            Assert.True(perFrame <= budget, $"whole grid ({mode}) allocated {perFrame} B/frame, budget {budget}");
        }
        Check(scroll: false);
        Check(scroll: true);
    }

    public static void Register(TestRegistry t)
    {
        t.Group("datagrid", t =>
        {
            t.Test("whole grid allocation budget on full refresh and scroll frames", WholeGridAllocations);

            t.Test("a narrow grid reveals the cursor column and scrolls the header with the rows", () =>
            {
                var state = new DataGridState<int>();
                var anchor = new KitAnchor();
                using var cx = H.Open((_, _) => Div().W(202).Child(Kit.DataGrid("narrow", state, new IndexRows(100))
                    .Column("A", _ => "a").Column("B", _ => "b").Column("C", _ => "c").AnchoredBy(anchor)));
                var g = H.B(anchor);
                Assert.True(state.ScrollHandle.Base.Bounds.Bottom <= g.Bottom - 8,
                    "the horizontal thumb must not cover the last visible row");
                var right = new Point(g.Right - 26, g.Top + Header + 16);
                cx.SimulateClick(Cell(g, 0, 0));
                cx.SimulateKeystrokes("right right");
                cx.SimulateClick(right);
                Assert.Equal(2, state.Selection.Cursor!.Value.Column, "clicking the revealed cell reaches column C");
                // The B/C divider must move with the rows. Drag it while shifted to prove the hitbox moved too.
                var edge = new Point(g.Right - 1 - ColW - 2, g.Top + Header / 2);
                cx.DragOnce(edge, edge + new Point(20, 0));
                Assert.Near(ColW + 20, state.ColumnWidth(1) ?? 0);
                cx.SimulateScroll(right, new Point(1000, 0));
                cx.RunUntilParked();
                cx.SimulateClick(Cell(g, 0, 0));
                Assert.Equal(new GridCell<int>(0, 0), state.Selection.Cursor!.Value, "horizontal scroll must not move rows");
            });

            t.Test("virtualization-bounded-node-count", () =>
            {
                const int N = 100_000;
                var state = new DataGridState<int>();
                int textCalls = 0;
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("big", state, new IndexRows(N))
                    .Column("Id", k => { textCalls++; return k.ToString(); })
                    .Column("Name", k => { textCalls++; return "Row " + k; })
                    .Column("Value", k => { textCalls++; return (k * 7 % 1000).ToString(); }, c => c.RightAligned())
                    .AnchoredBy(a)));
                var nodes = cx.Window!.Diagnostics.LayoutNodes;
                int visible = state.ScrollHandle.VisibleRange.Count;
                Assert.True(visible is > 0 and < 20, $"visible rows {visible}");
                Assert.True(nodes < 250, $"layout nodes {nodes} must not scale with 100k rows");
                Assert.True(textCalls <= visible * 3 * 2, $"cell text built {textCalls} times for {visible} visible rows");

                // Wheel-scroll through the rows: the node count stays constant (rows are recycled per frame, never accumulated).
                var counts = new List<int>();
                for (int i = 0; i < 20; i++)
                {
                    cx.SimulateScroll(H.Center(a), new Point(0, -400));
                    cx.RunUntilParked();
                    counts.Add(cx.Window!.Diagnostics.LayoutNodes);
                }
                Assert.True(state.ScrollHandle.VisibleRange.Start > 100, $"scrolled to row {state.ScrollHandle.VisibleRange.Start}");
                Assert.True(counts.Max() - counts.Min() <= 3 * 4 && counts.Max() < 250, "nodes while scrolling: " + string.Join(",", counts));

                // Keyboard to the last row: cursor and scroll follow, node count stays bounded.
                cx.SimulateClick(Cell(H.B(a), 0, 0));
                textCalls = 0;
                cx.SimulateKeystrokes(OperatingSystem.IsMacOS() ? "cmd-down" : "ctrl-end");   // GridActions.DefaultBindings: last row
                cx.RunUntilParked();
                Assert.Equal(N - 1, state.Selection.Cursor!.Value.Row);
                Assert.True(state.ScrollHandle.VisibleRange.Contains(N - 1), $"last row visible, range {state.ScrollHandle.VisibleRange}");
                Assert.True(cx.Window!.Diagnostics.LayoutNodes < 250, $"nodes after jump {cx.Window!.Diagnostics.LayoutNodes}");
                Assert.True(textCalls < 200, $"cell text built {textCalls} times while jumping to row {N - 1}");
                cx.SimulateKeystrokes("pageup");
                Assert.True(state.Selection.Cursor!.Value.Row < N - 1 && state.Selection.Cursor!.Value.Row > N - 20, "page up moves by the visible rows");
            });

            t.Test("dragging the scrollbar thumb of a 100k-row grid to the bottom shows the last row; presses on it select nothing", () =>
            {
                const int N = 100_000;
                var state = new DataGridState<int>();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("big", state, new IndexRows(N))
                    .Column("Id", k => k.ToString()).Column("Name", k => "Row " + k)));
                var rows = state.ScrollHandle.Base.Bounds;
                float x = rows.Right - 5;
                // The thumb has its 16 px minimum here (the rows are 3.2M px); at the top it starts 2 px below the rows' top.
                cx.SimulateMouseMove(new Point(x, rows.Top + 10));
                cx.SimulateMouseDown(new Point(x, rows.Top + 10));
                cx.SimulateMouseMove(new Point(x, rows.Top + rows.Height / 2), MouseButton.Left);
                int middle = state.ScrollHandle.VisibleRange.Start;
                Assert.True(middle is > N / 2 - N / 20 and < N / 2 + N / 20, $"half way down the track shows row {middle}");
                cx.SimulateMouseMove(new Point(x, rows.Bottom + 400), MouseButton.Left); // below the grid
                cx.SimulateMouseUp(new Point(x, rows.Bottom + 400));
                Assert.Equal(N, state.ScrollHandle.VisibleRange.End, "the last row is in view");
                Assert.Near(-state.ScrollHandle.Base.MaxOffset.Height, state.ScrollHandle.Offset.Y, 0.01f, "scrolled to the end");
                cx.SimulateClick(new Point(x, rows.Top + 20)); // the track above the thumb: one page up
                Assert.True(state.ScrollHandle.VisibleRange.End < N, "a press on the track pages up");
                Assert.Equal(0, state.Selection.SelectedCount(new IndexRows(N)), "no row was selected");
                Assert.True(state.Selection.Cursor is null, "no cell cursor");
                Assert.False(state.FocusHandle!.IsFocused(cx.Window!), "the grid did not take focus");
            });

            t.Test("selection-stable-on-refresh", () =>
            {
                var keys = Enumerable.Range(0, 1000).Select(i => "r" + i).ToList();
                IGridRows<string> rows = GridRows.From(keys);
                var state = new DataGridState<string>();
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("g", state, rows)
                    .Column("Key", k => k).Column("Len", k => k.Length.ToString()).AnchoredBy(a)));
                cx.SimulateClick(Cell(H.B(a), 5, 0));
                cx.SimulateKeystrokes("shift-down shift-down shift-right");
                var sel = state.Selection;
                Assert.Equal("r7", sel.Cursor!.Value.Row);
                Assert.Equal((0, 2), sel.Columns);

                // Refresh: three new rows at the top and r6 deleted. The same records stay selected; the cursor stays on r7.
                keys = ["new-a", "new-b", "new-c", .. keys.Where(k => k != "r6")];
                rows = GridRows.From(keys);
                H.Refresh(cx);
                Assert.Equal("r7", sel.Cursor!.Value.Row);
                Assert.True(sel.IsRowSelected("r5") && sel.IsRowSelected("r7") && !sel.IsRowSelected("r6") && !sel.IsRowSelected("new-c"), "selection follows keys");
                Assert.Equal(2, sel.SelectedCount(rows));

                // Highlight is painted on the rows' new positions (r5 is now at index 8).
                var fill = KitColor.Fade(cx.App.KitTheme().Colors.Primary, 0.12f);
                var r5 = Cell(H.B(a), 8, 0);
                Assert.True(H.Quads(cx).Any(q => q.Bounds.Contains(r5) && H.Near(q.Background.Color0, fill)), "r5 painted selected at its new index");
                var newC = Cell(H.B(a), 2, 0);
                Assert.False(H.Quads(cx).Any(q => q.Bounds.Contains(newC) && H.Near(q.Background.Color0, fill)), "inserted row not painted selected");

                // Keyboard continues from the record, not the old index.
                cx.SimulateKeystrokes("down");
                Assert.Equal("r8", sel.Cursor!.Value.Row);

                // Re-sort (reverse): cursor stays on r8.
                keys.Reverse(); rows = GridRows.From(keys);
                H.Refresh(cx);
                Assert.Equal("r8", sel.Cursor!.Value.Row);
                cx.SimulateKeystrokes("down");
                Assert.Equal("r7", sel.Cursor!.Value.Row);
            });

            t.Test("edit-commit-cancel-focus-restore", () =>
            {
                var names = new List<string> { "Ada", "Grace", "Linus" };
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("people", state, new IndexRows(names.Count))
                    .Column("Name", k => names[k], c => c.Editable((k, text, _, _) => names[k] = text))
                    .Column("Length", k => names[k].Length.ToString())
                    .AnchoredBy(a)));
                cx.SimulateClick(Cell(H.B(a), 1, 0));
                var gridFocus = cx.Window!.FocusedHandle;
                Assert.True(gridFocus is not null, "click focuses the grid");

                cx.SimulateKeystrokes("enter");
                Assert.Equal(new GridCell<int>(1, 0), state.EditingCell!.Value);
                Assert.False(Equals(gridFocus, cx.Window!.FocusedHandle), "editor has focus while editing");
                cx.SimulateKeystrokes("secondary-a backspace h o p p e r");   // cmd-a on macOS, ctrl-a on Windows/Linux
                cx.SimulateKeystrokes("enter");
                Assert.Equal("hopper", names[1]);
                Assert.True(state.EditingCell is null, "enter commits and ends editing");
                Assert.True(Equals(gridFocus, cx.Window!.FocusedHandle), "focus returns to the grid after commit");

                cx.SimulateKeystrokes("down f2 secondary-a backspace x y z escape");
                Assert.Equal("Linus", names[2]);
                Assert.True(state.EditingCell is null, "escape cancels");
                Assert.True(Equals(gridFocus, cx.Window!.FocusedHandle), "focus returns to the grid after cancel");
                cx.SimulateKeystrokes("up");
                Assert.Equal(1, state.Selection.Cursor!.Value.Row);

                // Double-click edits; a non-editable column does not.
                cx.SimulateClick(Cell(H.B(a), 0, 1)); cx.SimulateClick(Cell(H.B(a), 0, 1));
                Assert.True(state.EditingCell is null, "length column is read-only");
                cx.SimulateClick(Cell(H.B(a), 0, 0)); cx.SimulateClick(Cell(H.B(a), 0, 0));
                Assert.Equal(new GridCell<int>(0, 0), state.EditingCell!.Value);
            });

            t.Test("editor is released on close, cancel and commit and the state can be reused", () =>
            {
                using var cx = TestAppContext.New();
                var state = new DataGridState<int>();
                var anchor = new KitAnchor();
                int baseline = cx.App.EntityCount;
                foreach (string end in new[] { "close", "cancel", "commit", "close on commit" })
                {
                    string name = "Ada";
                    var window = cx.OpenWindow(() => new TestView((_, _) => Kit.Root(
                        Kit.DataGrid("people", state, new IndexRows(1))
                            .Column("Name", _ => name, c => c.Editable((_, text, w, _) =>
                            {
                                name = text;
                                if (end == "close on commit") w.Close();
                            })).AnchoredBy(anchor)))).Window;
                    cx.SimulateWindowActivation(true);
                    int mounted = cx.App.EntityCount;
                    cx.SimulateClick(Cell(H.B(anchor), 0, 0));
                    cx.SimulateKeystrokes("f2 secondary-a x");
                    Assert.Equal(new GridCell<int>(0, 0), state.EditingCell!.Value);
                    Assert.Equal(mounted + 1, cx.App.EntityCount);
                    if (end == "close") window.Close();
                    else cx.SimulateKeystrokes(end == "cancel" ? "escape" : "enter");
                    Assert.Equal(end is "commit" or "close on commit" ? "x" : "Ada", name);
                    if (end is "cancel" or "commit")
                    {
                        Assert.Equal(mounted, cx.App.EntityCount, end);
                        window.Close();
                    }
                    Assert.Equal(baseline, cx.App.EntityCount, end);
                    Assert.Null(state.EditingCell, end);
                }
            });

            t.Test("replacing or unmounting a grid discards its pending edit", () =>
            {
                var state = new DataGridState<int>();
                var anchor = new KitAnchor();
                bool show = true;
                int commits = 0;
                using var cx = H.Open((_, _) => show
                    ? Kit.DataGrid("people", state, new IndexRows(1))
                        .Column("Name", _ => "Ada", c => c.Editable((_, _, _, _) => commits++)).AnchoredBy(anchor)
                    : Div());
                int baseline = cx.App.EntityCount;
                foreach (bool replace in new[] { true, false })
                {
                    var previous = state;
                    cx.SimulateClick(Cell(H.B(anchor), 0, 0));
                    cx.SimulateKeystrokes("f2");
                    Assert.Equal(new GridCell<int>(0, 0), previous.EditingCell!.Value);
                    if (replace) state = new DataGridState<int>();
                    else show = false;
                    H.Refresh(cx);
                    Assert.Null(previous.EditingCell);
                    Assert.Equal(baseline, cx.App.EntityCount);
                    Assert.Equal(0, commits);
                }
            });

            t.Test("copy-tsv", () =>
            {
                string[][] data = [["a", "b\tc", "plain"], ["say \"hi\"", "x\ny", "z"], ["1", "2", "3"]];
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("tsv", state, new IndexRows(data.Length))
                    .Column("A", k => data[k][0]).Column("B", k => data[k][1]).Column("C", k => data[k][2]).AnchoredBy(a)));
                cx.SimulateClick(Cell(H.B(a), 0, 0));
                cx.SimulateKeystrokes("shift-right shift-down secondary-c");   // cmd-c on macOS, ctrl-c on Windows/Linux
                // Copy goes to the app clipboard (the headless platform's private clipboard in tests).
                Assert.Equal("a\t\"b\tc\"\n\"say \"\"hi\"\"\"\t\"x\ny\"", cx.ClipboardText);
                Assert.SequenceEqual(new[] { "a", "b\tc", "say \"hi\"", "x\ny" }, Tsv.Parse(cx.ClipboardText!).SelectMany(r => r), "round-trips through Tsv.Parse");

                // Cmd+A copies everything.
                cx.SimulateKeystrokes("secondary-a secondary-c");
                Assert.Equal(3, Tsv.Parse(cx.ClipboardText!).Count);
                Assert.Equal("1\t2\t3", cx.ClipboardText!.Split('\n')[^1]);
            });

            t.Test("Tabs.Fill + DataGrid.Fill take the parent's height; DataGridState.Focus puts focus on the grid (D-K-workbench-gaps 1, 2)", () =>
            {
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                Assert.False(state.Focus(null!), "no handle before the first render");
                using var cx = H.Open((w, app) => Div().Flex().FlexCol().H(400).W(500).P(10)
                    .Child(Kit.Tabs("t", "grid").Tab("grid", "Grid").Fill()
                        .Content(_ => Kit.DataGrid("g", state, new IndexRows(1000)).Column("A", k => "a" + k).Fill().AnchoredBy(a))));
                var g = H.B(a);
                Assert.True(g.Bottom > 380 && g.Bottom <= 390.5f, $"grid fills the tab panel down to the container's padding: {g}");
                Assert.True(g.Height > 250, $"grid height {g.Height}");
                Assert.True(state.ScrollHandle.VisibleRange.Count > 8, $"more rows visible: {state.ScrollHandle.VisibleRange}");
                Assert.False(state.FocusHandle!.IsFocused(cx.Window!), "not focused yet");
                cx.Update(_ => state.Focus(cx.Window!));
                cx.RunUntilParked();
                Assert.True(state.FocusHandle!.IsFocused(cx.Window!), "Focus(window) focused the grid");
                cx.SimulateKeystrokes("down");
                Assert.Equal(0, state.Selection.Cursor!.Value.Row);
            });

            t.Test("row separators span the full grid width when the columns are narrower than the grid", () =>
            {
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(10).W(520).Child(Kit.DataGrid("narrow", state, new IndexRows(5))
                    .Column("A", k => "a" + k, c => c.Width(80)).Column("B", k => "b" + k, c => c.Width(80)).AnchoredBy(a)));
                var g = H.B(a);
                float s = cx.Window!.ScaleFactor;
                Assert.Near(g.Bottom - 1, state.ScrollHandle.Base.Bounds.Bottom,
                    msg: "when columns fit the last row gets the full viewport");
                var border = cx.App.KitTheme().Colors.Border;
                // Scene: every row quad (32px high, bottom border in the border color) ends at the grid's inner right edge (1px frame).
                var rows = H.Quads(cx).Where(q => q.BorderWidths.Bottom > 0 && q.BorderWidths.Top == 0 && H.Near(q.BorderColor, border)
                    && MathF.Abs(q.Bounds.Height / s - RowH) < 0.5f).ToList();
                Assert.Equal(5, rows.Count, "one separator quad per row");
                foreach (var q in rows)
                    Assert.Near(g.Right - 1, q.Bounds.Right / s, 0.5f, $"row quad right edge {q.Bounds.Right / s} vs grid inner right {g.Right - 1}");
                // Pixels: the first row's separator line is drawn near the right edge, far past the 160px of columns.
                float lineY = g.Top + 1 + Header + RowH - 0.5f;
                Assert.True(H.Near(H.Pixel(cx, new Point(g.Right - 6, lineY)), border, 0.04f), $"separator pixel at the right edge {H.Pixel(cx, new Point(g.Right - 6, lineY))} vs {border}");
                Assert.True(H.Near(H.Pixel(cx, new Point(g.Left + 300, lineY)), border, 0.04f), "separator pixel past the last column");
            });

            t.Test("a retained header follows column and theme changes and resizes only the current grid state", () =>
            {
                var state = new DataGridState<int>();
                string label = "A";
                float width = ColW;
                bool right = false;
                using var cx = H.Open((_, _) => Kit.DataGrid("g", state, new IndexRows(4))
                    .Column(label, _ => "x", c => c.Width(width).RightAligned(right)));
                var window = cx.Window!;
                window.AccessibilityActive = true;
                void Refresh() { cx.Update(_ => window.Refresh()); cx.RunUntilParked(); }
                AccessibilityNode Head() => window.AccessibilityTree.Nodes.Single(n => n.Role == AccessibilityRole.ColumnHeader);
                float GlyphX() => cx.Scene()!.MonochromeSprites.AsSpan().ToArray().Single(g => g.Bounds.Top < Header).Bounds.Left;

                Refresh();
                float left = GlyphX();
                right = true;
                Refresh();
                Assert.True(GlyphX() > left + ColW / 2, "the heading moved to the right");
                label = "B";
                Refresh();
                Assert.Equal("B", Head().Label);
                width = 180;
                Refresh();
                Assert.Near(width, Head().Bounds.Width);
                var muted = Rgba.FromRgb(0x0FA5BF);
                cx.Update(app => app.SetKitThemeOverride(t => t with { Colors = t.Colors with { Muted = muted } }));
                cx.RunUntilParked();
                Assert.True(H.Quads(cx).Any(q => q.Bounds.Contains(Head().Bounds.Center) && H.Near(q.Background.Color0, muted)),
                    "the header uses the new theme");

                var old = state;
                state = new DataGridState<int>();
                Refresh();
                var edge = new Point(Head().Bounds.Right - 2, Head().Bounds.Center.Y);
                cx.DragOnce(edge, new Point(edge.X + 30, edge.Y));
                Assert.True(old.Resizing is null && old.ColumnWidth(0) is null, "the old state received no drag");
                Assert.Near(width + 30, Head().Bounds.Width);
            });

            t.Test("column resize by dragging the header edge (layout only, rows follow)", () =>
            {
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("rz", state, new IndexRows(5))
                    .Column("A", k => "a" + k).Column("B", k => "b" + k).AnchoredBy(a)));
                var g = H.B(a);
                var edge = new Point(g.Left + 1 + ColW - 2, g.Top + 1 + Header / 2);
                cx.DragOnce(edge, new Point(edge.X + 60, edge.Y));
                Assert.Near(ColW + 60, state.ColumnWidth(0) ?? 0);
                // A click 30px into where column B used to be now hits column A.
                cx.SimulateClick(new Point(g.Left + 1 + ColW + 30, Cell(g, 0, 0).Y));
                Assert.Equal(0, state.Selection.Cursor!.Value.Column);
            });

            // bench/compare's scroll driver sets the offset like this every frame and calls no Notify.
            t.Test("setting ScrollHandle.Offset without Notify builds the new rows of a plain or cached pane and renders no view", () =>
            {
                foreach (bool cached in new[] { false, true })
                {
                    const int N = 100_000;
                    var state = new DataGridState<int>();
                    var built = new HashSet<int>();
                    TextInput.DefaultBlinkInterval = null;
                    using var cx = TestAppContext.New(new Size(640, 480));
                    // The layout of bench/compare/gpx/CompareView.cs: a flex column whose flex-1 body holds the grid pane.
                    var pane = cx.New(() => new TestView((_, _) => Div().SizeFull().Flex().FlexCol().MinH(Length.Px(0))
                        .Child(Kit.DataGrid("big", state, new IndexRows(N)).Fill().Column("Id", k => { built.Add(k); return k.ToString(); }))));
                    IIntoElement Grid() => cached ? pane.ToAnyView().Cached(s => s.Flex1().MinH(Length.Px(0))) : pane;
                    cx.OpenWindow(() => new TestView((_, _) => Kit.Root(Div().SizeFull().Flex().FlexCol()
                        .Child(Div().Flex1().Flex().FlexCol().MinH(Length.Px(0)).Child(Grid())))));
                    var window = cx.Window!;
                    Assert.True(state.ScrollHandle.VisibleRange.Count > 5, $"cached={cached}: first frame shows rows {state.ScrollHandle.VisibleRange}");
                    long renders = window.Diagnostics.RenderPasses;
                    for (int step = 1; step <= 5; step++)
                    {
                        built.Clear();
                        state.ScrollHandle.Offset = new Point(0, -step * 1000 * RowH);
                        cx.RunUntilParked();
                        Assert.True(state.ScrollHandle.VisibleRange.Contains(step * 1000), $"cached={cached} step {step}: range {state.ScrollHandle.VisibleRange}");
                        Assert.True(built.Contains(step * 1000), $"cached={cached} step {step}: row {step * 1000} not built ({built.Count} rows built)");
                    }
                    Assert.Equal(renders, window.Diagnostics.RenderPasses);
                }
            });
        });
    }
}
