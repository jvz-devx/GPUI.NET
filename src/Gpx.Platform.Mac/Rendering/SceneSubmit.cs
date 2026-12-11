using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>Primitive spans and batches pass as-is (blittable); the batches are AtlasFrame.CollectBatches, as the wgpu renderer draws.</summary>
internal sealed unsafe class SceneSubmit
{
    AtlasFrame _atlasFrame = new(), _lastFrame = new();

    internal void Clear() { _atlasFrame.Clear(); _lastFrame.Clear(); }
    PrimitiveBatch[] _batches = new PrimitiveBatch[64];
    int _count;

    public enum Target { Window, Offscreen, CoreGraphics }

    public int BatchCount => _count;

    void BuildBatches(Scene scene) => _count = _atlasFrame.CollectBatches(scene, ref _batches);

    /// <summary>A window result of 2 also records a frame for later use.</summary>
    public int Submit(Scene scene, Target target, nint handle, IntSize size, byte* outRgba, FrameStats* stats, FrameAtlasImages images, MetalSurfaceHost? surfaces = null)
    {
        _atlasFrame.Update(scene, images);
        try { return SubmitPrepared(scene, target, handle, size, outRgba, stats, surfaces); }
        finally { _atlasFrame.Clear(); }
    }

    int SubmitPrepared(Scene scene, Target target, nint handle, IntSize size, byte* outRgba, FrameStats* stats, MetalSurfaceHost? surfaces)
    {
        BuildBatches(scene);
        var clear = scene.ClearColor;
        fixed (Shadow* sh = scene.Shadows.AsSpan())
        fixed (Quad* qu = scene.Quads.AsSpan())
        fixed (Underline* un = scene.Underlines.AsSpan())
        fixed (MonochromeSpriteData* mo = _atlasFrame.Monos)
        fixed (PolychromeSpriteData* po = _atlasFrame.Polys)
        fixed (SurfaceSprite* sf = scene.Surfaces.AsSpan())
        fixed (PathPrimitive* pa = scene.Paths.AsSpan())
        fixed (PathVertex* pv = scene.PathVertices.AsSpan())
        fixed (InsetShadow* ish = scene.InsetShadows.AsSpan())
        fixed (PrimitiveBatch* b = _batches)   // the layout of GpxBatch (Gpx.Wgpu.Tests batching/ checks it)
        {
            var f = new GpxFrame
            {
                Width = size.Width, Height = size.Height,
                ClearR = clear.R, ClearG = clear.G, ClearB = clear.B, ClearA = clear.A,
                Shadows = sh, ShadowCount = scene.Shadows.Count,
                Quads = qu, QuadCount = scene.Quads.Count,
                Underlines = un, UnderlineCount = scene.Underlines.Count,
                Monos = mo, MonoCount = scene.MonochromeSprites.Count,
                Polys = po, PolyCount = scene.PolychromeSprites.Count,
                Batches = (GpxBatch*)b, BatchCount = _count,
                Surfaces = sf, SurfaceCount = scene.Surfaces.Count, SurfaceHost = surfaces?.Handle ?? 0,
                Paths = pa, PathCount = scene.Paths.Count,
                PathVertices = pv, PathVertexCount = scene.PathVertices.Count,
                InsetShadows = ish, InsetShadowCount = scene.InsetShadows.Count,
            };
            var result = target switch
            {
                Target.Window => N.gpx_window_draw(handle, &f),
                Target.Offscreen => N.gpx_gpu_render_offscreen(handle, &f, outRgba, stats),
                _ => N.gpx_cg_render(handle, &f, outRgba),
            };
            if (target == Target.Window && result != 0) (_atlasFrame, _lastFrame) = (_lastFrame, _atlasFrame);
            return result;
        }
    }
}
