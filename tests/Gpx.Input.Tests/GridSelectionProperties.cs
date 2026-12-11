using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Input.Tests;

// Mutation testing (R11) found GridSelection's moves, toggles, select-all and refresh handling, and Tsv's quoting and line ends,
// reached by a few examples only. These properties run random operation sequences against a model of the documented rules and
// round-trip random cells through Tsv.
static class GridSelectionProperties
{
    // One step: Kind picks the operation, the other fields are its arguments.
    readonly record struct Step(int Kind, int A, int B, int C, bool Extend, bool Toggle, ulong Seed);

    // The documented behavior, kept as plain data: selected row keys or all rows, a column span, the cursor and anchor cells, and
    // the display index the cursor had when it was last placed or reconciled.
    sealed class Model
    {
        public GridCell<int>? Cursor, Anchor;
        public readonly HashSet<int> Rows = [];
        public bool All;
        public (int Start, int End) Columns;
        public int CursorIndex;

        public void Clear() { Rows.Clear(); All = false; Cursor = Anchor = null; Columns = (0, 0); }

        void Place(List<int> rows, GridCell<int> cell) { Cursor = cell; CursorIndex = rows.IndexOf(cell.Row); }

        // The rectangle between the anchor and the cursor in display order (the cursor's row alone when the anchor's row is gone).
        void Span(List<int> rows)
        {
            All = false;
            Rows.Clear();
            var a = Anchor!.Value; var c = Cursor!.Value;
            int ci = rows.IndexOf(c.Row), ai = rows.IndexOf(a.Row) is >= 0 and var i ? i : ci;
            for (int r = Math.Min(ai, ci); r <= Math.Max(ai, ci); r++) Rows.Add(rows[r]);
            Columns = (Math.Min(a.Column, c.Column), Math.Max(a.Column, c.Column) + 1);
        }

        public void SelectAll(List<int> rows, int columns)
        {
            if (rows.Count == 0 || columns <= 0) { Clear(); return; }
            Rows.Clear(); All = true;
            if (Cursor is null) Place(rows, new(rows[0], 0));
            Anchor = new(rows[0], 0);
            Columns = (0, columns);
        }

        public void Click(List<int> rows, GridCell<int> cell, bool extend, bool toggle)
        {
            if (extend && Anchor is not null) { Place(rows, cell); Span(rows); return; }
            if (toggle)
            {
                if (All) { All = false; Rows.UnionWith(rows); }
                if (!Rows.Remove(cell.Row)) Rows.Add(cell.Row);
                Place(rows, cell);
                Anchor = cell;
                if (Columns.End <= Columns.Start) Columns = (cell.Column, cell.Column + 1);
                return;
            }
            Place(rows, cell); Anchor = cell; Span(rows);
        }

        public bool Move(List<int> rows, GridMove move, bool extend, int columns, int pageRows)
        {
            if (rows.Count == 0 || columns <= 0) return false;
            int row = Cursor is { } c ? rows.IndexOf(c.Row) : -1;
            if (row < 0)
            {
                var first = new GridCell<int>(rows[0], 0);
                Place(rows, first); Anchor = first; Span(rows);
                return true;
            }
            int col = Math.Clamp(Cursor!.Value.Column, 0, columns - 1), page = Math.Max(1, pageRows), last = rows.Count - 1;
            (row, col) = move switch
            {
                GridMove.Up => (row - 1, col), GridMove.Down => (row + 1, col),
                GridMove.Left => (row, col - 1), GridMove.Right => (row, col + 1),
                GridMove.PageUp => (row - page, col), GridMove.PageDown => (row + page, col),
                GridMove.RowStart => (row, 0), GridMove.RowEnd => (row, columns - 1),
                GridMove.First => (0, col), _ => (last, col),
            };
            var cell = new GridCell<int>(rows[Math.Clamp(row, 0, last)], Math.Clamp(col, 0, columns - 1));
            Place(rows, cell);
            if (!extend || Anchor is null || !rows.Contains(Anchor.Value.Row)) Anchor = cell;
            Span(rows);
            return true;
        }

        public void Reconcile(List<int> rows)
        {
            if (rows.Count == 0) { Clear(); return; }
            if (!All) Rows.IntersectWith(rows);
            if (Cursor is { } c)
            {
                if (!rows.Contains(c.Row))
                {
                    Cursor = new GridCell<int>(rows[Math.Clamp(CursorIndex, 0, rows.Count - 1)], c.Column);
                    if (!All && Rows.Count == 0) Rows.Add(Cursor.Value.Row);
                }
                CursorIndex = rows.IndexOf(Cursor.Value.Row);
            }
            if (Anchor is { } a && !rows.Contains(a.Row)) Anchor = Cursor;
        }
    }

    // New rows after a data change: some rows dropped, fresh keys inserted, sometimes reversed, sometimes none at all.
    static List<int> Refresh(List<int> rows, ulong seed, ref int nextKey)
    {
        var g = new Gen(seed);
        if (g.Chance(0.1)) return [];
        var next = rows.Where(_ => !g.Chance(0.3)).ToList();
        if (g.Chance(0.3)) next.Reverse();
        for (int n = g.Int(0, 4); n > 0; n--) next.Insert(g.Int(0, next.Count), nextKey++);
        return next;
    }

    static void Check(GridSelection<int> sel, Model m, List<int> rows, int step)
    {
        var view = GridRows.From(rows);
        string at = $"step {step}";
        Assert.Equal(m.Cursor, sel.Cursor, at + " cursor");
        Assert.Equal(m.Anchor, sel.Anchor, at + " anchor");
        Assert.Equal(m.Columns, sel.Columns, at + " columns");
        Assert.Equal(m.All, sel.AllRows, at + " all rows");
        Assert.Equal(m.All ? rows.Count : m.Rows.Count, sel.SelectedCount(view), at + " selected count");
        Assert.SequenceEqual(rows.Where(k => m.All || m.Rows.Contains(k)).ToList(), sel.SelectedRows(view).ToList(), at + " selected rows");
        foreach (int key in rows.Append(-1))
            for (int col = -1; col <= 5; col++)
            {
                bool rowIn = m.All || m.Rows.Contains(key);
                Assert.Equal(rowIn, sel.IsRowSelected(key), $"{at} row {key} selected");
                Assert.Equal(rowIn && col >= m.Columns.Start && col < m.Columns.End, sel.IsSelected(key, col), $"{at} cell ({key}, {col}) selected");
            }
    }

    static Step NextStep(Gen g) => new(g.Int(0, 6), g.Int(0, 30), g.Int(-1, 5), g.Int(-1, 6), g.Bool(), g.Chance(0.3), g.NextULong());

    public static void Register(TestRegistry t)
    {
        t.Test("regress/grid selection: clicks, moves, select-all, clear and refreshes follow the documented rules", () =>
            Prop.ForAll(g => (Count: g.Int(0, 24), Steps: g.List(1, 40, NextStep)), x =>
            {
                var rows = Enumerable.Range(0, x.Count).ToList();
                int nextKey = 1000;
                var sel = new GridSelection<int>();
                var m = new Model();
                for (int i = 0; i < x.Steps.Count; i++)
                {
                    var s = x.Steps[i];
                    var view = GridRows.From(rows);
                    switch (s.Kind)
                    {
                        case 0 when rows.Count > 0:
                            var cell = new GridCell<int>(rows[s.A % rows.Count], Math.Max(0, s.B));
                            sel.Click(view, cell, s.Extend, s.Toggle);
                            m.Click(rows, cell, s.Extend, s.Toggle);
                            break;
                        case 1:
                            var move = (GridMove)(s.A % 10);
                            Assert.Equal(m.Move(rows, move, s.Extend, s.B, s.C), sel.Move(view, move, s.Extend, s.B, s.C), $"step {i} {move} moved");
                            break;
                        case 2: sel.SelectAll(view, s.B); m.SelectAll(rows, s.B); break;
                        case 3 when s.Toggle: sel.Clear(); m.Clear(); break;
                        case 4:
                            rows = Refresh(rows, s.Seed, ref nextKey);
                            sel.Reconcile(GridRows.From(rows)); m.Reconcile(rows);
                            break;
                        // The rows change and the app forgets Reconcile: operations still use the rows they are given.
                        case 5: rows = Refresh(rows, s.Seed, ref nextKey); break;
                        case 6:
                            int unknown = -2 - s.A;
                            Assert.Throws<ArgumentException>(() => sel.Click(view, new GridCell<int>(unknown, 0)));
                            break;
                    }
                    Check(sel, m, rows, i);
                }
            }, cases: 300));

        t.Test("regress/grid selection: after select-all on an empty selection, a removed first row hands the cursor to the row now first", () =>
        {
            var rows = new List<int> { 0, 1, 2, 3, 4, 5, 6, 7 };
            var sel = new GridSelection<int>();
            sel.Click(GridRows.From(rows), new GridCell<int>(6, 1));
            sel.Clear();
            sel.SelectAll(GridRows.From(rows), 3);
            Assert.Equal(new GridCell<int>(0, 0), sel.Cursor);
            rows.RemoveAt(0);
            sel.Reconcile(GridRows.From(rows));
            Assert.Equal(new GridCell<int>(1, 0), sel.Cursor, "the row now at the cursor's index 0");
            Assert.Equal(-1, GridRows.From(rows).IndexOf(0), "a key that is gone has index -1");
            // Click takes any column; a move starts from it clamped to the grid's columns.
            sel.Click(GridRows.From(rows), new GridCell<int>(3, -1));
            sel.Move(GridRows.From(rows), GridMove.Right, false, 3, 5);
            Assert.Equal(new GridCell<int>(3, 1), sel.Cursor, "right from column -1 moves from column 0");
        });

        t.Test("regress/grid actions: UseBindings registers the actions and keeps the defaults out; copy without cells writes nothing; moves and select-all redraw", () =>
        {
            var sel = new GridSelection<int>();
            var rows = GridRows.From(Enumerable.Range(0, 20).ToList());
            int columns = 3, renders = 0;
            FocusHandle? focus = null;
            using var cx = TestAppContext.New(new Size(300, 200));
            cx.Update(app =>
            {
                var mine = GridActions.MacBindings;
                GridActions.UseBindings(app, mine);
                foreach (var b in mine) Assert.True(app.ActionRegistry.Contains(b.Action.Name), b.Action.Name + " is registered by name");
                int bound = app.Keymap.Bindings.Count;
                GridActions.EnsureBindings(app);
                Assert.Equal(bound, app.Keymap.Bindings.Count, "EnsureBindings adds no defaults after UseBindings");
            });
            cx.OpenWindow(() => new TestView((w, c) =>
            {
                renders++;
                focus ??= c.FocusHandle().TabStop(true);
                return GridActions.Wire(Ui.Div().Id("grid").KeyContext(GridActions.KeyContext).Size(Length.Full).TrackFocus(focus), sel, () => rows,
                    columnCount: columns, pageRows: () => 5, cell: (r, col) => $"{r}:{col}");
            }));
            cx.SimulateWindowActivation(true);
            cx.Update(app => focus!.Focus(cx.Window!));
            cx.RunUntilParked();

            cx.SimulateKeystrokes("cmd-c");
            Assert.Null(cx.ClipboardText, "nothing selected: nothing copied");
            int before = renders;
            cx.SimulateKeystrokes("down");
            cx.RunUntilParked();
            Assert.True(renders > before, "a move redraws the grid");
            before = renders;
            cx.SimulateKeystrokes("cmd-a");
            cx.RunUntilParked();
            Assert.True(renders > before, "select-all redraws the grid");
            Assert.Equal((0, 3), sel.Columns);
            sel.Click(rows, new GridCell<int>(4, 2));
            columns = 2; // the next render wires the grid with fewer columns than the selection names
            cx.SimulateKeystrokes("down");
            cx.RunUntilParked();
            Assert.Equal((2, 3), sel.Columns);
            cx.SimulateKeystrokes("cmd-c");
            Assert.Null(cx.ClipboardText, "a selection past the last column copies nothing");
            cx.SimulateKeystrokes("cmd-a");
            rows = GridRows.From(new List<int>());
            cx.SimulateKeystrokes("cmd-c");
            Assert.Null(cx.ClipboardText, "select-all over rows that are gone copies nothing");
        });

        // Cells built from the characters Tsv must quote, the quote itself and plain text.
        static string Cell(Gen g) => string.Concat(g.List(0, 3, g2 => g2.Pick("a", "b c", "\t", "\n", "\r", "\r\n", "\"", "\"\"", "")));

        t.Test("regress/tsv: Format then Parse gives back every cell, with or without a trailing line end", () =>
            Prop.ForAll(g => (Rows: g.Int(1, 4), Columns: g.Int(1, 4), Grid: g.List(16, 16, Cell), End: g.Pick("", "\n", "\r\n")), x =>
            {
                int rowCount = x.Rows;
                // Some empty cells come back from the callback as null, which Format writes as empty.
                string? At(int row, int col)
                {
                    string v = x.Grid[row * 4 + col];
                    return v.Length == 0 && (row + col) % 3 == 0 ? null : v;
                }
                string text = Tsv.Format(Enumerable.Range(0, rowCount), (0, x.Columns), At);
                var back = Tsv.Parse(text + x.End);
                Assert.Equal(rowCount, back.Count, $"rows of <{text}>");
                for (int r = 0; r < rowCount; r++)
                    Assert.SequenceEqual(Enumerable.Range(0, x.Columns).Select(c => At(r, c) ?? "").ToList(), back[r].ToList(), $"row {r} of <{text}>");
            }, cases: 400));

        t.Test("regress/tsv: Format writes a column span, quotes only cells that need it, and Parse reads every line end and stray quote", () =>
        {
            Assert.Equal("1\t2\n11\t12", Tsv.Format(new[] { 0, 1 }, (1, 3), (r, c) => (r * 10 + c).ToString()));
            Assert.Equal("", Tsv.Format(Array.Empty<int>(), (0, 1), (_, _) => "x"));
            Assert.Equal("\"\"", Tsv.Format(new[] { 0 }, (0, 1), (_, _) => ""));
            Assert.Equal("a\n\"\"", Tsv.Format(new[] { 0, 1 }, (0, 1), (r, _) => r == 0 ? "a" : null));
            Assert.Equal("a\n\"\"", Tsv.Format(new[] { 0, 1 }, (2, 3), (r, _) => r == 0 ? "a" : ""), "one column that is not the first");
            Assert.Equal("\t", Tsv.Format(new[] { 0 }, (0, 2), (_, _) => ""));
            Assert.Equal("a b\t\"q\"\"\"\t\"c\rd\"", Tsv.Format(new[] { 0 }, (0, 3), (_, c) => c switch { 0 => "a b", 1 => "q\"", _ => "c\rd" }));
            static string Rows(string text) => string.Concat(Tsv.Parse(text).Select(r => "[" + string.Join(",", r) + "]"));
            Assert.Equal("[a,b][c]", Rows("a\tb\rc"));
            Assert.Equal("[a,b][c]", Rows("a\tb\r\nc\r"));
            Assert.Equal("[a][][b]", Rows("a\n\nb"));
            Assert.Equal("", Rows(""));
            Assert.Equal("[,]", Rows("\t"));
            Assert.Equal("[a\"b]", Rows("a\"b"), "a quote inside a cell is literal");
            Assert.Equal("[xy]", Rows("\"x\"y"), "text after a closing quote joins the cell");
            Assert.Equal("[open]", Rows("\"open"), "an unclosed quote runs to the end");
            Assert.Equal("[q\"]", Rows("\"q\"\"\""), "a doubled quote at the end");
            Assert.Equal("[]", Rows("\"\""), "one empty quoted cell");
            Assert.Equal("[][]", Rows("\n\"\""), "an empty row, then an empty quoted cell");
            Assert.Equal("[\"]", Rows("\"\"\""), "an unclosed cell holding one doubled quote");
        });
    }
}
