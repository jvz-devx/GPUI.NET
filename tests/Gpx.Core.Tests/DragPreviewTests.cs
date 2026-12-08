using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class DragPreviewTests
{
    static FnView Preview() => new((_, _, _) => Ui.Empty());

    public static void Register(TestRegistry tests) => tests.Group("drag previews", tests =>
    {
        tests.Test("releases a newly built preview after drop cancel and close", () =>
        {
            using var test = TestAppContext.New(new Size(400, 300));
            int drops = 0;
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Flex()
                .Child(Ui.Div().Id("source").W(60).H(30).OnDrag("payload", (_, _, _, app) => app.New(Preview)))
                .Child(Ui.Div().Id("target").W(60).H(30).OnDrop<string>((_, _, _) => drops++)))).Window;
            int baseline = test.App.EntityCount;
            var target = new Point(80, 10);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                BeginDrag(test);
                var preview = Assert.NotNull(window.ActiveDrag).View.Entity;
                var destination = attempt == 1 ? new Point(250, 10) : target;
                test.SimulateMouseMove(destination, MouseButton.Left);
                test.SimulateMouseUp(destination);
                test.RunUntilParked();
                Assert.Null(window.ActiveDrag);
                Assert.True(preview.IsReleased);
                Assert.Equal(baseline, test.App.EntityCount);
            }
            Assert.Equal(2, drops);

            BeginDrag(test);
            var closingPreview = Assert.NotNull(window.ActiveDrag).View.Entity;
            window.Close();
            Assert.Null(window.ActiveDrag);
            Assert.True(closingPreview.IsReleased);
            Assert.Equal(0, test.App.EntityCount);
        });

        tests.Test("releases the file drag preview on exit submit and close", () =>
        {
            using var test = TestAppContext.New(new Size(400, 300));
            var window = test.OpenWindow(Preview).Window;
            int baseline = test.App.EntityCount;
            var point = new Point(10, 10);
            for (int attempt = 0; attempt < 5; attempt++)
            {
                test.SimulateFileDragOver(point, ["/tmp/file.txt"]);
                var preview = Assert.NotNull(window.ActiveDrag).View.Entity;
                test.SimulateFileDragExit();
                Assert.True(preview.IsReleased);
                Assert.Equal(baseline, test.App.EntityCount);
            }
            test.SimulateFileDrop(point, ["/tmp/file.txt"]);
            Assert.Null(window.ActiveDrag);
            Assert.Equal(baseline, test.App.EntityCount);

            test.SimulateFileDragOver(point, ["/tmp/file.txt"]);
            var closingPreview = Assert.NotNull(window.ActiveDrag).View.Entity;
            window.Close();
            Assert.Null(window.ActiveDrag);
            Assert.True(closingPreview.IsReleased);
            Assert.Equal(0, test.App.EntityCount);
        });

        tests.Test("does not release a preexisting preview from the caller", () =>
        {
            using var test = TestAppContext.New();
            var shared = test.New(Preview);
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("source").W(60).H(30)
                .OnDrag("payload", (_, _, _, _) => shared))).Window;

            BeginDrag(test);
            test.SimulateMouseUp(new Point(120, 10));
            Assert.False(shared.IsReleased);
            BeginDrag(test);
            Assert.Equal(shared.Id, Assert.NotNull(window.ActiveDrag).View.EntityId);
            window.Close();
            Assert.False(shared.IsReleased);
        });

        tests.Test("keeps drops working when a lazy builder returns a released preview", () =>
        {
            using var test = TestAppContext.New();
            Entity<FnView>? cached = null;
            List<string> drops = [];
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Flex()
                .Child(Ui.Div().Id("source").W(60).H(30).OnDrag("payload", (_, _, _, app) => cached ??= app.New(Preview)))
                .Child(Ui.Div().Id("target").W(60).H(30).OnDrop<string>((value, _, _) => drops.Add(value))))).Window;
            int baseline = test.App.EntityCount;
            var target = new Point(80, 10);

            for (int attempt = 0; attempt < 2; attempt++)
            {
                BeginDrag(test);
                Assert.False(Assert.NotNull(window.ActiveDrag).View.Entity.IsReleased);
                test.SimulateMouseMove(new Point(40, 10), MouseButton.Left);
                test.SimulateMouseMove(target, MouseButton.Left);
                test.SimulateMouseUp(target);
                Assert.Null(window.ActiveDrag);
                Assert.True(Assert.NotNull(cached).IsReleased);
                Assert.Equal(baseline, test.App.EntityCount);
            }
            Assert.SequenceEqual(new[] { "payload", "payload" }, drops);
        });

        tests.Test("ends the drag on repaint after the caller has released its preview", () =>
        {
            using var test = TestAppContext.New();
            var shared = test.New(Preview);
            int drops = 0;
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Flex()
                .Child(Ui.Div().Id("source").W(60).H(30).OnDrag("payload", (_, _, _, _) => shared))
                .Child(Ui.Div().Id("target").W(60).H(30).OnDrop<string>((_, _, _) => drops++)))).Window;

            BeginDrag(test);
            Assert.Equal(shared.Id, Assert.NotNull(window.ActiveDrag).View.EntityId);
            test.Update(app => shared.Release(app));
            window.Refresh();
            test.RunUntilParked();

            Assert.Null(window.ActiveDrag);
            var target = new Point(80, 10);
            test.SimulateMouseMove(target, MouseButton.Left);
            test.SimulateMouseUp(target);
            Assert.Equal(0, drops);
        });
    });

    static void BeginDrag(TestAppContext test)
    {
        test.SimulateMouseDown(new Point(10, 10));
        test.SimulateMouseMove(new Point(30, 10), MouseButton.Left);
    }
}
