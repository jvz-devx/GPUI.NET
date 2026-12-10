namespace Gpx.Platform.Mac;

/// <summary>Offscreen built-in lanes behind <see cref="IRenderer"/> so parity tests can drive every renderer the same way.</summary>
internal sealed class NativeOffscreenRenderer : IRenderer, ISurfaceHost, INativeSurfaceHost
{
    readonly OffscreenRenderer _r;
    readonly bool _cg;
    IntSize _size;
    float _scale;
    RgbaImage? _last;

    public NativeOffscreenRenderer(bool coreGraphics, IntSize devicePixels, float scaleFactor, MetalContext? context = null)
    {
        _r = new OffscreenRenderer(context);
        _cg = coreGraphics;
        Resize(devicePixels, scaleFactor);
    }

    public RendererInfo Info => _cg ? MacWindow.CoreGraphicsInfo : _r.Context.Info;
    /// <summary>The CoreGraphics lane reads tiles from the same textures.</summary>
    public IPlatformAtlas Atlas => _r.Atlas;
    public FrameStatistics LastStats => _r.LastStats;

    public void Resize(IntSize devicePixels, float scaleFactor) { _size = devicePixels; _scale = scaleFactor; }

    public void Draw(Scene scene)
    {
        if (scene.ViewportSize.Width <= 0 || scene.ViewportSize.Height <= 0) scene.ViewportSize = _size;
        _last = _cg ? _r.RenderCoreGraphics(scene) : _r.RenderMetal(scene);
    }

    public RgbaImage? Capture() => _last;
    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba) => _r.Surfaces.UploadSurface(id, generation, size, rgba);
    public void DestroySurface(SurfaceId id) => _r.Surfaces.DestroySurface(id);
    /// <remarks>Null on the CoreGraphics lane (it draws CPU uploads only).</remarks>
    public INativeSurfaceTarget? CreateNativeTarget(SurfaceId id, IntSize size) => _cg ? null : _r.Surfaces.CreateNativeTarget(id, size);
    public void Dispose() { _last = null; _r.Surfaces.Dispose(); }
}

/// <summary>Offscreen only: attaching to a foreign CAMetalLayer is not supported. Not registered automatically.</summary>
internal sealed class NativeRendererFactory(bool coreGraphics = false) : IRendererFactoryBackend
{
    public string Name => coreGraphics ? "coregraphics" : "metal";
    public bool Supports(SurfaceKind kind) => false;
    public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        => throw new NotSupportedException("the built-in Metal/CoreGraphics lanes draw MacWindow surfaces directly; use CreateOffscreen or a MacWindow");
    public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => new NativeOffscreenRenderer(coreGraphics, devicePixels, scaleFactor);
}
