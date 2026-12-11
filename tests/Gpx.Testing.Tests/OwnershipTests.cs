using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Testing.Tests;

static class OwnershipTests
{
    static IIntoElement Form(Host host, Window window, Context<Host> context) => Ui.Div().Id("form").Role(AccessibilityRole.Group)
        .Child(Ui.Div().Id("value").Role(AccessibilityRole.Button).AriaLabel("Value"));

    public static void Register(TestRegistry tests) => tests.Group("ownership", tests =>
    {
        tests.Test("foreign locators are rejected without drawing or changing redaction", () =>
        {
            using var first = Rig.Open(Form);
            using var second = Rig.Open(Form);
            var group = first.Ui.GetByRole(AccessibilityRole.Group);
            var local = first.Ui.GetByRole(AccessibilityRole.Button);
            var foreign = second.Ui.GetByRole(AccessibilityRole.Button);
            var localElement = local.Element();
            var foreignElement = foreign.Element();
            Assert.Equal(localElement.Id, foreignElement.Id);
            var firstFrames = first.Ui.FramesDrawn;
            var secondFrames = second.Ui.FramesDrawn;

            Reject("locator", () => first.Ui.Expect(foreign));
            Reject("locator", () => first.Ui.MarkSecure(foreign));
            Reject("has", () => group.Filter(has: foreign));
            Reject("hasNot", () => group.Filter(hasNot: foreign));
            Assert.Equal(firstFrames, first.Ui.FramesDrawn);
            Assert.Equal(secondFrames, second.Ui.FramesDrawn);
            Assert.False(first.Ui.IsSecure(localElement.Node));
            Assert.False(second.Ui.IsSecure(foreignElement.Node));

            Assert.Equal(1, group.Filter(has: local).Count());
            Assert.Equal(0, group.Filter(hasNot: local).Count());
            first.Ui.MarkSecure(local);
            Assert.True(first.Ui.IsSecure(localElement.Node));
        });

        tests.Test("headless rejects another app's window before enabling accessibility or recording", () =>
        {
            using var first = TestAppContext.New();
            using var second = TestAppContext.New();
            var (_, secondary) = first.AddWindowView<Host>((_, _) => new Host { Body = Form });
            first.AddWindowView<Host>((_, _) => new Host());
            var (_, foreign) = second.AddWindowView<Host>((_, _) => new Host { Body = Form });

            var error = Assert.Throws<ArgumentException>(() => UiSession.Headless(first, foreign.Window, new() { RecordInput = true }));
            Assert.Equal("window", error.ParamName);
            Assert.False(foreign.Window.AccessibilityActive);
            Assert.True(foreign.Window.Recorder is null);

            using var ui = UiSession.Headless(first, secondary.Window);
            Assert.True(ReferenceEquals(secondary.Window, ui.Window));
            Assert.Equal("Value", ui.GetByRole(AccessibilityRole.Button).Element().Name);
        });

        tests.Test("Run refuses a worker before invoking its callback or writing artifacts", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "gpx-ownership-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var rig = Rig.Open(Form, new() { ArtifactsDirectory = root });
                bool called = false;
                Exception? error = null;
                Thread worker = new(() =>
                {
                    try { rig.Ui.Run(() => { called = true; throw new Exception("wrong-thread callback ran"); }); }
                    catch (Exception failure) { error = failure; }
                });
                worker.Start();
                worker.Join();
                Assert.True(error is InvalidOperationException && error.Message.Contains("owning UI thread", StringComparison.Ordinal));
                Assert.True(error!.Message.Contains("UiSession.Run", StringComparison.Ordinal) && error.Message.Contains("Fix:", StringComparison.Ordinal), error.Message);
                Assert.False(called);
                Assert.False(Directory.Exists(root));
                Assert.True(rig.Ui.LastArtifactsDirectory is null);
                rig.Ui.Run(() => called = true);
                Assert.True(called);
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        });
    });

    static void Reject(string parameter, Action body)
    {
        var error = Assert.Throws<ArgumentException>(body);
        Assert.Equal(parameter, error.ParamName);
        Assert.True(error.Message.Contains("different UiSession", StringComparison.Ordinal));
        Assert.True(error.Message.Contains("Create the locator on this session", StringComparison.Ordinal));
        Assert.True(error.Message.Contains("GetByRole(Button)", StringComparison.Ordinal), "names the foreign locator: " + error.Message);
    }
}
