using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>PARITY 3.2: window chrome — background appearance (opaque/transparent/blurred), titlebar options (transparent titlebar,
/// traffic light position), popup and floating kinds, edited flag, start_window_move. Checked by reading NSWindow state back
/// (no screen capture, so no TCC); transparent pixels are checked in the window's own capture.</summary>
static class ChromeTests
{
    static Dictionary<string, string> Chrome(MacWindow w) =>
        w.DescribeChrome().Split(';', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);

    public static void Register(TestRegistry t)
    {
        MacFocusTests.Register(t);
        RegisterChrome(t);
        MacWindowKindTests.Register(t);
    }

    static void RegisterChrome(TestRegistry t) => t.Group("chrome", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        var P = WindowTests.P;

        t.Test("background appearance: opaque → transparent → blurred → opaque", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "bg", Bounds = new Bounds(360, 200, 160, 100) });
            try
            {
                var c = Chrome(w);
                Assert.True(c["appearance"] == "0" && c["opaque"] == "1" && c["layer_opaque"] == "1" && c["effect"] == "0", w.DescribeChrome());
                IPlatformWindow iw = w;
                iw.SetBackgroundAppearance(WindowBackgroundAppearance.Transparent);
                c = Chrome(w);
                Assert.True(c["opaque"] == "0" && c["bg_alpha"] == "0.00" && c["layer_opaque"] == "0" && c["effect"] == "0", w.DescribeChrome());
                iw.SetBackgroundAppearance(WindowBackgroundAppearance.Blurred);
                c = Chrome(w);
                Assert.True(c["effect"] == "1" && c["view_parent"] == "NSVisualEffectView" && c["opaque"] == "0", w.DescribeChrome());
                Assert.True(c["first_responder_is_view"] == "1", "keyboard focus kept on the Gpx view");
                // Still renders and captures through the effect view.
                float sc = w.ScaleFactor;
                var s = new Scene { ScaleFactor = sc, ViewportSize = new IntSize((int)(160 * sc), (int)(100 * sc)), ClearColor = new Rgba(0, 0, 0, 0) };
                s.Insert(H.Quad(new Bounds(10, 10, 40, 40).Scale(sc), new Rgba(1, 0, 0, 1)));
                w.Draw(s);
                var img = w.CaptureFrame() ?? throw new AssertionException("capture");
                H.Color(img, (int)(20 * sc), (int)(20 * sc), 255, 0, 0, tol: 2, what: "quad drawn on a blurred window");
                Assert.True(H.Px(img, (int)(100 * sc), (int)(80 * sc)).A == 0, "clear alpha 0 stays transparent");
                iw.SetBackgroundAppearance(WindowBackgroundAppearance.Opaque);
                c = Chrome(w);
                Assert.True(c["effect"] == "0" && c["view_parent"] != "NSVisualEffectView" && c["opaque"] == "1" && c["first_responder_is_view"] == "1", w.DescribeChrome());
                Assert.Equal(160f, w.ContentSize.Width, "content size unchanged by the view moves");
            }
            finally { w.Dispose(); }
        });

        t.Test("window opened blurred with a transparent titlebar and moved traffic lights", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions
            {
                Title = "chrome", Bounds = new Bounds(380, 220, 240, 120), WindowBackground = WindowBackgroundAppearance.Blurred,
                Titlebar = new TitlebarOptions(AppearsTransparent: true, TrafficLightPosition: new Point(20, 16)),
            });
            try
            {
                var c = Chrome(w);
                Assert.True(c["effect"] == "1" && c["fullsize"] == "1" && c["titlebar_transparent"] == "1" && c["title_hidden"] == "1", w.DescribeChrome());
                Assert.Equal("20,16", c["close"], "close button at the requested position (window px, top-left)");
                w.Resize(new Size(300, 150)); P.PumpEvents(0.02);
                Assert.Equal("20,16", Chrome(w)["close"], "position kept after a resize");
            }
            finally { w.Dispose(); }
        });

        t.Test("popup and floating kinds, edited flag, movable", () =>
        {
            var popup = (MacWindow)P.OpenWindow(new WindowOptions { Title = "popup", Kind = WindowKind.PopUp, Bounds = new Bounds(400, 240, 80, 40) });
            var floating = (MacWindow)P.OpenWindow(new WindowOptions { Title = "floating", Kind = WindowKind.Floating, Movable = false, Bounds = new Bounds(420, 260, 80, 40) });
            try
            {
                var cp = Chrome(popup); var cf = Chrome(floating);
                Assert.True(cp["level"] == "popup" && cp["titled"] == "0" && cp["close"] == "none", popup.DescribeChrome());
                Assert.True(cf["level"] == "floating" && cf["titled"] == "1" && cf["movable"] == "0", floating.DescribeChrome());
                IPlatformWindow iw = floating;
                Assert.True(!iw.IsEdited && Chrome(floating)["edited"] == "0", "not edited");
                iw.SetEdited(true);
                Assert.True(iw.IsEdited && Chrome(floating)["edited"] == "1", "documentEdited set");
                iw.SetEdited(false);
                Assert.Equal("0", Chrome(floating)["edited"]);
            }
            finally { popup.Dispose(); floating.Dispose(); }
        });

        t.Test("start_window_move needs a mouse-down (the drag itself is not driven: it tracks the real mouse)", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "move", Bounds = new Bounds(440, 280, 120, 60) });
            try
            {
                Assert.True(!w.TryStartWindowMove(), "no button down: no-op");
                ((IPlatformWindow)w).StartWindowMove();   // no-op, no throw
                w.SimulateMouseDown(new Point(10, 10)); w.SimulateMouseUp(new Point(10, 10));
                Assert.True(!w.TryStartWindowMove(), "after mouse up: no-op");
                w.Dispose();
                Assert.True(!w.TryStartWindowMove() && w.DescribeChrome() == "", "inert after close");
            }
            finally { w.Dispose(); }
        });

        // PARITY 2.1.6 (A2): B's WindowOptions fields. Fullscreen start is not driven (it would take over a Space on the shared Mac).
        t.Test("WindowOptions 2.1.6: Minimizable, TabbingIdentifier, DisplayId centering, StartState Maximized; RestoreBounds while zoomed", () =>
        {
            var plain = (MacWindow)P.OpenWindow(new WindowOptions { Title = "opts-plain", Bounds = new Bounds(380, 220, 160, 100) });
            var w = (MacWindow)P.OpenWindow(new WindowOptions
            {
                Title = "opts", Bounds = new Bounds(400, 240, 160, 100), Minimizable = false, TabbingIdentifier = "gpx-a2-tabs",
                AppId = "ignored.on.mac", Decorations = WindowDecorations.Client,
            });
            var primary = P.Displays.First(d => d.IsPrimary);
            var centered = (MacWindow)P.OpenWindow(new WindowOptions { Title = "opts-center", DisplayId = primary.Id });
            var max = (MacWindow)P.OpenWindow(new WindowOptions { Title = "opts-max", Bounds = new Bounds(420, 260, 200, 120), StartState = WindowStartState.Maximized });
            try
            {
                var c0 = Chrome(plain);
                Assert.True(c0["miniaturizable"] == "1" && c0["tabbing_id"] != "gpx-a2-tabs" && c0["zoomed"] == "0", "defaults unchanged: " + plain.DescribeChrome());
                var c = Chrome(w);
                Assert.True(c["miniaturizable"] == "0" && c["minimize_button"] == "0", "Minimizable=false drops NSWindowStyleMaskMiniaturizable: " + w.DescribeChrome());
                Assert.True(c["tabbing_id"] == "gpx-a2-tabs" && c["tabbing_mode"] == "1", "tabbingIdentifier + NSWindowTabbingModePreferred: " + w.DescribeChrome());
                Assert.True(c["titled"] == "1", "Decorations/AppId are ignored on macOS (window keeps its titlebar)");

                var cb = centered.ScreenBounds; var vb = primary.VisibleBounds;
                float dx = Math.Abs(cb.Left + cb.Width / 2 - (vb.Left + vb.Width / 2)), dy = Math.Abs(cb.Top + cb.Height / 2 - (vb.Top + vb.Height / 2));
                Assert.True(dx <= 2 && dy <= 2, $"centered on display {primary.Id}: content {cb} in visible {vb} (off by {dx},{dy})");
                Assert.True(centered.DisplayId == primary.Id, "window reports that display");

                for (int i = 0; i < 50 && !max.IsMaximized; i++) P.PumpEvents(0.01);
                var mf = max.FrameBounds;
                Assert.True(max.IsMaximized && Chrome(max)["zoomed"] == "1", "StartState.Maximized → zoomed: " + max.DescribeChrome());
                Assert.True(mf.Width > 200 + 100 && mf.Height > 120 + 100, "zoomed frame larger than the restore bounds: " + mf);
                // IPlatformWindow.RestoreBounds (B 02:56): the pre-zoom content rect while zoomed; current bounds otherwise.
                var rb = ((IPlatformWindow)max).RestoreBounds;
                Assert.True(Math.Abs(rb.Left - 420) <= 1 && Math.Abs(rb.Top - 260) <= 1 && rb.Width == 200 && rb.Height == 120,
                    "RestoreBounds = the Bounds it opened with: " + rb);
                Assert.True(((IPlatformWindow)plain).RestoreBounds == plain.ScreenBounds, "not zoomed: RestoreBounds = ScreenBounds");
                max.Zoom();
                for (int i = 0; i < 50 && max.IsMaximized; i++) P.PumpEvents(0.01);
                Assert.True(!max.IsMaximized && max.RestoreBounds == max.ScreenBounds && Math.Abs(max.ScreenBounds.Width - 200) <= 1,
                    "unzoomed back to the restore size: " + max.ScreenBounds);
            }
            finally { plain.Dispose(); w.Dispose(); centered.Dispose(); max.Dispose(); P.PumpEvents(0.02); }
        });
        // M2 window chrome (lead, upstream gpui_macos window.rs @7c643f45). Background windows of an Accessory app: nothing is activated,
        // nothing goes fullscreen, the Dock is not bounced (RequestAttention and ToggleWindowTabOverview are not driven).
        t.Test("M2: title, document path, runtime traffic lights + titlebar visibility, Display P3 layer, controls/decorations, double-click actions", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-chrome", Bounds = new Bounds(400, 240, 260, 140) });
            var p3 = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-p3", Bounds = new Bounds(420, 260, 120, 80), UseDisplayP3 = true });
            var fixedW = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-fixed", Bounds = new Bounds(440, 280, 160, 90), Resizable = false, Minimizable = false });
            try
            {
                Assert.Equal("m2-chrome", ((IPlatformWindow)w).Title, "get_title");
                w.SetTitle("m2 renamed ✓");
                Assert.Equal("m2 renamed ✓", ((IPlatformWindow)w).Title, "set_title round-trips (non-ASCII)");

                w.SetTrafficLightPosition(new Point(14, 20));
                Assert.Equal("14,20", Chrome(w)["close"], "set_traffic_light_position at runtime: " + w.DescribeChrome());
                var doc = Path.Combine(Path.GetTempPath(), "gpx-m2-doc.txt");
                w.SetDocumentPath(doc);
                var c = Chrome(w);
                Assert.True(c["represented"] == doc && w.DocumentPath == doc, "set_document_path → representedFilename: " + w.DescribeChrome());
                Assert.Equal("14,20", c["close"], "buttons stay where they were put after the proxy icon changed the titlebar");
                w.SetTitle("again");
                Assert.Equal("14,20", Chrome(w)["close"], "and after a title change");
                w.SetDocumentPath(null);
                Assert.True(w.DocumentPath is null && Chrome(w)["represented"] == "", "null clears it");

                Assert.True(w.NativeTitlebarHidden == false, "titlebar shown by default");
                w.SetNativeTitlebarVisible(false);
                Assert.True(w.NativeTitlebarHidden == true && Chrome(w)["titlebar_hidden"] == "1", "set_native_titlebar_visibility(false) hides the container");
                w.SetNativeTitlebarVisible(true);
                Assert.True(w.NativeTitlebarHidden == false, "and shows it again");

                Assert.True(Chrome(w)["colorspace"].Contains("SRGB", StringComparison.OrdinalIgnoreCase), "default layer: sRGB, got " + Chrome(w)["colorspace"]);
                Assert.True(Chrome(p3)["colorspace"].Contains("DisplayP3", StringComparison.OrdinalIgnoreCase), "use_display_p3: " + Chrome(p3)["colorspace"]);

                Assert.True(w.WindowControls is { Fullscreen: true, Maximize: true, Minimize: true, WindowMenu: true }, "controls: upstream default");
                Assert.Equal(Decorations.Server, w.Decorations, "macOS: server decorations");
                ((IPlatformWindow)w).RequestDecorations(WindowDecorations.Client);
                Assert.Equal(Decorations.Server, w.Decorations, "request_decorations is ignored on macOS");
                Assert.True(w.IsResizable && w.IsMinimizable && !fixedW.IsResizable && !fixedW.IsMinimizable, "is_resizable / is_minimizable");

                var setting = MacWindow.TitlebarDoubleClickSetting;   // read-only; value depends on the user's System Settings
                Assert.True(setting is "" or "Maximize" or "Fill" or "Minimize" or "None", "AppleActionOnDoubleClick read: '" + setting + "'");
                Assert.Equal("none", w.PerformTitlebarAction("None", true, true), "None");
                Assert.True(!w.IsMaximized, "None did nothing");
                Assert.Equal("zoom", w.PerformTitlebarAction("Maximize", true, true), "Maximize zooms");
                for (int i = 0; i < 50 && !w.IsMaximized; i++) P.PumpEvents(0.01);
                Assert.True(w.IsMaximized, "zoomed");
                Assert.Equal("zoom", w.PerformTitlebarAction("Fill", true, true), "Fill zooms (public zoom:)");
                for (int i = 0; i < 50 && w.IsMaximized; i++) P.PumpEvents(0.01);
                Assert.True(!w.IsMaximized, "toggled back");
                var fixedBefore = (fixedW.FrameBounds, fixedW.IsMinimized, fixedW.IsMaximized);   // AppKit can report isZoomed for a non-resizable window
                Assert.Equal("none", fixedW.PerformTitlebarAction("Maximize", fixedW.IsResizable, fixedW.IsMinimizable), "not resizable: no zoom");
                Assert.Equal("none", fixedW.PerformTitlebarAction("Minimize", fixedW.IsResizable, fixedW.IsMinimizable), "not minimizable: no minimize");
                P.PumpEvents(0.05);
                Assert.Equal(fixedBefore, (fixedW.FrameBounds, fixedW.IsMinimized, fixedW.IsMaximized), "fixed window unchanged");
            }
            finally { w.Dispose(); p3.Dispose(); fixedW.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("M2: Dialog kind without a main window, visibility callback on change only, native window state round-trip", () =>
        {
            var dlg = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-dialog", Kind = WindowKind.Dialog, Bounds = new Bounds(400, 240, 200, 100) });
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-state", Bounds = new Bounds(410, 250, 240, 130) });
            try
            {
                var c = Chrome(dlg);
                Assert.True(c["kind"] == "3" && c["titled"] == "1" && c["closable"] == "1" && c["miniaturizable"] == "0" && c["fullscreen_primary"] == "0",
                    "Dialog: titled, closable, no minimize, no fullscreen: " + dlg.DescribeChrome());
                Assert.True(c["sheet"] == "0" && c["level"] == "normal", "no main window (tests never activate): a free-standing dialog, not a sheet");
                Assert.True(!dlg.IsMinimizable, "Dialog is not minimizable");

                var seen = new List<WindowVisibility>();
                w.OnVisibilityChange = v => seen.Add(v);
                w.SimulateOcclusionChange();
                P.PumpEvents(0.02);
                Assert.True(seen.Count == 1 && seen[0] == w.Visibility, $"first occlusion notification reports the current state ({string.Join(",", seen)} vs {w.Visibility})");
                w.SimulateOcclusionChange();
                P.PumpEvents(0.02);
                Assert.Equal(1, seen.Count, "same state again: no second call (reported on change only)");

                var before = w.ScreenBounds;
                var state = w.NativeWindowState();
                Assert.True(state is { Length: > 0 }, "native_window_state: keyed archive bytes");
                w.SetScreenPosition(new Point(before.Left + 60, before.Top + 40));
                w.Resize(new Size(300, 170));
                P.PumpEvents(0.02);
                Assert.True(w.ScreenBounds != before, "moved and resized: " + w.ScreenBounds);
                w.RestoreNativeWindowState(state);
                P.PumpEvents(0.02);
                var after = w.ScreenBounds;
                Assert.True(Math.Abs(after.Left - before.Left) <= 1 && Math.Abs(after.Top - before.Top) <= 1 && Math.Abs(after.Width - before.Width) <= 1
                    && Math.Abs(after.Height - before.Height) <= 1, $"restore_native_window_state: {after} == {before}");
                w.RestoreNativeWindowState([1, 2, 3, 4]);
                P.PumpEvents(0.02);
                Assert.True(Math.Abs(w.ScreenBounds.Left - before.Left) <= 1, "garbage state is ignored");
            }
            finally { dlg.Dispose(); w.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("M2: native tabs — merge_all_windows groups the same tabbing identifier, tabbed_windows maps back, move_tab_to_new_window, identifier off", () =>
        {
            var a = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-tab-a", TabbingIdentifier = "gpx-m2-tabs", Bounds = new Bounds(400, 240, 260, 140) });
            var b = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-tab-b", TabbingIdentifier = "gpx-m2-tabs", Bounds = new Bounds(430, 270, 260, 140) });
            var other = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m2-tab-other", TabbingIdentifier = "gpx-m2-other", Bounds = new Bounds(460, 300, 200, 100) });
            try
            {
                P.PumpEvents(0.05);
                var before = a.TabbedWindows;
                a.MergeAllWindows();
                List<IPlatformWindow>? tabs = null;
                for (int i = 0; i < 100; i++) { P.PumpEvents(0.01); tabs = a.TabbedWindows?.ToList(); if (tabs is { Count: 2 }) break; }
                Assert.True(tabs is { Count: 2 } && tabs.Contains(a) && tabs.Contains(b) && !tabs.Contains(other),
                    $"merge: a+b tabbed (before: {before?.Count.ToString() ?? "null"}, after: {tabs?.Count.ToString() ?? "null"}) " + a.DescribeChrome());
                Assert.True(a.TabBarVisible, "tab bar visible with two tabs");
                Assert.Equal(2, int.Parse(Chrome(b)["tabbed"]), "b sees the same group");
                int activations = MacPlatform.ActivationCount;
                b.MoveTabToNewWindow();
                for (int i = 0; i < 100 && a.TabbedWindows is { Count: > 1 }; i++) P.PumpEvents(0.01);
                Assert.True(a.TabbedWindows is null or { Count: 1 }, "move_tab_to_new_window: a is alone again");
                Assert.True(b.TabbedWindows is null or { Count: 1 } && b.IsVisible, "b is its own visible window: " + b.DescribeChrome());
                // Upstream follows moveTabToNewWindow: with makeKeyAndOrderFront:. AppKit itself makes the moved tab key, but only in an
                // active app; background mode skips the makeKeyAndOrderFront: and the app is never active, so no window is key and the
                // user's frontmost app keeps focus. (This assertion failed when the test process had been activated at launch.)
                var f = MacFocusTests.Focus();
                Assert.True(!b.IsActive && !a.IsActive && f["app_active"] == "0" && f["key"] == "-" && f["front_is_self"] == "0"
                    && MacPlatform.ActivationCount == activations, "the moved tab did not take focus (background mode): " + MacPlatform.DescribeFocus());
                a.SetTabbingIdentifier(null);
                var ca = Chrome(a);
                Assert.True(ca["tabbing_mode"] == "0" && a.TabbingIdentifier is null, "identifier off → automatic mode: " + a.DescribeChrome());
            }
            finally { a.Dispose(); b.Dispose(); other.Dispose(); P.PumpEvents(0.02); }
        });

        // PARITY 3.3.4 (A2): window.prompt as an NSAlert sheet. Answered through the buttons' own actions and key equivalents (no real
        // input, nothing activated).
        t.Test("native prompt: NSAlert sheet, style from level, index = position in answers, Escape, replaced and closed prompts cancel", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "prompt", Bounds = new Bounds(460, 300, 420, 200) });
            int activations = MacPlatform.ActivationCount;
            Task<int>? Wait(Task<int>? task) { for (int i = 0; i < 300 && task is { IsCompleted: false }; i++) P.PumpEvents(0.01); return task; }
            // A sheet that follows another one is attached once the previous sheet has finished ending.
            void Shown() { for (int i = 0; i < 300 && !w.DescribePrompt().EndsWith("parent=1"); i++) P.PumpEvents(0.01); }
            try
            {
                IPlatformWindow iw = w;
                var t1 = iw.Prompt(PromptLevel.Warning, "Save changes?", "They are lost otherwise.",
                    [PromptButton.Ok("Save"), PromptButton.Other("Don't Save"), PromptButton.Cancel("Cancel")]);
                Assert.True(t1 is not null, "the Mac window shows a native prompt");
                Shown();
                var d = w.DescribePrompt();
                Assert.True(d.Contains("style=0;") && d.Contains("message=Save changes?;") && d.Contains("detail=They are lost otherwise.;"), "warning style, texts: " + d);
                Assert.True(d.Contains("buttons=Save#0(return)|Don't Save#1|Cancel#2(esc);"), "order kept, Return on the first, Escape on Cancel: " + d);
                Assert.True(d.Contains("focus=Don't Save;") && d.Contains("sheet=1;parent=1"), "focus on the middle button; shown as a sheet on the window: " + d);
                Assert.True(!t1!.IsCompleted, "waits for an answer");
                Assert.True(w.ClickPromptButton(1), "click Don't Save");
                Assert.Equal(1, Wait(t1)!.Result, "index of the clicked button");
                Assert.Equal("", w.DescribePrompt(), "sheet gone");

                var t2 = iw.Prompt(PromptLevel.Critical, "Discard?", null, [PromptButton.Cancel("Keep"), PromptButton.Ok("Discard")]);
                Shown();
                d = w.DescribePrompt();
                Assert.True(d.Contains("style=2;") && d.Contains("detail=;") && d.Contains("buttons=Keep#0(esc)|Discard#1"), "critical, Cancel first keeps Escape: " + d);
                Assert.True(w.SendPromptKey((char)27), "Escape taken by the sheet");
                Assert.Equal(0, Wait(t2)!.Result, "Escape answers the Cancel button's index");

                var t3 = iw.Prompt(PromptLevel.Info, "First", null, ["A", "B"]);
                Shown();
                Assert.True(w.DescribePrompt().Contains("style=1;"), "informational: " + w.DescribePrompt());
                var t4 = iw.Prompt(PromptLevel.Info, "Second", null, ["Ok"]);
                Assert.True(t3!.IsCanceled, "a new prompt cancels the one still shown");
                Shown();
                Assert.True(w.DescribePrompt().Contains("message=Second;") && w.DescribePrompt().EndsWith("parent=1"), "the new one is shown: " + w.DescribePrompt());
                Assert.True(w.DescribePrompt().Contains("buttons=Ok#0(return)"), "the first button is the default (Return) button: " + w.DescribePrompt());
                Assert.True(w.ClickPromptButton(0), "click Ok");
                Assert.Equal(0, Wait(t4)!.Result, "first button answers 0");

                var t5 = iw.Prompt(PromptLevel.Info, "Closing", null, ["Ok"]);
                Shown();
                w.Dispose();
                Assert.True(Wait(t5)!.IsCanceled, "closing the window cancels the prompt");
                Assert.True(iw.Prompt(PromptLevel.Info, "x", null, ["Ok"]) is null, "closed window: null (in-window fallback)");
                // NSAlert's sheet path asks AppKit to activate the app for every sheet; the no-activation modes drop those requests
                // (lane M), so the user's frontmost app keeps focus even when a window closes with its sheet up.
                P.PumpEvents(0.1);
                Assert.True(MacPlatform.ActivationCount == activations && MacFocusTests.Focus()["app_active"] == "0",
                    "native prompts did not activate the app: " + MacPlatform.DescribeFocus());
            }
            finally { w.Dispose(); P.PumpEvents(0.02); }
        });

        t.Test("no-activation mode: still never activated after the chrome tests (tabs, dialogs, sheets, zoom)", () => MacFocusTests.AssertNeverActivated("after the chrome tests"));
    });
}
