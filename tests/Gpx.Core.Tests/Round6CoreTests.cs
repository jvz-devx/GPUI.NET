using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static partial class Round6CoreTests
{
    public static void Register(TestRegistry tests) => tests.Group("round6-core", tests =>
    {
        tests.Test("next-frame failure runs other callbacks and leaves Refresh schedulable", () =>
        {
            using var test = TestAppContext.New();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var platform = test.PlatformWindow(window);
            test.RunUntilParked();
            var frames = window.FrameCount;
            bool secondRan = false;
            var failure = new InvalidOperationException("next-frame callback failed");
            window.OnNextFrame((_, _) => throw failure);
            window.OnNextFrame((_, _) => secondRan = true);

            Assert.Equal(failure, Assert.Throws<InvalidOperationException>(test.RunUntilParked));
            Assert.True(secondRan);
            var requests = platform.RequestFrameCount;
            window.Refresh();
            Assert.True(platform.RequestFrameCount > requests);
            test.RunUntilParked();
            Assert.True(window.FrameCount > frames);
        });
        tests.Test("application creation must run on the platform thread", () =>
        {
            var platform = new HeadlessPlatform();
            var error = Task.Run(() => Assert.Throws<InvalidOperationException>(() => Application.New(platform)))
                .GetAwaiter().GetResult();
            Assert.True(error.Message.Contains("platform's main (UI) thread", StringComparison.Ordinal), error.Message);
        });
    });
}
