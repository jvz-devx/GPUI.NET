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
                    var red = new Rgba(1, 0, 0, 1);
                    foreach (var op in ops)
                    {
                        int before = calls;
                        KitTheme a = KitTheme.Light, b = KitTheme.Light;
                        cx.Update(app =>
                        {
                            switch (op)
                            {
                                case 0: app.SetKitTheme(KitTheme.Light with { Name = "Explicit" }); break;
                                case 1: app.SetKitTheme(null); break;
                                case 2: app.SetKitThemeOverride(th => { calls++; return th with { Colors = th.Colors with { Primary = red } }; }); break;
                                case 3: app.SetKitThemeOverride(null); break;
                                case 4: app.SetKitAppearance(ThemeAppearance.Dark); break;
                                default: app.SetKitAppearance(ThemeAppearance.Light); break;
                            }
                        });
                        cx.RunUntilParked();
                        cx.Update(app => { a = app.KitTheme(); b = app.KitTheme(); });
                        Assert.True(ReferenceEquals(a, b), $"op {op}: two reads return one instance");
                        cx.Update(app => b = app.KitTheme());
                        Assert.True(ReferenceEquals(a, b), $"op {op}: a later read returns the same instance");
                        Assert.True(calls - before <= 1, $"op {op}: the override ran {calls - before} times for one change");
                    }
                }, cases: 60));
        });

        t.Group("regress/tree", t =>
        {
            // WIP fix described at Tree.cs OnKeyDown ("Read the rows and selection now, not from the last render")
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
            // WIP fix described at DataGrid.cs cell OnMouseDown (w2.PreventDefault so the grid's TrackFocus keeps the editor focused)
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
