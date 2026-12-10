namespace Gpx.Renderer.Wgpu;

/// <summary>
/// The "wgpu" renderer factory. Register once before opening windows:
/// <c>Renderers.Register(new WgpuRendererFactory());</c> — platforms then pick it for WindowOptions.Renderer = Auto/Wgpu or
/// GPX_RENDERER=wgpu. Surfaces: CAMetalLayer (macOS), HWND (Windows), and Wayland/Xlib (Linux).
/// On Linux, native Wayland has been tested with Vulkan in a Native AOT build.
/// </summary>
public sealed class WgpuRendererFactory : IRendererFactoryBackend
{
    /// <summary>"wgpu": the name GPX_RENDERER and RendererPreference.Wgpu select.</summary>
    public string Name => "wgpu";

    /// <summary>True when the surface kind belongs to the current OS (CAMetalLayer on macOS, HWND on Windows, Wayland/Xlib on Linux) and
    /// the pinned wgpu-native library can be loaded. Does not create a device; a failing adapter shows up in CreateForSurface.</summary>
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

    /// <summary>Creates a renderer that presents to a native window surface; see <see cref="WgpuRenderer.CreateForSurface"/>.</summary>
    internal IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        => WgpuRenderer.CreateForSurface(surface, devicePixels, scaleFactor);

    /// <summary>Creates a renderer that draws into an offscreen texture; see <see cref="WgpuRenderer.CreateOffscreen"/>.</summary>
    internal IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor)
        => WgpuRenderer.CreateOffscreen(devicePixels, scaleFactor);

    bool IRendererFactoryBackend.Supports(SurfaceKind kind) => Supports(kind);
    IRenderer IRendererFactoryBackend.CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => CreateForSurface(surface, devicePixels, scaleFactor);
    IRenderer IRendererFactoryBackend.CreateOffscreen(IntSize devicePixels, float scaleFactor) => CreateOffscreen(devicePixels, scaleFactor);
}
