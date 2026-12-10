// M2 lane 2 (worker R), DX11.a gap: recording a REAL Mac window. Opens one Gpx window on MacPlatform in the background (no activation,
// Accessory policy, no menus) and drives it with MacWindow.Simulate* (real NSEvents through [NSWindow sendEvent:], as the DX10 Mac
// self-test does). Checks: StartRecording without RecordingOptions.AllowRealInput is refused with an actionable message; with it, a
// simulated click is recorded with its element id path; inspector input sent the same way is not recorded; typed keys stay redacted.
// Runs only with GPX_NO_ACTIVATE=1 (./gx test and the AOT runner set it) so it never takes focus; GPX_SKIP_WINDOW=1 skips it.
using Gpx;
using Gpx.DevTools;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.DevTools.Tests;

static class MacRecordingTests
{
    public static void Register(TestRegistry t) => t.Group("mac-recording", t =>
    {
        const string name = "real window: StartRecording needs AllowRealInput (actionable refusal); with it a simulated NSEvent click is recorded, inspector input is not";
        if (!OperatingSystem.IsMacOS()) { t.Skip(name, "macOS only: records NSEvents in an NSWindow"); return; }
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip(name, "GPX_SKIP_WINDOW=1"); return; }
        if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") { t.Skip(name, "needs GPX_NO_ACTIVATE=1 (never activate a window from a test)"); return; }

        t.Test(name, () =>
        {
            var P = new MacPlatform(new MacPlatformOptions { Background = true, ActivationPolicy = MacActivationPolicy.Accessory, InstallDefaultMenus = false });
            Assert.True(P.NoActivate, "GPX_NO_ACTIVATE=1 makes Activate a no-op");
            var app = Gpx.Application.New(P).App;
            int clicks = 0;
            var h = app.OpenWindow(new WindowOptions { Title = "gpx-devtools-recording", Bounds = new Bounds(360, 240, 240, 160) },
                (w, cx) => cx.New<TestView>(() => new TestView((w2, c) => Div().Id("root").Size(Length.Full).Bg(Rgba.FromRgb(0xffffff))
                    .Child(Div().Id("btn").W(Length.Px(100)).H(Length.Px(40)).Bg(Rgba.FromRgb(0x3366cc)).OnClick((_, _, _) => clicks++)))));
            var mw = P.NativeWindows[^1];
            var win = h.Window;
            void Pump(Func<bool> until, string what)
            {
                for (int i = 0; i < 300 && !until(); i++) P.PumpEvents(0.01);
                Assert.True(until(), "timed out waiting for " + what);
            }
            try
            {
                Pump(() => win.FrameCount > 0, "first frame");
                Assert.Equal("macos-appkit-metal", P.Name);

                var ex = Assert.Throws<InvalidOperationException>(() => win.StartRecording());
                Assert.True(ex.Message.Contains("AllowRealInput = true", StringComparison.Ordinal) && ex.Message.Contains("StartRecording(", StringComparison.Ordinal),
                    "refusal says how to opt in: " + ex.Message);
                Assert.Null(win.Recorder);
                ex = Assert.Throws<InvalidOperationException>(() => win.StartRecording(new RecordingOptions { IncludeText = true }));
                Assert.Null(win.Recorder);

                var ins = Inspector.Install(win);
                win.StartRecording(new RecordingOptions { AllowRealInput = true });
                var p = new Point(30, 20);

                mw.SimulateKeystrokes("cmd-alt-i");                         // inspector on + pick, through NSEvent
                Pump(() => ins.Active && ins.PickMode, "hotkey via NSEvent");
                mw.SimulateMouseMove(p);
                Pump(() => ins.Hovered is not null, "pick hover");
                mw.SimulateClick(p);
                Pump(() => ins.Selected is not null && !ins.PickMode, "pick click selects");
                mw.SimulateKeystrokes("escape");
                Pump(() => !ins.Active, "Escape turns the inspector off");
                Assert.Equal(0, clicks, "inspector clicks never reached the app");

                mw.SimulateClick(p);                                         // the app's own click
                Pump(() => clicks == 1, "app click");
                mw.SimulateKeystrokes("q z");                                // plain letters: redacted by default
                P.PumpEvents(0.05);
                var rec = Assert.NotNull(win.StopRecording(), "recording");
                var json = rec.ToJson();

                var downs = rec.Events.Where(e => e.Kind == RecordedKind.MouseDown).ToList();
                Assert.Equal(1, downs.Count, "exactly the app's click is recorded:\n" + json);
                Assert.True(downs[0].Target is { } tg && tg.EndsWith("/btn", StringComparison.Ordinal), "click carries the element id path: " + downs[0].Target);
                Assert.Equal(p, downs[0].Position);
                Assert.Equal(1, rec.Events.Count(e => e.Kind == RecordedKind.MouseUp), "the pick click's mouse-up is not recorded");
                var keys = rec.Events.Where(e => e.Kind is RecordedKind.KeyDown or RecordedKind.KeyUp).ToList();
                Assert.True(keys.Count == 4 && keys.All(e => e.Redacted && e.Keystroke is null), "two typed letters, redacted:\n" + json);
                foreach (var leak in new[] { "cmd-alt-i", "escape", "\"q\"", "\"z\"" })
                    Assert.False(json.Contains(leak, StringComparison.Ordinal), "leaked into the recording: " + leak + "\n" + json);
                // Modifier-only events (flagsChanged) are not inspector-specific; document what a real window produced.
                Console.Error.WriteLine($"[mac-recording] events={rec.Events.Count} modifiers={rec.Events.Count(e => e.Kind == RecordedKind.Modifiers)} kinds={string.Join(",", rec.Events.Select(e => e.Kind))}");
            }
            finally { mw.Dispose(); P.PumpEvents(0.05); }
        });
    });
}
