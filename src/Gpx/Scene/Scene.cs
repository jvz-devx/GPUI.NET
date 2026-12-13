// The frame loop fills the scene; renderers consume the batches in paint order.
using System.Diagnostics.CodeAnalysis;

namespace Gpx;

/// <summary>Growable struct list exposing a read-only span over its items (no per-frame allocation once warm). Only the scene
/// and the backends that fill or reorder it write to it.</summary>
[Experimental("GPXRENDER")]
public sealed class PrimitiveList<T> where T : struct
{
    T[] _items = new T[64];
    /// <summary>Number of items.</summary>
    public int Count { get; private set; }
    /// <summary>Appends an item.</summary>
    internal void Add(in T item)
    {
        if (Count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
        _items[Count++] = item;
    }
    // Keep the previous paint-order tail until this frame has reused its unchanged
    // slices. Trim releases any unclaimed sprite leases before the next swap.
    int _retained;
    internal void Rewind() { _retained = Count; Count = 0; }
    internal void Keep(int count) => Count += count;
    internal void Trim()
    {
        if (System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>() && _retained > Count)
            _items.AsSpan(Count, _retained - Count).Clear();
        _retained = 0;
    }

    /// <summary>Removes all items (keeps capacity).</summary>
    internal void Clear()
    {
        Trim();
        if (System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>()) AsWritableSpan().Clear();
        Count = 0;
    }
    /// <summary>The items as a read-only span.</summary>
    public ReadOnlySpan<T> AsSpan() => _items.AsSpan(0, Count);
    /// <summary>The items as a writable span (the scene and backends only).</summary>
    internal Span<T> AsWritableSpan() => _items.AsSpan(0, Count);
    /// <summary>Item at the index, by read-only reference.</summary>
    public ref readonly T this[int index] => ref _items[index];
    /// <summary>Item at the index, by writable reference (the scene and backends only).</summary>
    internal ref T ItemRef(int index) => ref _items[index];
    /// <summary>The backing array. Only the first Count items belong to this frame.</summary>
    internal T[] Items => _items;
    /// <summary>Exchanges paint and draw storage. Retain the old order only for animation replay.</summary>
    internal void SwapItems(ref T[] scratch, bool retain = false)
    {
        if (Count == 0) return;
        (_items, scratch) = (scratch, _items);
        if (!retain && System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>()) scratch.AsSpan(0, Count).Clear();
    }
}

/// <summary>
/// One frame's display list (GPUI: Scene). Primitives are appended in paint order; Insert assigns Order.
/// Batches() yields runs in global paint order so a renderer can draw with one pipeline/texture switch per run.
/// </summary>
/// <remarks>
/// Before the first batch is read, a scene with many runs is reordered so that primitives which cannot touch the same pixel share
/// batches (BatchCoalescer). Each kind list is then sorted into draw order and Order is rewritten to match; every
/// pair of primitives that can touch a pixel keeps its paint order, so the rendered pixels are unchanged.
/// </remarks>
[Experimental("GPXRENDER")]
public sealed partial class Scene
{
    uint _nextOrder;
    // Painter's-order batch coalescing (Finish): _finished until the next change; _runBound is an upper bound on the batch count in
    // insertion order (exact for Insert, every replayed primitive counted as its own run).
    const PrimitiveKind NoKind = (PrimitiveKind)(-1);
    bool _finished;
    int _runBound;
    PrimitiveKind _lastKind = NoKind;
    AtlasTextureId _lastTexture;
    BatchCoalescer? _coalescer;

    /// <summary>Fewest batches in insertion order worth coalescing; smaller scenes keep their insertion order exactly.</summary>
    internal const int DefaultCoalesceMinBatches = 16;
    /// <summary>Fewest batches in insertion order worth coalescing (tests lower it; int.MaxValue turns coalescing off).</summary>
    internal int CoalesceMinBatches { get; set; } = DefaultCoalesceMinBatches;
    /// <summary>The coalescer of the last Finish that searched (diagnostics and tests).</summary>
    internal BatchCoalescer? Coalescer => _coalescer;
    internal int Coalesced { get; private set; }
    internal int Patched { get; private set; }
    /// <summary>Shadows, sorted by Order (see remarks).</summary>
    public PrimitiveList<Shadow> Shadows { get; } = new();
    /// <summary>Quads, sorted by Order (see remarks).</summary>
    public PrimitiveList<Quad> Quads { get; } = new();
    /// <summary>Underlines, sorted by Order (see remarks).</summary>
    public PrimitiveList<Underline> Underlines { get; } = new();
    /// <summary>Single-color (glyph) sprites, sorted by Order (see remarks).</summary>
    public PrimitiveList<MonochromeSprite> MonochromeSprites { get; } = new();
    /// <summary>Full-color (emoji, image) sprites, sorted by Order (see remarks).</summary>
    public PrimitiveList<PolychromeSprite> PolychromeSprites { get; } = new();
    /// <summary>App-produced surfaces.</summary>
    public PrimitiveList<SurfaceSprite> Surfaces { get; } = new();
    /// <summary>Filled paths, sorted by Order (see remarks); their triangles are in <see cref="PathVertices"/>.</summary>
    public PrimitiveList<PathPrimitive> Paths { get; } = new();
    /// <summary>Triangle vertices of all paths (3 per triangle, device px).</summary>
    public PrimitiveList<PathVertex> PathVertices { get; } = new();
    /// <summary>Inset shadows, sorted by Order (see remarks).</summary>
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
        var s = new Scene { ScaleFactor = ScaleFactor, ViewportSize = ViewportSize, ClearColor = ClearColor };
        s.CopyBatchStateFrom(this);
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

    /// <summary>
    /// Copies the order counter and the batch-coalescing state (Finish) from <paramref name="source"/>, for a scene whose lists were
    /// just filled with a copy of the source's lists. Clone and the headless copy both go through here, so a field added to that
    /// state needs adding only once.
    /// </summary>
    internal void CopyBatchStateFrom(Scene source)
    {
        _nextOrder = source._nextOrder;
        _finished = source._finished; _runBound = source._runBound; _lastKind = source._lastKind; _lastTexture = source._lastTexture;
        CoalesceMinBatches = source.CoalesceMinBatches;
    }

    /// <summary>Total number of primitives.</summary>
    public int PrimitiveCount => Shadows.Count + Quads.Count + Underlines.Count + MonochromeSprites.Count + PolychromeSprites.Count + Surfaces.Count + Paths.Count + InsetShadows.Count;

    /// <summary>Removes all primitives for the next frame.</summary>
    public void Clear()
    {
        ForgetAnimation();
        Coalesced = Patched = 0;
        _nextOrder = 0;
        _finished = false; _runBound = 0; _lastKind = NoKind; _lastTexture = default;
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
        long replayed = (long)(end.Shadows - start.Shadows) + (end.Quads - start.Quads) + (end.Underlines - start.Underlines)
            + (end.MonochromeSprites - start.MonochromeSprites) + (end.PolychromeSprites - start.PolychromeSprites) + (end.Surfaces - start.Surfaces)
            + (end.Paths - start.Paths) + (end.InsetShadows - start.InsetShadows);
        _finished = false;
        _runBound = (int)Math.Min(int.MaxValue, _runBound + replayed);
        _lastKind = NoKind;

        static ReadOnlySpan<T> Slice<T>(T[] items, int source, int start, int end) => items.AsSpan(start - source, end - start);
    }

    internal static bool Visible(in Bounds b, in Bounds mask) => !b.IsEmpty && b.Intersects(mask);

    /// <summary>Adds a shadow (skipped when fully clipped).</summary>
    public void Insert(Shadow p) { if (!Visible(p.Bounds.Inset(Edges.All(-p.BlurRadius * 2)), p.ContentMask)) return; p.Order = _nextOrder++; Shadows.Add(p); Track(PrimitiveKind.Shadow); }
    /// <summary>Adds an inset shadow (skipped when fully clipped or transparent).</summary>
    public void Insert(InsetShadow p) { if (p.Color.A <= 0 || !Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; InsetShadows.Add(p); Track(PrimitiveKind.InsetShadow); }
    /// <summary>Adds a quad (skipped when fully clipped).</summary>
    public void Insert(Quad p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Quads.Add(p); Track(PrimitiveKind.Quad); }
    /// <summary>Adds an underline (skipped when fully clipped).</summary>
    public void Insert(Underline p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Underlines.Add(p); Track(PrimitiveKind.Underline); }
    /// <summary>Adds a single-color sprite (skipped when fully clipped).</summary>
    public void Insert(MonochromeSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; MonochromeSprites.Add(p); Track(PrimitiveKind.MonochromeSprite, p.Tile.TextureId); }
    /// <summary>Adds a full-color sprite (skipped when fully clipped).</summary>
    public void Insert(PolychromeSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; PolychromeSprites.Add(p); Track(PrimitiveKind.PolychromeSprite, p.Tile.TextureId); }
    /// <summary>Adds a surface sprite (skipped when fully clipped).</summary>
    public void Insert(SurfaceSprite p) { if (!Visible(p.Bounds, p.ContentMask)) return; p.Order = _nextOrder++; Surfaces.Add(p); Track(PrimitiveKind.Surface); }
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
        Track(PrimitiveKind.Path);
    }

    // Keeps the insertion-order batch count (same kind and texture as the previous primitive = same batch) and invalidates Finish.
    void Track(PrimitiveKind kind, AtlasTextureId texture = default)
    {
        _finished = false;
        if (kind == _lastKind && texture == _lastTexture) return;
        _lastKind = kind;
        _lastTexture = texture;
        if (_runBound < int.MaxValue) _runBound++;
    }

    /// <summary>Merges the per-kind lists by Order into batches of consecutive same-kind (and same-texture) primitives.</summary>
    /// <remarks>
    /// The first <c>MoveNext</c> after a change settles the draw order (see the class remarks), which can reorder every kind list and
    /// rewrite Order. A renderer that copies or indexes the lists must therefore start the walk first and read the lists after it.
    /// Two threads must not start the first walk of one scene at once. The sequence is cached per scene, and a walk disposed by
    /// <c>foreach</c> (or LINQ) hands its enumerator back for the next walk, so steady frames allocate nothing. Dispose each
    /// enumerator once and do not use it afterwards: it may already be serving the next walk.
    /// </remarks>
    public IEnumerable<PrimitiveBatch> Batches() => _batchSequence ??= new BatchSequence(this);

    // Batches(): one stateless sequence per scene, and one enumerator that a finished foreach hands back on Dispose, so a steady
    // frame walks its batches without allocating. A walk that starts while another is open gets an enumerator of its own.
    BatchSequence? _batchSequence;
    BatchEnumerator? _freeBatchEnumerator;

    sealed class BatchSequence(Scene scene) : IEnumerable<PrimitiveBatch>
    {
        public IEnumerator<PrimitiveBatch> GetEnumerator() =>
            (Interlocked.Exchange(ref scene._freeBatchEnumerator, null) ?? new BatchEnumerator(scene)).Open();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Settles the order (Finish) and collects the batches on the first MoveNext, like the iterator it replaces. Must not be used
    // after Dispose: it may already be serving another walk.
    sealed class BatchEnumerator(Scene scene) : IEnumerator<PrimitiveBatch>
    {
        PrimitiveBatch[] _batches = [];
        int _count, _next;
        bool _open, _started;
        internal BatchEnumerator Open() { _count = _next = 0; _open = true; _started = false; return this; }
        public PrimitiveBatch Current => _next > 0 ? _batches[_next - 1] : default;
        object System.Collections.IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (!_open) return false;
            if (!_started)
            {
                _started = true;
                scene.Finish();      // first: coalescing can swap the lists the spans below are taken from
                _count = scene.CollectBatches<MonochromeSprite, MonochromeAccess, PolychromeSprite, PolychromeAccess>(
                    scene.MonochromeSprites.AsSpan(), scene.PolychromeSprites.AsSpan(), ref _batches);
            }
            if (_next >= _count) return false;
            _next++;
            return true;
        }
        public void Reset() => throw new NotSupportedException();
        public void Dispose()
        {
            if (!_open) return;
            _open = false;
            Volatile.Write(ref scene._freeBatchEnumerator, this);
        }
    }

    /// <summary>
    /// Settles the draw order before a renderer reads the lists (GPUI: Scene::finish). A scene whose insertion order needs at least
    /// <see cref="CoalesceMinBatches"/> batches is reordered by <see cref="BatchCoalescer"/> when that saves batches; otherwise nothing
    /// changes. Idempotent until the next Insert, Replay or Clear. Renderers call it before reading any kind list.
    /// </summary>
    internal void Finish()
    {
        if (_finished) return;
        _finished = true;
        if (FinishAnimation()) return;
        if (_runBound < CoalesceMinBatches) return;
        var profile = FrameProfiler.Begin();
        Coalesced = PrimitiveCount;
        (_coalescer ??= new()).Coalesce(this, _runBound);
        if (_animation && _coalescer.LastBatches < _coalescer.LastRuns) SaveAnimation();
        FrameProfiler.End(FrameProfilePhase.Scene, profile);
    }

    /// <summary>
    /// Settles the draw order, then writes the batches into <paramref name="batches"/> (grown as needed) and returns their count:
    /// the per-kind lists merged by Order, a batch ending at a kind or texture change. Sprites are read from <paramref name="mo"/> and
    /// <paramref name="po"/>: this scene's own lists, or a renderer's copies of them (AtlasFrame, whose photos name their real page).
    /// Take those spans after <see cref="Finish"/>: coalescing can swap a kind list's storage.
    /// </summary>
    internal int CollectBatches<TMono, TMonoKey, TPoly, TPolyKey>(ReadOnlySpan<TMono> mo, ReadOnlySpan<TPoly> po, ref PrimitiveBatch[] batches)
        where TMono : struct where TMonoKey : ISpriteKey<TMono> where TPoly : struct where TPolyKey : ISpriteKey<TPoly>
    {
        Finish();
        if (HasBatchIndex) return _coalescer!.CopyBatches(ref batches);
        var all = batches;   // a local, not the ref: the loop keeps it in a register
        int count = 0;
        var sh = Shadows.AsSpan(); var qu = Quads.AsSpan(); var un = Underlines.AsSpan();
        var sf = Surfaces.AsSpan(); var pa = Paths.AsSpan(); var ins = InsetShadows.AsSpan();
        int s = 0, q = 0, u = 0, m = 0, p = 0, f = 0, a = 0, n = 0;
        while (true)
        {
            uint best = uint.MaxValue; var kind = PrimitiveKind.Quad;
            if (s < sh.Length && sh[s].Order < best) { best = sh[s].Order; kind = PrimitiveKind.Shadow; }
            if (q < qu.Length && qu[q].Order < best) { best = qu[q].Order; kind = PrimitiveKind.Quad; }
            if (u < un.Length && un[u].Order < best) { best = un[u].Order; kind = PrimitiveKind.Underline; }
            if (m < mo.Length && TMonoKey.Order(mo[m]) < best) { best = TMonoKey.Order(mo[m]); kind = PrimitiveKind.MonochromeSprite; }
            if (p < po.Length && TPolyKey.Order(po[p]) < best) { best = TPolyKey.Order(po[p]); kind = PrimitiveKind.PolychromeSprite; }
            if (f < sf.Length && sf[f].Order < best) { best = sf[f].Order; kind = PrimitiveKind.Surface; }
            if (a < pa.Length && pa[a].Order < best) { best = pa[a].Order; kind = PrimitiveKind.Path; }
            if (n < ins.Length && ins[n].Order < best) { best = ins[n].Order; kind = PrimitiveKind.InsetShadow; }
            if (best == uint.MaxValue) { batches = all; return count; }
            // Next order owned by another kind bounds this batch.
            uint limit = uint.MaxValue;
            if (kind != PrimitiveKind.Shadow && s < sh.Length) limit = Math.Min(limit, sh[s].Order);
            if (kind != PrimitiveKind.Quad && q < qu.Length) limit = Math.Min(limit, qu[q].Order);
            if (kind != PrimitiveKind.Underline && u < un.Length) limit = Math.Min(limit, un[u].Order);
            if (kind != PrimitiveKind.MonochromeSprite && m < mo.Length) limit = Math.Min(limit, TMonoKey.Order(mo[m]));
            if (kind != PrimitiveKind.PolychromeSprite && p < po.Length) limit = Math.Min(limit, TPolyKey.Order(po[p]));
            if (kind != PrimitiveKind.Surface && f < sf.Length) limit = Math.Min(limit, sf[f].Order);
            if (kind != PrimitiveKind.Path && a < pa.Length) limit = Math.Min(limit, pa[a].Order);
            if (kind != PrimitiveKind.InsetShadow && n < ins.Length) limit = Math.Min(limit, ins[n].Order);
            int st, len;
            AtlasTextureId tex = default;
            switch (kind)
            {
                case PrimitiveKind.Shadow: st = s; while (s < sh.Length && sh[s].Order < limit) s++; len = s - st; break;
                case PrimitiveKind.Quad: st = q; while (q < qu.Length && qu[q].Order < limit) q++; len = q - st; break;
                case PrimitiveKind.Surface: st = f; while (f < sf.Length && sf[f].Order < limit) f++; len = f - st; break;
                case PrimitiveKind.InsetShadow: st = n; while (n < ins.Length && ins[n].Order < limit) n++; len = n - st; break;
                case PrimitiveKind.Path: st = a; while (a < pa.Length && pa[a].Order < limit) a++; len = a - st; break;
                case PrimitiveKind.Underline: st = u; while (u < un.Length && un[u].Order < limit) u++; len = u - st; break;
                case PrimitiveKind.MonochromeSprite:
                    st = m; tex = TMonoKey.Texture(mo[m]);
                    while (m < mo.Length && TMonoKey.Order(mo[m]) < limit && TMonoKey.Texture(mo[m]) == tex) m++;
                    len = m - st; break;
                default:
                    st = p; tex = TPolyKey.Texture(po[p]);
                    while (p < po.Length && TPolyKey.Order(po[p]) < limit && TPolyKey.Texture(po[p]) == tex) p++;
                    len = p - st; break;
            }
            if (count == all.Length) Array.Resize(ref all, Math.Max(16, all.Length * 2));
            all[count++] = new(kind, st, len, tex);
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

/// <summary>
/// Painter's-order-preserving batch coalescing (GPUI: BoundsTree orders + Scene::finish), run by Scene.Finish.
/// <para>Every primitive gets a layer in paint order: one more than the highest layer of an earlier primitive whose pixels it can
/// touch, or equal to it when that primitive is drawn by the same pipeline from the same texture (one batch draws its instances in
/// list order). Primitives are then emitted by layer, kind and texture, each kind list keeping paint order within a group, so a
/// primitive only ever moves ahead of earlier primitives it cannot touch: every renderer writes the same pixels in the same order.</para>
/// <para>The pixels a primitive can touch: floor/ceil of Bounds ∩ ContentMask, the rectangle SoftwareRaster fills and the wgpu, Metal
/// and CoreGraphics lanes stay inside (their quads, sprites, underlines, inset shadows, surfaces and path regions are drawn over
/// Bounds and clipped to the mask). Drop shadows add their blur margin (GPU: 1.5 × blur + 1 px; taken as 3 × blur + 2 px).
/// Overlap is tested exactly on those rectangles through a grid of 32 px cells.</para>
/// <para>Bounded work: the scene is left as it was when the result saves no batch, when the overlap search exceeds its budget
/// (many large overlapping primitives) or when the first quarter or half of the scene is one long chain of overlaps; similar scenes
/// after such a one skip the search for up to 60 frames. All scratch arrays live as long as the scene, so a steady frame allocates
/// nothing.</para>
/// </summary>
internal sealed partial class BatchCoalescer
{
    const int Kinds = 8;
    const int CellShift = 5;                 // 32 px grid cells
    const int MaxCells = 1 << 16;
    const long WorkPerPrimitive = 64, WorkBase = 1 << 16;
    // Kind order inside a layer when nothing else decides it (GPUI's PrimitiveKind order); Emit prefers continuing the last batch.
    static ReadOnlySpan<byte> Rank => [(byte)PrimitiveKind.Shadow, (byte)PrimitiveKind.Quad, (byte)PrimitiveKind.InsetShadow, (byte)PrimitiveKind.Path,
        (byte)PrimitiveKind.Underline, (byte)PrimitiveKind.MonochromeSprite, (byte)PrimitiveKind.PolychromeSprite, (byte)PrimitiveKind.Surface];

    // Per primitive, indexed by flat id = _start[kind] + index in that kind's list.
    readonly int[] _start = new int[Kinds + 1];
    byte[] _kind = [];
    uint[] _order = [];                      // Order before coalescing; reused for the new Order
    int[] _group = [];                       // equal = same batch: the kind, plus 8 × (1 + texture slot) for sprites
    PixelRect[] _rect = [];
    int[] _layer = [];
    int[] _dest = [];                        // index in its kind list after coalescing
    // Flat ids in paint order, by layer, and in draw order.
    int[] _seq = [], _byLayer = [], _emit = [], _tmp = [];
    int[] _layerStart = [];
    byte[] _layerKinds = [];
    // Grid: per cell the newest entry of a newest-first list. MaxBelow = highest layer of the entry and every older one in its cell;
    // TopGroup = the group all of those at that layer share, or -1.
    int[] _head = [];
    Entry[] _entries = [];
    readonly List<AtlasTextureId> _textures = new();   // sprite textures of this scene, by slot
    readonly List<int> _groups = new();
    // Reordered kind lists are built here and swapped in; the previous backing arrays become the next frame's scratch.
    Shadow[] _shadows = []; Quad[] _quads = []; Underline[] _underlines = []; MonochromeSprite[] _monos = [];
    PolychromeSprite[] _polys = []; SurfaceSprite[] _surfaces = []; PathPrimitive[] _paths = []; InsetShadow[] _insets = [];

    struct Entry { public PixelRect Rect; public int Layer, Group, Next, MaxBelow, TopGroup, Flat; }

    // After a scene the search could not improve, scenes like it (primitive count and insertion-order batch bound within 1/8) skip
    // the search for up to RetrySkipped frames, so a scene that coalescing cannot help pays for it about once a second.
    const int RetrySkipped = 60;
    int _declinedCount = -1, _declinedRuns, _skipped;

    /// <summary>Batches the last Coalesce saw in paint order and produced (diagnostics and tests); equal when it changed nothing.</summary>
    internal int LastRuns { get; private set; }
    internal int LastBatches { get; private set; }
    /// <summary>Highest layer of the last coalesced scene (0 when it stopped before assigning layers).</summary>
    internal int LastMaxLayer { get; private set; }
    /// <summary>Overlap-search steps (cells visited + entries scanned) of the last call.</summary>
    internal long LastWork { get; private set; }
    /// <summary>The last call skipped the search: a similar scene before it saved nothing.</summary>
    internal bool LastSkipped { get; private set; }

    internal void Coalesce(Scene scene, int runBound)
    {
        LastRuns = LastBatches = LastMaxLayer = 0; LastWork = 0; LastSkipped = false;
        int n = scene.PrimitiveCount;
        if (n < 2) return;
        if (_declinedCount >= 0 && _skipped < RetrySkipped && Near(n, _declinedCount) && Near(runBound, _declinedRuns))
        {
            _skipped++;
            LastSkipped = true;
            return;
        }
        // Until this scene is applied, assume it saves nothing (every early return below).
        _declinedCount = n; _declinedRuns = runBound; _skipped = 0;
        Grow(ref _kind, n); Grow(ref _order, n); Grow(ref _group, n); Grow(ref _rect, n); Grow(ref _layer, n); Grow(ref _dest, n);
        Grow(ref _seq, n); Grow(ref _byLayer, n); Grow(ref _emit, n);

        _textures.Clear();
        int f = 0;
        f = Gather<Shadow, ShadowAccess>(scene.Shadows, PrimitiveKind.Shadow, f);
        f = Gather<Quad, QuadAccess>(scene.Quads, PrimitiveKind.Quad, f);
        f = Gather<Underline, UnderlineAccess>(scene.Underlines, PrimitiveKind.Underline, f);
        f = Gather<MonochromeSprite, MonochromeAccess>(scene.MonochromeSprites, PrimitiveKind.MonochromeSprite, f);
        f = Gather<PolychromeSprite, PolychromeAccess>(scene.PolychromeSprites, PrimitiveKind.PolychromeSprite, f);
        f = Gather<SurfaceSprite, SurfaceAccess>(scene.Surfaces, PrimitiveKind.Surface, f);
        f = Gather<PathPrimitive, PathAccess>(scene.Paths, PrimitiveKind.Path, f);
        f = Gather<InsetShadow, InsetShadowAccess>(scene.InsetShadows, PrimitiveKind.InsetShadow, f);
        _start[Kinds] = f;

        int runs = Merge(n);
        LastRuns = LastBatches = runs;
        if (runs == 0 || runs < scene.CoalesceMinBatches) return;   // 0: no usable paint order (see Merge)
        if (!AssignLayers(n, scene.ViewportSize, out int maxLayer)) return;
        LastMaxLayer = maxLayer;

        int batches = Emit(n, maxLayer, runs);
        if (batches >= runs) return;
        LastBatches = batches;
        _declinedCount = -1;

        _retain = scene.Animation;
        if (_retain)
        {
            _moving = -1;
            _upperWork = 0;
            for (int c = 0; c < _cols * _rows; c++)
            {
                int cost = 2;
                for (int e = _head[c]; e >= 0; e = _entries[e].Next) _upperWork += cost++;
            }
        }
        Span<int> fill = stackalloc int[Kinds];
        for (int pos = 0; pos < n; pos++)
        {
            int g = _emit[pos];
            _dest[g] = fill[_kind[g]]++;
            _order[g] = (uint)pos;
        }
        Permute<Shadow, ShadowAccess>(scene.Shadows, ref _shadows, PrimitiveKind.Shadow);
        Permute<Quad, QuadAccess>(scene.Quads, ref _quads, PrimitiveKind.Quad);
        Permute<Underline, UnderlineAccess>(scene.Underlines, ref _underlines, PrimitiveKind.Underline);
        Permute<MonochromeSprite, MonochromeAccess>(scene.MonochromeSprites, ref _monos, PrimitiveKind.MonochromeSprite);
        Permute<PolychromeSprite, PolychromeAccess>(scene.PolychromeSprites, ref _polys, PrimitiveKind.PolychromeSprite);
        Permute<SurfaceSprite, SurfaceAccess>(scene.Surfaces, ref _surfaces, PrimitiveKind.Surface);
        Permute<PathPrimitive, PathAccess>(scene.Paths, ref _paths, PrimitiveKind.Path);
        Permute<InsetShadow, InsetShadowAccess>(scene.InsetShadows, ref _insets, PrimitiveKind.InsetShadow);
    }

    // Order, batch group and pixel footprint of one kind list, read in one pass.
    int Gather<T, TAccess>(PrimitiveList<T> list, PrimitiveKind kind, int f) where T : struct where TAccess : IPrimitiveAccess<T>
    {
        _start[(int)kind] = f;
        var items = list.AsSpan();
        bool sprite = kind is PrimitiveKind.MonochromeSprite or PrimitiveKind.PolychromeSprite;
        AtlasTextureId lastTexture = default;
        int lastGroup = -1;
        for (int i = 0; i < items.Length; i++, f++)
        {
            ref readonly T p = ref items[i];
            _kind[f] = (byte)kind;
            _order[f] = TAccess.Order(in p);
            _rect[f] = TAccess.Footprint(in p);
            if (!sprite) { _group[f] = (int)kind; continue; }
            var texture = TAccess.Texture(in p);
            if (lastGroup < 0 || texture != lastTexture) { lastGroup = (int)kind + Kinds * (1 + TextureSlot(texture)); lastTexture = texture; }
            _group[f] = lastGroup;
        }
        return f;
    }

    int TextureSlot(AtlasTextureId texture)
    {
        int slot = _textures.IndexOf(texture);
        if (slot >= 0) return slot;
        _textures.Add(texture);
        return _textures.Count - 1;
    }

    // Paint order: the kind lists merged by Order exactly like Scene.CollectBatches; returns its batch count (0 = do not coalesce).
    int Merge(int n)
    {
        Span<int> cur = stackalloc int[Kinds], end = stackalloc int[Kinds];
        for (int k = 0; k < Kinds; k++) { cur[k] = _start[k]; end[k] = _start[k + 1]; }
        var order = _order; var seq = _seq; var group = _group;
        int s = 0, runs = 0, lastGroup = -1;
        while (true)
        {
            uint best = uint.MaxValue; int bk = -1;
            for (int k = 0; k < Kinds; k++) if (cur[k] < end[k] && order[cur[k]] < best) { best = order[cur[k]]; bk = k; }
            if (bk < 0) break;
            uint limit = uint.MaxValue;
            for (int k = 0; k < Kinds; k++) if (k != bk && cur[k] < end[k]) limit = Math.Min(limit, order[cur[k]]);
            if (limit == best) return 0;     // two kinds share an Order: not a paint order this pass can reason about
            int i = cur[bk], e = end[bk];
            for (; i < e && order[i] < limit; i++)
            {
                seq[s++] = i;
                if (group[i] != lastGroup) { runs++; lastGroup = group[i]; }
            }
            cur[bk] = i;
        }
        return s == n ? runs : 0;            // an Order of uint.MaxValue is never drawn by CollectBatches either
    }

    // Layer of every primitive, in paint order (see the type summary). False when the search exceeded its budget or the scene
    // is one long chain: at a quarter and at half of the primitives, layers ≥ 15/16 of the batches so far.
    bool AssignLayers(int n, IntSize viewport, out int maxLayer)
    {
        maxLayer = 0;
        long ox = 0, oy = 0, w = viewport.Width, h = viewport.Height;
        if (w <= 0 || h <= 0)
        {
            // No viewport (hand-built scenes): cover the footprints instead.
            long x0 = long.MaxValue, y0 = long.MaxValue, x1 = long.MinValue, y1 = long.MinValue;
            for (int i = 0; i < n; i++)
            {
                var r = _rect[i];
                if (r.IsEmpty) continue;
                x0 = Math.Min(x0, r.X0); y0 = Math.Min(y0, r.Y0); x1 = Math.Max(x1, r.X1); y1 = Math.Max(y1, r.Y1);
            }
            if (x0 == long.MaxValue) { x0 = y0 = 0; x1 = y1 = 1; }
            ox = x0; oy = y0; w = x1 - x0; h = y1 - y0;
        }
        int shift = CellShift;
        long colsL, rowsL;
        while (true)
        {
            colsL = Math.Max(1, (w + (1L << shift) - 1) >> shift);
            rowsL = Math.Max(1, (h + (1L << shift) - 1) >> shift);
            if (colsL * rowsL <= MaxCells) break;
            shift++;
        }
        int cols = (int)colsL, cells = (int)(colsL * rowsL), lastCol = cols - 1, lastRow = (int)rowsL - 1;
        (_cols, _rows, _shift) = (cols, lastRow + 1, shift);
        Grow(ref _head, cells);
        var head = _head.AsSpan(0, cells);
        head.Fill(-1);
        int count = 0;
        long work = 0, budget = WorkPerPrimitive * n + WorkBase;
        var rect = _rect; var layer = _layer; var group = _group; var seq = _seq;
        var entries = _entries;
        maxLayer = 1;
        int runs = 0, lastGroup = -1, quarter = n / 4, half = n / 2;
        for (int si = 0; si < n; si++)
        {
            if ((si == quarter || si == half) && runs >= 32 && maxLayer >= runs - runs / 16) { LastWork = work; return false; }
            int f = seq[si], g = group[f];
            if (g != lastGroup) { runs++; lastGroup = g; }
            var r = rect[f];
            if (r.IsEmpty) { layer[f] = 1; continue; }     // writes no pixel
            int cx0 = Cell(r.X0 - ox, shift, lastCol), cx1 = Cell(r.X1 - 1 - ox, shift, lastCol);
            int cy0 = Cell(r.Y0 - oy, shift, lastRow), cy1 = Cell(r.Y1 - 1 - oy, shift, lastRow);
            int best = 1;
            for (int cy = cy0; cy <= cy1; cy++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    work++;
                    for (int e = head[cy * cols + cx]; e >= 0;)
                    {
                        ref readonly Entry en = ref entries[e];
                        // No older entry here can raise best: all below it, or at it in this primitive's group.
                        if (en.MaxBelow < best || (en.MaxBelow == best && en.TopGroup == g)) break;
                        work++;
                        if (en.Rect.X0 < r.X1 && r.X0 < en.Rect.X1 && en.Rect.Y0 < r.Y1 && r.Y0 < en.Rect.Y1)
                        {
                            int l = en.Layer + (en.Group == g ? 0 : 1);
                            if (l > best) { best = l; if (best > maxLayer) goto Found; }   // above every layer so far: final
                        }
                        e = en.Next;
                    }
                }
            Found:
            int add = (cx1 - cx0 + 1) * (cy1 - cy0 + 1);
            work += add;   // the grid insert below is one step per cell, also when the scan above stopped early
            if (work > budget) { LastWork = work; return false; }
            layer[f] = best;
            if (best > maxLayer) maxLayer = best;
            if (count + add > entries.Length)
            {
                Array.Resize(ref _entries, Math.Max(count + add, Math.Max(1024, _entries.Length * 2)));
                entries = _entries;
            }
            for (int cy = cy0; cy <= cy1; cy++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    int c = cy * cols + cx, top = head[c];
                    ref Entry en = ref entries[count];
                    en.Flat = f;
                    en.Rect = r; en.Layer = best; en.Group = g; en.Next = top;
                    if (top < 0 || best > entries[top].MaxBelow) { en.MaxBelow = best; en.TopGroup = g; }
                    else
                    {
                        ref readonly Entry below = ref entries[top];
                        en.MaxBelow = below.MaxBelow;
                        en.TopGroup = best < below.MaxBelow || below.TopGroup == g ? below.TopGroup : -1;
                    }
                    head[c] = count++;
                }
        }
        LastWork = work;
        return true;

        static int Cell(long v, int shift, int last) => (int)Math.Clamp(v >> shift, 0, last);
    }

    // Draw order: by layer, then kind (continuing the previous layer's last kind, and ending on a kind the next layer has), then
    // texture for sprites, paint order within each group. Fills _emit and returns its batch count, or runs as soon as it reaches it.
    int Emit(int n, int maxLayer, int runs)
    {
        Grow(ref _layerStart, maxLayer + 2); Grow(ref _layerKinds, maxLayer + 2);
        var start = _layerStart.AsSpan(0, maxLayer + 2);
        var kinds = _layerKinds.AsSpan(0, maxLayer + 2);
        start.Clear(); kinds.Clear();
        var layer = _layer; var kind = _kind; var group = _group; var seq = _seq; var byLayer = _byLayer; var emit = _emit;
        for (int si = 0; si < n; si++)
        {
            int g = seq[si], l = layer[g];
            start[l + 1]++;
            kinds[l] |= (byte)(1 << kind[g]);
        }
        for (int l = 1; l < start.Length; l++) start[l] += start[l - 1];
        for (int si = 0; si < n; si++) { int g = seq[si]; byLayer[start[layer[g]]++] = g; }
        // start[l] is now the end of layer l.

        Span<int> count = stackalloc int[Kinds], offset = stackalloc int[Kinds], order = stackalloc int[Kinds];
        int prevKind = -1, prevGroup = -1, batches = 0, s = 0;
        for (int l = 1; l <= maxLayer; l++)
        {
            int e = start[l];
            if (e == s) continue;
            int mask = kinds[l];
            if ((mask & (mask - 1)) == 0)
            {
                // One kind: the layer is already in paint order.
                int k = System.Numerics.BitOperations.TrailingZeroCount(mask);
                byLayer.AsSpan(s, e - s).CopyTo(emit.AsSpan(s));
                if (e - s > 1 && k is (int)PrimitiveKind.MonochromeSprite or (int)PrimitiveKind.PolychromeSprite)
                    GroupByTexture(s, e, k == prevKind ? prevGroup : -1);
            }
            else
            {
                int next = l < maxLayer ? kinds[l + 1] : 0, no = 0;
                if (prevKind >= 0 && (mask & (1 << prevKind)) != 0) order[no++] = prevKind;
                foreach (byte k in Rank) if (k != prevKind && (mask & (1 << k)) != 0 && (next & (1 << k)) == 0) order[no++] = k;
                foreach (byte k in Rank) if (k != prevKind && (mask & (1 << k)) != 0 && (next & (1 << k)) != 0) order[no++] = k;
                count.Clear();
                for (int i = s; i < e; i++) count[kind[byLayer[i]]]++;
                int o = s;
                for (int j = 0; j < no; j++) { offset[order[j]] = o; o += count[order[j]]; }
                for (int i = s; i < e; i++) { int g = byLayer[i]; emit[offset[kind[g]]++] = g; }
                o = s;
                for (int j = 0; j < no; j++)
                {
                    int k = order[j], c = count[k];
                    if (c > 1 && k is (int)PrimitiveKind.MonochromeSprite or (int)PrimitiveKind.PolychromeSprite)
                        GroupByTexture(o, o + c, j == 0 && k == prevKind ? prevGroup : -1);
                    o += c;
                }
            }
            for (int i = s; i < e; i++)
            {
                int g = group[emit[i]];
                if (g != prevGroup) { batches++; prevGroup = g; }
            }
            prevKind = kind[emit[e - 1]];
            if (batches >= runs) return batches;   // cannot save a batch any more
            s = e;
        }
        return batches;
    }

    // Sprites of one kind and layer from several textures: stable grouping by texture, the group that continues the previous batch
    // (if any) first, then by first appearance. Same-layer sprites of different textures never overlap, so any grouping draws the
    // same pixels.
    void GroupByTexture(int a, int b, int continues)
    {
        var emit = _emit; var group = _group;
        int first = group[emit[a]], i = a + 1;
        while (i < b && group[emit[i]] == first) i++;
        if (i == b) return;
        _groups.Clear();
        if (continues >= 0) _groups.Add(continues);
        for (int j = a; j < b; j++) { int t = group[emit[j]]; if (!_groups.Contains(t)) _groups.Add(t); }
        int len = b - a;
        Grow(ref _tmp, len);
        emit.AsSpan(a, len).CopyTo(_tmp);
        int o = a;
        foreach (int t in _groups)
            for (int j = 0; j < len; j++)
                if (group[_tmp[j]] == t) emit[o++] = _tmp[j];
    }

    // Moves each primitive of one kind to its draw position and gives it its new Order (the draw index).
    void Permute<T, TAccess>(PrimitiveList<T> list, ref T[] scratch, PrimitiveKind kind) where T : struct where TAccess : IPrimitiveAccess<T>
    {
        int n = list.Count;
        if (n == 0) return;
        int b = _start[(int)kind];
        var items = list.Items;
        bool moved = _retain;
        for (int i = 0; i < n && !moved; i++) moved = _dest[b + i] != i;
        if (!moved)
        {
            for (int i = 0; i < n; i++) TAccess.SetOrder(ref items[i], _order[b + i]);
            return;
        }
        if (scratch.Length < items.Length) scratch = new T[items.Length];
        for (int i = 0; i < n; i++)
        {
            ref var d = ref scratch[_dest[b + i]];
            d = items[i];
            TAccess.SetOrder(ref d, _order[b + i]);
        }
        list.SwapItems(ref scratch, _retain);
    }

    static bool Near(int value, int reference) => Math.Abs((long)value - reference) <= reference / 8;

    static void Grow<T>(ref T[] array, int n) { if (array.Length < n) array = new T[Math.Max(n, array.Length * 2)]; }
}

/// <summary>Integer pixel rectangle [X0, X1) × [Y0, Y1) a primitive may write (BatchCoalescer).</summary>
internal readonly record struct PixelRect(int X0, int Y0, int X1, int Y1)
{
    const float Limit = 1 << 30;
    /// <summary>Overlaps every rectangle (a primitive with NaN geometry keeps its place relative to everything).</summary>
    internal static readonly PixelRect Everything = new(-(1 << 30), -(1 << 30), 1 << 30, 1 << 30);
    internal bool IsEmpty => X0 >= X1 || Y0 >= Y1;
    internal bool Overlaps(in PixelRect o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;

    /// <summary>Pixels of bounds ∩ mask rounded out (SoftwareRaster.Fill). An empty intersection keeps the hull of its edges, which
    /// still covers the pixel a fractional degenerate clip rounds out to.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static PixelRect Of(in Bounds b, in Bounds mask)
    {
        float bl = b.Origin.X, bt = b.Origin.Y, br = bl + b.Size.Width, bb = bt + b.Size.Height;
        float ml = mask.Origin.X, mt = mask.Origin.Y, mr = ml + mask.Size.Width, mb = mt + mask.Size.Height;
        if (float.IsNaN(bl + bt + br + bb + ml + mt + mr + mb)) return Everything;   // any NaN (or +∞ with −∞)
        float l = bl > ml ? bl : ml, r = br < mr ? br : mr, t = bt > mt ? bt : mt, bo = bb < mb ? bb : mb;
        // SoftwareRaster.Fill reads the right/bottom edge back from Bounds.Intersect as origin + size; l + (r - l) can round above r.
        float hr = l > r ? l : r, hb = t > bo ? t : bo;
        if (r > l && l + (r - l) > hr) hr = l + (r - l);
        if (bo > t && t + (bo - t) > hb) hb = t + (bo - t);
        return new(Floor(l < r ? l : r), Floor(t < bo ? t : bo), Ceil(hr), Ceil(hb));
    }

    internal static PixelRect Union(in PixelRect a, in PixelRect b) =>
        a.IsEmpty ? b : b.IsEmpty ? a : new(Math.Min(a.X0, b.X0), Math.Min(a.Y0, b.Y0), Math.Max(a.X1, b.X1), Math.Max(a.Y1, b.Y1));

    static int Floor(float v) { v = MathF.Floor(v); return (int)(v < -Limit ? -Limit : v > Limit ? Limit : v); }
    static int Ceil(float v) { v = MathF.Ceiling(v); return (int)(v < -Limit ? -Limit : v > Limit ? Limit : v); }
}

/// <summary>Order and texture of one primitive kind, without boxing (Scene.CollectBatches).</summary>
internal interface ISpriteKey<T> where T : struct
{
    static abstract uint Order(in T p);
    static abstract AtlasTextureId Texture(in T p);
}

/// <summary>Order, texture and pixel footprint of one primitive kind, without boxing (BatchCoalescer).</summary>
internal interface IPrimitiveAccess<T> : ISpriteKey<T> where T : struct
{
    static abstract void SetOrder(ref T p, uint order);
    static abstract PixelRect Footprint(in T p);
}

readonly struct ShadowAccess : IPrimitiveAccess<Shadow>
{
    public static uint Order(in Shadow p) => p.Order;
    public static void SetOrder(ref Shadow p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in Shadow p) => default;
    // SoftwareRaster fills Bounds; the GPU lanes widen it by 1.5 × blur + 1 px and CoreGraphics blurs with its own kernel.
    public static PixelRect Footprint(in Shadow p) =>
        PixelRect.Union(PixelRect.Of(p.Bounds, p.ContentMask), PixelRect.Of(p.Bounds.Inset(Edges.All(-(3 * MathF.Max(p.BlurRadius, 0) + 2))), p.ContentMask));
}

readonly struct QuadAccess : IPrimitiveAccess<Quad>
{
    public static uint Order(in Quad p) => p.Order;
    public static void SetOrder(ref Quad p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in Quad p) => default;
    public static PixelRect Footprint(in Quad p) => PixelRect.Of(p.Bounds, p.ContentMask);
}

readonly struct UnderlineAccess : IPrimitiveAccess<Underline>
{
    public static uint Order(in Underline p) => p.Order;
    public static void SetOrder(ref Underline p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in Underline p) => default;
    public static PixelRect Footprint(in Underline p) => PixelRect.Of(p.Bounds, p.ContentMask);
}

readonly struct MonochromeAccess : IPrimitiveAccess<MonochromeSprite>
{
    public static uint Order(in MonochromeSprite p) => p.Order;
    public static void SetOrder(ref MonochromeSprite p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in MonochromeSprite p) => p.Tile.TextureId;
    public static PixelRect Footprint(in MonochromeSprite p) => PixelRect.Of(p.Bounds, p.ContentMask);
}

readonly struct PolychromeAccess : IPrimitiveAccess<PolychromeSprite>
{
    public static uint Order(in PolychromeSprite p) => p.Order;
    public static void SetOrder(ref PolychromeSprite p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in PolychromeSprite p) => p.Tile.TextureId;
    public static PixelRect Footprint(in PolychromeSprite p) => PixelRect.Of(p.Bounds, p.ContentMask);
}

readonly struct SurfaceAccess : IPrimitiveAccess<SurfaceSprite>
{
    public static uint Order(in SurfaceSprite p) => p.Order;
    public static void SetOrder(ref SurfaceSprite p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in SurfaceSprite p) => default;
    public static PixelRect Footprint(in SurfaceSprite p) => PixelRect.Of(p.Bounds, p.ContentMask);
}

readonly struct PathAccess : IPrimitiveAccess<PathPrimitive>
{
    public static uint Order(in PathPrimitive p) => p.Order;
    public static void SetOrder(ref PathPrimitive p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in PathPrimitive p) => default;
    public static PixelRect Footprint(in PathPrimitive p) => PixelRect.Of(p.Bounds, p.ContentMask);
}

readonly struct InsetShadowAccess : IPrimitiveAccess<InsetShadow>
{
    public static uint Order(in InsetShadow p) => p.Order;
    public static void SetOrder(ref InsetShadow p, uint order) => p.Order = order;
    public static AtlasTextureId Texture(in InsetShadow p) => default;
    public static PixelRect Footprint(in InsetShadow p) => PixelRect.Of(p.Bounds, p.ContentMask);
}
