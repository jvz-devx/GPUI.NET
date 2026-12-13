namespace Gpx.Renderer.Wgpu;

/// <summary>The "wgpu" renderer factory. Register once before opening windows: <c>Renderers.Register(new WgpuRendererFactory());</c>.
/// Platforms pick it for WindowOptions.Renderer = Wgpu or GPX_RENDERER=wgpu, and under Auto on Linux or when a platform's
/// built-in GPU renderer is unavailable. Surfaces: CAMetalLayer (macOS), HWND (Windows), Wayland/Xlib (Linux).</summary>
public sealed class WgpuRendererFactory : IRendererFactoryBackend
{
    /// <summary>"wgpu": the name GPX_RENDERER and RendererPreference.Wgpu select.</summary>
    public string Name => "wgpu";

    // Does not create a device; a failing adapter shows up in CreateForSurface.
    internal bool Supports(SurfaceKind kind)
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

    internal IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        => WgpuRenderer.CreateForSurface(surface, devicePixels, scaleFactor);

    internal IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor)
        => WgpuRenderer.CreateOffscreen(devicePixels, scaleFactor);

    bool IRendererFactoryBackend.Supports(SurfaceKind kind) => Supports(kind);
    IRenderer IRendererFactoryBackend.CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => CreateForSurface(surface, devicePixels, scaleFactor);
    IRenderer IRendererFactoryBackend.CreateOffscreen(IntSize devicePixels, float scaleFactor) => CreateOffscreen(devicePixels, scaleFactor);
}
