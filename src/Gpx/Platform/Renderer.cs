// CONTRACT (lead, added 2026-12-05 23:25: wgpu is the intended cross-platform renderer; native Metal stays as the
// baseline/diagnostic lane). Seams: platform window/surface (A on macOS, G on Windows) | renderer (W: wgpu; A: Metal + CoreGraphics)
// | shared Scene/style/display list (B). Additive only; existing implementers keep compiling via default interface members.
namespace Gpx;

/// <summary>Which renderer a window should use. Auto = the platform default (macOS: Wgpu when the Gpx.Renderer.Wgpu package is
/// registered and an adapter is found, else Metal). Override at runtime with GPX_RENDERER=wgpu|metal|cg.</summary>
public enum RendererPreference { Auto, Wgpu, Metal, CoreGraphics, Direct3D11 }

/// <summary>Native drawable surface a renderer can attach to (GPUI: raw window handle).</summary>
public enum SurfaceKind { None, MetalLayer, Win32Hwnd, WaylandSurface, XlibWindow }

/// <summary>Handles for creating a GPU surface. MetalLayer: Handle0 = CAMetalLayer*. Win32Hwnd: Handle0 = HWND, Handle1 = HINSTANCE.
/// WaylandSurface: Handle0 = wl_display*, Handle1 = wl_surface*. XlibWindow: Handle0 = Display*, Handle1 = Window.</summary>
public readonly record struct PlatformSurface(SurfaceKind Kind, nint Handle0, nint Handle1)
{
    public static readonly PlatformSurface None = default;
}

/// <summary>What actually renders the frames, for logs, diagnostics, tests and benchmarks.</summary>
/// <param name="Renderer">"wgpu", "metal", "coregraphics", "headless", ...</param>
/// <param name="Backend">GPU API in use: "Metal", "Vulkan", "Dx12", "Gl", "None" (CPU).</param>
/// <param name="Adapter">Adapter/device name as reported by the API.</param>
/// <param name="DeviceType">"DiscreteGpu", "IntegratedGpu", "VirtualGpu", "Cpu", "Unknown".</param>
/// <param name="IsSoftware">True for CPU rasterizers (WARP, llvmpipe, SwiftShader, CoreGraphics fallback).</param>
/// <param name="Driver">Driver / library description and version (e.g. "wgpu-native v27.x").</param>
public sealed record RendererInfo(string Renderer, string Backend, string Adapter, string DeviceType, bool IsSoftware, string Driver)
{
    public override string ToString() => $"{Renderer} ({Backend}, {Adapter}, {DeviceType}{(IsSoftware ? ", software" : "")}, {Driver})";
}

/// <summary>A scene renderer bound to one surface or offscreen target. Owns its atlas and GPU resources; Dispose releases them in order.</summary>
public interface IRenderer : IDisposable
{
    RendererInfo Info { get; }
    IPlatformAtlas Atlas { get; }
    /// <summary>Surface size in device pixels and the scale factor (logical → device).</summary>
    void Resize(IntSize devicePixels, float scaleFactor);
    /// <summary>Renders and presents (or, offscreen, renders into the target).</summary>
    void Draw(Scene scene);
    /// <summary>Reads back the last rendered frame as straight-alpha RGBA8 (device pixels). No OS permissions involved.</summary>
    RgbaImage? Capture();
}

/// <summary>Creates renderers. Registered by renderer packages (e.g. Gpx.Renderer.Wgpu) and consulted by platforms when opening windows.</summary>
public interface IRendererFactory
{
    /// <summary>Short name: "wgpu", "metal", ...</summary>
    string Name { get; }
    /// <summary>Whether this factory can draw to the given surface kind on this machine (cheap check; no device creation required).</summary>
    bool Supports(SurfaceKind kind);
    IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor);
    IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor);
}

/// <summary>Process-wide renderer registration (AOT-safe, explicit; no reflection/discovery).
/// Apps opt in with e.g. <c>Renderers.Register(new WgpuRendererFactory())</c> before opening windows.</summary>
public static class Renderers
{
    static readonly List<IRendererFactory> s_factories = [];
    public static void Register(IRendererFactory factory) { lock (s_factories) { s_factories.RemoveAll(f => f.Name == factory.Name); s_factories.Add(factory); } }
    public static IRendererFactory? Find(string name) { lock (s_factories) return s_factories.Find(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)); }
    public static IReadOnlyList<IRendererFactory> All { get { lock (s_factories) return s_factories.ToArray(); } }
    /// <summary>GPX_RENDERER env override, or null.</summary>
    public static string? EnvironmentOverride => Environment.GetEnvironmentVariable("GPX_RENDERER") is { Length: > 0 } v ? v : null;
}
