using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// Turns a <see cref="Scene"/> into the native GpxFrame: primitive spans are passed as-is (blittable),
/// batches are merged by paint order without allocating (same semantics as Scene.Batches()).
/// </summary>
internal sealed unsafe class SceneSubmit
{
    AtlasFrame _atlasFrame = new(), _lastFrame = new();

    internal void Clear() { _atlasFrame.Clear(); _lastFrame.Clear(); }
    GpxBatch[] _batches = new GpxBatch[64];
    int _count;

    public enum Target { Window, Offscreen, CoreGraphics }

    void Add(PrimitiveKind kind, int start, int count, AtlasTextureId tex)
    {
        if (_count == _batches.Length) Array.Resize(ref _batches, _batches.Length * 2);
        _batches[_count++] = new GpxBatch { Kind = (int)kind, Start = start, Count = count, TexIndex = tex.Index, TexKind = (uint)tex.Kind };
    }

    public int BatchCount => _count;

    void BuildBatches(Scene scene)
    {
        _count = 0;
        var sh = scene.Shadows.AsSpan(); var qu = scene.Quads.AsSpan(); var un = scene.Underlines.AsSpan();
        var mo = _atlasFrame.Monos; var po = _atlasFrame.Polys; var sf = scene.Surfaces.AsSpan();
        var pa = scene.Paths.AsSpan(); var ins = scene.InsetShadows.AsSpan();
        int s = 0, q = 0, u = 0, m = 0, p = 0, f = 0, a = 0, n = 0;
        while (true)
        {
            uint best = uint.MaxValue; var kind = PrimitiveKind.Quad;
            if (s < sh.Length && sh[s].Order < best) { best = sh[s].Order; kind = PrimitiveKind.Shadow; }
            if (q < qu.Length && qu[q].Order < best) { best = qu[q].Order; kind = PrimitiveKind.Quad; }
            if (u < un.Length && un[u].Order < best) { best = un[u].Order; kind = PrimitiveKind.Underline; }
            if (m < mo.Length && mo[m].Order < best) { best = mo[m].Order; kind = PrimitiveKind.MonochromeSprite; }
            if (p < po.Length && po[p].Order < best) { best = po[p].Order; kind = PrimitiveKind.PolychromeSprite; }
            if (f < sf.Length && sf[f].Order < best) { best = sf[f].Order; kind = PrimitiveKind.Surface; }
            if (a < pa.Length && pa[a].Order < best) { best = pa[a].Order; kind = PrimitiveKind.Path; }
            if (n < ins.Length && ins[n].Order < best) { best = ins[n].Order; kind = PrimitiveKind.InsetShadow; }
            if (best == uint.MaxValue) return;
            uint limit = uint.MaxValue;
            if (kind != PrimitiveKind.Shadow && s < sh.Length) limit = Math.Min(limit, sh[s].Order);
            if (kind != PrimitiveKind.Quad && q < qu.Length) limit = Math.Min(limit, qu[q].Order);
            if (kind != PrimitiveKind.Underline && u < un.Length) limit = Math.Min(limit, un[u].Order);
            if (kind != PrimitiveKind.MonochromeSprite && m < mo.Length) limit = Math.Min(limit, mo[m].Order);
            if (kind != PrimitiveKind.PolychromeSprite && p < po.Length) limit = Math.Min(limit, po[p].Order);
            if (kind != PrimitiveKind.Surface && f < sf.Length) limit = Math.Min(limit, sf[f].Order);
            if (kind != PrimitiveKind.Path && a < pa.Length) limit = Math.Min(limit, pa[a].Order);
            if (kind != PrimitiveKind.InsetShadow && n < ins.Length) limit = Math.Min(limit, ins[n].Order);
            int st;
            switch (kind)
            {
                case PrimitiveKind.Shadow: st = s; while (s < sh.Length && sh[s].Order < limit) s++; Add(kind, st, s - st, default); break;
                case PrimitiveKind.Quad: st = q; while (q < qu.Length && qu[q].Order < limit) q++; Add(kind, st, q - st, default); break;
                case PrimitiveKind.Surface: st = f; while (f < sf.Length && sf[f].Order < limit) f++; Add(kind, st, f - st, default); break;
                case PrimitiveKind.InsetShadow: st = n; while (n < ins.Length && ins[n].Order < limit) n++; Add(kind, st, n - st, default); break;
                case PrimitiveKind.Path: st = a; while (a < pa.Length && pa[a].Order < limit) a++; Add(kind, st, a - st, default); break;
                case PrimitiveKind.Underline: st = u; while (u < un.Length && un[u].Order < limit) u++; Add(kind, st, u - st, default); break;
                case PrimitiveKind.MonochromeSprite:
                {
                    st = m; var tex = mo[m].Tile.TextureId;
                    while (m < mo.Length && mo[m].Order < limit && mo[m].Tile.TextureId == tex) m++;
                    Add(kind, st, m - st, tex); break;
                }
                case PrimitiveKind.PolychromeSprite:
                {
                    st = p; var tex = po[p].Tile.TextureId;
                    while (p < po.Length && po[p].Order < limit && po[p].Tile.TextureId == tex) p++;
                    Add(kind, st, p - st, tex); break;
                }
                default: return;   // unreachable: every kind chosen above has a case
            }
        }
    }

    /// <summary>Builds batches and submits the native frame. A window result of 2 also records a frame for later use.</summary>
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
        fixed (GpxBatch* b = _batches)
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
                Batches = b, BatchCount = _count,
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
