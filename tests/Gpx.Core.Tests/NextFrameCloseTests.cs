using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class NextFrameCloseTests
{
    public static void Register(TestRegistry tests) => tests.Test("closing in the first next-frame callback stops the frame", () =>
    {
        using var cx = TestAppContext.New();
        var root = new FnView((_, _, _) => Ui.Div());
        var window = cx.OpenWindow(() => root).Window;
        var inspector = new RecordingInspector(true);
        window.Inspector = inspector;
        var platform = cx.PlatformWindow(window);
        var renders = root.Renders;
        var frames = window.FrameCount;
        var presents = platform.DrawCount;
        bool secondRan = false;
        window.OnNextFrame((current, _) => current.Close());
        window.OnNextFrame((_, _) => secondRan = true);
        cx.RunUntilParked();

        Assert.False(secondRan);
        Assert.True(window.IsClosed);
        Assert.Equal(0, cx.App.Diagnostics.OpenWindows);
        Assert.Equal(renders, root.Renders);
        Assert.Equal(frames, window.FrameCount);
        Assert.Equal(presents, platform.DrawCount);
        Assert.Equal(0, inspector.Frames.Count);
    });
}
