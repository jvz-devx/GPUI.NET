using Gpx.Platform.Mac;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Render.Tests;

/// <summary>Lane M: window kinds, Window-menu tab actions, native popups and in-window anchored overlays on real background windows of an
/// app that is never activated (upstream gpui_macos window.rs / platform.rs @7c643f45). AppKit state is read back; nothing is
/// activated, nothing goes fullscreen or changes Space.</summary>
static class MacWindowKindTests
{
    static Dictionary<string, string> Chrome(MacWindow w) =>
        w.DescribeChrome().Split(';', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);

    sealed class AnchoredView : IRender<AnchoredView>
    {
        public IIntoElement Render(Window window, Context<AnchoredView> cx) =>
            Div().Id("root").W(200).H(150).Bg(Rgba.White).Children(
                // SwitchAnchor (default): the 40x30 box at (190,140) would leave the window, so it flips to its bottom-right anchor.
                Deferred(Anchored().Position(new Point(190, 140)).Child(Div().W(40).H(30).Bg(new Rgba(1, 0, 0, 1)))),
                // SnapToWindow: a 40x20 box at (180,5) is moved back to the right edge.
                Deferred(Anchored().Position(new Point(180, 5)).SnapToWindow().Child(Div().W(40).H(20).Bg(new Rgba(0, 0, 1, 1)))),
                // Attach below a "button" near the bottom: it does not fit below, so it opens above the button.
                Deferred(Anchored().Attach(new Bounds(10, 120, 40, 10), Anchor.BottomLeft).Child(Div().W(30).H(30).Bg(new Rgba(0, 1, 0, 1)))));
    }

    public static void Register(TestRegistry t) => t.Group("window-kinds", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        var P = WindowTests.P;

        t.Test("PopUp, Floating and Dialog are panels as upstream (pop-up: non-activating, every Space + fullscreen auxiliary, utility animation); Normal is a window; all can become key", () =>
        {
            int activations = MacPlatform.ActivationCount;
            var normal = (MacWindow)P.OpenWindow(new WindowOptions { Title = "kind-normal", Bounds = new Bounds(400, 240, 160, 90) });
            var popup = (MacWindow)P.OpenWindow(new WindowOptions { Title = "kind-popup", Kind = WindowKind.PopUp, Bounds = new Bounds(420, 260, 80, 40) });
            var floating = (MacWindow)P.OpenWindow(new WindowOptions { Title = "kind-floating", Kind = WindowKind.Floating, Bounds = new Bounds(440, 280, 80, 40) });
            var dialog = (MacWindow)P.OpenWindow(new WindowOptions { Title = "kind-dialog", Kind = WindowKind.Dialog, Bounds = new Bounds(460, 300, 120, 60) });
            try
            {
                P.PumpEvents(0.05);
                var cn = Chrome(normal); var cp = Chrome(popup); var cf = Chrome(floating); var cd = Chrome(dialog);
                Assert.True(cn["class"] == "window" && cp["class"] == "panel" && cf["class"] == "panel" && cd["class"] == "panel",
                    $"classes: {cn["class"]}/{cp["class"]}/{cf["class"]}/{cd["class"]}");
                Assert.True(cp["nonactivating"] == "1" && cf["nonactivating"] == "0" && cd["nonactivating"] == "0" && cn["nonactivating"] == "0",
                    "only the pop-up is a non-activating panel: " + popup.DescribeChrome());
                Assert.True(cp["level"] == "popup" && cp["titled"] == "0" && cp["all_spaces"] == "1" && cp["fullscreen_aux"] == "1" && cp["animation"] == "4",
                    "pop-up: popup level, borderless, CanJoinAllSpaces|FullScreenAuxiliary, NSWindowAnimationBehaviorUtilityWindow: " + popup.DescribeChrome());
                Assert.True(cf["level"] == "floating" && cf["all_spaces"] == "0" && cn["all_spaces"] == "0", "floating level; only pop-ups join all Spaces");
                Assert.True(new[] { cn, cp, cf, cd }.All(c => c["can_key"] == "1" && c["can_main"] == "1"),
                    "every kind can become key and main (upstream returns YES), including the borderless pop-up");
                Assert.True(cp["hides_on_deactivate"] == "0" && cf["hides_on_deactivate"] == "1" && cd["hides_on_deactivate"] == "1" && cn["hides_on_deactivate"] == "0",
                    "AppKit defaults kept: panels hide when the app resigns active, except the non-activating pop-up; windows do not");
                Assert.True(normal.IsVisible && popup.IsVisible && floating.IsVisible && dialog.IsVisible, "all shown although the app is not active");
                Assert.True(MacPlatform.ActivationCount == activations && MacFocusTests.Focus()["app_active"] == "0", "nothing activated: " + MacPlatform.DescribeFocus());
            }
            finally { normal.Dispose(); popup.Dispose(); floating.Dispose(); dialog.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("Window-menu tab actions go through AppKit's action dispatch to the window and are reported: merge, next/previous (dispatch only), tab bar, move", () =>
        {
            int activations = MacPlatform.ActivationCount;
            var a = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wm-a", TabbingIdentifier = "gpx-wm-tabs", Bounds = new Bounds(400, 240, 260, 140) });
            var b = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wm-b", TabbingIdentifier = "gpx-wm-tabs", Bounds = new Bounds(420, 260, 260, 140) });
            var c = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wm-c", TabbingIdentifier = "gpx-wm-tabs", Bounds = new Bounds(440, 280, 260, 140) });
            var solo = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wm-solo", TabbingIdentifier = "gpx-wm-solo", Bounds = new Bounds(460, 300, 200, 100) });
            var seen = new List<string>();
            foreach (var (w, n) in new[] { (a, "a"), (b, "b"), (c, "c"), (solo, "solo") }) w.OnSystemWindowTabAction = act => seen.Add(n + ":" + act);
            string Selected() => string.Join("", new[] { (a, "a"), (b, "b"), (c, "c") }.Where(p => Chrome(p.Item1)["selected_tab"] == "1").Select(p => p.Item2));
            void Wait(Func<bool> done) { for (int i = 0; i < 100 && !done(); i++) P.PumpEvents(0.01); }
            try
            {
                P.PumpEvents(0.05);
                Assert.True(a.SendSystemWindowTabAction(SystemWindowTabAction.MergeAllWindows), "mergeAllWindows: dispatched");
                Wait(() => a.TabbedWindows is { Count: 3 });
                Assert.True(a.TabbedWindows is { Count: 3 } && !(solo.TabbedWindows is { Count: > 1 }), "merged a, b, c; solo has another identifier");
                var first = Selected();
                Assert.True(first.Length == 1, "one selected tab after the merge: " + first);
                var sel = first == "a" ? a : first == "b" ? b : c;
                // Show Next/Previous Tab reach the window's override through AppKit's action dispatch and are reported. In an app that is
                // not active AppKit does not switch the selected tab (observed: tabGroup.selectedWindow unchanged, every tab still ordered
                // in), so the selection change itself is not asserted here; it needs a key window, i.e. an active app.
                Assert.True(sel.SendSystemWindowTabAction(SystemWindowTabAction.SelectNextTab), "selectNextTab: dispatched");
                P.PumpEvents(0.05);
                Console.Error.WriteLine("[M-evidence] inactive app: selected tab after selectNextTab: " + Selected() + " (before: " + first + ")");
                Assert.True(sel.SendSystemWindowTabAction(SystemWindowTabAction.SelectPreviousTab), "selectPreviousTab: dispatched");
                P.PumpEvents(0.05);
                Console.Error.WriteLine("[M-evidence] inactive app: selected tab after selectPreviousTab: " + Selected());

                bool bar = solo.TabBarVisible;
                Assert.True(solo.SendSystemWindowTabAction(SystemWindowTabAction.ToggleTabBar), "toggleTabBar: dispatched");
                Wait(() => solo.TabBarVisible != bar);
                Assert.True(solo.TabBarVisible != bar, $"tab bar toggled on a single window ({bar} → {solo.TabBarVisible})");
                solo.SendSystemWindowTabAction(SystemWindowTabAction.ToggleTabBar);
                Wait(() => solo.TabBarVisible == bar);
                Assert.True(solo.TabBarVisible == bar, "and back");

                Assert.True(b.SendSystemWindowTabAction(SystemWindowTabAction.MoveTabToNewWindow), "moveTabToNewWindow: dispatched");
                Wait(() => a.TabbedWindows is not { Count: 3 });
                Assert.True(b.TabbedWindows is null or { Count: 1 } && a.TabbedWindows is { Count: 2 }, "b moved out");
                var expected = $"a:MergeAllWindows,{first}:SelectNextTab,{first}:SelectPreviousTab,solo:ToggleTabBar,solo:ToggleTabBar,b:MoveTabToNewWindow";
                Assert.Equal(expected, string.Join(",", seen), "each action reported once, by the window AppKit ran it on");
                Assert.True(MacPlatform.ActivationCount == activations && MacFocusTests.Focus()["key"] == "-", "nothing activated, no key window: " + MacPlatform.DescribeFocus());
            }
            finally { a.Dispose(); b.Dispose(); c.Dispose(); solo.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("AnchoredPopup is rejected as upstream gpui_macos does (PopupNotSupportedException), no native window created", () =>
        {
            var parent = (MacWindow)P.OpenWindow(new WindowOptions { Title = "popup-parent", Bounds = new Bounds(400, 240, 200, 120) });
            try
            {
                int before = P.Windows.Count;
                var app = Gpx.Application.New(P).App;
                var opts = new WindowOptions { Kind = WindowKind.AnchoredPopup, Bounds = new Bounds(0, 0, 120, 80),
                    Popup = new PopupOptions(null!, new Bounds(10, 10, 60, 20), PopupAnchor.BottomLeft, PopupGravity.BottomRight) };
                Assert.Throws<PopupNotSupportedException>(() => P.OpenWindow(opts));
                Assert.Throws<PopupNotSupportedException>(() => app.OpenWindow(opts, (w, cx) => cx.New<AnchoredView>(_ => new AnchoredView())));
                Assert.Equal(before, P.Windows.Count, "no window was created");
            }
            finally { parent.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("in-window anchored overlays on a background Mac window: switch anchor, snap to window and attach-flip use the AppKit content size", () =>
        {
            var app = Gpx.Application.New(P).App;
            app.OpenWindow(new WindowOptions { Title = "anchored", Bounds = new Bounds(400, 240, 200, 150), Renderer = RendererPreference.Metal },
                (w, cx) => cx.New<AnchoredView>(_ => new AnchoredView()));
            var mw = P.NativeWindows[^1];
            try
            {
                float sc = mw.ScaleFactor;
                Assert.True(mw.ContentSize == new Size(200, 150), "content size from AppKit: " + mw.ContentSize);
                int X(float v) => (int)(v * sc);
                RgbaImage? img = null;
                for (int i = 0; i < 200; i++)
                {
                    P.PumpEvents(0.01);
                    img = mw.CaptureFrame();
                    if (img is not null && H.Px(img, X(170), X(125)).R > 200) break;
                }
                if (img is null) throw new AssertionException("no frame");
                H.Color(img, X(170), X(125), 255, 0, 0, tol: 2, what: "flipped box at (150,110)-(190,140)");
                H.Color(img, X(152), X(112), 255, 0, 0, tol: 2, what: "its top-left corner moved to 150,110");
                H.Color(img, X(145), X(105), 255, 255, 255, tol: 2, what: "nothing above-left of it");
                H.Color(img, X(180), X(15), 0, 0, 255, tol: 2, what: "snapped box at (160,5)-(200,25)");
                H.Color(img, X(158), X(15), 255, 255, 255, tol: 2, what: "left of the snapped box");
                H.Color(img, X(25), X(105), 0, 255, 0, tol: 2, what: "attached box opened above the button: (10,90)-(40,120)");
                H.Color(img, X(25), X(135), 255, 255, 255, tol: 2, what: "not below the button");
                H.Color(img, X(100), X(75), 255, 255, 255, tol: 2, what: "background");
            }
            finally { mw.Dispose(); P.PumpEvents(0.02); }
        });
    });
}
