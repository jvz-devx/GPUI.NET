using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Lane C1: the app-wide native tab model (GPUI app.rs SystemWindowTabController @7c643f45), headless. The first three tests are the
// upstream app.rs tests (sync follows the platform grouping, sync keeps a dragged order, add after sync keeps groups) restated for Gpx,
// where every opened window already starts as a group of one.
static class WindowTabTests
{
    static IIntoElement Empty(FnView v, Window w, Context<FnView> c) => Ui.Div();

    static (TestAppContext cx, Window[] ws, SystemWindowTab[] tabs) Windows(int n, WindowOptions? options = null)
    {
        var cx = TestAppContext.New();
        var ws = new Window[n];
        for (int i = 0; i < n; i++) ws[i] = cx.OpenWindow(() => new FnView(Empty), options).Window;
        var tabs = ws.Select((w, i) => new SystemWindowTab($"tab {i}", w.Handle)).ToArray();
        return (cx, ws, tabs);
    }

    static ulong[] Ids(SystemWindowTabController c, Window w) => Assert.NotNull(c.Tabs(w.Id), $"window {w.Id.Value} recorded").Select(t => t.Handle.Id.Value).ToArray();
    static ulong[] Ids(params Window[] ws) => ws.Select(w => w.Id.Value).ToArray();

    public static void Register(TestRegistry t) => t.Group("window-tabs", t =>
    {
        t.Test("every opened window is a group of one; closing a window removes its tab", () =>
        {
            var (cx, ws, _) = Windows(3);
            using var _cx = cx;
            var c = cx.App.SystemWindowTabs;
            Assert.Equal(3, c.TabGroups.Count);
            foreach (var w in ws) Assert.SequenceEqual(Ids(w), Ids(c, w));
            ws[1].Close();
            Assert.Equal(2, c.TabGroups.Count);
            Assert.Null(c.Tabs(ws[1].Id));
        });

        t.Test("upstream: sync_tab_group follows the platform's grouping; an unchanged membership is left alone", () =>
        {
            var (cx, ws, tabs) = Windows(2);
            using var _cx = cx;
            var c = cx.App.SystemWindowTabs;
            c.SyncTabGroup([tabs[0], tabs[1]]);
            Assert.Equal(1, c.TabGroups.Count);
            Assert.SequenceEqual(Ids(ws[0], ws[1]), Ids(c, ws[0]));
            c.SyncTabGroup([tabs[0], tabs[1]]);
            Assert.Equal(1, c.TabGroups.Count);
            c.SyncTabGroup([tabs[1]]);
            Assert.Equal(2, c.TabGroups.Count);
            Assert.Equal(1, c.Tabs(ws[0].Id)!.Count);
            Assert.Equal(1, c.Tabs(ws[1].Id)!.Count);
        });

        t.Test("upstream: sync keeps an order the app set (dragged tabs); windows joining take the platform's positions", () =>
        {
            var (cx, ws, tabs) = Windows(3);
            using var _cx = cx;
            var c = cx.App.SystemWindowTabs;
            c.AddTab(ws[1].Id, [tabs[0], tabs[1]]);   // second joins first's group
            Assert.Equal(2, c.TabGroups.Count, "second left its own group (Gpx: a window is in one group)");
            c.UpdateTabPosition(ws[1].Id, 0);
            Assert.SequenceEqual(Ids(ws[1], ws[0]), Ids(c, ws[0]));
            c.SyncTabGroup([tabs[0], tabs[1]]);   // the platform still reports the old order
            Assert.SequenceEqual(Ids(ws[1], ws[0]), Ids(c, ws[0]), "dragged order kept");
            c.SyncTabGroup([tabs[0], tabs[2], tabs[1]]);
            Assert.Equal(1, c.TabGroups.Count);
            Assert.SequenceEqual(Ids(ws[1], ws[2], ws[0]), Ids(c, ws[0]));
        });

        t.Test("upstream: add_tab after a sync keeps the existing groups", () =>
        {
            var (cx, ws, tabs) = Windows(4);
            using var _cx = cx;
            var c = cx.App.SystemWindowTabs;
            c.SyncTabGroup([tabs[0], tabs[1]]);
            c.AddTab(ws[3].Id, [tabs[3]]);
            Assert.Equal(3, c.TabGroups.Count);
            Assert.SequenceEqual(Ids(ws[0], ws[1]), Ids(c, ws[0]));
            Assert.SequenceEqual(Ids(ws[2]), Ids(c, ws[2]));
            Assert.SequenceEqual(Ids(ws[3]), Ids(c, ws[3]));
        });

        t.Test("merge, move out, remove; merged group is group 0 with the acting window's tabs first", () =>
        {
            var (cx, ws, tabs) = Windows(4);
            using var _cx = cx;
            var c = cx.App.SystemWindowTabs;
            c.SyncTabGroup([tabs[2], tabs[3]]);
            c.MergeAllWindows(ws[2].Id);
            Assert.Equal(1, c.TabGroups.Count);
            Assert.SequenceEqual(Ids(ws[2], ws[3], ws[0], ws[1]), Ids(c, ws[0]));
            c.MoveTabToNewWindow(ws[3].Id);
            Assert.Equal(2, c.TabGroups.Count);
            Assert.SequenceEqual(Ids(ws[2], ws[0], ws[1]), Ids(c, ws[0]));
            Assert.SequenceEqual(Ids(ws[3]), Ids(c, ws[3]));
            Assert.Equal(ws[0].Handle, c.RemoveTab(ws[0].Id)!.Handle);
            Assert.SequenceEqual(Ids(ws[2], ws[1]), Ids(c, ws[1]));
            Assert.Null(c.RemoveTab(ws[0].Id), "already removed");
        });

        t.Test("next/previous tab wrap around; SelectNextTab/SelectPreviousTab activate that window (app-drawn tab bars)", () =>
        {
            var (cx, ws, tabs) = Windows(3);
            using var _cx = cx;
            var c = cx.App.SystemWindowTabs;
            c.SyncTabGroup([tabs[0], tabs[1], tabs[2]]);
            Assert.Equal(ws[1].Handle, c.NextTab(ws[0].Id)!.Handle);
            Assert.Equal(ws[0].Handle, c.NextTab(ws[2].Id)!.Handle, "wraps forward");
            Assert.Equal(ws[2].Handle, c.PreviousTab(ws[0].Id)!.Handle, "wraps backward");
            c.SelectNextTab(ws[2].Id);
            cx.RunUntilParked();
            Assert.True(ws[0].IsActive && !ws[1].IsActive && !ws[2].IsActive, "the tab after the last is the first");
            c.SelectPreviousTab(ws[0].Id);
            cx.RunUntilParked();
            Assert.True(ws[2].IsActive);
        });

        t.Test("next/previous tab group window: group-id order, wrapping, the group's most recently active tab", () =>
        {
            var (cx, ws, tabs) = Windows(4);
            using var _cx = cx;
            var c = cx.App.SystemWindowTabs;
            c.SyncTabGroup([tabs[0], tabs[1]]);   // groups: [w2] [w3] [w0 w1]
            cx.PlatformWindow(ws[1]).Activate(); cx.RunUntilParked();
            cx.PlatformWindow(ws[3]).Activate(); cx.RunUntilParked();
            Assert.Equal(ws[3].Handle, c.NextTabGroupWindow(ws[2].Id));
            Assert.Equal(ws[1].Handle, c.NextTabGroupWindow(ws[3].Id), "most recently active of [w0 w1]");
            Assert.Equal(ws[2].Handle, c.NextTabGroupWindow(ws[0].Id), "wraps to the first group");
            Assert.Equal(ws[1].Handle, c.PreviousTabGroupWindow(ws[2].Id), "wraps to the last group");
            cx.PlatformWindow(ws[0]).Activate(); cx.RunUntilParked();
            Assert.Equal(ws[0].Handle, c.NextTabGroupWindow(ws[3].Id), "w0 is now the most recent of its group");
        });

        t.Test("system Window menu actions (headless platform performs them, then reports): merge by tabbing identifier, move out, toggle bar", () =>
        {
            using var cx = TestAppContext.New();
            var doc = new WindowOptions { TabbingIdentifier = "doc" };
            var a = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var b = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var d = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var other = cx.OpenWindow(() => new FnView(Empty), new WindowOptions { TabbingIdentifier = "other" }).Window;
            var c = cx.App.SystemWindowTabs;
            int changes = 0;
            c.Observe(_ => changes++);
            cx.PlatformWindow(a).SimulateSystemWindowTabAction(SystemWindowTabAction.MergeAllWindows);
            cx.RunUntilParked();
            Assert.SequenceEqual(Ids(a, b, d), Ids(c, a), "windows sharing the identifier merged");
            Assert.SequenceEqual(Ids(other), Ids(c, other), "a different identifier stays apart");
            Assert.SequenceEqual(cx.PlatformWindow(a).TabbedWindows!.Select(p => ((HeadlessWindow)p).Title), new[] { a, b, d }.Select(w => cx.PlatformWindow(w).Title), "model matches the platform group");
            Assert.Equal(1, changes, "observers ran once for the change");

            cx.PlatformWindow(b).SimulateSystemWindowTabAction(SystemWindowTabAction.MoveTabToNewWindow);
            cx.RunUntilParked();
            Assert.SequenceEqual(Ids(a, d), Ids(c, a));
            Assert.SequenceEqual(Ids(b), Ids(c, b));

            bool before = cx.PlatformWindow(a).TabBarVisible;
            cx.PlatformWindow(a).SimulateSystemWindowTabAction(SystemWindowTabAction.ToggleTabBar);
            cx.RunUntilParked();
            Assert.Equal(!before, c.IsVisible, "visibility follows the platform's tab bar");
        });

        t.Test("Show Next/Previous Tab from the system menu: the platform switches, the model does not activate anything (no fight with AppKit)", () =>
        {
            using var cx = TestAppContext.New();
            var doc = new WindowOptions { TabbingIdentifier = "doc" };
            var a = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var b = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var pa = cx.PlatformWindow(a);
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.MergeAllWindows);
            cx.RunUntilParked();
            var c = cx.App.SystemWindowTabs;
            var groupsBefore = Ids(c, a);
            var active = cx.App.ActiveWindow;
            int activations = 0;
            a.ObserveActivation((_, _) => activations++);
            b.ObserveActivation((_, _) => activations++);
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.SelectNextTab);
            cx.RunUntilParked();
            Assert.Equal(cx.PlatformWindow(b), pa.SelectedTab, "platform selected the next tab itself");
            Assert.Equal(0, activations, "Gpx activated no window in response");
            Assert.Equal(active, cx.App.ActiveWindow);
            Assert.SequenceEqual(groupsBefore, Ids(c, a), "model unchanged");
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.SelectPreviousTab);
            cx.RunUntilParked();
            Assert.Equal(pa, pa.SelectedTab);
            Assert.Equal(0, activations);
        });

        t.Test("activation re-syncs a grouping changed outside Gpx (platform merge without a menu action)", () =>
        {
            using var cx = TestAppContext.New();
            var doc = new WindowOptions { TabbingIdentifier = "doc" };
            var a = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var b = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var c = cx.App.SystemWindowTabs;
            cx.PlatformWindow(b).MergeAllWindows();   // e.g. the user dragged a tab; nothing reported
            Assert.Equal(2, c.TabGroups.Count, "not yet known");
            cx.PlatformWindow(a).Activate();
            cx.RunUntilParked();
            Assert.Equal(1, c.TabGroups.Count, "synced on activation");
            Assert.SequenceEqual(Ids(b, a), Ids(c, a), "platform order for a new group");
        });

        t.Test("Window.SetTitle renames the tab; a window opened into an existing platform group joins its record", () =>
        {
            using var cx = TestAppContext.New();
            var doc = new WindowOptions { TabbingIdentifier = "doc" };
            var a = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            var b = cx.OpenWindow(() => new FnView(Empty), doc).Window;
            cx.PlatformWindow(a).SimulateSystemWindowTabAction(SystemWindowTabAction.MergeAllWindows);
            cx.RunUntilParked();
            var c = cx.App.SystemWindowTabs;
            b.SetTitle("Readme");
            Assert.Equal("Readme", c.Tabs(a.Id)!.Single(x => x.Handle.Id == b.Id).Title);
            Assert.Equal("Readme", cx.PlatformWindow(b).Title);
        });
    });
}
