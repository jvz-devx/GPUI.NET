using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

static class GridTests
{
    sealed class Data
    {
        public List<int> Keys = Enumerable.Range(0, 100_000).ToList();
        public IGridRows<int> Rows;
        public Data() { Rows = GridRows.From(Keys); }
        public void Refresh() => Rows = GridRows.From(Keys);
        public static string? Cell(int row, int col) => col switch { 0 => "r" + row, 1 => row % 2 == 0 ? "even" : "odd", _ => (row * 10 + col).ToString() };
    }

    static (TestAppContext cx, GridSelection<int> sel, Data data, FocusHandle focus) Open(IReadOnlyList<KeyBinding> bindings)
    {
        var data = new Data();
        var sel = new GridSelection<int>();
        FocusHandle? focus = null;
        TextInput.DefaultBlinkInterval = null;
        var cx = TestAppContext.New(new Size(400, 300));
        cx.Update(app => GridKeys.EnsureBindings(app, bindings));
        cx.OpenWindow(() => new TestView((w, c) =>
        {
            focus ??= c.FocusHandle().TabStop(true);
            return GridKeys.Wire(Div().Id("grid").KeyContext(GridKeys.Context).Size(Length.Full).TrackFocus(focus), sel, () => data.Rows,
                columnCount: 3, pageRows: () => 10, cell: (r, col) => Data.Cell(r, col), clipboard: new AppClipboard(c));
        }));
        cx.SimulateWindowActivation(true);
        cx.Update(app => focus!.Focus(cx.Window!));
        cx.RunUntilParked();
        return (cx, sel, data, focus!);
    }

    public static void Register(TestRegistry t) => t.Group("grid", t =>
    {
        t.Test("keyboard-navigation/arrows, page keys, row edges and first/last over 100k rows (mac and windows bindings)", () =>
        {
            foreach (var (name, bindings, first, last) in new[] { ("mac", GridKeys.MacBindings, "cmd-up", "cmd-down"), ("win", GridKeys.WindowsLinuxBindings, "ctrl-home", "ctrl-end") })
            {
                var (cx, sel, data, _) = Open(bindings);
                cx.SimulateKeystrokes("down");
                Assert.Equal(new GridCell<int>(0, 0), sel.Cursor, name + ": first move lands on the first cell");
                cx.SimulateKeystrokes("down down right pagedown");
                Assert.Equal(new GridCell<int>(12, 1), sel.Cursor, name);
                cx.SimulateKeystrokes("end");
                Assert.Equal(2, sel.Cursor!.Value.Column, name + ": end = last column");
                cx.SimulateKeystrokes(last);
                Assert.Equal(99_999, sel.Cursor!.Value.Row, name + ": last row");
                cx.SimulateKeystrokes("down right");
                Assert.Equal(new GridCell<int>(99_999, 2), sel.Cursor, name + ": clamped at the edges");
                cx.SimulateKeystrokes(first + " home");
                Assert.Equal(new GridCell<int>(0, 0), sel.Cursor, name);
                Assert.Equal(1, sel.SelectedCount(data.Rows), name + ": plain moves collapse the selection");
            }
        });

        t.Test("range/shift extends a rectangle from the anchor; shift-click; toggle click adds rows", () =>
        {
            var (cx, sel, data, _) = Open(GridKeys.MacBindings);
            cx.SimulateKeystrokes("down down shift-down shift-down shift-right");
            Assert.SequenceEqual(new[] { 1, 2, 3 }, sel.SelectedRows(data.Rows));
            Assert.Equal((0, 2), sel.Columns);
            Assert.Equal(new GridCell<int>(1, 0), sel.Anchor);
            sel.Click(data.Rows, new GridCell<int>(10, 1));
            sel.Click(data.Rows, new GridCell<int>(7, 2), extend: true);
            Assert.SequenceEqual(new[] { 7, 8, 9, 10 }, sel.SelectedRows(data.Rows));
            Assert.Equal((1, 3), sel.Columns);
            sel.Click(data.Rows, new GridCell<int>(500, 1), toggle: true);
            sel.Click(data.Rows, new GridCell<int>(8, 1), toggle: true);
            Assert.SequenceEqual(new[] { 7, 9, 10, 500 }, sel.SelectedRows(data.Rows));
        });

        t.Test("selection-stable-on-refresh/selection follows row identity through sort, delete and insert", () =>
        {
            var (cx, sel, data, _) = Open(GridKeys.MacBindings);
            sel.Click(data.Rows, new GridCell<int>(5, 0));
            sel.Click(data.Rows, new GridCell<int>(7, 1), extend: true);     // rows 5,6,7
            data.Keys.Reverse(); data.Refresh(); sel.Reconcile(data.Rows);  // sort descending
            Assert.SequenceEqual(new[] { 7, 6, 5 }, sel.SelectedRows(data.Rows), "same rows, new order");
            Assert.Equal(7, sel.Cursor!.Value.Row);
            data.Keys.Remove(6); data.Keys.Insert(0, -1); data.Refresh(); sel.Reconcile(data.Rows);
            Assert.SequenceEqual(new[] { 7, 5 }, sel.SelectedRows(data.Rows), "deleted row drops out, insert does not shift the selection");
            int cursorIndex = data.Rows.IndexOf(7);
            data.Keys.Remove(7); data.Refresh(); sel.Reconcile(data.Rows);
            Assert.Equal(data.Rows.KeyAt(cursorIndex), sel.Cursor!.Value.Row, "removed cursor row: cursor takes the row now at its index");
            cx.SimulateKeystrokes("shift-down");
            Assert.Equal(2, sel.SelectedCount(data.Rows), "keyboard keeps working after the refresh");
            cx.SimulateKeystrokes("cmd-a");
            Assert.Equal(data.Keys.Count, sel.SelectedCount(data.Rows));
            data.Keys.Add(123_456); data.Refresh(); sel.Reconcile(data.Rows);
            Assert.True(sel.AllRows && sel.SelectedCount(data.Rows) == data.Keys.Count, "select-all includes new rows");
        });

        t.Test("copy-tsv/copies the selection through the app clipboard adapter (headless clipboard) with Excel quoting", () =>
        {
            var (cx, sel, data, _) = Open(GridKeys.MacBindings);
            cx.SimulateKeystrokes("down down shift-down shift-right");
            cx.SimulateKeystrokes("cmd-c");
            Assert.Equal("r1\todd\nr2\teven", cx.ClipboardText);
            var tsv = Tsv.Format(new[] { 0, 1 }, (0, 3), (r, c) => (r, c) switch
            {
                (0, 0) => "tab\there", (0, 1) => "line\nbreak", (0, 2) => "say \"hi\"",
                (1, 0) => "plain", (1, 1) => null, _ => "x\r\ny",
            });
            Assert.Equal("\"tab\there\"\t\"line\nbreak\"\t\"say \"\"hi\"\"\"\nplain\t\t\"x\r\ny\"", tsv);
            var back = Tsv.Parse(tsv + "\r\n");
            Assert.Equal(2, back.Count);
            Assert.SequenceEqual(new[] { "tab\there", "line\nbreak", "say \"hi\"" }, back[0]);
            Assert.SequenceEqual(new[] { "plain", "", "x\r\ny" }, back[1]);
            var mem = new MemoryClipboard();
            mem.WriteText(tsv);
            Assert.Equal(tsv, mem.ReadText());
        });

        t.Test("errors/duplicate row keys and unknown rows say what to fix", () =>
        {
            var ex = Assert.Throws<ArgumentException>(() => GridRows.From(new[] { 1, 2, 1 }));
            Assert.True(ex.Message.Contains("unique keys"), ex.Message);
            var sel = new GridSelection<int>();
            var ex2 = Assert.Throws<ArgumentException>(() => sel.Click(GridRows.From(new[] { 1 }), new GridCell<int>(9, 0)));
            Assert.True(ex2.Message.Contains("current rows"), ex2.Message);
        });
    });
}
