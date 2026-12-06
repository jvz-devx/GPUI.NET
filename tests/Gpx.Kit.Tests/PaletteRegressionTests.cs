using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

/// <summary>Regression for coord/issues/D-K-palette-stale-list.md (Workbench, second palette open showed the wrong list).</summary>
static class PaletteRegressionTests
{
    public static void Register(TestRegistry t) => t.Group("palette", t =>
    {
        t.Test("non-matching keywords never rank a command (second open after running a command, D-K-palette-stale-list)", () =>
        {
            // Unit level: only the command whose title or keywords match is returned.
            var cmds = new[] { Kit.Command("Show live surface").Keywords("gpu chart animation"), Kit.Command("Toggle dark theme").Keywords("appearance light"), Kit.Command("Show orders") };
            Assert.SequenceEqual(new[] { "Toggle dark theme" }, CommandPalette.Filter(cmds, "dark theme").Select(c => c.Title));
            Assert.SequenceEqual(new[] { "Show live surface" }, CommandPalette.Filter(cmds, "chart").Select(c => c.Title), "keyword match");
            Assert.SequenceEqual(new[] { "Show orders" }, CommandPalette.Filter(cmds, "orders").Select(c => c.Title));
            // Window level, the Workbench sequence: cmd-k, "live surface", Enter, click a switch twice, cmd-k, "dark theme", Enter.
            bool open = false, on = false; var ran = new List<string>();
            var cx = H.Open((w, app) => Div().Id("root").KeyContext("Repro").P(10)
                .OnAction<Open>((_, w2, _) => { open = true; w2.Refresh(); })
                .Child(Kit.Switch("animate", on).Label("Animate").OnChange((v, w2, _) => { on = v; w2.Refresh(); }))
                .Child(Kit.CommandPalette("palette", open).Commands(
                    Kit.Command("Show orders").Group("View").Shortcut("cmd-1").OnRun((_, _) => ran.Add("orders")),
                    Kit.Command("Show live surface").Group("View").Shortcut("cmd-2").Keywords("gpu chart animation").OnRun((_, _) => ran.Add("surface")),
                    Kit.Command("Toggle sidebar").Group("View").Shortcut("cmd-b").OnRun((_, _) => ran.Add("sidebar")),
                    Kit.Command("Toggle dark theme").Group("View").Keywords("appearance light").OnRun((_, _) => ran.Add("dark")),
                    Kit.Command("Pause or resume animation").Group("Surface").OnRun((_, _) => ran.Add("pause")),
                    Kit.Command("Delete selected rows…").Group("Data").OnRun((_, _) => ran.Add("delete")),
                    Kit.Command("Clear filter").Group("Data").OnRun((_, _) => ran.Add("clear")))
                    .OnOpenChange((v, w2, _) => { open = v; w2.Refresh(); })));
            cx.Update(app => app.BindKeys(new KeyBinding("cmd-k", new Open(), "Repro")));
            cx.Window!.AccessibilityActive = true;
            cx.SimulateClick(new Point(30, 20));
            cx.SimulateKeystrokes("cmd-k");
            Assert.True(open, "opened");
            cx.SimulateInput("live surface");
            cx.SimulateKeystrokes("enter");
            Assert.SequenceEqual(new[] { "surface" }, ran);
            cx.SimulateClick(new Point(30, 20)); cx.SimulateClick(new Point(30, 20));
            cx.SimulateKeystrokes("cmd-k");
            Assert.True(open, "opened again");
            cx.SimulateInput("dark theme");
            cx.RunUntilParked();
            var rows = cx.Window!.AccessibilityTree.Nodes.Where(n => n.Role == AccessibilityRole.ListItem).Select(n => n.Label).ToList();
            var q = cx.Window!.AccessibilityTree.Nodes.Where(n => n.Role == AccessibilityRole.TextInput).Select(n => n.Value).ToList();
            Assert.SequenceEqual(new[] { "Toggle dark theme" }, rows, "rows: " + string.Join(", ", rows) + " query nodes: " + string.Join(", ", q));
            cx.SimulateKeystrokes("enter");
            Assert.SequenceEqual(new[] { "surface", "dark" }, ran);
        });
    });
    sealed record Open : IAction;
}
