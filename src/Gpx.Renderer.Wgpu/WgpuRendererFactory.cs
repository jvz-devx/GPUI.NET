namespace Gpx.Renderer.Wgpu;

/// <summary>
/// The "wgpu" renderer factory (agent W). Register once before opening windows:
/// <c>Renderers.Register(new WgpuRendererFactory());</c> — platforms then pick it for WindowOptions.Renderer = Auto/Wgpu or
/// GPX_RENDERER=wgpu. Surfaces: CAMetalLayer (macOS), HWND (Windows), Wayland/Xlib (Linux; untested).
/// </summary>
public sealed class WgpuRendererFactory : IRendererFactory
{
    public string Name => "wgpu";

    public bool Supports(SurfaceKind kind)
    {
        bool os = kind switch
        {
            SurfaceKind.MetalLayer => OperatingSystem.IsMacOS(),
            SurfaceKind.Win32Hwnd => OperatingSystem.IsWindows(),
            SurfaceKind.WaylandSurface or SurfaceKind.XlibWindow => OperatingSystem.IsLinux(),
            _ => false,
        };
        return os && WgpuContext.IsLibraryAvailable;
    }

    public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        => WgpuRenderer.CreateForSurface(surface, devicePixels, scaleFactor);

    public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor)
        => WgpuRenderer.CreateOffscreen(devicePixels, scaleFactor);
}
