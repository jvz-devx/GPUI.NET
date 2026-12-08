// The frame loop fills the scene; renderers consume the batches in paint order.
namespace Gpx;

/// <summary>Growable struct list exposing a span over its items (no per-frame allocation once warm).</summary>
public sealed class PrimitiveList<T> where T : struct
{
    T[] _items = new T[64];
    /// <summary>Number of items.</summary>
    public int Count { get; private set; }
    /// <summary>Appends an item.</summary>
    public void Add(in T item)
    {
        if (Count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
        _items[Count++] = item;
    }
    /// <summary>Removes all items (keeps capacity).</summary>
    public void Clear()
    {
        if (System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>()) AsSpan().Clear();
        Count = 0;
    }
    /// <summary>The items as a span.</summary>
    public Span<T> AsSpan() => _items.AsSpan(0, Count);
    /// <summary>Item at the index, by reference.</summary>
    public ref T this[int index] => ref _items[index];
}

/// <summary>
/// One frame's display list (GPUI: Scene). Primitives are appended in paint order; Insert assigns Order.
/// Batches() yields runs in global paint order so a renderer can draw with one pipeline/texture switch per run.
/// </summary>
public sealed class Scene
{
    uint _nextOrder;
    /// <summary>Shadows in insertion order.</summary>
    public PrimitiveList<Shadow> Shadows { get; } = new();
    /// <summary>Quads in insertion order.</summary>
    public PrimitiveList<Quad> Quads { get; } = new();
    /// <summary>Underlines in insertion order.</summary>
    public PrimitiveList<Underline> Underlines { get; } = new();
    /// <summary>Single-color (glyph) sprites in insertion order.</summary>
    public PrimitiveList<MonochromeSprite> MonochromeSprites { get; } = new();
    /// <summary>Full-color (emoji, image) sprites in insertion order.</summary>
    public PrimitiveList<PolychromeSprite> PolychromeSprites { get; } = new();
    /// <summary>App-produced surfaces.</summary>
    public PrimitiveList<SurfaceSprite> Surfaces { get; } = new();
    /// <summary>Filled paths in insertion order (PARITY 2.13); their triangles are in <see cref="PathVertices"/>.</summary>
    public PrimitiveList<PathPrimitive> Paths { get; } = new();
    /// <summary>Triangle vertices of all paths (3 per triangle, device px).</summary>
    public PrimitiveList<PathVertex> PathVertices { get; } = new();
    /// <summary>Inset shadows in insertion order (S #7).</summary>
    public PrimitiveList<InsetShadow> InsetShadows { get; } = new();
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
        foreach (var p in Paths.AsSpan()) s.Paths.Add(p);
        foreach (var v in PathVertices.AsSpan()) s.PathVertices.Add(v);
        foreach (var p in InsetShadows.AsSpan()) s.InsetShadows.Add(p);
        return s;
    }

    /// <summary>Total number of primitives.</summary>
    public int PrimitiveCount => Shadows.Count + Quads.Count + Underlines.Count + MonochromeSprites.Count + PolychromeSprites.Count + Surfaces.Count + Paths.Count + InsetShadows.Count;

    /// <summary>Removes all primitives for the next frame.</summary>
    public void Clear()
    {
        _nextOrder = 0;
        Shadows.Clear(); Quads.Clear(); Underlines.Clear(); MonochromeSprites.Clear(); PolychromeSprites.Clear(); Surfaces.Clear(); Paths.Clear(); PathVertices.Clear(); InsetShadows.Clear();
    }

    // ---------------- cached-view replay (GPUI: Scene::replay over a range of the previous frame's primitives) ----------------

    /// <summary>Position in the primitive lists and paint order (start of a cached view's paint).</summary>
    internal SceneMark Mark() => new(_nextOrder, Shadows.Count, Quads.Count, Underlines.Count, MonochromeSprites.Count, PolychromeSprites.Count,
        Surfaces.Count, Paths.Count, PathVertices.Count, InsetShadows.Count);

    /// <summary>Copies every primitive added since mark, with Order relative to the mark (so it can be appended to a later frame).</summary>
    internal SceneRange Capture(SceneMark m, SceneRange? ownedStorage = null)
    {
        static int Copy<T>(PrimitiveList<T> list, int start, ref T[] array) where T : struct
        {
            var source = list.AsSpan()[start..];
            if (source.Length > array.Length || source.Length < array.Length / 2) array = source.ToArray();
            else
            {
                source.CopyTo(array);
                if (System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                    array.AsSpan(source.Length).Clear();
            }
            return source.Length;
        }

        var r = ownedStorage ?? new SceneRange();
        int shadows = Copy(Shadows, m.Shadows, ref r.Shadows);
        int quads = Copy(Quads, m.Quads, ref r.Quads);
        int underlines = Copy(Underlines, m.Underlines, ref r.Underlines);
        int mono = Copy(MonochromeSprites, m.MonochromeSprites, ref r.MonochromeSprites);
        int poly = Copy(PolychromeSprites, m.PolychromeSprites, ref r.PolychromeSprites);
        int surfaces = Copy(Surfaces, m.Surfaces, ref r.Surfaces);
        int paths = Copy(Paths, m.Paths, ref r.Paths);
        int inset = Copy(InsetShadows, m.InsetShadows, ref r.InsetShadows);
        Copy(PathVertices, m.PathVertices, ref r.PathVertices);
        for (int i = 0; i < shadows; i++) r.Shadows[i].Order -= m.Order;
        for (int i = 0; i < quads; i++) r.Quads[i].Order -= m.Order;
        for (int i = 0; i < underlines; i++) r.Underlines[i].Order -= m.Order;
        for (int i = 0; i < mono; i++) r.MonochromeSprites[i].Order -= m.Order;
        for (int i = 0; i < poly; i++) r.PolychromeSprites[i].Order -= m.Order;
        for (int i = 0; i < surfaces; i++) r.Surfaces[i].Order -= m.Order;
        for (int i = 0; i < paths; i++) { r.Paths[i].Order -= m.Order; r.Paths[i].VertexStart -= m.PathVertices; }
        for (int i = 0; i < inset; i++) r.InsetShadows[i].Order -= m.Order;
        r.PrimitiveCount = shadows + quads + underlines + mono + poly + surfaces + paths + inset;
        return r;
    }

    /// <summary>Appends a captured range at the current paint position (orders rebased, path vertices moved along).</summary>
    internal void Replay(SceneRange range, SceneMark source, SceneMark start, SceneMark end)
    {
        uint order = unchecked(_nextOrder - (start.Order - source.Order));
        int vertices = PathVertices.Count - (start.PathVertices - source.PathVertices);
        foreach (var p in Slice(range.Shadows, source.Shadows, start.Shadows, end.Shadows)) { var q = p; q.Order += order; Shadows.Add(q); }
        foreach (var p in Slice(range.Quads, source.Quads, start.Quads, end.Quads)) { var q = p; q.Order += order; Quads.Add(q); }
        foreach (var p in Slice(range.Underlines, source.Underlines, start.Underlines, end.Underlines)) { var q = p; q.Order += order; Underlines.Add(q); }
        foreach (var p in Slice(range.MonochromeSprites, source.MonochromeSprites, start.MonochromeSprites, end.MonochromeSprites)) { var q = p; q.Order += order; MonochromeSprites.Add(q); }
        foreach (var p in Slice(range.PolychromeSprites, source.PolychromeSprites, start.PolychromeSprites, end.PolychromeSprites)) { var q = p; q.Order += order; PolychromeSprites.Add(q); }
        foreach (var p in Slice(range.Surfaces, source.Surfaces, start.Surfaces, end.Surfaces)) { var q = p; q.Order += order; Surfaces.Add(q); }
        foreach (var p in Slice(range.Paths, source.Paths, start.Paths, end.Paths)) { var q = p; q.Order += order; q.VertexStart += vertices; Paths.Add(q); }
        foreach (var p in Slice(range.PathVertices, source.PathVertices, start.PathVertices, end.PathVertices)) PathVertices.Add(p);
        foreach (var p in Slice(range.InsetShadows, source.InsetShadows, start.InsetShadows, end.InsetShadows)) { var q = p; q.Order += order; InsetShadows.Add(q); }
        _nextOrder += end.Order - start.Order;

        static ReadOnlySpan<T> Slice<T>(T[] items, int source, int start, int end) => items.AsSpan(start - source, end - start);
    }

    static bool Visible(in Bounds b, in Bounds mask) => !b.IsEmpty && b.Intersects(mask);

    /// <summary>Adds a shadow (skipped when fully clipped).</summary>
    public void Insert(Shadow p) { if (!Visible(p.Bounds.Inset(Edges.All(-p.BlurRadius * 2)), p.ContentMask)) return; p.Order = _nextOrder++; Shadows.Add(p); }
    /// <summary>Adds an inset shadow (skipped when fully clipped or transparent).</summary>
    public void Insert(InsetShadow p) { if (p.Color.A <= 0 || !Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; InsetShadows.Add(p); }
    /// <summary>Adds a quad (skipped when fully clipped).</summary>
    public void Insert(Quad p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Quads.Add(p); }
    /// <summary>Adds an underline (skipped when fully clipped).</summary>
    public void Insert(Underline p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Underlines.Add(p); }
    /// <summary>Adds a single-color sprite (skipped when fully clipped).</summary>
    public void Insert(MonochromeSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; MonochromeSprites.Add(p); }
    /// <summary>Adds a full-color sprite (skipped when fully clipped).</summary>
    public void Insert(PolychromeSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; PolychromeSprites.Add(p); }
    /// <summary>Adds a surface sprite (skipped when fully clipped).</summary>
    public void Insert(SurfaceSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Surfaces.Add(p); }
    /// <summary>Adds a path with its triangles (count must be a multiple of 3; skipped when empty or fully clipped). Bounds is computed
    /// from the vertices when p.Bounds is empty.</summary>
    public void Insert(PathPrimitive p, ReadOnlySpan<PathVertex> vertices)
    {
        if (vertices.Length < 3) return;
        if (vertices.Length % 3 != 0) throw new ArgumentException("path vertex count must be a multiple of 3 (triangles)", nameof(vertices));
        if (p.Bounds.IsEmpty)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var v in vertices) { x0 = MathF.Min(x0, v.Xy.X); y0 = MathF.Min(y0, v.Xy.Y); x1 = MathF.Max(x1, v.Xy.X); y1 = MathF.Max(y1, v.Xy.Y); }
            p.Bounds = new Bounds(new Point(x0, y0), new Size(x1 - x0, y1 - y0));
        }
        if (!Visible(p.Bounds, p.ContentMask)) return;
        p.Order = _nextOrder++;
        p.VertexStart = PathVertices.Count;
        p.VertexCount = vertices.Length;
        foreach (var v in vertices) PathVertices.Add(v);
        Paths.Add(p);
    }

    /// <summary>Merges the per-kind lists by Order into batches of consecutive same-kind (and same-texture) primitives.</summary>
    public IEnumerable<PrimitiveBatch> Batches()
    {
        int s = 0, q = 0, u = 0, m = 0, pc = 0, sf = 0, pa = 0, ins = 0;
        while (true)
        {
            uint best = uint.MaxValue; PrimitiveKind kind = PrimitiveKind.Quad;
            if (s < Shadows.Count && Shadows[s].Order < best) { best = Shadows[s].Order; kind = PrimitiveKind.Shadow; }
            if (q < Quads.Count && Quads[q].Order < best) { best = Quads[q].Order; kind = PrimitiveKind.Quad; }
            if (u < Underlines.Count && Underlines[u].Order < best) { best = Underlines[u].Order; kind = PrimitiveKind.Underline; }
            if (m < MonochromeSprites.Count && MonochromeSprites[m].Order < best) { best = MonochromeSprites[m].Order; kind = PrimitiveKind.MonochromeSprite; }
            if (pc < PolychromeSprites.Count && PolychromeSprites[pc].Order < best) { best = PolychromeSprites[pc].Order; kind = PrimitiveKind.PolychromeSprite; }
            if (sf < Surfaces.Count && Surfaces[sf].Order < best) { best = Surfaces[sf].Order; kind = PrimitiveKind.Surface; }
            if (pa < Paths.Count && Paths[pa].Order < best) { best = Paths[pa].Order; kind = PrimitiveKind.Path; }
            if (ins < InsetShadows.Count && InsetShadows[ins].Order < best) { best = InsetShadows[ins].Order; kind = PrimitiveKind.InsetShadow; }
            if (best == uint.MaxValue) yield break;
            // Next order owned by another kind bounds this batch.
            uint limit = uint.MaxValue;
            if (kind != PrimitiveKind.Shadow && s < Shadows.Count) limit = Math.Min(limit, Shadows[s].Order);
            if (kind != PrimitiveKind.Quad && q < Quads.Count) limit = Math.Min(limit, Quads[q].Order);
            if (kind != PrimitiveKind.Underline && u < Underlines.Count) limit = Math.Min(limit, Underlines[u].Order);
            if (kind != PrimitiveKind.MonochromeSprite && m < MonochromeSprites.Count) limit = Math.Min(limit, MonochromeSprites[m].Order);
            if (kind != PrimitiveKind.PolychromeSprite && pc < PolychromeSprites.Count) limit = Math.Min(limit, PolychromeSprites[pc].Order);
            if (kind != PrimitiveKind.Surface && sf < Surfaces.Count) limit = Math.Min(limit, Surfaces[sf].Order);
            if (kind != PrimitiveKind.Path && pa < Paths.Count) limit = Math.Min(limit, Paths[pa].Order);
            if (kind != PrimitiveKind.InsetShadow && ins < InsetShadows.Count) limit = Math.Min(limit, InsetShadows[ins].Order);
            switch (kind)
            {
                case PrimitiveKind.Shadow: { int st = s; while (s < Shadows.Count && Shadows[s].Order < limit) s++; yield return new(kind, st, s - st, default); break; }
                case PrimitiveKind.Quad: { int st = q; while (q < Quads.Count && Quads[q].Order < limit) q++; yield return new(kind, st, q - st, default); break; }
                case PrimitiveKind.Path: { int st = pa; while (pa < Paths.Count && Paths[pa].Order < limit) pa++; yield return new(kind, st, pa - st, default); break; }
                case PrimitiveKind.InsetShadow: { int st = ins; while (ins < InsetShadows.Count && InsetShadows[ins].Order < limit) ins++; yield return new(kind, st, ins - st, default); break; }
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

/// <summary>Start of a primitive range in a Scene (cached-view replay).</summary>
internal readonly record struct SceneMark(uint Order, int Shadows, int Quads, int Underlines, int MonochromeSprites, int PolychromeSprites,
    int Surfaces, int Paths, int PathVertices, int InsetShadows)
{
    public SceneMark Translate(SceneMark from, SceneMark to) => new(
        unchecked(Order - from.Order + to.Order), Shadows - from.Shadows + to.Shadows, Quads - from.Quads + to.Quads,
        Underlines - from.Underlines + to.Underlines, MonochromeSprites - from.MonochromeSprites + to.MonochromeSprites,
        PolychromeSprites - from.PolychromeSprites + to.PolychromeSprites, Surfaces - from.Surfaces + to.Surfaces,
        Paths - from.Paths + to.Paths, PathVertices - from.PathVertices + to.PathVertices, InsetShadows - from.InsetShadows + to.InsetShadows);
}

/// <summary>Primitives a cached view painted, with Order relative to the range start (cached-view replay).</summary>
internal sealed class SceneRange
{
    public Shadow[] Shadows = [];
    public Quad[] Quads = [];
    public Underline[] Underlines = [];
    public MonochromeSprite[] MonochromeSprites = [];
    public PolychromeSprite[] PolychromeSprites = [];
    public SurfaceSprite[] Surfaces = [];
    public PathPrimitive[] Paths = [];
    public PathVertex[] PathVertices = [];
    public InsetShadow[] InsetShadows = [];
    public int PrimitiveCount { get; set; }
}
