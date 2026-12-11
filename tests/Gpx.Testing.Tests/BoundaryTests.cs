using Gpx.Headless;
using Gpx.Testing.Mac;

namespace Gpx.Testing.Tests;

/// <summary>A driver that claims real-window mode over a headless window: lets the boundary rules be tested without opening an
/// NSWindow. Uses UiDriver's defaults for the real-window-only behavior (no virtual clock, AdvanceClock refuses, no capture).</summary>
sealed class FakeRealDriver(TestAppContext cx, Window window) : UiDriver
{
    readonly HeadlessDriver _h = new(cx, window);
    public override UiTestMode Mode => UiTestMode.RealWindow;
    public override Window Window => _h.Window;
    public override App App => _h.App;
    internal override void Settle() => _h.Settle();
    internal override void Step(TimeSpan step) => _h.Step(step);
    internal override void Draw() => _h.Draw();
    internal override TimeSpan Now => _h.Now;
    internal override void MouseMove(Point p, MouseButton? b, Modifiers m) => _h.MouseMove(p, b, m);
    internal override void MouseDown(Point p, MouseButton b, Modifiers m, int c) => _h.MouseDown(p, b, m, c);
    internal override void MouseUp(Point p, MouseButton b, Modifiers m, int c) => _h.MouseUp(p, b, m, c);
    internal override void Scroll(Point p, Point d, Modifiers m) => _h.Scroll(p, d, m);
    internal override void Keystrokes(string k) => _h.Keystrokes(k);
    internal override void TypeText(string t) => _h.TypeText(t);
    internal override void CommitText(Utf16Range? r, string t) => _h.CommitText(r, t);
    internal override int? FocusedTextLength() => _h.FocusedTextLength();
    internal override string? ReadClipboard() => _h.ReadClipboard();
    internal override void WriteClipboard(string t) => _h.WriteClipboard(t);
    internal override Func<TimeSpan> RecordingClock => _h.RecordingClock;
    internal override RealWindowInfo? RealWindowInfo => new("fake", 2, false, true, "none");
}

static class BoundaryTests
{
    public static void Register(TestRegistry t) => t.Group("boundary", t =>
    {
        t.Test("headless refuses real-window APIs with a clear error and says what headless does not prove", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h));
            Assert.Equal(UiTestMode.Headless, r.Ui.Mode);
            var ex = Assert.Throws<ModeBoundaryException>(() => _ = r.Ui.RealWindow);
            foreach (var s in new[] { "only available in real-window mode", "OS focus", "DPI", "hardware pixels", "IME candidate windows", "screen readers", "MacRealWindowDriver" })
                Assert.True(ex.Message.Contains(s, StringComparison.Ordinal), $"missing '{s}' in {ex.Message}");
            var ex2 = Assert.Throws<ModeBoundaryException>(() => r.Ui.Require(UiTestMode.RealWindow, "OS focus"));
            foreach (var s in new[] { "UiSession.Require", "needs RealWindow mode (OS focus)", "runs in Headless mode", "Fix:", "MacRealWindowDriver" })
                Assert.True(ex2.Message.Contains(s, StringComparison.Ordinal), $"missing '{s}' in {ex2.Message}");
            r.Ui.Require(UiTestMode.Headless, "fine");
            r.Ui.AdvanceClock(TimeSpan.FromMilliseconds(5));   // fine in headless
        });

        t.Test("real-window mode refuses headless-only APIs, takes no capture, budgets in frames, and labels its metadata", () =>
        {
            var cx = TestAppContext.New(new Size(300, 200));
            try
            {
                var (host, vcx) = cx.AddWindowView<Host>((w, c) => { var h = new Host { RootFocus = c.FocusHandle() }; h.Body = (hh, _, _) => V.Root(hh).Child(V.Button(hh, "go", "Go", 10, 10)); return h; });
                var root = ArtifactTests.Root("boundary-real");
                using var ui = new UiSession(new FakeRealDriver(cx, vcx.Window), new UiTestOptions { TestName = "real", ArtifactsDirectory = root, TimeoutFrames = 3 });
                Assert.Equal(UiTestMode.RealWindow, ui.Mode);
                Assert.Equal("fake", ui.RealWindow.Platform);
                var ex = Assert.Throws<ModeBoundaryException>(() => ui.AdvanceClock(TimeSpan.FromSeconds(1)));
                Assert.True(ex.Message.Contains("headless virtual clock", StringComparison.Ordinal), ex.Message);
                var ex2 = Assert.Throws<WaitTimeoutException>(() => ui.WaitFor(() => false, "never"));
                Assert.True(ex2.Message.Contains("real-window mode has no virtual clock", StringComparison.Ordinal), ex2.Message);
                ui.GetByRole(AccessibilityRole.Button, "Go").Click();
                var dir = ui.WriteArtifacts();
                Assert.False(File.Exists(Path.Combine(dir, "capture.png")));
                Assert.True(File.ReadAllText(Path.Combine(dir, "capture-skipped.txt")).Contains("no capture in real-window mode", StringComparison.Ordinal));
                var meta = File.ReadAllText(Path.Combine(dir, "metadata.json"));
                foreach (var s in new[] { "\"mode\": \"real-window\"", "\"realWindow\"", "deterministic timing", "the general pasteboard" })
                    Assert.True(meta.Contains(s, StringComparison.Ordinal), $"missing {s} in {meta}");
                Assert.False(meta.Contains("virtualTimeMs", StringComparison.Ordinal), "no virtual time in real-window metadata");
            }
            finally { cx.Dispose(); }
        });

        t.Test("the Mac real-window driver refuses to run without GPX_NO_ACTIVATE=1 (never activates the app or steals focus)", () =>
        {
            var old = Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE");
            try
            {
                // Unset or anything but "1": the shared platform, the public constructor and Open all refuse before touching anything.
                foreach (var value in new string?[] { null, "0", "true", "" })
                {
                    Environment.SetEnvironmentVariable("GPX_NO_ACTIVATE", value);
                    var ex = Assert.Throws<ModeBoundaryException>(() => _ = MacRealWindowDriver.SharedPlatform);
                    Assert.True(ex.Message.Contains("set GPX_NO_ACTIVATE=1", StringComparison.Ordinal) && ex.Message.Contains("never takes keyboard focus", StringComparison.Ordinal), ex.Message);
                    Assert.Throws<ModeBoundaryException>(() => new MacRealWindowDriver(null!, null!, null!));
                    Assert.Throws<ModeBoundaryException>(() => MacRealWindowDriver.Open<Host>(null, (w, c) => new Host(), out _));
                }
            }
            finally { Environment.SetEnvironmentVariable("GPX_NO_ACTIVATE", old); }
        });
    });
}
