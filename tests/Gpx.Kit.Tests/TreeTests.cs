using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class TreeTests
{
    // src/{app.cs, lib/{a.cs, b.cs}}, docs/{readme.md}, build.sh
    static readonly Dictionary<string, string[]> s_children = new()
    {
        ["src"] = ["app.cs", "lib"], ["lib"] = ["a.cs", "b.cs"], ["docs"] = ["readme.md"],
    };
    static IReadOnlyList<string> Kids(string n) => s_children.TryGetValue(n, out var k) ? k : [];
    static readonly string[] s_roots = ["src", "docs", "build.sh"];

    public static void Register(TestRegistry t)
    {
        t.Group("tree", t =>
        {
            t.Test("flatten follows expanded nodes depth-first", () =>
            {
                var rows = Tree<string>.FlattenRows(s_roots, Kids, new HashSet<string> { "src", "lib" });
                Assert.SequenceEqual(new[] { "src", "app.cs", "lib", "a.cs", "b.cs", "docs", "build.sh" }, rows.Select(r => r.Key));
                Assert.SequenceEqual(new[] { 0, 1, 1, 2, 2, 0, 0 }, rows.Select(r => r.Depth));
                Assert.Equal(2, rows[3].Parent);
            });

            t.Test("keyboard: down/up, right expands then enters, left collapses then goes to parent, typeahead, enter activates", () =>
            {
                var state = new TreeState<string>();
                var activated = new List<string>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tree("files", state, s_roots, Kids, n => n)
                    .OnActivate((n, _, _) => activated.Add(n)).AnchoredBy(a)));
                cx.SimulateClick(new Point(H.B(a).Left + 40, H.B(a).Top + 4 + 14));
                Assert.Equal("src", state.Selected);
                cx.SimulateKeystrokes("right");
                Assert.True(state.Expanded.Contains("src"), "right expands");
                cx.SimulateKeystrokes("right");
                Assert.Equal("app.cs", state.Selected);
                cx.SimulateKeystrokes("down right right");
                Assert.Equal("a.cs", state.Selected);
                cx.SimulateKeystrokes("left");
                Assert.Equal("lib", state.Selected);
                cx.SimulateKeystrokes("left");
                Assert.False(state.Expanded.Contains("lib"), "left collapses");
                cx.SimulateKeystrokes("left");
                Assert.Equal("src", state.Selected);
                cx.SimulateKeystrokes("b");
                Assert.Equal("build.sh", state.Selected);
                cx.SimulateKeystrokes("enter");
                Assert.SequenceEqual(new[] { "build.sh" }, activated);
                cx.SimulateKeystrokes("end");
                Assert.Equal("build.sh", state.Selected);
                cx.SimulateKeystrokes("home");
                Assert.Equal("src", state.Selected);
                state.ClearSelection();
                Assert.False(state.HasSelection, "ClearSelection clears HasSelection");
                Assert.Null(state.Selected, "no selected key after ClearSelection");
                cx.SimulateKeystrokes("down");
                Assert.True(state.HasSelection && state.Selected == "src", "down without a selection selects the first row");
            });

            t.Test("keys handled before the next frame act on the current rows (D-K-workbench-gaps 5)", () =>
            {
                var state = new TreeState<string>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tree("files", state, s_roots, Kids, n => n).AnchoredBy(a)));
                cx.SimulateClick(new Point(H.B(a).Left + 40, H.B(a).Top + 4 + 14));
                Assert.Equal("src", state.Selected);
                // Two key-downs with no frame in between (a batch of AppKit key events): "right" expands src, "down" must then
                // move to its first child, not to the next row of the old (collapsed) list.
                var pw = cx.PlatformWindow();
                pw.SimulateInput(new KeyDownEvent(Keystroke.Parse("right")));
                pw.SimulateInput(new KeyDownEvent(Keystroke.Parse("down")));
                pw.SimulateInput(new KeyDownEvent(Keystroke.Parse("right")));
                pw.SimulateInput(new KeyDownEvent(Keystroke.Parse("down")));
                cx.RunUntilParked();
                Assert.True(state.Expanded.Contains("src"), "src expanded");
                Assert.Equal("lib", state.Selected, "right (expand) down (app.cs) right (leaf: no-op) down (lib)");
                pw.SimulateInput(new KeyDownEvent(Keystroke.Parse("right")));
                pw.SimulateInput(new KeyDownEvent(Keystroke.Parse("down")));
                cx.RunUntilParked();
                Assert.Equal("a.cs", state.Selected, "expand lib, then its first child in the same batch");
            });

            t.Test("virtualized: 10,000 expanded children build only visible rows", () =>
            {
                var kids = Enumerable.Range(0, 10_000).Select(i => "file" + i).ToArray();
                var state = new TreeState<string>();
                state.Expanded.Add("big");
                int labels = 0;
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tree("big", state, ["big"], n => n == "big" ? kids : [], n => { labels++; return n; })));
                Assert.True(cx.Window!.Diagnostics.LayoutNodes < 200, $"nodes {cx.Window!.Diagnostics.LayoutNodes}");
                Assert.True(labels < 100, $"labels built {labels}");
            });
        });
    }
}
