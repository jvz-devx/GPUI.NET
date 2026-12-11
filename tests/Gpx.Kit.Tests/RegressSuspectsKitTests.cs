using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

// Property tests for suspects settled by R12-SUSPECTS (Tree mouse handlers after batched keys, the Tsv round trip) and R13-SUSPECTS
// (CommandPalette.Placeholder after the first render, arrow keys on a disabled Select).
static class RegressSuspectsKitTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("regress/tree-mouse", t =>
        {
            // R12-SUSPECTS item 6: row mouse handlers indexed rows the key handler had re-flattened since the frame was painted
            t.Test("a click batched after keys acts on the node painted under it, or on nothing once that row is gone", () =>
            {
                int gone = 0;
                Prop.ForAll(g =>
                {
                    var kids = new Dictionary<string, string[]>();
                    int next = 0;
                    string[] Level(int depth) => [.. Enumerable.Range(0, g.Int(depth == 0 ? 1 : 0, 3)).Select(_ =>
                    {
                        var n = "n" + next++;
                        if (depth < 2) kids[n] = Level(depth + 1);
                        return n;
                    })];
                    var roots = Level(0);
                    return (Roots: roots, Kids: kids, Open: kids.Keys.Where(_ => g.Bool()).ToArray(), Keys: g.List(0, 6, g => g.Pick("up", "down", "left", "right", "home", "end", "enter")),
                        Row: g.Int(0, 40), Click: g.Pick("single", "double", "chevron"));
                }, c =>
                {
                    IReadOnlyList<string> Children(string n) => c.Kids.TryGetValue(n, out var k) ? k : [];
                    var state = new TreeState<string>();
                    state.Expanded.UnionWith(c.Open);
                    var a = new KitAnchor();
                    var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tree("t", state, c.Roots, Children, n => n)
                        .Height(Length.Px(1200)).AnchoredBy(a)), new Size(640, 1300));
                    cx.SimulateClick(new Point(H.B(a).Left + 9, H.B(a).Top + 5 + 14));
                    cx.RunUntilParked();
                    Assert.Equal(c.Roots[0], state.HasSelection ? state.Selected : null, "the first click selects the first row");
                    var painted = Tree<string>.FlattenRows(c.Roots, Children, state.Expanded);
                    var pw = cx.PlatformWindow();
                    foreach (var k in c.Keys) pw.SimulateInput(new KeyDownEvent(Keystroke.Parse(k)));
                    string? selected = state.HasSelection ? state.Selected : null;
                    var expanded = state.Expanded.ToHashSet();
                    var current = Tree<string>.FlattenRows(c.Roots, Children, expanded);

                    var row = painted[c.Row % painted.Count];
                    var b = H.B(a);
                    var p = new Point(c.Click == "chevron" ? b.Left + 5 + 8 + row.Depth * 16 + 7 : b.Left + 5 + 4 + row.Depth * 16, b.Top + 5 + 28 * (c.Row % painted.Count) + 14);
                    pw.SimulateInput(new MouseDownEvent(MouseButton.Left, p, default, 1));
                    pw.SimulateInput(new MouseUpEvent(MouseButton.Left, p, default, 1));
                    if (c.Click == "double")
                    {
                        pw.SimulateInput(new MouseDownEvent(MouseButton.Left, p, default, 2));
                        pw.SimulateInput(new MouseUpEvent(MouseButton.Left, p, default, 2));
                    }
                    cx.RunUntilParked();

                    bool shown = current.Any(r => r.Key == row.Key);
                    if (!shown) gone++;
                    if (shown)   // a leaf's empty chevron slot passes the press on to its row
                    {
                        selected = row.Key;
                        if (c.Click != "single" && row.HasChildren && !expanded.Remove(row.Key)) expanded.Add(row.Key);
                    }
                    string what = $"keys [{string.Join(" ", c.Keys)}] then a {c.Click} click on painted row {c.Row % painted.Count} ({row.Key}) of [{string.Join(" ", painted.Select(r => r.Key))}], {(shown ? "still shown" : "gone")} in [{string.Join(" ", current.Select(r => r.Key))}]";
                    Assert.Equal(selected, state.HasSelection ? state.Selected : null, what + ": selection");
                    Assert.Equal(string.Join(",", expanded.Order()), string.Join(",", state.Expanded.Order()), what + ": expanded nodes");
                }, cases: 120);
                if (Environment.GetEnvironmentVariable("GPX_PROP_CASES") is null)   // a replay runs one case
                    Assert.True(gone > 0, "some cases click a row whose parent the keys collapsed");
            });
        });

        t.Group("regress/tsv", t =>
        {
            // R12-SUSPECTS item 7: Format wrote a last row of one empty cell as nothing, which Parse reads as the trailing newline
            t.Test("Parse(Format(rows)) returns the rows for any cells and at least one column", () =>
                Prop.ForAll(g =>
                {
                    int cols = g.Int(1, 3);
                    return g.List(0, 4, g => Enumerable.Range(0, cols).Select(_ => g.Chance(0.4) ? "" : g.String(0, 5, "ab \t\n\r\"")).ToArray());
                }, rows =>
                {
                    int cols = rows.Count == 0 ? 1 : rows[0].Length;
                    var text = Tsv.Format(Enumerable.Range(0, rows.Count), (0, cols), (r, col) => rows[r][col]);
                    var back = Tsv.Parse(text);
                    Assert.Equal(rows.Count, back.Count, $"row count of \"{text}\"");
                    for (int r = 0; r < rows.Count; r++) Assert.SequenceEqual(rows[r], back[r], $"row {r} of \"{text}\"");
                }));
        });

        t.Group("regress/palette-placeholder", t =>
        {
            // R13-SUSPECTS item 2: the query TextInput was created with the first render's placeholder and never updated
            t.Test("the query shows the placeholder of the latest render, whether it changed while open or while closed", () =>
                Prop.ForAll(g => g.List(1, 5, g => (Open: g.Bool(), Placeholder: g.Pick("Type a command or search…", "Find", "Run an action"))), steps =>
                {
                    bool open = true; string placeholder = "Search commands…";
                    using var cx = H.Open((w, app) => Div().P(10).Child(Kit.CommandPalette("palette", open).Placeholder(placeholder)
                        .Commands(Kit.Command("Open file").OnRun((_, _) => { }))
                        .OnOpenChange((v, w2, _) => { open = v; w2.Refresh(); })));
                    string? Shown()
                    {
                        cx.Window!.AccessibilityActive = true;
                        cx.RunUntilParked();
                        return cx.Window!.AccessibilityTree.Nodes.SingleOrDefault(n => n.Role == AccessibilityRole.TextInput)?.Placeholder;
                    }
                    Assert.Equal("Search commands…", Shown(), "first render");
                    foreach (var (o, p) in steps)
                    {
                        open = o; placeholder = p;
                        cx.Update(_ => cx.Window!.Refresh());
                        var shown = Shown();
                        if (o) Assert.Equal(p, shown, $"open with placeholder \"{p}\"");
                        else Assert.Equal(null, shown, "closed: no query field");
                    }
                }, cases: 40));
        });

        t.Group("regress/select-disabled", t =>
        {
            // R13-SUSPECTS item 3: the trigger's Down/Up handler opened the list even when the Select was disabled
            t.Test("Down and Up on a focused disabled trigger leave it closed; enabling it again makes them open it", () =>
                Prop.ForAll(g => (ByClick: g.Bool(), Keys: g.List(1, 4, g => g.Pick("down", "up"))), c =>
                {
                    bool disabled = false; var chosen = new List<string>();
                    using var cx = H.Open((w, app) => Div().P(10).Child(Kit.Select("plan", "pro").AriaLabel("Plan").Disabled(disabled)
                        .Option("free", "Free").Option("pro", "Pro").Option("team", "Team").OnChange((v, _, _) => chosen.Add(v))));
                    AccessibilityTree Tree() { cx.Window!.AccessibilityActive = true; cx.RunUntilParked(); return cx.Window!.AccessibilityTree; }
                    AccessibilityNode Combo() => Tree().Nodes.Single(n => n.Role == AccessibilityRole.ComboBox);
                    string? Focused() => Tree() is var tree && tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null;
                    if (c.ByClick)
                    {
                        // A press on a disabled trigger still focuses it: it keeps its focus handle, only the Tab stop goes.
                        disabled = true;
                        cx.Update(_ => cx.Window!.Refresh());
                        cx.SimulateClick(Combo().Bounds.Center);
                    }
                    else
                    {
                        // Focused while enabled, then disabled (a form that disables its fields while it submits).
                        var combo = Combo().Id;
                        Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(combo, AccessibilityAction.Focus, app)));
                        disabled = true;
                        cx.Update(_ => cx.Window!.Refresh());
                    }
                    Assert.True(Combo().Disabled, "the trigger is disabled");
                    Assert.Equal("Plan", Focused(), "the disabled trigger has focus");
                    foreach (var key in c.Keys)
                    {
                        cx.SimulateKeystrokes(key);
                        Assert.Equal(false, Combo().Expanded, key + " on the disabled trigger");
                    }
                    Assert.Equal(0, chosen.Count, "nothing chosen");
                    Assert.Equal("Plan", Focused(), "the disabled trigger keeps focus after the keys");
                    disabled = false;
                    cx.Update(_ => cx.Window!.Refresh());
                    Assert.Equal("Plan", Focused(), "the enabled trigger has focus");
                    Assert.False(Combo().Disabled, "enabled again");
                    cx.SimulateKeystrokes(c.Keys[0]);
                    Assert.Equal(true, Combo().Expanded, c.Keys[0] + " opens the enabled trigger");
                }, cases: 30));
        });
    }
}
