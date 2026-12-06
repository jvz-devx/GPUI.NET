using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// The built-in Metal and CoreGraphics lanes behind the shared <see cref="IRenderer"/> seam, offscreen (agent A).
/// Windows use these lanes directly (MacWindow); this adapter exists so renderer parity tests (e.g. Metal vs wgpu) can drive
/// every renderer the same way. Draw renders into an offscreen target and keeps the pixels; Capture returns them.
/// </summary>
public sealed class NativeOffscreenRenderer : IRenderer, ISurfaceHost, INativeSurfaceHost
{
    readonly OffscreenRenderer _r;
    readonly bool _cg;
    IntSize _size;
    float _scale;
    RgbaImage? _last;

    /// <summary>Creates an offscreen renderer on the Metal lane, or the CoreGraphics lane when <paramref name="coreGraphics"/> is true.</summary>
    public NativeOffscreenRenderer(bool coreGraphics, IntSize devicePixels, float scaleFactor, MetalContext? context = null)
    {
        _r = new OffscreenRenderer(context);
        _cg = coreGraphics;
        Resize(devicePixels, scaleFactor);
    }

    /// <inheritdoc/>
    public RendererInfo Info => _cg ? MacWindow.CoreGraphicsInfo : _r.Context.Info;
    /// <summary>Shared MetalContext atlas (the CoreGraphics lane reads tiles from the same textures).</summary>
    public IPlatformAtlas Atlas => _r.Atlas;
    /// <summary>GPU timing of the last Metal draw.</summary>
    public FrameStats LastStats => _r.LastStats;

    /// <inheritdoc/>
    public void Resize(IntSize devicePixels, float scaleFactor) { _size = devicePixels; _scale = scaleFactor; }

    /// <inheritdoc/>
    public void Draw(Scene scene)
    {
        if (scene.ViewportSize.Width <= 0 || scene.ViewportSize.Height <= 0) scene.ViewportSize = _size;
        _last = _cg ? _r.RenderCoreGraphics(scene) : _r.RenderMetal(scene);
    }

    /// <inheritdoc/>
    public RgbaImage? Capture() => _last;
    /// <inheritdoc/>
    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba) => _r.Surfaces.UploadSurface(id, generation, size, rgba);
    /// <inheritdoc/>
    public void DestroySurface(SurfaceId id) => _r.Surfaces.DestroySurface(id);
    /// <inheritdoc/>
    /// <remarks>Metal lane: a <see cref="MetalSurfaceTarget"/>. CoreGraphics lane: null (it draws CPU uploads only).</remarks>
    public INativeSurfaceTarget? CreateNativeTarget(SurfaceId id, IntSize size) => _cg ? null : _r.Surfaces.CreateNativeTarget(id, size);
    /// <inheritdoc/>
    public void Dispose() { _last = null; _r.Surfaces.Dispose(); }
}

/// <summary>Factory for the built-in lanes ("metal" or "coregraphics"). Offscreen only: windows on macOS use the lanes
/// directly, and attaching the built-in renderer to a foreign CAMetalLayer is not supported (Supports returns false).
/// Not registered automatically; register it explicitly if a test wants Renderers.Find("metal").</summary>
public sealed class NativeRendererFactory(bool coreGraphics = false) : IRendererFactory
{
    /// <inheritdoc/>
    public string Name => coreGraphics ? "coregraphics" : "metal";
    /// <inheritdoc/>
    public bool Supports(SurfaceKind kind) => false;
    /// <inheritdoc/>
    public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        => throw new NotSupportedException("the built-in Metal/CoreGraphics lanes draw MacWindow surfaces directly; use CreateOffscreen or a MacWindow");
    /// <inheritdoc/>
    public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => new NativeOffscreenRenderer(coreGraphics, devicePixels, scaleFactor);
}
