using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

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

    public static void Register(TestRegistry t)
    {
        t.Group("datagrid", t =>
        {
            t.Test("virtualization-bounded-node-count", () =>
            {
                const int N = 100_000;
                var state = new DataGridState<int>();
                int textCalls = 0;
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("big", state, new IndexRows(N))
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

            t.Test("selection-stable-on-refresh", () =>
            {
                var keys = Enumerable.Range(0, 1000).Select(i => "r" + i).ToList();
                IGridRows<string> rows = GridRows.From(keys);
                var state = new DataGridState<string>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("g", state, rows)
                    .Column("Key", k => k).Column("Len", k => k.Length.ToString()).AnchoredBy(a)));
                cx.SimulateClick(Cell(H.B(a), 5, 0));
                cx.SimulateKeystrokes("shift-down shift-down shift-right");
                var sel = state.Selection;
                Assert.Equal("r7", sel.Cursor!.Value.Row);
                Assert.Equal((0, 2), sel.Columns);

                // Refresh: three new rows at the top and r6 deleted. The same records stay selected; the cursor stays on r7.
                keys = ["new-a", "new-b", "new-c", .. keys.Where(k => k != "r6")];
                rows = GridRows.From(keys);
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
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
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                Assert.Equal("r8", sel.Cursor!.Value.Row);
                cx.SimulateKeystrokes("down");
                Assert.Equal("r7", sel.Cursor!.Value.Row);
            });

            t.Test("edit-commit-cancel-focus-restore", () =>
            {
                var names = new List<string> { "Ada", "Grace", "Linus" };
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("people", state, new IndexRows(names.Count))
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

            t.Test("copy-tsv", () =>
            {
                string[][] data = [["a", "b\tc", "plain"], ["say \"hi\"", "x\ny", "z"], ["1", "2", "3"]];
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("tsv", state, new IndexRows(data.Length))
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
                var cx = H.Open((w, app) => Div().Flex().FlexCol().H(400).W(500).P(10)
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
                var cx = H.Open((w, app) => Div().P(10).W(520).Child(Kit.DataGrid("narrow", state, new IndexRows(5))
                    .Column("A", k => "a" + k, c => c.Width(80)).Column("B", k => "b" + k, c => c.Width(80)).AnchoredBy(a)));
                var g = H.B(a);
                float s = cx.Window!.ScaleFactor;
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

            t.Test("column resize by dragging the header edge (layout only, rows follow)", () =>
            {
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("rz", state, new IndexRows(5))
                    .Column("A", k => "a" + k).Column("B", k => "b" + k).AnchoredBy(a)));
                var g = H.B(a);
                var edge = new Point(g.Left + 1 + ColW - 2, g.Top + 1 + Header / 2);
                cx.SimulateMouseDown(edge);
                cx.SimulateMouseMove(new Point(edge.X + 60, edge.Y), MouseButton.Left);
                cx.SimulateMouseUp(new Point(edge.X + 60, edge.Y));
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
                    var pane = cx.New(() => new KitView((_, _) => Div().SizeFull().Flex().FlexCol().MinH(Length.Px(0))
                        .Child(Kit.DataGrid("big", state, new IndexRows(N)).Fill().Column("Id", k => { built.Add(k); return k.ToString(); }))));
                    IIntoElement Grid() => cached ? pane.ToAnyView().Cached(s => s.Flex1().MinH(Length.Px(0))) : pane;
                    cx.OpenWindow(() => new KitView((_, _) => Kit.Root(Div().SizeFull().Flex().FlexCol()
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
