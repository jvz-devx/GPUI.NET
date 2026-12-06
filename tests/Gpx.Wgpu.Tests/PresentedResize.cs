using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

// Linked into both window suites so HWND and X11 must present the same pixels.
static class PresentedResize
{
    internal static void Check(IPlatformWindow window, WgpuRenderer renderer, Action<IntSize> waitForResize)
    {
        Assert.True(renderer.CapturesSwapchainTexture, "surface must support COPY_SRC for presented-frame readback");
        renderer.ReadBackPresentedFrames = true;
        foreach (var (logical, marker) in new[] {
            (new Size(224, 144), Rgba.FromRgb(0xff0000)),
            (new Size(304, 192), Rgba.FromRgb(0x00ff00)),
            (new Size(192, 128), Rgba.FromRgb(0x0000ff)),
        })
        {
            window.Resize(logical);
            var expected = new IntSize((int)MathF.Round(logical.Width * window.ScaleFactor), (int)MathF.Round(logical.Height * window.ScaleFactor));
            waitForResize(expected);
            Assert.Equal(expected, renderer.Size, "renderer size after native resize");
            int w = expected.Width, h = expected.Height;
            var scene = new Scene { ViewportSize = expected, ScaleFactor = window.ScaleFactor, ClearColor = Rgba.White };
            scene.Insert(new Quad { Bounds = new Bounds(w - 12, h - 8, 12, 8), ContentMask = new Bounds(0, 0, w, h),
                Background = Background.Solid(marker) });
            long before = renderer.PresentedFrames;
            window.Draw(scene);
            Assert.Equal(before + 1, renderer.PresentedFrames, $"{expected}: present ({renderer.LastSkipReason})");
            Assert.Equal(0L, renderer.PresentErrors, $"{expected}: present errors");
            var frame = Assert.NotNull(renderer.LastPresentedImage, $"{expected}: swapchain texture");
            Assert.Equal(w, frame.Width);
            Assert.Equal(h, frame.Height);
            Assert.Equal(marker, frame.GetPixel(w - 1, h - 1), $"{expected}: bottom right");
            Assert.Equal(marker, frame.GetPixel(w - 12, h - 8), $"{expected}: marker origin");
            Assert.Equal(Rgba.White, frame.GetPixel(w - 13, h - 8), $"{expected}: left of marker");
            Assert.Equal(Rgba.White, frame.GetPixel(w - 12, h - 9), $"{expected}: above marker");
            var errors = WgpuContext.DrainErrors();
            Assert.True(errors.Length == 0, $"{expected}: {string.Join(" | ", errors)}");
        }
    }
}
