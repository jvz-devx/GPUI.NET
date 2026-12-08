using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class PlatformCallbackOrderingTests
{
    public static void Register(TestRegistry tests) => tests.Group("platform callback ordering", tests =>
    {
        tests.Test("resize and move observe the view only after its update", () =>
        {
            using var test = TestAppContext.New(new Size(300, 200));
            var observed = new List<Size>();
            var handle = test.OpenWindow((window, app) => app.New<FnView>(cx =>
            {
                cx.ObserveWindowBounds(window, (_, owner, _) => observed.Add(owner.ViewportSize));
                return new FnView((_, _, _) => Ui.Div().SizeFull());
            }));
            test.RunUntilParked();
            var platform = test.PlatformWindow(handle.Window);

            handle.Update(test.App, (_, window, _) =>
            {
                window.Resize(new Size(500, 400));
                platform.OnMoved!();
                window.Resize(new Size(520, 410));
                Assert.Equal(0, observed.Count);
            });
            Assert.Equal(3, observed.Count);
            Assert.Equal(new Size(500, 400), observed[0]);
            Assert.Equal(new Size(500, 400), observed[1]);
            Assert.Equal(new Size(520, 410), observed[2]);
            test.RunUntilParked();
            Assert.Equal(3, observed.Count);
        });

        tests.Test("activation observes the view only after its update", () =>
        {
            using var test = TestAppContext.New();
            int calls = 0;
            var handle = test.OpenWindow((window, app) => app.New<FnView>(cx =>
            {
                cx.ObserveWindowActivation(window, (_, _, _) => calls++);
                return new FnView((_, _, _) => Ui.Div());
            }));
            test.RunUntilParked();
            test.SimulateWindowActivation(false, handle.Window);
            var before = calls;
            handle.Update(test.App, (_, window, _) =>
            {
                window.Activate();
                Assert.Equal(before, calls);
            });
            Assert.True(handle.Window.IsActive);
            Assert.Equal(before + 1, calls);
            test.RunUntilParked();
            Assert.Equal(before + 1, calls);
        });

        tests.Test("forced resize frame waits for the update and presents the new size", () =>
        {
            var (test, handle) = H.Window((_, _, _) => Ui.Div().SizeFull(), w: 300, h: 200);
            using var context = test;
            var window = handle.Window;
            var platform = test.PlatformWindow(window);
            test.RunUntilParked();
            var before = window.FrameCount;
            Assert.Equal(new IntSize(300, 200), test.Scene(window)!.ViewportSize);

            handle.Update(test.App, (_, owner, _) =>
            {
                owner.Resize(new Size(500, 400));
                platform.ProcessFrameRequest(force: true);
                Assert.Equal(before, window.FrameCount);
            });
            if (window.FrameCount == before) Assert.True(window.IsDirty);
            test.RunUntilParked();
            Assert.Equal(new IntSize(500, 400), test.Scene(window)!.ViewportSize);
            Assert.Equal(before + 1, window.FrameCount);
            Assert.False(window.IsDirty);
        });

        tests.Test("a forced frame requested while rendering is preserved for the next tick", () =>
        {
            HeadlessWindow platform = null!;
            bool requestAgain = false;
            var (test, handle) = H.Window((_, _, _) =>
            {
                if (requestAgain)
                {
                    requestAgain = false;
                    platform.ProcessFrameRequest(force: true);
                }
                return Ui.Div().SizeFull();
            });
            using var context = test;
            var window = handle.Window;
            platform = test.PlatformWindow(window);
            test.RunUntilParked();
            var before = window.FrameCount;
            requestAgain = true;
            platform.ProcessFrameRequest(force: true);
            Assert.Equal(before + 1, window.FrameCount);
            Assert.True(window.IsDirty);
            test.RunUntilParked();
            Assert.Equal(before + 2, window.FrameCount);
            Assert.False(window.IsDirty);
        });
    });
}
