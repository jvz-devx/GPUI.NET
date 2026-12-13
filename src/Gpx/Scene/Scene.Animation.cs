namespace Gpx;

public sealed partial class Scene
{
    // On consecutive animation frames the coalescer's existing scratch arrays alternate between
    // paint order (for capture and replay) and draw order (for the renderer). Never carry a
    // permutation through a public Clear, a partial walk during paint, or a scene shape change.
    bool _animation, _saved, _restored;
    SceneMark _shape;
    IntSize _viewport;
    int _threshold;
    internal bool Animation => _animation;
    // Versions span scenes: renderers can draw other scenes (including captures)
    // between two frames. Zero always requires a fresh upload.
    static long s_glyphVersion;
    long _glyphVersion;
    internal long GlyphVersion => HasBatchIndex && _finished ? _glyphVersion : 0;
    // FrameAtlasImages can substitute another page for a photo. That can split a
    // batch, so only reuse the original batch indices when no such sprite exists.
    bool HasBatchIndex => _saved && PolychromeSprites.Count == 0 && _viewport.Width > 0 && _viewport.Height > 0;
    internal int DamageBatches(IntBounds damage, ref PrimitiveBatch[] batches) =>
        HasBatchIndex ? _coalescer!.Clip(damage, ref batches) : -1;
    internal readonly List<(SceneMark Start, SceneMark End)> Kept = new();

    // A replay record has not changed since its last use. If it also starts at exactly
    // the same indices, its slice is still in both the paint and draw buffers.
    internal bool Keep(SceneMark target, SceneMark start, SceneMark end)
    {
        if (!_restored || target != Mark()) return false;
        Shadows.Keep(end.Shadows - start.Shadows);
        Quads.Keep(end.Quads - start.Quads);
        Underlines.Keep(end.Underlines - start.Underlines);
        MonochromeSprites.Keep(end.MonochromeSprites - start.MonochromeSprites);
        PolychromeSprites.Keep(end.PolychromeSprites - start.PolychromeSprites);
        Surfaces.Keep(end.Surfaces - start.Surfaces);
        Paths.Keep(end.Paths - start.Paths);
        PathVertices.Keep(end.PathVertices - start.PathVertices);
        InsetShadows.Keep(end.InsetShadows - start.InsetShadows);
        uint count = end.Order - start.Order;
        _nextOrder += count;
        _runBound = (int)Math.Min(int.MaxValue, (long)_runBound + count);
        _lastKind = NoKind;
        Kept.Add((target, Mark()));
        return true;
    }

    internal bool BeginAnimationRestored()
    {
        if (!_saved || !_finished) return false;
        BeginAnimation();
        return _restored;
    }

    internal void BeginAnimation()
    {
        if (!_saved || !_finished) Clear();
        else
        {
            _coalescer!.Swap(this);
            Shadows.Rewind(); Quads.Rewind(); Underlines.Rewind(); MonochromeSprites.Rewind();
            PolychromeSprites.Rewind(); Surfaces.Rewind(); Paths.Rewind(); PathVertices.Rewind(); InsetShadows.Rewind();
            _nextOrder = 0;
            _finished = _saved = false;
            _restored = true;
            _runBound = Coalesced = Patched = 0;
            _lastKind = NoKind;
            Kept.Clear();
        }
        _animation = true;
    }

    void ForgetAnimation()
    {
        if (_restored || _saved) _coalescer!.ReleaseSprites(_shape);
        _restored = _saved = _animation = false;
        Kept.Clear();
    }

    void SaveAnimation()
    {
        _shape = Mark();
        _viewport = ViewportSize;
        _threshold = CoalesceMinBatches;
        _saved = true;
        if (HasBatchIndex)
        {
            _glyphVersion = Interlocked.Increment(ref s_glyphVersion);
            _coalescer!.IndexBatches();
        }
    }

    bool FinishAnimation()
    {
        if (_saved) ForgetAnimation();  // appended after Finish
        if (!_restored) return false;
        _restored = false;
        MonochromeSprites.Trim();
        PolychromeSprites.Trim();
        if (_viewport.Width > 0 && _viewport.Height > 0 && Mark() == _shape && _viewport == ViewportSize && _threshold == CoalesceMinBatches &&
            _coalescer!.TryPatch(this, out int patched))
        {
            Patched = patched;
            if (_coalescer.GlyphsChanged) _glyphVersion = Interlocked.Increment(ref s_glyphVersion);
            _coalescer.Swap(this);
            _saved = true;
            return true;
        }
        _coalescer!.ReleaseSprites(_shape);
        return false;
    }
}

internal sealed partial class BatchCoalescer
{
    bool _retain;
    int _cols, _rows, _shift;
    long _upperWork;
    PrimitiveBatch[] _batches = [];
    int[] _first = [], _last = [];

    internal void IndexBatches()
    {
        Grow(ref _batches, LastBatches);
        Grow(ref _first, LastBatches);
        Grow(ref _last, LastBatches);
        int pos = 0;
        for (int i = 0; i < LastBatches; i++)
        {
            int f = _emit[pos], group = _group[f], start = pos;
            // After Emit, _byLayer is free. Reuse it as a reverse index into the batch list.
            do { _byLayer[_emit[pos++]] = i; } while (pos < _start[Kinds] && _group[_emit[pos]] == group);
            _batches[i] = new((PrimitiveKind)_kind[f], _dest[f], pos - start, group < Kinds ? default : _textures[group / Kinds - 1]);
        }
    }

    internal int CopyBatches(ref PrimitiveBatch[] batches)
    {
        Grow(ref batches, LastBatches);
        _batches.AsSpan(0, LastBatches).CopyTo(batches);
        return LastBatches;
    }

    // For a small scissor, bound each batch by its first and last intersecting instance.
    // All intervening instances stay in order and the hardware scissor still clips them.
    // The grid describes the baseline, so always include the one possible mover separately.
    internal int Clip(IntBounds area, ref PrimitiveBatch[] batches)
    {
        if (area.Width <= 0 || area.Height <= 0) return 0;
        var r = new PixelRect(area.X - 1, area.Y - 1, area.X + area.Width + 1, area.Y + area.Height + 1);
        int left = Math.Clamp(r.X0 >> _shift, 0, _cols - 1), right = Math.Clamp((r.X1 - 1) >> _shift, 0, _cols - 1);
        int top = Math.Clamp(r.Y0 >> _shift, 0, _rows - 1), bottom = Math.Clamp((r.Y1 - 1) >> _shift, 0, _rows - 1);
        if ((right - left + 1) * (bottom - top + 1) > 64) return -1;
        _first.AsSpan(0, LastBatches).Fill(int.MaxValue);
        _last.AsSpan(0, LastBatches).Fill(-1);
        if (_moving >= 0) Include(_moving);
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
                for (int e = _head[y * _cols + x]; e >= 0; e = _entries[e].Next)
                    if (r.Overlaps(_entries[e].Rect)) Include(_entries[e].Flat);

        Grow(ref batches, LastBatches);
        int count = 0;
        for (int i = 0; i < LastBatches; i++)
            if (_last[i] >= 0)
                batches[count++] = _batches[i] with { Start = _first[i], Count = _last[i] - _first[i] + 1 };
        return count;

        void Include(int f)
        {
            int b = _byLayer[f];
            _first[b] = Math.Min(_first[b], _dest[f]);
            _last[b] = Math.Max(_last[b], _dest[f]);
        }
    }

    internal void ReleaseSprites(SceneMark shape)
    {
        _monos.AsSpan(0, shape.MonochromeSprites).Clear();
        _polys.AsSpan(0, shape.PolychromeSprites).Clear();
    }

    internal void Swap(Scene scene)
    {
        scene.Shadows.SwapItems(ref _shadows, true);
        scene.Quads.SwapItems(ref _quads, true);
        scene.Underlines.SwapItems(ref _underlines, true);
        scene.MonochromeSprites.SwapItems(ref _monos, true);
        scene.PolychromeSprites.SwapItems(ref _polys, true);
        scene.Surfaces.SwapItems(ref _surfaces, true);
        scene.Paths.SwapItems(ref _paths, true);
        scene.InsetShadows.SwapItems(ref _insets, true);
    }

    // _seq, _dest, _order and the grid describe the last successful full search. Compare with
    // that fixed baseline, not the last move: two independent moves could create a new overlap.
    int _moving = -1;
    internal bool GlyphsChanged { get; private set; }
    internal bool TryPatch(Scene scene, out int patched)
    {
        GlyphsChanged = false;
        patched = _patched = 0;
        SceneMark start = default;
        foreach (var range in scene.Kept)
        {
            if (!PatchRange(scene, start, range.Start)) return false;
            start = range.End;
        }
        if (!PatchRange(scene, start, scene.Mark())) return false;
        patched = _patched;
        _patched = 0;
        return true;
    }

    int _patched;
    bool PatchRange(Scene s, SceneMark a, SceneMark b) =>
        Patch<Quad, QuadAccess>(s.Quads, _quads, PrimitiveKind.Quad, a.Quads, b.Quads) &&
        Patch<Shadow, ShadowAccess>(s.Shadows, _shadows, PrimitiveKind.Shadow, a.Shadows, b.Shadows) &&
        Patch<Underline, UnderlineAccess>(s.Underlines, _underlines, PrimitiveKind.Underline, a.Underlines, b.Underlines) &&
        Patch<MonochromeSprite, MonochromeAccess>(s.MonochromeSprites, _monos, PrimitiveKind.MonochromeSprite, a.MonochromeSprites, b.MonochromeSprites) &&
        Patch<PolychromeSprite, PolychromeAccess>(s.PolychromeSprites, _polys, PrimitiveKind.PolychromeSprite, a.PolychromeSprites, b.PolychromeSprites) &&
        Patch<SurfaceSprite, SurfaceAccess>(s.Surfaces, _surfaces, PrimitiveKind.Surface, a.Surfaces, b.Surfaces) &&
        Patch<PathPrimitive, PathAccess>(s.Paths, _paths, PrimitiveKind.Path, a.Paths, b.Paths) &&
        Patch<InsetShadow, InsetShadowAccess>(s.InsetShadows, _insets, PrimitiveKind.InsetShadow, a.InsetShadows, b.InsetShadows);

    bool Patch<T, TAccess>(PrimitiveList<T> paint, T[] draw, PrimitiveKind kind, int start, int end)
        where T : struct where TAccess : IPrimitiveAccess<T>
    {
        int offset = _start[(int)kind];
        for (int i = start; i < end; i++)
        {
            int f = offset + i;
            ref readonly var item = ref paint[i];
            uint order = TAccess.Order(item);
            if (order >= _start[Kinds] || _seq[order] != f) return false;
            ref var dest = ref draw[_dest[f]];
            if (TAccess.Texture(item) != TAccess.Texture(dest)) return false;
            var rect = TAccess.Footprint(item);
            if (rect != _rect[f] && !CanMove(f, rect)) return false;
            if (typeof(T) == typeof(MonochromeSprite) && !GlyphsChanged)
            {
                var previous = System.Runtime.CompilerServices.Unsafe.As<T, MonochromeSprite>(ref dest);
                var glyph = System.Runtime.CompilerServices.Unsafe.As<T, MonochromeSprite>(ref paint.ItemRef(i));
                GlyphsChanged = glyph.Bounds != previous.Bounds || glyph.ContentMask != previous.ContentMask ||
                    glyph.Color != previous.Color || glyph.Padding0 != previous.Padding0 || glyph.Tile != previous.Tile ||
                    !ReferenceEquals(glyph.Tile.Lease, previous.Tile.Lease);
            }
            dest = item;
            TAccess.SetOrder(ref dest, _order[f]);
            _patched++;
        }
        return true;
    }

    // Same overlap graph and groups => identical layer recurrence, chain cutoff, Emit and permutation.
    // The grid search also has a work cutoff: bound even a scan with no early exits by two visits
    // per entry plus every pair in each cell. Charge the new footprint without subtracting the old.
    bool CanMove(int f, PixelRect next)
    {
        if (_moving != -1 && _moving != f) return false;
        _moving = f;
        var old = _rect[f];
        long work = _upperWork;
        return CheckCells(old, f, old, next, ref work) && CheckCells(next, f, old, next, ref work)
            && work <= WorkPerPrimitive * _start[Kinds] + WorkBase;
    }

    bool CheckCells(PixelRect r, int f, PixelRect old, PixelRect next, ref long work)
    {
        if (r.IsEmpty) return true;
        int left = Math.Clamp(r.X0 >> _shift, 0, _cols - 1), right = Math.Clamp((r.X1 - 1) >> _shift, 0, _cols - 1);
        int top = Math.Clamp(r.Y0 >> _shift, 0, _rows - 1), bottom = Math.Clamp((r.Y1 - 1) >> _shift, 0, _rows - 1);
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                work += 2;
                for (int e = _head[y * _cols + x]; e >= 0; e = _entries[e].Next)
                {
                    work++;
                    ref readonly var entry = ref _entries[e];
                    if (entry.Flat != f && (!old.IsEmpty && old.Overlaps(entry.Rect)) != (!next.IsEmpty && next.Overlaps(entry.Rect)))
                        return false;
                }
            }
        return true;
    }
}
