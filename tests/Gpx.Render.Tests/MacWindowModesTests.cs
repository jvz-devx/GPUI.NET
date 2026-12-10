using Gpx.Platform.Mac;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Render.Tests;

/// <summary>
/// Lane M5: macOS window options and modes that would take over the shared Mac's screen if driven for real (gpui_macos window.rs
/// @7c643f45): WindowOptions.AppOwnsTitlebarDrag (app_owns_titlebar_drag), StartState.Fullscreen, Dialog kind shown as a sheet, and
/// toggle_simple_fullscreen. Every test runs on background windows of the never-activated test app. Fullscreen, simple fullscreen and
/// NSApp.presentationOptions go through P.WindowStateOps, which these tests replace with a recorder: the requests and plans are checked,
/// nothing enters fullscreen, no window is framed to the screen and the Dock/menu bar are never touched. The sheet test names one of its
/// own background windows as the main window (P.MainWindowForSheets), because an inactive app has none.
/// </summary>
static class MacWindowModesTests
{
    static MacPlatform P => WindowTests.P;
    static Dictionary<string, string> Chrome(MacWindow w) =>
        w.DescribeChrome().Split(';', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "");

    /// <summary>Records what would change the screen; PresentationOptions is a plain value.</summary>
    sealed class Recorder : IMacWindowStateOps
    {
        public readonly List<MacWindow> Fullscreen = [];
        public readonly List<(MacWindow Window, ulong Mask, NsRect Frame)> Applied = [];
        public readonly List<ulong> PresentationSets = [];
        public ulong Presentation;
        public void ToggleFullscreen(MacWindow window) => Fullscreen.Add(window);
        public void ApplyStyleAndFrame(MacWindow window, ulong styleMask, NsRect frame) => Applied.Add((window, styleMask, frame));
        public ulong PresentationOptions { get => Presentation; set { Presentation = value; PresentationSets.Add(value); } }
    }

    static void WithRecorder(Recorder rec, Action body)
    {
        var prev = P.WindowStateOps;
        P.WindowStateOps = rec;
        try { body(); }
        finally
        {
            P.WindowStateOps = prev;
            Assert.Equal(0, SimpleFullscreenPresentation.WindowCount, "no window left in simple fullscreen");
        }
    }

    sealed class Probe : IRender<Probe>
    {
        public IIntoElement Render(Window window, Context<Probe> cx) => Div().W(120).H(60).Bg(new Rgba(0.3f, 0.5f, 0.7f, 1));
    }

    static void Pump(int n = 5) { for (int i = 0; i < n; i++) P.PumpEvents(0.01); }

    public static void Register(TestRegistry t) => t.Group("window-modes", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("A3/app-owned titlebar drag follows view bounds independently of Movable", () =>
        {
            var tb = new TitlebarOptions(AppearsTransparent: true);
            var owns = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-owns", Bounds = new Bounds(380, 220, 260, 140), Titlebar = tb, AppOwnsTitlebarDrag = true });
            var plain = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-plain", Bounds = new Bounds(400, 240, 260, 140), Titlebar = tb });
            var fixedOwns = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-fixed", Bounds = new Bounds(420, 260, 200, 100), AppOwnsTitlebarDrag = true, Movable = false });
            try
            {
                Pump();
                var c = Chrome(owns);
                Console.WriteLine($"[m5] appkit_titlebar_hook={c["appkit_titlebar_hook"]} (1 = AppKit's NSView has _opaqueRectForWindowMoveWhenInTitlebar on this macOS)");
                Assert.Equal("1", c["app_owns_titlebar_drag"], "option carried to the native window: " + owns.DescribeChrome());
                var sz = owns.ContentSize;
                Assert.Equal($"0,0,{sz.Width:0}x{sz.Height:0}", c["titlebar_opaque_rect"], "the whole view is app-owned titlebar content");
                Assert.Equal("1", c["movable"], "still movable (independent of is_movable, as upstream)");
                var p = Chrome(plain);
                Assert.True(p["app_owns_titlebar_drag"] == "0" && p["titlebar_opaque_rect"] == "0,0,0x0", "default: nothing claimed, AppKit drags: " + plain.DescribeChrome());
                var f = Chrome(fixedOwns);
                var fs = fixedOwns.ContentSize;
                Assert.True(f["movable"] == "0" && f["titlebar_opaque_rect"] == $"0,0,{fs.Width:0}x{fs.Height:0}", "Movable=false does not change the claim: " + fixedOwns.DescribeChrome());
                owns.Resize(new Size(300, 160));
                Pump();
                Assert.Equal("0,0,300x160", Chrome(owns)["titlebar_opaque_rect"], "follows the view's bounds after a resize");
            }
            finally { owns.Dispose(); plain.Dispose(); fixedOwns.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("A3/fullscreen start requests native fullscreen for shown and hidden windows", () =>
        {
            var rec = new Recorder();
            WithRecorder(rec, () =>
            {
                var restore = new Bounds(360, 200, 240, 130);
                var full = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-start-full", Bounds = restore, StartState = WindowStartState.Fullscreen });
                var hidden = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-start-hidden", Bounds = restore, StartState = WindowStartState.Fullscreen, Show = false });
                var windowed = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-start-windowed", Bounds = restore });
                try
                {
                    Pump();
                    Assert.True(rec.Fullscreen.SequenceEqual([full, hidden]), $"one request for each Fullscreen window ({rec.Fullscreen.Count})");
                    Assert.True(!full.IsFullscreen && Chrome(full)["fullscreen_primary"] == "1", "not entered (recorded only); the window can go fullscreen: " + full.DescribeChrome());
                    Assert.Equal(restore, full.ScreenBounds, "Bounds is the restore frame the window opens with");
                    Assert.Equal(restore, full.RestoreBounds, "restore bounds = WindowOptions.Bounds");
                    full.ToggleSimpleFullscreen();
                    full.ToggleFullscreen();
                    full.Close();
                    ((IPlatformWindow)windowed).ToggleFullscreen();
                    Pump();
                    Assert.True(rec.Fullscreen.SequenceEqual([full, hidden, windowed]), "queued requests for the closed window were discarded");
                    Assert.Equal(0, rec.Applied.Count, "the closed window never entered simple fullscreen");
                }
                finally { full.Dispose(); hidden.Dispose(); windowed.Dispose(); P.PumpEvents(0.02); }
            });
        });

        t.Test("A6/simple fullscreen shares and restores presentation options across windows", () =>
        {
            const ulong savedOptions = 1UL << 6;
            var rec = new Recorder { Presentation = savedOptions };
            int activations = MacPlatform.ActivationCount;
            WithRecorder(rec, () =>
            {
                var b = new Bounds(380, 230, 260, 150);
                var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-simple-1", Bounds = b });
                var w2 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-simple-2", Bounds = new Bounds(400, 250, 200, 110) });
                try
                {
                    Pump();
                    var g = w.ReadStyleFrame();
                    Assert.True(g is not null, "the window is on a screen");
                    var (mask, frame, screen) = g!.Value;
                    string chromeBefore = Chrome(w)["style_mask"];

                    w.ToggleSimpleFullscreen();
                    Assert.True(!w.IsSimpleFullscreen && rec.Applied.Count == 0, "deferred to the next run-loop turn, as upstream");
                    Pump();
                    Assert.True(w.IsSimpleFullscreen && !w.IsFullscreen, "simple fullscreen, not native fullscreen");
                    Assert.Equal(1, rec.Applied.Count, "one style/frame change");
                    Assert.True(ReferenceEquals(rec.Applied[0].Window, w) && rec.Applied[0].Mask == MacWindow.BorderlessStyleMask && rec.Applied[0].Frame == screen,
                        $"borderless, framed to its screen {screen}: {rec.Applied[0]}");
                    Assert.True(rec.PresentationSets.SequenceEqual([SimpleFullscreenPresentation.AutoHideDock | SimpleFullscreenPresentation.AutoHideMenuBar]),
                        "first window: Dock and menu bar auto-hide: " + string.Join(",", rec.PresentationSets));
                    Assert.Equal(1, SimpleFullscreenPresentation.WindowCount);
                    Assert.Equal(b, w.RestoreBounds, "RestoreBounds = the bounds before simple fullscreen (upstream window_bounds)");
                    Assert.True(w.ScreenBounds == b && Chrome(w)["style_mask"] == chromeBefore, "recorded only: the real window is unchanged");
                    Assert.Equal("none", w.PerformTitlebarAction("Maximize", true, true), "titlebar double-click does nothing in simple fullscreen");
                    Assert.False(w.TryStartWindowMove(), "start_window_move does nothing in simple fullscreen");
                    Assert.True(w.NativeWindowState() is null, "no native window state in simple fullscreen");

                    w2.ToggleSimpleFullscreen(); Pump();
                    Assert.True(w2.IsSimpleFullscreen && SimpleFullscreenPresentation.WindowCount == 2 && rec.PresentationSets.Count == 1, "second window: counted, options not set again");

                    w.ToggleSimpleFullscreen(); Pump();
                    Assert.True(!w.IsSimpleFullscreen && rec.Applied.Count == 3, "left");
                    Assert.True(ReferenceEquals(rec.Applied[2].Window, w) && rec.Applied[2].Mask == mask && rec.Applied[2].Frame == frame,
                        $"exit restores style mask {mask} and frame {frame}: {rec.Applied[2]}");
                    Assert.True(SimpleFullscreenPresentation.WindowCount == 1 && rec.PresentationSets.Count == 1, "another window still in it: options kept");
                    Assert.Equal(w.ScreenBounds, w.RestoreBounds, "RestoreBounds back to the current bounds");

                    w2.ToggleSimpleFullscreen(); Pump();
                    Assert.True(!w2.IsSimpleFullscreen && SimpleFullscreenPresentation.WindowCount == 0, "both left");
                    Assert.True(rec.PresentationSets.Count == 2 && rec.PresentationSets[1] == savedOptions && rec.Presentation == savedOptions, "last window out restores the saved options");

                    w.ToggleSimpleFullscreen(); Pump();
                    Assert.True(w.IsSimpleFullscreen && SimpleFullscreenPresentation.WindowCount == 1, "entered again");
                    int applied = rec.Applied.Count;
                    w.Dispose(); P.PumpEvents(0.02);
                    Assert.True(SimpleFullscreenPresentation.WindowCount == 0 && rec.Presentation == savedOptions, "closing a window in simple fullscreen gives back its share (upstream close_window)");
                    Assert.Equal(applied, rec.Applied.Count, "closing does not restyle the closed window");
                    w.ToggleSimpleFullscreen(); Pump();
                    Assert.Equal(applied, rec.Applied.Count, "a disposed window ignores the toggle");
                    w2.ToggleSimpleFullscreen(); Pump();
                    w2.Close();
                    Assert.True(!w2.IsSimpleFullscreen && rec.Presentation == savedOptions && SimpleFullscreenPresentation.WindowCount == 0,
                        "the native close notification restores the presentation options before disposal");
                }
                finally { w.Dispose(); w2.Dispose(); P.PumpEvents(0.02); }
            });
            Assert.Equal(activations, MacPlatform.ActivationCount, "no activation");
        });

        t.Test("A6/simple fullscreen ignores native fullscreen and requires a screen to enter", () =>
        {
            var g = (StyleMask: 15UL, Frame: new NsRect(100, 200, 300, 180), ScreenFrame: new NsRect(0, 0, 1512, 982));
            var saved = new SimpleFullscreenSaved(g.Frame, new Bounds(100, 120, 300, 152), 15);
            var (p1, s1) = MacWindow.PlanSimpleFullscreen(nativeFullscreen: true, null, g, new Bounds(1, 2, 3, 4));
            Assert.True(p1 is null && s1 is null, "native fullscreen: no plan, state unchanged (none)");
            var (p2, s2) = MacWindow.PlanSimpleFullscreen(nativeFullscreen: true, saved, g, new Bounds(1, 2, 3, 4));
            Assert.True(p2 is null && ReferenceEquals(s2, saved), "native fullscreen: state kept");
            var (p3, s3) = MacWindow.PlanSimpleFullscreen(false, null, null, new Bounds(1, 2, 3, 4));
            Assert.True(p3 is null && s3 is null, "no screen: nothing");
            var (p4, s4) = MacWindow.PlanSimpleFullscreen(false, null, g, new Bounds(1, 2, 3, 4));
            Assert.True(p4 is SimpleFullscreenPlan.Enter { ScreenFrame: var sf } && sf == g.ScreenFrame, "enter: the screen frame");
            Assert.Equal(new SimpleFullscreenSaved(g.Frame, new Bounds(1, 2, 3, 4), 15), s4, "enter: frame, content bounds and style mask saved");
            var (p5, s5) = MacWindow.PlanSimpleFullscreen(false, saved, g, new Bounds(1, 2, 3, 4));
            Assert.True(p5 is SimpleFullscreenPlan.Exit { Saved: var sv } && ReferenceEquals(sv, saved) && s5 is null, "exit: the saved state, cleared");
        });

        t.Test("A6/native style and frame changes preserve the first responder", () =>
        {
            int activations = MacPlatform.ActivationCount;
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-apply", Bounds = new Bounds(420, 260, 220, 120) });
            try
            {
                Pump();
                var (mask, frame, _) = w.ReadStyleFrame()!.Value;
                var before = w.ScreenBounds;
                var small = new NsRect(frame.X + 20, frame.Y, 200, 100);
                w.ApplyStyleAndFrameNative(MacWindow.BorderlessStyleMask, small);
                Pump();
                var c = Chrome(w);
                Assert.True(c["style_mask"] == "0" && c["titled"] == "0", "borderless: " + w.DescribeChrome());
                Assert.Equal(small, w.ReadStyleFrame()!.Value.Frame, "frame applied");
                Assert.True(c["first_responder_is_view"] == "1" && c["key"] == "0" && !w.IsActive, "view stays first responder; not keyed in the no-activation mode");
                w.ApplyStyleAndFrameNative(mask, frame);
                Pump();
                var c2 = Chrome(w);
                Assert.True(c2["style_mask"] == mask.ToString() && c2["titled"] == "1" && c2["first_responder_is_view"] == "1", "restored: " + w.DescribeChrome());
                Assert.Equal(frame, w.ReadStyleFrame()!.Value.Frame, "frame restored");
                Assert.Equal(before, w.ScreenBounds, "content bounds restored");
                Console.WriteLine($"[m5] NSApp.presentationOptions (read only) = {P.WindowStateOps.PresentationOptions}");
                Assert.Equal(activations, MacPlatform.ActivationCount, "no activation");
            }
            finally { w.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("A3/dialogs attach to the main window or its sheet and detach on close", () =>
        {
            int activations = MacPlatform.ActivationCount;
            var parent = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-sheet-parent", Bounds = new Bounds(360, 200, 360, 240) });
            MacWindow? d1 = null, d2 = null, d3 = null;
            var prevMain = P.MainWindowForSheets;
            P.MainWindowForSheets = parent;
            try
            {
                Pump();
                d1 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-sheet-1", Kind = WindowKind.Dialog, Bounds = new Bounds(0, 0, 220, 110) });
                for (int i = 0; i < 100 && Chrome(d1)["sheet"] != "1"; i++) P.PumpEvents(0.01);
                var c1 = Chrome(d1);
                Assert.True(c1["sheet"] == "1" && c1["sheet_parent"] == "m5-sheet-parent", "a sheet on the main window: " + d1.DescribeChrome());
                Assert.Equal("m5-sheet-1", Chrome(parent)["attached_sheet"], "the parent holds it");

                d2 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-sheet-2", Kind = WindowKind.Dialog, Bounds = new Bounds(0, 0, 180, 90) });
                for (int i = 0; i < 100 && Chrome(d2)["sheet"] != "1"; i++) P.PumpEvents(0.01);
                Assert.True(Chrome(d2)["sheet_parent"] == "m5-sheet-1", "a second dialog goes on the main window's attached sheet (upstream): " + d2.DescribeChrome());

                d2.Dispose(); d2 = null;
                for (int i = 0; i < 100 && Chrome(d1)["attached_sheet"] != "-"; i++) P.PumpEvents(0.01);
                Assert.Equal("-", Chrome(d1)["attached_sheet"], "closing the nested dialog ends its sheet");
                d1.Dispose(); d1 = null;
                for (int i = 0; i < 100 && Chrome(parent)["attached_sheet"] != "-"; i++) P.PumpEvents(0.01);
                Assert.Equal("-", Chrome(parent)["attached_sheet"], "closing the dialog ends the sheet");

                d3 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-sheet-hidden", Kind = WindowKind.Dialog, Bounds = new Bounds(0, 0, 160, 80), Show = false });
                for (int i = 0; i < 100 && Chrome(d3)["sheet"] != "1"; i++) P.PumpEvents(0.01);
                Assert.True(Chrome(d3)["sheet"] == "1" && Chrome(d3)["sheet_parent"] == "m5-sheet-parent", "Show=false: still begun as a sheet (upstream begins it before looking at show): " + d3.DescribeChrome());
                d3.Dispose(); d3 = null;
                for (int i = 0; i < 100 && Chrome(parent)["attached_sheet"] != "-"; i++) P.PumpEvents(0.01);

                P.MainWindowForSheets = prevMain;
                var free = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m5-free-dialog", Kind = WindowKind.Dialog, Bounds = new Bounds(380, 220, 160, 80) });
                try { Pump(); Assert.True(Chrome(free)["sheet"] == "0" && Chrome(free)["sheet_parent"] == "-", "no main window: a free-standing dialog"); }
                finally { free.Dispose(); }
                Assert.Equal(activations, MacPlatform.ActivationCount, "no activation");
            }
            finally
            {
                P.MainWindowForSheets = prevMain;
                d3?.Dispose(); d2?.Dispose(); d1?.Dispose(); parent.Dispose(); P.PumpEvents(0.05);
            }
        });

        t.Test("A6/Window forwards simple fullscreen and preserves restore bounds", () =>
        {
            var rec = new Recorder();
            WithRecorder(rec, () =>
            {
                var app = Gpx.Application.New(P).App;
                Window? core = null;
                app.OpenWindow(new WindowOptions { Title = "m5-core", Bounds = new Bounds(440, 280, 200, 110) }, (w, cx) => { core = w; return cx.New<Probe>(_ => new Probe()); });
                var mw = P.NativeWindows[^1];
                try
                {
                    Pump();
                    Assert.True(core is not null && !core.IsSimpleFullscreen, "opened, not in simple fullscreen");
                    core!.ToggleSimpleFullscreen(); Pump();
                    Assert.True(core.IsSimpleFullscreen && mw.IsSimpleFullscreen && rec.Applied.Count == 1, "entered through the core window");
                    Assert.Equal(new WindowBounds(WindowStartState.Windowed, new Bounds(440, 280, 200, 110)), core.WindowBounds(),
                        "window_bounds in simple fullscreen: Windowed with the bounds before it (upstream)");
                    core.ToggleSimpleFullscreen(); Pump();
                    Assert.True(!core.IsSimpleFullscreen && rec.Applied.Count == 2, "left");
                }
                finally { core?.Close(); P.PumpEvents(0.02); }
            });
        });
    });
}
