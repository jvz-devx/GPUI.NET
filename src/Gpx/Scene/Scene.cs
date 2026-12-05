// PHASE-1 CONTRACT (lead). After phase 1 owned by agent B (producer); agent A consumes Batches()/spans.
namespace Gpx;

/// <summary>Growable struct list exposing a span over its items (no per-frame allocation once warm).</summary>
public sealed class PrimitiveList<T> where T : struct
{
    T[] _items = new T[64];
    public int Count { get; private set; }
    public void Add(in T item)
    {
        if (Count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
        _items[Count++] = item;
    }
    public void Clear() => Count = 0;
    public Span<T> AsSpan() => _items.AsSpan(0, Count);
    public ref T this[int index] => ref _items[index];
}

/// <summary>
/// One frame's display list (GPUI: Scene). Primitives are appended in paint order; Insert assigns Order.
/// Batches() yields runs in global paint order so a renderer can draw with one pipeline/texture switch per run.
/// </summary>
public sealed class Scene
{
    uint _nextOrder;
    public PrimitiveList<Shadow> Shadows { get; } = new();
    public PrimitiveList<Quad> Quads { get; } = new();
    public PrimitiveList<Underline> Underlines { get; } = new();
    public PrimitiveList<MonochromeSprite> MonochromeSprites { get; } = new();
    public PrimitiveList<PolychromeSprite> PolychromeSprites { get; } = new();
    /// <summary>App-produced surfaces (DX13, added by B 2026-12-06 under the lead's 23:41 pre-approval).</summary>
    public PrimitiveList<SurfaceSprite> Surfaces { get; } = new();
    /// <summary>Device pixels per logical pixel this scene was painted at.</summary>
    public float ScaleFactor { get; set; } = 1;
    /// <summary>Viewport in device pixels.</summary>
    public IntSize ViewportSize { get; set; }
    /// <summary>Clear color (straight alpha) drawn before the first primitive.</summary>
    public Rgba ClearColor { get; set; } = Rgba.White;

    /// <summary>Deep copy (used by test/headless platforms to keep a presented frame).</summary>
    public Scene Clone()
    {
        var s = new Scene { ScaleFactor = ScaleFactor, ViewportSize = ViewportSize, ClearColor = ClearColor, _nextOrder = _nextOrder };
        foreach (var p in Shadows.AsSpan()) s.Shadows.Add(p);
        foreach (var p in Quads.AsSpan()) s.Quads.Add(p);
        foreach (var p in Underlines.AsSpan()) s.Underlines.Add(p);
        foreach (var p in MonochromeSprites.AsSpan()) s.MonochromeSprites.Add(p);
        foreach (var p in PolychromeSprites.AsSpan()) s.PolychromeSprites.Add(p);
        foreach (var p in Surfaces.AsSpan()) s.Surfaces.Add(p);
        return s;
    }

    public int PrimitiveCount => Shadows.Count + Quads.Count + Underlines.Count + MonochromeSprites.Count + PolychromeSprites.Count + Surfaces.Count;

    public void Clear()
    {
        _nextOrder = 0;
        Shadows.Clear(); Quads.Clear(); Underlines.Clear(); MonochromeSprites.Clear(); PolychromeSprites.Clear(); Surfaces.Clear();
    }

    static bool Visible(in Bounds b, in Bounds mask) => !b.IsEmpty && b.Intersects(mask);

    public void Insert(Shadow p) { if (!Visible(p.Bounds.Inset(Edges.All(-p.BlurRadius * 2)), p.ContentMask)) return; p.Order = _nextOrder++; Shadows.Add(p); }
    public void Insert(Quad p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Quads.Add(p); }
    public void Insert(Underline p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Underlines.Add(p); }
    public void Insert(MonochromeSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; MonochromeSprites.Add(p); }
    public void Insert(PolychromeSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; PolychromeSprites.Add(p); }
    public void Insert(SurfaceSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Surfaces.Add(p); }

    /// <summary>Merges the per-kind lists by Order into batches of consecutive same-kind (and same-texture) primitives.</summary>
    public IEnumerable<PrimitiveBatch> Batches()
    {
        int s = 0, q = 0, u = 0, m = 0, pc = 0, sf = 0;
        while (true)
        {
            uint best = uint.MaxValue; PrimitiveKind kind = PrimitiveKind.Quad;
            if (s < Shadows.Count && Shadows[s].Order < best) { best = Shadows[s].Order; kind = PrimitiveKind.Shadow; }
            if (q < Quads.Count && Quads[q].Order < best) { best = Quads[q].Order; kind = PrimitiveKind.Quad; }
            if (u < Underlines.Count && Underlines[u].Order < best) { best = Underlines[u].Order; kind = PrimitiveKind.Underline; }
            if (m < MonochromeSprites.Count && MonochromeSprites[m].Order < best) { best = MonochromeSprites[m].Order; kind = PrimitiveKind.MonochromeSprite; }
            if (pc < PolychromeSprites.Count && PolychromeSprites[pc].Order < best) { best = PolychromeSprites[pc].Order; kind = PrimitiveKind.PolychromeSprite; }
            if (sf < Surfaces.Count && Surfaces[sf].Order < best) { best = Surfaces[sf].Order; kind = PrimitiveKind.Surface; }
            if (best == uint.MaxValue) yield break;
            // Next order owned by another kind bounds this batch.
            uint limit = uint.MaxValue;
            if (kind != PrimitiveKind.Shadow && s < Shadows.Count) limit = Math.Min(limit, Shadows[s].Order);
            if (kind != PrimitiveKind.Quad && q < Quads.Count) limit = Math.Min(limit, Quads[q].Order);
            if (kind != PrimitiveKind.Underline && u < Underlines.Count) limit = Math.Min(limit, Underlines[u].Order);
            if (kind != PrimitiveKind.MonochromeSprite && m < MonochromeSprites.Count) limit = Math.Min(limit, MonochromeSprites[m].Order);
            if (kind != PrimitiveKind.PolychromeSprite && pc < PolychromeSprites.Count) limit = Math.Min(limit, PolychromeSprites[pc].Order);
            if (kind != PrimitiveKind.Surface && sf < Surfaces.Count) limit = Math.Min(limit, Surfaces[sf].Order);
            switch (kind)
            {
                case PrimitiveKind.Shadow: { int st = s; while (s < Shadows.Count && Shadows[s].Order < limit) s++; yield return new(kind, st, s - st, default); break; }
                case PrimitiveKind.Quad: { int st = q; while (q < Quads.Count && Quads[q].Order < limit) q++; yield return new(kind, st, q - st, default); break; }
                case PrimitiveKind.Surface: { int st = sf; while (sf < Surfaces.Count && Surfaces[sf].Order < limit) sf++; yield return new(kind, st, sf - st, default); break; }
                case PrimitiveKind.Underline: { int st = u; while (u < Underlines.Count && Underlines[u].Order < limit) u++; yield return new(kind, st, u - st, default); break; }
                case PrimitiveKind.MonochromeSprite:
                {
                    int st = m; var tex = MonochromeSprites[m].Tile.TextureId;
                    while (m < MonochromeSprites.Count && MonochromeSprites[m].Order < limit && MonochromeSprites[m].Tile.TextureId == tex) m++;
                    yield return new(kind, st, m - st, tex); break;
                }
                default:
                {
                    int st = pc; var tex = PolychromeSprites[pc].Tile.TextureId;
                    while (pc < PolychromeSprites.Count && PolychromeSprites[pc].Order < limit && PolychromeSprites[pc].Tile.TextureId == tex) pc++;
                    yield return new(kind, st, pc - st, tex); break;
                }
            }
        }
    }
}
