using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>PARITY 3.1 (A part): app menus with actions, key equivalents, OS actions, validation (enabled state) and the Dock menu,
/// invoked in-process with -[NSMenu performActionForItemAtIndex:] after -[NSMenu update] (no clicks, no permissions).</summary>
static class MenuTests
{
    sealed record TestAction(string Id) : IAction;

    public static void Register(TestRegistry t) => t.Group("menus", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        var P = WindowTests.P;

        t.Test("app menu items: key equivalents, validation, performActionForItemAtIndex dispatches the action", () =>
        {
            var save = new TestAction("save"); var export = new TestAction("export");
            var got = new List<IAction>();
            var prevAction = P.OnMenuAction; var prevValidate = P.OnValidateMenuAction;
            P.OnMenuAction = a => got.Add(a);
            IPlatformBackend ip = P;
            ip.OnValidateMenuAction = a => !ReferenceEquals(a, export);
            try
            {
                ip.SetMenus([
                    new PlatformMenu("File", [new("Save", save, "cmd-s"), PlatformMenuItem.Separator, new("Export", export, "shift-cmd-e")]),
                    new PlatformMenu("Edit", [new("Copy", KeyEquivalent: "cmd-c", OsAction: "copy")]),
                ]);
                var d = MacPlatform.DescribeMenus();
                Assert.True(d.StartsWith("File submenu\n"), d);
                Assert.True(d.Contains("  Save key=s mods=cmd enabled=1 action=app:"), d);
                Assert.True(d.Contains("  Export key=e mods=shift,cmd enabled=0 action=app:"), "validation disables Export:\n" + d);
                Assert.True(d.Contains("  Copy key=c mods=cmd") && d.Contains("action=os:copy:"), d);
                Assert.Equal(1, MacPlatform.PerformMenuItem("File/Save"));
                Assert.Equal(1, got.Count); Assert.True(ReferenceEquals(save, got[0]), "OnMenuAction got the Save action");
                Assert.Equal(-1, MacPlatform.PerformMenuItem("File/Export"), "disabled by OnValidateMenuAction");
                Assert.Equal(-2, MacPlatform.PerformMenuItem("File/Nope"));
                Assert.Equal(1, got.Count, "disabled item did not dispatch");
                ip.OnValidateMenuAction = null;
                Assert.Equal(1, MacPlatform.PerformMenuItem("File/Export"), "enabled again without a validator");
                Assert.True(ReferenceEquals(export, got[^1]), "Export dispatched");
            }
            finally { P.OnMenuAction = prevAction; P.OnValidateMenuAction = prevValidate; P.SetMenus([]); }
        });

        t.Test("dock menu: applicationDockMenu: returns it; items dispatch actions", () =>
        {
            var newWindow = new TestAction("new-window");
            var got = new List<IAction>();
            var prevAction = P.OnMenuAction;
            P.OnMenuAction = a => got.Add(a);
            try
            {
                ((IPlatformBackend)P).SetMenus([new PlatformMenu("File", [new("Save", new TestAction("save"), "cmd-s")])]);
                ((IPlatformBackend)P).SetDockMenu([new("New Window", newWindow), PlatformMenuItem.Separator, new("Hide", OsAction: "hide")]);
                var d = MacPlatform.DescribeMenus(dock: true);
                Assert.True(d.StartsWith("New Window key= mods= enabled=1 action=app:"), d);
                Assert.True(d.Contains("---") && d.Contains("Hide key= mods= ") && d.Contains("action=os:hide:"), "OS item wired to hide: (AppKit validates it):\n" + d);
                Assert.Equal(1, MacPlatform.PerformMenuItem("dock:New Window"));
                Assert.True(got.Count == 1 && ReferenceEquals(newWindow, got[0]), "dock item dispatched its own action (tags kept apart from the main menu)");
                Assert.True(MacPlatform.DescribeMenus().Contains("Save key=s"), "main menu untouched by SetDockMenu");
                ((IPlatformBackend)P).SetDockMenu([]);
                Assert.Equal("", MacPlatform.DescribeMenus(dock: true), "empty dock menu removed");
            }
            finally { P.OnMenuAction = prevAction; P.SetMenus([]); }
        });
    });
}
