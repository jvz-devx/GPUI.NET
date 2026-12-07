using Gpx.Renderer.Wgpu;

namespace Gpx.Testing;

internal static class WgpuChecks
{
    internal static readonly WgpuPrerequisite Native = new(() => WgpuContext.LibraryVersion, WgpuContext.PinnedVersion);

    internal static void Offscreen()
    {
        var size = new IntSize(4, 4);
        using var renderer = WgpuRenderer.CreateOffscreen(size, 1);
        renderer.Draw(new Scene { ViewportSize = size, ScaleFactor = 1, ClearColor = Rgba.White });
        var image = Assert.NotNull(renderer.Capture(), "wgpu offscreen draw produced no frame");
        Assert.Equal(Rgba.White, image.GetPixel(0, 0), "wgpu offscreen clear");
        var errors = WgpuContext.DrainErrors();
        Assert.Equal(0, errors.Length, string.Join(" | ", errors));
    }
}
