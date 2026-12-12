using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;

namespace Gpx.Linux.Tests;

// The Wayland CPU presenter reuses its frame pixels between draws, so a capture has to be a copy that later frames leave alone.
// The packing and the shared presenter core are tested in tests/Gpx.Core.Tests/SoftwarePresenterTests.cs.
internal static class SoftwarePresenterTests
{
    internal static void Register(TestRegistry t) => t.Group("software-presenter", t =>
    {
        t.SocketTest("socketpair/wayland captures keep their pixels while later frames reuse the renderer's frames",
            Env.IsLinux ? WaylandWindowTests.Scenario(CapturesSurviveLaterFrames) : null);
    });

    [SupportedOSPlatform("linux")]
    static void CapturesSurviveLaterFrames(MockWaylandServer server, WaylandConnection conn, LinuxDispatcher dispatcher)
    {
        using var window = new WaylandWindow(conn, new() { Title = "pixels", AppId = "gpx.pixels", Bounds = new(0, 0, 6, 4) }, dispatcher);
        var scene = new Scene { ClearColor = new(1, 0, 0, 1), ViewportSize = new(6, 4) };
        window.OnRequestFrame = _ => window.Draw(scene);
        window.RequestFrame();
        WaylandWindowTests.Sync(conn);
        uint surface = server.Created("wl_compositor", WlCompositorOp.CreateSurface);
        WaylandWindowTests.Configure(server, window, 6, 4);
        WaylandWindowTests.Sync(conn);
        dispatcher.Drain();
        WaylandWindowTests.Sync(conn);
        Assert.Equal(1L, window.DrawCount);
        var red = Assert.NotNull(window.CaptureFrame());
        Assert.True(ReferenceEquals(red, window.CaptureFrame()), "a second capture of the same frame reuses the copy");

        var captures = new List<(RgbaImage Image, byte[] Pixel)> { (red, [255, 0, 0, 255]) };
        (Rgba Color, byte[] Pixel)[] next = [(new(0, 0, 1, 1), [0, 0, 255, 255]), (new(0, 1, 0, 1), [0, 255, 0, 255]), (new(1, 1, 1, 1), [255, 255, 255, 255])];
        for (int i = 0; i < next.Length; i++)
        {
            server.SendEvent(server.Last(surface, WlSurfaceOp.Frame).Word(), WlCallbackEvt.Done, 16 * (i + 1));
            uint pool = server.Created("wl_shm", WlShmOp.CreatePool);
            var buffers = server.Requests(pool, WlShmPoolOp.CreateBuffer);
            Assert.Equal(2, buffers.Length);
            foreach (var buffer in buffers) server.SendEvent(buffer.Word(), WlBufferEvt.Release);
            WaylandWindowTests.Sync(conn);
            dispatcher.Drain();
            scene.ClearColor = next[i].Color;
            window.RequestFrame();
            dispatcher.Drain();
            WaylandWindowTests.Sync(conn);
            Assert.Equal(i + 2L, window.DrawCount);
            var image = Assert.NotNull(window.CaptureFrame());
            Assert.False(captures.Any(c => ReferenceEquals(c.Image, image)), $"frame {i + 2} returns a new capture");
            captures.Add((image, next[i].Pixel));
        }
        foreach (var (image, pixel) in captures)
        {
            Assert.Equal(6, image.Width);
            Assert.Equal(4, image.Height);
            for (int k = 0; k < image.Pixels.Length; k += 4)
                Assert.SequenceEqual(pixel, image.Pixels.Skip(k).Take(4), $"capture of {string.Join(",", pixel)} at byte {k}");
        }
    }
}
