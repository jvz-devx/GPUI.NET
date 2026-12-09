using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
/// <summary>The GDI software presenter without a window (hwnd 0 skips GDI; OS-independent, runs on every host). The pixel packing it
/// shares with X11 and Wayland is tested in tests/Gpx.Core.Tests/SoftwarePresenterTests.cs.</summary>
static class SoftwareGdiPresenterTests
{
    public static void Register(TestRegistry suite) => suite.Group("portable/presenter/gdi", tests =>
    {
        tests.Test("captures keep their pixels while later frames reuse the renderer's frame", () =>
        {
            using var renderer = new SoftwareGdiRenderer(0);
            Assert.Equal(new RendererInfo("software-gdi", "None", "CPU: Gpx SoftwareRaster", "Cpu", true, "SoftwareRaster + GDI StretchDIBits"), renderer.Info);
            Assert.Null(renderer.Capture(), "no capture before the first draw");
            renderer.Present();
            var scene = new Scene { ClearColor = new(1, 0, 0, 1), ViewportSize = new(6, 4) };
            renderer.Draw(scene);
            var red = Assert.NotNull(renderer.Capture());
            Assert.True(ReferenceEquals(red, renderer.Capture()), "a second capture of the same frame reuses the copy");
            scene.ClearColor = new(0, 0, 1, 1);
            renderer.Draw(scene);
            var blue = Assert.NotNull(renderer.Capture());
            Assert.False(ReferenceEquals(red, blue), "a new frame returns a new capture");
            foreach (var (image, pixel) in new[] { (red, new byte[] { 255, 0, 0, 255 }), (blue, new byte[] { 0, 0, 255, 255 }) })
            {
                Assert.Equal(6, image.Width);
                Assert.Equal(4, image.Height);
                for (int k = 0; k < image.Pixels.Length; k += 4)
                    Assert.SequenceEqual(pixel, image.Pixels.Skip(k).Take(4), $"capture of {string.Join(",", pixel)} at byte {k}");
            }
            renderer.Dispose();
            Assert.Null(renderer.Capture(), "no capture after dispose");
        });
    });
}
#pragma warning restore CA1416
