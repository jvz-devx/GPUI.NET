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

    public static void Register(TestRegistry t) => t.Group("chrome", t =>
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
        // PARITY 3.3.4 (A2): window.prompt as an NSAlert sheet. Answered through the buttons' own actions and key equivalents (no real
        // input, nothing activated).
        t.Test("native prompt: NSAlert sheet, style from level, index = position in answers, Escape, replaced and closed prompts cancel", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "prompt", Bounds = new Bounds(460, 300, 420, 200) });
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
            }
            finally { w.Dispose(); P.PumpEvents(0.02); }
        });
    });
}
