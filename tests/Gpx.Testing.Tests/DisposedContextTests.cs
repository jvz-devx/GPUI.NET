using Gpx.Headless;

namespace Gpx.Testing.Tests;

static class DisposedContextTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("disposed contexts/session rejects UI operations without drawing or retrying", DisposedSession);
        tests.Test("disposed contexts/test app rejects operations without invoking callbacks", DisposedTestApp);
    }

    static void DisposedSession()
    {
        var root = Path.Combine(Path.GetTempPath(), "gpx-disposed-session-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var rig = Rig.Open((host, _, _) => V.Root(host).Child(V.Button(host, "go", "Go", 0, 0)),
                new UiTestOptions { Artifacts = ArtifactPolicy.Always, ArtifactsDirectory = root });
            var session = rig.Ui;
            var locator = session.GetByRole(AccessibilityRole.Button, "Go");
            var assertion = session.Expect(locator);
            var keyboard = session.Keyboard;
            var clipboard = session.Clipboard;
            var mouse = session.Mouse;
            var snapshot = locator.Element();

            session.Dispose();
            var frames = session.FramesDrawn;
            var retries = session.RetryFrames;
            var now = rig.Cx.Dispatcher.Now;
            bool ran = false;
            Action[] operations = [() => locator.Click(), locator.Focus, () => locator.Count(), () => session.Expect(locator),
                assertion.ToBeVisible, () => session.GetByTestId("go"), () => session.Run(() => { ran = true; }),
                () => session.WaitFor(() => ran = true, "callback"), () => keyboard.Press("a"), () => clipboard.ReadText(),
                () => clipboard.WriteText("unwritten"), () => mouse.Click(Point.Zero), () => session.AdvanceClock(TimeSpan.FromSeconds(1)),
                () => session.Frame(), session.Settle, () => session.WriteArtifacts()];
            foreach (var operation in operations)
                Assert.Equal(typeof(UiSession).FullName, Assert.Throws<ObjectDisposedException>(operation).ObjectName);

            Assert.False(ran);
            Assert.Equal(0, rig.H.Clicks);
            Assert.Equal(now, rig.Cx.Dispatcher.Now);
            Assert.Equal(frames, session.FramesDrawn);
            Assert.Equal(retries, session.RetryFrames);
            Assert.False(snapshot.Frame.IsSecure(snapshot.Node));
            Assert.True(File.Exists(Path.Combine(Assert.NotNull(session.LastArtifactsDirectory), "metadata.json")));
            session.Dispose();
            Assert.Equal(frames, session.FramesDrawn);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    static void DisposedTestApp()
    {
        using var context = TestAppContext.New();
        var entity = context.New(() => new object());
        var visual = context.AddEmptyWindow();
        bool ran = false;
        object Build() { ran = true; return new object(); }
        context.Dispose();

        Action[] operations = [() => context.Update(_ => { ran = true; }), () => context.Update<bool>(_ => ran = true),
            () => context.New(Build), () => context.New<object>(_ => Build()), () => context.Read(entity),
            () => context.AddEmptyWindow(), () => context.SimulateKeystrokes("a"), () => context.SimulateKeystrokes(""),
            () => context.SimulateInput(""), () => context.SimulateMouseDown(Point.Zero), () => context.Draw(),
            () => context.StartRecording(window: visual.Window), () => context.ClipboardText = "unwritten",
            () => context.AdvanceClock(TimeSpan.Zero), context.RunUntilParked,
            () => visual.Update((_, _) => { ran = true; }), () => visual.Update<bool>((_, _) => ran = true),
            () => visual.Draw((_, _) => { ran = true; return Ui.Empty(); })];
        foreach (var operation in operations)
            Assert.Equal(typeof(TestAppContext).FullName, Assert.Throws<ObjectDisposedException>(operation).ObjectName);

        Assert.False(ran);
        context.Dispose();
    }
}
