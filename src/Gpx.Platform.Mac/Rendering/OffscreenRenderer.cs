using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>Renders a <see cref="Scene"/> without a window and reads the pixels back; needs no window server access or OS permission.</summary>
internal sealed unsafe class OffscreenRenderer
{
    readonly SceneSubmit _submit = new();
    FrameStats _lastStats;
    /// <summary>Scenes must reference tiles from <see cref="Atlas"/>.</summary>
    public MetalContext Context { get; }
    public MetalAtlas Atlas => Context.Atlas;
    public FrameStatistics LastStats => new(_lastStats);
    public int LastBatchCount => _submit.BatchCount;

    public OffscreenRenderer(MetalContext? context = null) { Context = context ?? MetalContext.Require(); Surfaces = new MetalSurfaceHost(Context); }

    public MetalSurfaceHost Surfaces { get; }

    static IntSize SizeOf(Scene scene) => scene.ViewportSize is { Width: > 0, Height: > 0 } v
        ? v : throw new ArgumentException("Scene.ViewportSize must be set for offscreen rendering");

    /// <summary>Straight-alpha RGBA8, device pixels.</summary>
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
