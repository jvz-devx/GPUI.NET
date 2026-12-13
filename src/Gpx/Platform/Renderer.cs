// The platform supplies the native surface; the renderer draws the shared scene to it.
// A renderer can also draw to an offscreen target without a window.
namespace Gpx;

/// <summary>Which renderer a window should use. Auto and Wgpu allow a built-in fallback when wgpu cannot start.
/// A nonblank GPX_RENDERER overrides this preference, including GPX_RENDERER=auto.</summary>
public enum RendererPreference
{
    /** <summary>Platform default: Metal on macOS, Direct3D 11 on Windows when a hardware device exists, otherwise wgpu where it starts.</summary> */ Auto,
    /** <summary>wgpu renderer (Gpx.Renderer.Wgpu).</summary> */ Wgpu,
    /** <summary>Native Metal renderer (macOS).</summary> */ Metal,
    /** <summary>CPU CoreGraphics fallback (macOS).</summary> */ CoreGraphics,
    /// <summary>Built-in Direct3D 11 renderer on Windows only (no wgpu), with a software fallback if unavailable.
    /// Other desktop backends throw <see cref="PlatformNotSupportedException"/>.</summary>
    Direct3D11,
    /** <summary>Use the platform's CPU renderer without attempting to start wgpu.</summary> */ Software
}

/// <summary>Native drawable surface a renderer can attach to (GPUI: raw window handle).</summary>
internal enum SurfaceKind { /** <summary>No native surface.</summary> */ None, /** <summary>A CAMetalLayer.</summary> */ MetalLayer, /** <summary>A Win32 window handle.</summary> */ Win32Hwnd, /** <summary>A Wayland surface.</summary> */ WaylandSurface, /** <summary>An Xlib window.</summary> */ XlibWindow }

/// <summary>Handles for creating a GPU surface. MetalLayer: Handle0 = CAMetalLayer*. Win32Hwnd: Handle0 = HWND, Handle1 = HINSTANCE.
/// WaylandSurface: Handle0 = wl_display*, Handle1 = wl_surface*. XlibWindow: Handle0 = Display*, Handle1 = Window.</summary>
internal readonly record struct PlatformSurface(SurfaceKind Kind, nint Handle0, nint Handle1)
{
    /// <summary>No surface.</summary>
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
    /// <inheritdoc/>
    public override string ToString() => $"{Renderer} ({Backend}, {Adapter}, {DeviceType}{(IsSoftware ? ", software" : "")}, {Driver})";
}

/// <summary>A scene renderer bound to one surface or offscreen target. Owns its atlas and GPU resources; Dispose releases them in order.</summary>
internal interface IRenderer : IDisposable
{
    /// <summary>What renders the frames.</summary>
    RendererInfo Info { get; }
    /// <summary>The renderer-owned sprite atlas.</summary>
    IPlatformAtlas Atlas { get; }
    /// <summary>Surface size in device pixels and the scale factor (logical → device).</summary>
    void Resize(IntSize devicePixels, float scaleFactor);
    /// <summary>Renders and presents (or, offscreen, renders into the target).</summary>
    void Draw(Scene scene);
    /// <summary>Reads back the last rendered frame as straight-alpha RGBA8 (device pixels). No OS permissions involved.</summary>
    RgbaImage? Capture();
}

/// <summary>Reports the outcome of a draw to a native surface.</summary>
internal interface IPresentationResult
{
    /// <summary>Read immediately after Draw. False if no frame was presented, including a skipped or deferred draw.</summary>
    bool LastDrawPresented { get; }
}

/// <summary>Accepts changes to how the compositor should treat the surface's alpha channel.</summary>
internal interface ISurfaceTransparency
{
    /// <summary>Requests per-pixel alpha when true, or opaque presentation when false, if the surface supports it.</summary>
    void RequestTransparency(bool transparent);
}

/// <summary>A surface whose platform can show a top-left part of a larger buffer (Wayland wp_viewport.set_source). The renderer
/// may then keep a swapchain larger than the window and reconfigure it only when the window outgrows it (or shrinks well below
/// it), instead of on every size step of a live resize.</summary>
internal interface ISurfaceCrop
{
    /// <summary>Turns cropping on. <paramref name="crop"/> is called on the window's thread right before a frame is presented
    /// whenever the client size or the buffer size changed since the last call: client and buffer are in device pixels; equal
    /// sizes mean no crop.</summary>
    void EnableCrop(Action<IntSize, IntSize> crop);
}

/// <summary>An opaque handle to a renderer package's factory (e.g. <c>new WgpuRendererFactory()</c>). Register it with
/// <see cref="Renderers.Register"/>; platforms consult the registered factories when they open windows. Only the renderer packages
/// that ship with Gpx implement it.</summary>
public interface IRendererFactory
{
    /// <summary>Short name: "wgpu", "metal", ...</summary>
    string Name { get; }
}

/// <summary>Creates renderers for a platform window or an offscreen target.</summary>
internal interface IRendererFactoryBackend : IRendererFactory
{
    /// <summary>Whether this factory can draw to the given surface kind on this machine (cheap check; no device creation required).</summary>
    bool Supports(SurfaceKind kind);
    /// <summary>Creates a renderer that presents to a native surface.</summary>
    IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor);
    /// <summary>Creates a renderer that draws into an offscreen target (Capture reads it back).</summary>
    IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor);
}

/// <summary>Process-wide renderer registration (AOT-safe, explicit; no reflection/discovery).
/// Apps opt in with e.g. <c>Renderers.Register(new WgpuRendererFactory())</c> before opening windows.</summary>
public static class Renderers
{
    static readonly List<IRendererFactory> s_factories = [];
    /// <summary>Registers a factory, replacing any factory with the same case-insensitive name.</summary>
    /// <param name="factory">The factory; its name is compared case-insensitively.</param>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is null.</exception>
    /// <exception cref="ArgumentException">The factory does not come from a Gpx renderer package.</exception>
    public static void Register(IRendererFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (factory is not IRendererFactoryBackend)
            throw new ArgumentException($"{factory.GetType().FullName} is not a Gpx renderer factory; register one from a renderer package such as Gpx.Renderer.Wgpu.", nameof(factory));
        lock (s_factories) { s_factories.RemoveAll(f => string.Equals(f.Name, factory.Name, StringComparison.OrdinalIgnoreCase)); s_factories.Add(factory); }
    }
    /// <summary>The registered backend factory with the given name (case-insensitive), or null.</summary>
    internal static IRendererFactoryBackend? FindBackend(string name) => Find(name) as IRendererFactoryBackend;
    /// <summary>The factory with the given name (case-insensitive), or null.</summary>
    public static IRendererFactory? Find(string name) { lock (s_factories) return s_factories.Find(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)); }
    /// <summary>All registered factories.</summary>
    public static IReadOnlyList<IRendererFactory> All { get { lock (s_factories) return s_factories.ToArray(); } }
    /// <summary>GPX_RENDERER env override, or null.</summary>
    public static string? EnvironmentOverride => Environment.GetEnvironmentVariable("GPX_RENDERER") is { Length: > 0 } v ? v : null;
}

// Lets a platform window gate a GPU renderer's surface
// configuration without referencing the renderer package.
/// <summary>Optional capability of a renderer that presents to a native surface whose (re)configuration cannot fail gracefully
/// (wgpu-native aborts the process when surface configuration fails). The renderer calls <see cref="PresentPrecondition"/> before it
/// configures the surface or acquires a frame. While the precondition gives a reason, frames are skipped (the surface is neither
/// configured nor drawn); when it returns null again, the renderer reconfigures and presents. When presenting stays blocked past the
/// renderer's threshold, <see cref="FallbackRequested"/> fires once so the window can switch to a CPU renderer.</summary>
internal interface IPresentGatedRenderer
{
    /// <summary>Platform check: returns null when the native surface can be configured and presented now, otherwise why not.
    /// Null (the default) means always allowed. Called on the drawing thread, before every configure and frame acquire.</summary>
    Func<string?>? PresentPrecondition { get; set; }
    /// <summary>Why frames are currently not presented (the precondition's reason or a renderer-side check), null while presenting.</summary>
    string? PresentBlockedReason { get; }
    /// <summary>Raised on the drawing thread if the device is lost or presentation stays blocked past the renderer's threshold.
    /// Handlers must not dispose the renderer synchronously; defer the switch (for example post a message).</summary>
    event Action<string>? FallbackRequested;
}
