using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

// Property tests for bugs fixed in Kit components (palette, key display, theme, tree, data grid).
static class RegressKitTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("regress/palette", t =>
        {
            // 5643e63 (comment at CommandPalette.Filter: a missing keyword match minus 100 wrapped around to a huge score)
            t.Test("Filter returns exactly the matching commands, best score first, stable for ties", () =>
                Prop.ForAll(g => (Cmds: g.List(0, 6, g => (Title: g.String(1, 6, "abc o"), Keywords: g.Chance(0.6) ? g.String(1, 8, "abcxy ") : null)),
                    Query: g.String(0, 3, "abcxy ")), c =>
                {
                    var commands = c.Cmds.Select(x => x.Keywords is { } k ? Kit.Command(x.Title).Keywords(k) : Kit.Command(x.Title)).ToList();
                    var expected = c.Cmds.Select((x, i) => (i, s: Math.Max(CommandPalette.Score(c.Query, x.Title) ?? int.MinValue,
                            x.Keywords is { } k && CommandPalette.Score(c.Query, k) is { } ks ? ks - 100 : int.MinValue)))
                        .Where(x => x.s > int.MinValue).OrderByDescending(x => x.s).ThenBy(x => x.i).Select(x => x.i).ToList();
                    var actual = CommandPalette.Filter(commands, c.Query).Select(cmd => commands.IndexOf(cmd)).ToList();
                    Assert.SequenceEqual(expected, actual, "matching commands in score order");
                    foreach (int i in actual)
                        Assert.True(CommandPalette.Score(c.Query, c.Cmds[i].Title) is not null
                            || c.Cmds[i].Keywords is { } k && CommandPalette.Score(c.Query, k) is not null, $"command {i} matches");
                }));
        });

        t.Group("regress/keys", t =>
        {
            // 4c140a2
            t.Test("KeyDisplay.Format never throws and shows text that is not binding syntax as written", () =>
                Prop.ForAll(g => (Text: g.Chance(0.1) ? null : string.Join(" ", g.List(0, 3, g => g.Pick("cmd-k", "ctrl-shift-p", "secondary-s",
                    "Ctrl+D", "+", "-", "a", "alt-", "shift--", "F5", "ctrl-alt-delete", "⌘S", "x y"))), Os: g.Pick(KeyDisplayOs.MacOS, KeyDisplayOs.Windows, KeyDisplayOs.Linux)), c =>
                {
                    string shown = KeyDisplay.Format(c.Text, c.Os);
                    if (string.IsNullOrWhiteSpace(c.Text)) { Assert.Equal("", shown); return; }
                    bool parses = c.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(s =>
                    {
                        try { Keystroke.Parse(s, secondaryIsPlatform: c.Os == KeyDisplayOs.MacOS); return true; }
                        catch (FormatException) { return false; }
                    });
                    if (!parses) Assert.Equal(c.Text, shown, "unparsable text is shown as written");
                }));
        });

        t.Group("regress/theme", t =>
        {
            // cee3c8a
            t.Test("KitTheme returns one instance per change and runs the override at most once per change", () =>
                Prop.ForAll(g => g.List(1, 10, g => g.Int(0, 5)), ops =>
                {
                    var cx = H.Open((w, app) => Div());
                    int calls = 0;
                    // Model: the explicit theme's name, the override's tag (it paints Primary with a red that encodes the tag) and
                    // the appearance. Every op gets its own name or tag, so a cache that survives a change serves visibly stale content.
                    string? explicitName = null;
                    int? overrideTag = null;
                    bool dark = false;
                    cx.Update(app => dark = app.Theme().Appearance == ThemeAppearance.Dark);
                    static Rgba Tagged(int tag) => new(tag / 16f, 0, 0, 1);
                    for (int i = 0; i < ops.Count; i++)
                    {
                        int op = ops[i], tag = i + 1, before = calls;
                        KitTheme a = KitTheme.Light, b = KitTheme.Light;
                        cx.Update(app =>
                        {
                            switch (op)
                            {
                                case 0: app.SetKitTheme(KitTheme.Light with { Name = "Explicit " + tag }); break;
                                case 1: app.SetKitTheme(null); break;
                                case 2: app.SetKitThemeOverride(th => { calls++; return th with { Colors = th.Colors with { Primary = Tagged(tag) } }; }); break;
                                case 3: app.SetKitThemeOverride(null); break;
                                case 4: app.SetKitAppearance(ThemeAppearance.Dark); break;
                                default: app.SetKitAppearance(ThemeAppearance.Light); break;
                            }
                        });
                        switch (op)
                        {
                            case 0: explicitName = "Explicit " + tag; break;
                            case 1: explicitName = null; break;
                            case 2: overrideTag = tag; break;
                            case 3: overrideTag = null; break;
                            default: dark = op == 4; break;
                        }
                        cx.RunUntilParked();
                        cx.Update(app => { a = app.KitTheme(); b = app.KitTheme(); });
                        Assert.True(ReferenceEquals(a, b), $"op {op}: two reads return one instance");
                        cx.Update(app => b = app.KitTheme());
                        Assert.True(ReferenceEquals(a, b), $"op {op}: a later read returns the same instance");
                        Assert.True(calls - before <= 1, $"op {op}: the override ran {calls - before} times for one change");

                        var derived = KitTheme.FromTheme(dark ? Theme.Dark : Theme.Light);
                        var baseTheme = explicitName is null ? derived : KitTheme.Light;
                        Assert.Equal(explicitName ?? derived.Name, a.Name, $"step {i} op {op}: theme name");
                        Assert.Equal(baseTheme.Appearance, a.Appearance, $"step {i} op {op}: appearance");
                        Assert.Equal(baseTheme.Colors.Background, a.Colors.Background, $"step {i} op {op}: background");
                        Assert.Equal(overrideTag is { } k ? Tagged(k) : baseTheme.Colors.Primary, a.Colors.Primary, $"step {i} op {op}: primary");
                    }
                }, cases: 60));
        });

        t.Group("regress/tree", t =>
        {
            // 5643e63 (Tree.cs OnKeyDown: "Read the rows and selection now, not from the last render")
            t.Test("keys batched before a frame end where the same keys with a frame after each end", () =>
                Prop.ForAll(g =>
                {
                    var kids = new Dictionary<string, string[]>();
                    int next = 0;
                    string[] Level(int depth) => [.. Enumerable.Range(0, g.Int(depth == 0 ? 1 : 0, 3)).Select(_ =>
                    {
                        var n = "n" + next++;
                        if (depth < 3) kids[n] = Level(depth + 1);
                        return n;
                    })];
                    var roots = Level(0);
                    return (Roots: roots, Kids: kids, Keys: g.List(1, 10, g => g.Pick("up", "down", "left", "right", "home", "end", "enter")));
                }, c =>
                {
                    (string? Selected, string Expanded) Run(bool batched)
                    {
                        var state = new TreeState<string>();
                        var a = new KitAnchor();
                        var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tree("t", state, c.Roots,
                            n => c.Kids.TryGetValue(n, out var k) ? k : [], n => n).AnchoredBy(a)));
                        cx.SimulateClick(new Point(H.B(a).Left + 40, H.B(a).Top + 4 + 14));
                        var pw = cx.PlatformWindow();
                        foreach (var k in c.Keys)
                        {
                            pw.SimulateInput(new KeyDownEvent(Keystroke.Parse(k)));
                            if (!batched) cx.RunUntilParked();
                        }
                        cx.RunUntilParked();
                        return (state.HasSelection ? state.Selected : null, string.Join(",", state.Expanded.Order()));
                    }
                    Assert.Equal(Run(batched: false), Run(batched: true), "batched keys act on the current rows");
                }, cases: 60));
        });

        t.Group("regress/datagrid", t =>
        {
            // 535ec81 (DataGrid.cs cell OnMouseDown: w2.PreventDefault so the grid's TrackFocus keeps the editor focused)
            t.Test("double-clicking any editable cell leaves the editor focused", () =>
                Prop.ForAll(g => (Rows: g.Int(1, 5), Row: g.Int(0, 4), Col: g.Int(0, 1)), c =>
                {
                    int row = Math.Min(c.Row, c.Rows - 1);
                    var state = new DataGridState<int>();
                    var a = new KitAnchor();
                    var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("g", state, new IndexRows(c.Rows))
                        .Column("A", k => "a" + k, col => col.Editable((_, _, _, _) => { }))
                        .Column("B", k => "b" + k, col => col.Editable((_, _, _, _) => { }))
                        .AnchoredBy(a)));
                    var p = DataGridTests.Cell(H.B(a), row, c.Col);
                    cx.SimulateClick(p);
                    var gridFocus = cx.Window!.FocusedHandle;
                    cx.SimulateClick(p);
                    Assert.Equal(new GridCell<int>(row, c.Col), state.EditingCell!.Value);
                    Assert.True(cx.Window!.FocusedHandle is not null && !Equals(gridFocus, cx.Window!.FocusedHandle), "the editor has focus, not the grid");
                }, cases: 40));

            // R13-INV2 counterexample (V5, same cause as R11-INV V4): the cursor keeps the column of an earlier render, and Enter/F2
            // after the grid lost that column indexed the column array (IndexOutOfRangeException) or passed the stale column to OnActivate.
            // Same cause: an edit in progress outlived its column (EditingCell named a cell that no longer exists, grid keys stayed off).
            t.Test("enter and f2 after the grid loses the cursor's column neither throw nor edit or activate a column it no longer has, and an edit of a removed column ends", () =>
                Prop.ForAll(g => (Before: g.Int(2, 5), After: g.Int(1, 4), Col: g.Int(0, 4), Editable: g.List(5, 5, g => g.Bool()),
                    Key: g.Pick("enter", "f2"), Moves: g.List(0, 3, g => g.Pick("left", "right", "up", "down")), EditFirst: g.Chance(0.3)), c =>
                {
                    int columns = c.Before, after = Math.Min(c.After, c.Before);
                    var state = new DataGridState<int>();
                    var activated = new List<int>();
                    var cx = H.Open((w, app) =>
                    {
                        var grid = Kit.DataGrid("g", state, new IndexRows(4)).OnActivate((cell, _, _) => activated.Add(cell.Column));
                        for (int i = 0; i < columns; i++)
                        {
                            int col = i;
                            grid.Column("C" + col, k => $"{k}:{col}", cc => c.Editable[col] ? cc.Width(60).Editable((_, _, _, _) => { }) : cc.Width(60));
                        }
                        return Div().P(10).Child(grid);
                    });
                    state.Selection.Click(new IndexRows(4), new GridCell<int>(1, Math.Min(c.Col, c.Before - 1)));
                    Assert.True(state.Focus(cx.Window!), "grid rendered");
                    cx.RunUntilParked();
                    if (c.EditFirst) cx.SimulateKeystrokes(c.Key);
                    var editing = state.EditingCell;
                    columns = after;
                    cx.Update(_ => cx.Window!.Refresh());
                    cx.RunUntilParked();
                    if (c.EditFirst)
                    {
                        if (editing is { } ed && ed.Column >= after) Assert.Null(state.EditingCell, $"edit of column {ed.Column} after the grid shrank to {after}");
                        else Assert.Equal(editing, state.EditingCell, "an edit of a live column goes on");
                        return;
                    }
                    if (c.Moves.Count > 0) cx.SimulateKeystrokes(string.Join(" ", c.Moves));
                    var cursor = state.Selection.Cursor!.Value;
                    cx.SimulateKeystrokes(c.Key);
                    cx.RunUntilParked();
                    string what = $"cursor column {cursor.Column} of {after} (was {c.Before}), {c.Key}";
                    Assert.True(state.EditingCell is not { } e || e.Column < after, what + $": editing column {state.EditingCell?.Column}");
                    Assert.True(activated.All(col => col < after), what + $": activated columns [{string.Join(",", activated)}]");
                    if (cursor.Column < after)   // a live column still edits or activates as before
                        Assert.True(c.Editable[cursor.Column] ? state.EditingCell == cursor : activated.SequenceEqual([cursor.Column]), what + ": live column handled");
                }, cases: 80));

            // R13-INV2 counterexample (same cause as V5): a header-edge drag keeps the column it started on, and a drag that went on
            // after a re-render without that column indexed the column array on the next mouse move (IndexOutOfRangeException).
            t.Test("a column resize drag that outlives its column ends without throwing and resizes nothing", () =>
                Prop.ForAll(g => (Before: g.Int(1, 4), After: g.Int(0, 3), Col: g.Int(0, 3), Dx: g.Float(-80, 80)), c =>
                {
                    int columns = c.Before, after = Math.Min(c.After, c.Before), col = Math.Min(c.Col, c.Before - 1);
                    var state = new DataGridState<int>();
                    var a = new KitAnchor();
                    var cx = H.Open((w, app) =>
                    {
                        var grid = Kit.DataGrid("g", state, new IndexRows(3));
                        for (int i = 0; i < columns; i++) { int k = i; grid.Column("C" + k, r => $"{r}:{k}"); }
                        return Div().P(10).Child(grid.AnchoredBy(a));
                    }, new Size(800, 400));
                    var b = H.B(a);
                    var edge = new Point(b.Left + 1 + 140 * (col + 1) - 2, b.Top + 1 + 18);   // default 140 px columns, 36 px header
                    cx.SimulateMouseDown(edge);
                    columns = after;
                    cx.Update(_ => cx.Window!.Refresh());
                    cx.RunUntilParked();
                    cx.SimulateMouseMove(new Point(edge.X + c.Dx, edge.Y), MouseButton.Left);
                    cx.SimulateMouseUp(new Point(edge.X + c.Dx, edge.Y));
                    string what = $"drag on column {col} of {c.Before}, grid shrank to {after}, dx {c.Dx}";
                    if (col >= after)
                        for (int k = 0; k < c.Before; k++) Assert.Null(state.ColumnWidth(k), what + $": column {k} resized");
                    else Assert.Near(MathF.Max(40, 140 + c.Dx), state.ColumnWidth(col) ?? 140, 0.5f, what + ": a live column still resizes");
                }, cases: 60));
        });

        t.Group("regress/kit-state", t =>
        {
            // 2cb598f (KitState clears its pending create in a finally block)
            t.Test("a create that throws leaves nothing it captured reachable once the call returns", () =>
                Prop.ForAll(g => g.List(1, 5, g => g.Bool()), throws =>
                {
                    var payloads = new List<WeakReference>();
                    var cx = H.Open((w, app) =>
                    {
                        for (int i = 0; i < throws.Count; i++) payloads.Add(GetWithPayload(w, "s" + i, throws[i]));
                        return Div();
                    });
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    for (int i = 0; i < payloads.Count; i++)
                        Assert.False(payloads[i].IsAlive, $"call {i} ({(throws[i] ? "throwing" : "returning")} create) left its captured payload reachable");
                    GC.KeepAlive(cx);
                }, cases: 40));
        });
    }

    sealed class Payload { public readonly byte[] Bytes = new byte[256]; }
    sealed class PayloadState;

    // Not inlined, so no local of the test keeps the payload alive.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference GetWithPayload(Window w, string id, bool throws)
    {
        var payload = new Payload();
        try { KitState.Get(w, id, () => throws ? throw new InvalidOperationException(payload.Bytes.Length.ToString()) : new PayloadState()); }
        catch (InvalidOperationException) { }
        return new WeakReference(payload);
    }
}
