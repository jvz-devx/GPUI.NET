using Gpx.Components;
using Gpx.Testing.Mac;

namespace Gpx.Testing.Validation;

/// <summary>Background real-window group (opt-in: --real-window; GPX_NO_ACTIVATE=1 and GPX_PASTEBOARD_NAME required). The app is an
/// accessory app in background mode; input goes only to its own NSWindow; nothing is captured.</summary>
static class RealWindowChecks
{
    sealed class RW : IDisposable
    {
        public required MacRealWindowDriver Driver;
        public required UiSession Ui;
        public required Entity<Probe> View;
        public Probe P => View.Read(Ui.App);
        public void Dispose() { Ui.Dispose(); Driver.Dispose(); }
    }

    static RW Open(string test, Func<Probe, Window, Context<Probe>, IIntoElement> body, Action<Probe, Window, Context<Probe>>? init = null)
    {
        var d = MacRealWindowDriver.Open<Probe>(null, (w, c) => { var p = new Probe { Body = body, RootFocus = c.FocusHandle() }; init?.Invoke(p, w, c); return p; },
            out var view, new Size(420, 300), app => { app.BindKeys(new KeyBinding("cmd-p", new PingAction(), "Probe")); TextInputActions.EnsureBindings(app); }, "TV real-window check");
        try
        {
            var o = new UiTestOptions { TestName = "tv-real-" + test, TimeoutFrames = 240 };
            if (Environment.GetEnvironmentVariable("GPX_TESTING_ARTIFACTS") is { Length: > 0 } a) o = o with { ArtifactsDirectory = a, Artifacts = ArtifactPolicy.Always };
            return new RW { Driver = d, Ui = new UiSession(d, o), View = view };
        }
        catch { d.Dispose(); throw; }
    }

    static void Later(RW r, TimeSpan delay, Action<Probe> change)
    {
        var v = r.View;
#pragma warning disable GPX4003 // a view released before the timer fires is a test bug, so the throw should surface
        r.Ui.App.Spawn(async app => { await app.BackgroundExecutor.Timer(delay); v.Update(app, (p, c) => { change(p); c.Notify(); return true; }); });
#pragma warning restore GPX4003
    }

    public static void Register(TestRegistry t) => t.Group("real-window", t =>
    {
        t.Test("background window: not active, renderer reported, headless-only APIs refuse, no capture in artifacts", () =>
        {
            using var r = Open("facts", (p, w, c) => El.Root(p).Child(El.Button(p, "go", "Go", 20, 20)));
            Assert.Equal(UiTestMode.RealWindow, r.Ui.Mode);
            var info = r.Ui.RealWindow;
            Assert.False(info.IsActive, "the window must never be active in background mode");
            Assert.True(info.ScaleFactor >= 1, "scale " + info.ScaleFactor);
            Assert.Throws<ModeBoundaryException>(() => r.Ui.AdvanceClock(TimeSpan.FromMilliseconds(1)));
            r.Ui.GetByRole(AccessibilityRole.Button, "Go").Click();
            Assert.Equal(1, r.P.Count("click go"));
            if (r.Ui.Options.ArtifactsDirectory is not null)
            {
                var dir = r.Ui.WriteArtifacts();
                Assert.False(File.Exists(Path.Combine(dir, "capture.png")), "no capture in real-window mode");
                Has.All(File.ReadAllText(Path.Combine(dir, "metadata.json")), "\"mode\": \"real-window\"", "\"active\": false");
            }
            Assert.False(r.Ui.RealWindow.IsActive, "still not active after input");
        });

        t.Test("late element and occluding overlay: frame-bounded waits work on the real run loop", () =>
        {
            using var r = Open("late-occluded", (p, w, c) =>
            {
                var root = El.Root(p);
                if (p.Get("shown", false)) root.Child(El.Button(p, "late", "Late", 20, 20));
                if (p.Get("veil", true)) root.Child(El.Box("veil", 0, 0, 400, 80).Occlude());
                return root;
            });
            Later(r, TimeSpan.FromMilliseconds(150), p => p.S["shown"] = true);
            Later(r, TimeSpan.FromMilliseconds(300), p => p.S["veil"] = false);
            r.Ui.GetByRole(AccessibilityRole.Button, "Late").Click();
            Assert.Equal(1, r.P.Count("click late"));
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Never").Click());
            Has.All(ex.Message, "real-window mode has no virtual clock");
        });

        t.Test("fill and type through NSTextInputClient; private pasteboard round trip via the app's paste binding", () =>
        {
            using var r = Open("text", (p, w, c) => El.Root(p).Child(El.Field(p, "n", 10, 10)), init: (p, w, c) => El.Input(p, c, "n", "Name"));
            var n = r.Ui.GetByLabel("Name");
            n.Fill("Zoë");
            n.Type(" 東京!");
            r.Ui.Expect(n).ToHaveValue("Zoë 東京!");
            r.Ui.Clipboard.WriteText("pasted");
            n.Press("cmd-a cmd-v");
            r.Ui.Expect(n).ToHaveValue("pasted");
            Assert.Equal("pasted", r.Ui.Clipboard.ReadText());
        });
    });
}
