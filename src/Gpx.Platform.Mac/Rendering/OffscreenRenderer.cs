using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// Renders a <see cref="Scene"/> without a window and reads the pixels back. Needs no window server access
/// and no OS permission. <see cref="RenderMetal"/> runs the real Metal pipelines into an offscreen MTLTexture;
/// <see cref="RenderCoreGraphics"/> replays the same frame on the CPU (fallback/reference).
/// </summary>
internal sealed unsafe class OffscreenRenderer
{
    readonly SceneSubmit _submit = new();
    FrameStats _lastStats;
    /// <summary>The Metal context (and atlas) used; scenes must reference tiles from <see cref="Atlas"/>.</summary>
    public MetalContext Context { get; }
    /// <summary>The context's sprite atlas (glyphs, images) used by scenes rendered here.</summary>
    public MetalAtlas Atlas => Context.Atlas;
    /// <summary>GPU timing of the last Metal render.</summary>
    public FrameStatistics LastStats => new(_lastStats);
    /// <summary>Batches submitted in the last render (for tests).</summary>
    public int LastBatchCount => _submit.BatchCount;

    /// <summary>Creates an offscreen renderer on <paramref name="context"/>, or on the shared Metal context when null (throws when Metal is unavailable).</summary>
    public OffscreenRenderer(MetalContext? context = null) { Context = context ?? MetalContext.Require(); Surfaces = new MetalSurfaceHost(Context); }

    /// <summary>DX13 surfaces sampled by SurfaceSprites in rendered scenes (both lanes).</summary>
    public MetalSurfaceHost Surfaces { get; }

    static IntSize SizeOf(Scene scene) => scene.ViewportSize is { Width: > 0, Height: > 0 } v
        ? v : throw new ArgumentException("Scene.ViewportSize must be set for offscreen rendering");

    /// <summary>Renders with Metal; returns straight-alpha RGBA8, device pixels.</summary>
    public RgbaImage RenderMetal(Scene scene)
    {
        var size = SizeOf(scene);
        var pixels = new byte[size.Width * size.Height * 4];
        FrameStats stats;
        fixed (byte* p = pixels)
            if (_submit.Submit(scene, SceneSubmit.Target.Offscreen, Context.Handle, size, p, &stats, Atlas.FrameImages, Surfaces) != 1)
                throw new InvalidOperationException("Metal offscreen render failed");
        _lastStats = stats;
        return new RgbaImage(size.Width, size.Height, pixels);
    }

    /// <summary>Renders the same scene with the CoreGraphics CPU fallback.</summary>
    public RgbaImage RenderCoreGraphics(Scene scene)
    {
        var size = SizeOf(scene);
        var pixels = new byte[size.Width * size.Height * 4];
        fixed (byte* p = pixels)
            if (_submit.Submit(scene, SceneSubmit.Target.CoreGraphics, Context.Handle, size, p, null, Atlas.FrameImages, Surfaces) != 1)
                throw new InvalidOperationException("CoreGraphics render failed");
        return new RgbaImage(size.Width, size.Height, pixels);
    }
}
