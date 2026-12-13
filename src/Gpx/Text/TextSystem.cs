// Core text system over IPlatformTextSystem (GPUI: TextSystem / WindowTextSystem / LineLayoutCache / LineWrapper;
// gpui/src/text_system.rs, text_system/line_layout.rs, text_system/line_wrapper.rs). Behavior mirrored, code our own.
using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Gpx;

/// <summary>Font resolution, shaping cache (frame-to-frame reuse), line wrapping and truncation.</summary>
public sealed class TextSystem
{
    const int StandaloneShapeCacheCapacity = 512, StandaloneLineCapacity = 4096;
    readonly IPlatformTextSystem _platform;
    readonly ThreadAffinity _affinity;
    readonly Dictionary<Font, FontId> _fonts = new();
    readonly Dictionary<FontId, FontMetrics> _metrics = new();
    // Glyph raster recipes in a CLOCK cache (slot index per key); the contract is on Raster.
    const int RasterSweep = 8;
    readonly Dictionary<RenderGlyphParams, int> _rasters = new();
    RasterSlot[] _rasterSlots = [];
    int _rasterHand, _rasterLimit = 8192;
    long _rasterFrame;
    // Line frames of the previous epoch not yet finished in this one; line frames finished in this one; misses not cached in it.
    int _rasterRound, _rasterFinished, _rasterUncached;
    // The line frame whose draw ended the last round early (see Raster); the finish of that draw does not count (see FinishFrame).
    LineFrame? _rasterReleased;
    internal int RasterCacheLimit
    {
        get => _rasterLimit;
        set { _rasterLimit = value; ClearRasterCache(); }
    }
    readonly Dictionary<LineKey, LineEntry> _current = new(), _previous = new();
    readonly LineFrame _standaloneLines = new(StandaloneShapeCacheCapacity);
    LineFrame? _activeLines;
    LineFrame ActiveLines => _activeLines ?? _standaloneLines;

    /// <summary>Creates a text system over the platform shaper for use on the creating thread.</summary>
    [Experimental("GPXRENDER")]
    public TextSystem(IPlatformTextSystem platform) : this(platform, new ThreadAffinity(null)) { }

    internal TextSystem(IPlatformTextSystem platform, ThreadAffinity affinity) { _platform = platform; _affinity = affinity; }
    /// <summary>The platform text system used for shaping and rasterizing.</summary>
    [Experimental("GPXRENDER")]
    public IPlatformTextSystem Platform => _platform;

    /// <summary>False paints every line of a text element, also lines outside the content mask (the parity oracle of the tests).</summary>
    internal bool CullOffscreenLines = true;

    /// <summary>Number of LineLayout cache hits/misses since creation (tests, benchmarks).</summary>
    internal long CacheHits { get; private set; }
    /// <summary>Line layout cache misses since startup.</summary>
    internal long CacheMisses { get; private set; }

    /// <summary>Resolves a font description to a platform font id (cached).</summary>
    public FontId ResolveFont(Font font)
    {
        _affinity.Check("TextSystem.ResolveFont");
        if (_fonts.TryGetValue(font, out var id)) return id;
        id = _platform.ResolveFont(font);
        _fonts[font] = id;
        return id;
    }

    /// <summary>Metrics of a font (cached).</summary>
    public FontMetrics Metrics(FontId font)
    {
        _affinity.Check("TextSystem.Metrics");
        if (_metrics.TryGetValue(font, out var m)) return m;
        return _metrics[font] = _platform.GetFontMetrics(font);
    }

    /// <summary>Ascent in pixels at the given font size.</summary>
    public float Ascent(FontId font, float fontSize) => Metrics(font).AscentPx(fontSize);
    /// <summary>Descent in pixels at the given font size.</summary>
    public float Descent(FontId font, float fontSize) => Metrics(font).DescentPx(fontSize);

    internal readonly record struct GlyphRaster(IntBounds Bounds, Func<(IntSize Size, byte[] Pixels)?> Build);

    struct RasterSlot
    {
        internal RenderGlyphParams Key;
        internal GlyphRaster Raster;
        internal long Frame;
    }

    /// <summary>The raster recipe of a glyph: its bounds (a platform call on a miss) and a pixel builder the sprite atlas runs
    /// when it lacks the glyph. Recipes live in a cache of at most RasterCacheLimit slots, with this contract (pinned by
    /// regress/text and regress/glyph rounds in Gpx.Core.Tests):
    /// <list type="bullet">
    /// <item>Retention: a hit stamps its slot with the current raster epoch, and only a slot unused in this epoch and the last
    /// one is replaced. The epoch advances once per round of line frames (see FinishFrame), so a window that draws every round
    /// finds every glyph its last draw cached, however often other windows draw in between. The exception is a round ended
    /// early: a window that draws again while the round waits on others, and meets turned-away misses for an eighth of the
    /// cache, ends the round so that the glyphs of windows that stopped drawing age out.</item>
    /// <item>Admission: a miss in a full cache takes the first replaceable slot within RasterSweep steps of the hand. When all
    /// of them were used in this epoch or the last, the recipe is returned uncached and misses again on its next use. That keeps
    /// most of a working set larger than the cache instead of evicting each key just before it is used again, but it also
    /// happens while the working set fits, with stale slots elsewhere: each turned-away miss passed RasterSweep recently used
    /// slots in a row, so a draw turns away at most (recent slots the hand passes) / RasterSweep misses. A window that draws
    /// next to another window's 46 glyphs can miss 5 of its own glyphs again in its second frame.</item>
    /// </list></summary>
    internal GlyphRaster Raster(in RenderGlyphParams glyph)
    {
        if (_rasters.TryGetValue(glyph, out int index))
        {
            ref var slot = ref _rasterSlots[index];
            slot.Frame = _rasterFrame;
            return slot.Raster;
        }
        var raster = CreateRaster(glyph);
        if (FreeRasterSlot() is int free)
        {
            _rasterSlots[free] = new() { Key = glyph, Raster = raster, Frame = _rasterFrame };
            _rasters.Add(glyph, free);
        }
        // A line frame that draws again in this epoch while the round waits on other line frames, and meets a cache that has
        // turned away an eighth of its size this epoch, ends the round: glyphs of windows that stopped drawing then age out.
        // The new round waits on the line frames that finished in the old epoch, this one among them.
        else if (++_rasterUncached >= Math.Max(1, _rasterLimit / 8) && ActiveLines.RasterEpoch == _rasterFrame)
        {
            AdvanceRasterEpoch();
            _rasterReleased = ActiveLines;
        }
        return raster;
    }

    void AdvanceRasterEpoch()
    {
        _rasterFrame++;
        _rasterRound = _rasterFinished;
        _rasterFinished = 0;
        _rasterUncached = 0;
    }

    int? FreeRasterSlot()
    {
        int count = _rasters.Count;
        if (count < _rasterLimit)
        {
            if (count == _rasterSlots.Length)
                Array.Resize(ref _rasterSlots, (int)Math.Min(_rasterLimit, Math.Max(64L, 2L * count)));
            return count;
        }
        for (int step = 0; step < RasterSweep && count > 0; step++)
        {
            int index = _rasterHand;
            _rasterHand = index + 1 == count ? 0 : index + 1;
            if (_rasterFrame - _rasterSlots[index].Frame <= 1) continue;
            _rasters.Remove(_rasterSlots[index].Key);
            _rasterSlots[index] = default;
            return index;
        }
        return null;
    }

    internal void ClearRasterCache()
    {
        _rasters.Clear();
        _rasterSlots = [];
        _rasterHand = 0;
    }

    GlyphRaster CreateRaster(RenderGlyphParams glyph)
    {
        var bounds = _platform.GlyphRasterBounds(glyph);
        return new(bounds, () => _platform.RasterizeGlyph(glyph, bounds) is { } pixels ? (bounds.Size, pixels) : null);
    }

    internal readonly record struct LineKey(string Text, float FontSize, FontRun? First, FontRun[]? Rest)
    {
        public bool Equals(LineKey other) => Text == other.Text && FontSize.Equals(other.FontSize) &&
            First == other.First && Rest.AsSpan().SequenceEqual(other.Rest);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            // GetValueOrDefault: HashCode.Add<FontRun?> boxes the FontRun in Dynamic PGO code. null and default hash alike;
            // Equals tells them apart.
            hash.Add(Text); hash.Add(FontSize); hash.Add(First.GetValueOrDefault().GetHashCode());
            if (Rest is not null) foreach (var run in Rest) hash.Add(run);
            return hash.ToHashCode();
        }
    }
    readonly record struct LineEntry(LineLayout Layout, int Owners);

    internal readonly record struct ShapeKey(string Text, float FontSize, IReadOnlyList<TextRun> Runs, float? WrapWidth = null, int? MaxLines = null)
    {
        public bool Equals(ShapeKey other)
        {
            if (Text != other.Text || !FontSize.Equals(other.FontSize) || !Nullable.Equals(WrapWidth, other.WrapWidth) || MaxLines != other.MaxLines ||
                Runs.Count != other.Runs.Count) return false;
            for (int index = 0; index < Runs.Count; index++)
                if (Runs[index] != other.Runs[index]) return false;
            return true;
        }

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Text); hash.Add(FontSize); hash.Add(WrapWidth); hash.Add(MaxLines);
            for (int index = 0; index < Runs.Count; index++) hash.Add(Runs[index]);
            return hash.ToHashCode();
        }

        internal ShapeKey Snapshot() => this with { Runs = Runs.ToArray() };
    }

    internal sealed class ShapeCache<T>(int capacity)
    {
        Dictionary<ShapeKey, Entry> _current = [], _lastFull = [];
        Dictionary<ShapeKey, Entry>? _lastPaint;
        readonly record struct Entry(ShapeKey Key, T Value);

        internal bool TryGet(ShapeKey key, out T value)
        {
            if (!_current.TryGetValue(key, out var entry))
            {
                if ((_lastPaint is null || !_lastPaint.TryGetValue(key, out entry)) && !_lastFull.TryGetValue(key, out entry))
                {
                    value = default!;
                    return false;
                }
                Store(entry);
            }
            value = entry.Value;
            return true;
        }

        internal void Add(ShapeKey key, T value)
        {
            var stored = key.Snapshot();
            Store(new(stored, value));
        }

        void Store(Entry entry)
        {
            if (_current.Count >= capacity) _current.Clear();
            _current[entry.Key] = entry;
        }

        internal void FinishFrame(bool paintOnly)
        {
            if (paintOnly) (_current, _lastPaint) = (_lastPaint ?? [], _current);
            else
            {
                (_current, _lastFull) = (_lastFull, _current);
                _lastPaint?.Clear();
            }
            _current.Clear();
        }

        internal void DiscardCurrent() => _current.Clear();
        internal void Clear() { _current.Clear(); _lastFull.Clear(); _lastPaint?.Clear(); }
    }

    internal sealed class LineFrame(int shapeCacheCapacity = int.MaxValue)
    {
        internal HashSet<LineKey> Current = [], Previous = [];
        internal readonly ShapeCache<(ShapedLine Line, LineKey Key)> Shaped = new(shapeCacheCapacity);
        internal readonly ShapeCache<(IReadOnlyList<WrappedLine> Lines, (LineKey Key, LineLayout Layout)[] Dependencies)> Wrapped = new(shapeCacheCapacity);
        internal readonly HashSet<LineCapture> Replayed = [];
        internal bool Animation;
        internal readonly HashSet<LineCapture> Keep = [];
        internal readonly Dictionary<LineCapture, LineKey[]> Kept = [];
        internal LineCapture? Capture;
        internal bool Released;
        /// <summary>The glyph raster epoch in which this frame last finished (-1: never).</summary>
        internal long RasterEpoch = -1;
    }

    internal sealed class LineCapture
    {
        internal HashSet<LineKey>? Keys;
        internal List<LineCapture>? Children;

        internal void Attach(LineCapture? child)
        {
            if (child is { Keys: not null } or { Children: not null }) (Children ??= []).Add(child);
        }
    }

    internal LineFrame? SetLineFrame(LineFrame? frame)
    {
        var previous = _activeLines;
        _activeLines = frame;
        return previous;
    }

    // Open captures that ended empty, reused by the next BeginLineCapture. Most capture scopes (cached view prepaint and paint)
    // shape no lines, so this keeps them from allocating a capture per scope per frame.
    readonly Stack<LineCapture> _spareCaptures = new();
    const int MaxSpareCaptures = 16;

    internal LineCapture? BeginLineCapture()
    {
        var frame = ActiveLines;
        var outer = frame.Capture;
        frame.Capture = _spareCaptures.TryPop(out var spare) ? spare : new();
        return outer;
    }

    /// <summary>Closes the capture BeginLineCapture opened. Returns null when it recorded no lines and kept none: an empty
    /// capture retains nothing and is not attached to the outer one, so null stands for it.</summary>
    internal LineCapture? EndLineCapture(LineCapture? outer, LineCapture? kept = null)
    {
        var frame = ActiveLines;
        var mine = frame.Capture!;
        if (mine.Keys is null && kept?.Keys is { } keys)
            foreach (var key in keys)
                if (RetainLine(frame, key)) (mine.Keys ??= []).Add(key);
        frame.Capture = outer;
        if (mine is { Keys: null, Children: null })
        {
            if (_spareCaptures.Count < MaxSpareCaptures) _spareCaptures.Push(mine);
            return null;
        }
        outer?.Attach(mine);
        return mine;
    }

    internal void RetainLines(LineCapture? capture)
    {
        var frame = ActiveLines;
        if (capture is null || frame.Released) return;
        frame.Capture?.Attach(capture);
        if (frame.Animation && (!frame.Keep.Add(capture) || frame.Kept.ContainsKey(capture))) return;
        RetainCapture(capture, frame);
    }

    void RetainCapture(LineCapture capture, LineFrame frame)
    {
        if (!frame.Replayed.Add(capture)) return;
        if (capture.Keys is { } keys)
            foreach (var key in keys) RetainLine(frame, key);
        if (capture.Children is { } children)
            foreach (var child in children) RetainCapture(child, frame);
    }

    bool RetainLine(LineFrame frame, LineKey key)
    {
        if (frame.Released) return false;
        if (frame.Current.Contains(key)) return true;
        if (!_current.TryGetValue(key, out var entry) && !_previous.TryGetValue(key, out entry)) return false;
        OwnCurrent(frame, key, entry.Layout);
        return true;
    }

    static void AddOwner(Dictionary<LineKey, LineEntry> lines, LineKey key, LineLayout layout)
    {
        ref var entry = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(lines, key, out bool exists);
        entry = new(layout, exists ? entry.Owners + 1 : 1);
    }

    static void DropOwner(Dictionary<LineKey, LineEntry> lines, LineKey key)
    {
        var entry = lines[key];
        if (entry.Owners == 1) lines.Remove(key);
        else lines[key] = entry with { Owners = entry.Owners - 1 };
    }

    void OwnCurrent(LineFrame frame, LineKey key, LineLayout layout)
    {
        if (frame.Released || !frame.Current.Add(key)) return;
        AddOwner(_current, key, layout);
        // Standalone use has no frame boundary until a window draws: roll it like a frame once it holds a cache's worth of lines.
        if (ReferenceEquals(frame, _standaloneLines) && frame.Current.Count >= StandaloneLineCapacity) FinishLineFrame(frame, paintOnly: false);
    }

    /// <summary>Shapes text (no newlines) with the platform, cached by (text, font size, font runs). Entries used in a frame
    /// survive into the next frame (GPUI: LineLayoutCache current/previous frame).</summary>
    [Experimental("GPXRENDER")]
    public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs)
    {
        _affinity.Check("TextSystem.LayoutLine");
        return LayoutLine(text, fontSize, runs, out _);
    }

    LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs, out LineKey key)
    {
        key = new LineKey(text, fontSize, runs.IsEmpty ? null : runs[0], runs.Length > 1 ? runs[1..].ToArray() : null);
        var frame = ActiveLines;
        if (!frame.Released && frame.Capture is { } capture) (capture.Keys ??= []).Add(key);
        if (_current.TryGetValue(key, out var entry) || _previous.TryGetValue(key, out entry))
        {
            CacheHits++;
            OwnCurrent(frame, key, entry.Layout);
            return entry.Layout;
        }
        CacheMisses++;
        var layout = text.Length == 0 && runs.Length > 0
            ? LineLayout.Empty(fontSize, Ascent(runs[0].FontId, fontSize), Descent(runs[0].FontId, fontSize))
            : _platform.LayoutLine(text, fontSize, runs);
        OwnCurrent(frame, key, layout);
        return layout;
    }

    void UseShapedLine(LineFrame frame, LineKey key, LineLayout layout)
    {
        if (!RetainLine(frame, key))
        {
            if (frame.Released) return;
            OwnCurrent(frame, key, layout);
        }
        CacheHits++;
        if (frame.Capture is { } capture) (capture.Keys ??= []).Add(key);
    }

    /// <summary>Finishes a full frame and evicts unused cached layouts and shaped results.</summary>
    [Experimental("GPXRENDER")]
    public void FinishFrame()
    {
        _affinity.Check("TextSystem.FinishFrame");
        FinishFrame(paintOnly: false);
    }

    internal void FinishFrame(bool paintOnly)
    {
        var frame = ActiveLines;
        // The raster epoch is one round of line frames (windows, or standalone use): it advances once every line frame that
        // finished in the previous epoch has finished in this one, so a window's glyphs are at most one epoch old when it draws
        // again however often other windows draw in between. A single window or standalone use advances it once per frame. A
        // window that stops drawing holds the round open; Raster releases it when the cache turns misses away (see there).
        // Before any round (startup), a line frame that finishes a second time closes the first round.
        // The draw that ended a round early does not finish in the new round: it painted glyphs of the old epoch before it ended
        // the round, and closing the new round at its finish (when the round is that line frame alone) would age them out while
        // it still paints them. Its next finish counts.
        if (ReferenceEquals(frame, _rasterReleased))
            _rasterReleased = null;
        else if (frame.RasterEpoch == _rasterFrame)
        {
            if (_rasterRound == 0) AdvanceRasterEpoch();
        }
        else
        {
            bool inRound = _rasterRound > 0 && frame.RasterEpoch == _rasterFrame - 1;
            frame.RasterEpoch = _rasterFrame;
            _rasterFinished++;
            if (inRound && --_rasterRound == 0) AdvanceRasterEpoch();
        }
        FinishLineFrame(frame, paintOnly);
        if (!ReferenceEquals(frame, _standaloneLines)) FinishLineFrame(_standaloneLines, paintOnly: false);
    }

    internal int LinesProcessed { get; private set; }
    internal void ResetAnimationFrameCounters() => LinesProcessed = 0;

    // An immutable replay capture owns its lines in the previous-frame cache until the
    // first frame that doesn't use it. Transfer ownership only at commit: an aborted
    // paint must leave the last frame intact. Overlapping captures own independent shares.
    void FinishCaptures(LineFrame frame)
    {
        foreach (var capture in frame.Keep)
        {
            if (frame.Kept.ContainsKey(capture)) continue;
            var keys = new HashSet<LineKey>();
            Gather(capture, keys, []);
            LinesProcessed += keys.Count;
            // A capture brought back after eviction may be missing lines. Retry those
            // normally next time, rather than pinning an incomplete set.
            if (!keys.IsSubsetOf(frame.Current)) continue;
            foreach (var key in keys) AddOwner(_previous, key, _current[key].Layout);
            frame.Kept.Add(capture, keys.ToArray());
        }
        foreach (var (capture, keys) in frame.Kept)
        {
            if (frame.Keep.Contains(capture)) continue;
            LinesProcessed += keys.Length;
            foreach (var key in keys) DropOwner(_previous, key);
            frame.Kept.Remove(capture);
        }
        frame.Keep.Clear();

        static void Gather(LineCapture capture, HashSet<LineKey> keys, HashSet<LineCapture> visited)
        {
            if (!visited.Add(capture)) return;
            if (capture.Keys is { } local) keys.UnionWith(local);
            if (capture.Children is { } children)
                foreach (var child in children) Gather(child, keys, visited);
        }
    }

    void FinishLineFrame(LineFrame frame, bool paintOnly)
    {
        if (!ReferenceEquals(frame, _standaloneLines)) LinesProcessed = frame.Previous.Count + frame.Current.Count;
        if (frame.Keep.Count != 0 || frame.Kept.Count != 0) FinishCaptures(frame);
        foreach (var key in frame.Previous) DropOwner(_previous, key);
        foreach (var key in frame.Current)
        {
            AddOwner(_previous, key, _current[key].Layout);
            DropOwner(_current, key);
        }
        (frame.Previous, frame.Current) = (frame.Current, frame.Previous);
        frame.Current.Clear();
        frame.Replayed.Clear();
        frame.Shaped.FinishFrame(paintOnly);
        frame.Wrapped.FinishFrame(paintOnly);
    }

    internal void DiscardCurrentLines(LineFrame frame)
    {
        frame.Keep.Clear();
        frame.Animation = false;
        foreach (var key in frame.Current) DropOwner(_current, key);
        frame.Current.Clear();
        frame.Replayed.Clear();
        frame.Shaped.DiscardCurrent();
        frame.Wrapped.DiscardCurrent();
    }

    internal void ReleaseLineFrame(LineFrame frame)
    {
        frame.Released = true;
        // A closed window leaves the rounds: it no longer counts as finished in this epoch, and the round no longer waits on it.
        if (ReferenceEquals(_rasterReleased, frame)) _rasterReleased = null;
        if (frame.RasterEpoch == _rasterFrame) _rasterFinished--;
        else if (_rasterRound > 0 && frame.RasterEpoch == _rasterFrame - 1 && --_rasterRound == 0)
        {
            AdvanceRasterEpoch();
            // Closed inside another window's draw that already finished in the old epoch: that draw painted glyphs of the old
            // epoch, so its finish must not close the new round (as when its draw ends a round early, see Raster).
            if (_activeLines is { Released: false } active && !ReferenceEquals(active, frame) && active.RasterEpoch == _rasterFrame - 1)
                _rasterReleased = active;
        }
        frame.RasterEpoch = -1;
        ClearLines(frame);
    }

    internal void ClearStandaloneLines() => ClearLines(_standaloneLines);

    void ClearLines(LineFrame frame)
    {
        DiscardCurrentLines(frame);
        FinishCaptures(frame);
        foreach (var key in frame.Previous) DropOwner(_previous, key);
        frame.Previous.Clear();
        frame.Shaped.Clear();
        frame.Wrapped.Clear();
    }

    FontRun[] ToFontRuns(string text, IReadOnlyList<TextRun> runs)
    {
        var list = new List<FontRun>(runs.Count);
        int total = 0;
        foreach (var r in runs)
        {
            if (r.Length <= 0) continue;
            int len = Math.Min(r.Length, text.Length - total);
            if (len <= 0) break;
            var id = ResolveFont(r.Font);
            if (list.Count > 0 && list[^1].FontId == id) list[^1] = new FontRun(list[^1].Length + len, id);
            else list.Add(new FontRun(len, id));
            total += len;
        }
        if (total < text.Length)
        {
            var id = list.Count > 0 ? list[^1].FontId : ResolveFont(runs.Count > 0 ? runs[^1].Font : new Font(Font.SystemUi));
            if (list.Count > 0) list[^1] = new FontRun(list[^1].Length + text.Length - total, id);
            else list.Add(new FontRun(text.Length - total, id));
        }
        return list.ToArray();
    }

    /// <summary>Shapes a single line (newlines are not interpreted). Runs must cover the text (GPUI: shape_line).</summary>
    /// <remarks>The cache shares the line and its immutable glyph and decoration runs.</remarks>
    /// <param name="text">The text of the line.</param>
    /// <param name="fontSize">The font size in logical px.</param>
    /// <param name="runs">The font and decoration runs in order. Text past the runs uses the last run's style; run length past
    /// the text is ignored.</param>
    /// <returns>The shaped line.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public ShapedLine ShapeLine(string text, float fontSize, IReadOnlyList<TextRun> runs)
    {
        _affinity.Check("TextSystem.ShapeLine");
        return ShapeLine(text, fontSize, runs, out _);
    }

    ShapedLine ShapeLine(string text, float fontSize, IReadOnlyList<TextRun> runs, out LineKey lineKey)
    {
        var frame = ActiveLines;
        var key = new ShapeKey(text, fontSize, runs);
        if (frame.Shaped.TryGet(key, out var cached))
        {
            lineKey = cached.Key;
            UseShapedLine(frame, lineKey, cached.Line.Layout);
            return cached.Line;
        }
        var fontRuns = ToFontRuns(text, runs);
        var layout = LayoutLine(text, fontSize, fontRuns, out lineKey);
        var line = new ShapedLine(text, layout, ToDecorations(text.Length, runs));
        if (!frame.Released) frame.Shaped.Add(key, (line, lineKey));
        return line;
    }

    static ImmutableArray<DecorationRun> ToDecorations(int length, IReadOnlyList<TextRun> runs)
    {
        var list = new List<DecorationRun>(runs.Count);
        int total = 0;
        foreach (var r in runs)
        {
            int len = Math.Min(r.Length, length - total);
            if (len <= 0) continue;
            list.Add(new DecorationRun(len, r.Color, r.BackgroundColor, r.Underline, r.Strikethrough));
            total += len;
        }
        // Like ToFontRuns: text past the runs takes the style of the last run that covered text.
        if (total < length && list.Count > 0) list[^1] = list[^1] with { Length = list[^1].Length + length - total };
        else if (total < length && runs.Count > 0)
        {
            var r = runs[^1];
            list.Add(new DecorationRun(length - total, r.Color, r.BackgroundColor, r.Underline, r.Strikethrough));
        }
        return list.ToImmutableArray();
    }

    /// <summary>
    /// Shapes text that may contain newlines and wraps each paragraph at wrapWidth (null = no wrapping)
    /// (GPUI: shape_text). maxLines limits the total number of visual lines (extra lines are dropped).
    /// </summary>
    /// <remarks>The cache shares the read-only paragraph list. Call ToArray() for a writable copy.</remarks>
    public IReadOnlyList<WrappedLine> ShapeText(string text, float fontSize, IReadOnlyList<TextRun> runs, float? wrapWidth, int? maxLines = null)
    {
        _affinity.Check("TextSystem.ShapeText");
        var frame = ActiveLines;
        var key = new ShapeKey(text, fontSize, runs, wrapWidth, maxLines);
        if (frame.Wrapped.TryGet(key, out var cached))
        {
            foreach (var (lineKey, layout) in cached.Dependencies) UseShapedLine(frame, lineKey, layout);
            return cached.Lines;
        }
        var result = new List<WrappedLine>();
        var dependencies = new List<(LineKey Key, LineLayout Layout)>();
        int start = 0, runIx = 0, runOffset = 0;
        int linesLeft = maxLines ?? int.MaxValue;
        while (true)
        {
            int nl = text.IndexOf('\n', start);
            int end = nl < 0 ? text.Length : nl;
            var paragraph = text.Substring(start, end - start);
            // Slice runs for [start, end).
            var pruns = new List<TextRun>();
            int need = end - start;
            while (need > 0 && runIx < runs.Count)
            {
                var r = runs[runIx];
                int avail = r.Length - runOffset;
                int take = Math.Min(avail, need);
                if (take > 0) pruns.Add(r with { Length = take });
                need -= take; runOffset += take;
                if (runOffset >= r.Length) { runIx++; runOffset = 0; }
            }
            if (pruns.Count == 0 && runs.Count > 0) pruns.Add(runs[Math.Min(runIx, runs.Count - 1)] with { Length = paragraph.Length });
            var shaped = ShapeLine(paragraph, fontSize, pruns, out var lineKey);
            dependencies.Add((lineKey, shaped.Layout));
            var boundaries = wrapWidth is { } ww ? LineWrapper.WrapBoundaries(paragraph, shaped, ww, linesLeft) : [];
            var wl = new WrappedLine(shaped, boundaries);
            result.Add(wl);
            linesLeft -= wl.LineCount;
            if (nl < 0 || linesLeft <= 0) break;
            // Consume the newline from runs.
            start = nl + 1;
            if (runIx < runs.Count) { runOffset++; if (runOffset >= runs[runIx].Length) { runIx++; runOffset = 0; } }
        }
        // Box once on a miss so cache hits and TextLayout.Paragraphs share the same read-only object.
        IReadOnlyList<WrappedLine> lines = result.ToImmutableArray();
        if (!frame.Released) frame.Wrapped.Add(key, (lines, dependencies.ToArray()));
        return lines;
    }

    /// <summary>
    /// Truncates text so that its shaped width plus the ellipsis fits maxWidth (GPUI: LineWrapper::truncate_line).
    /// Truncation happens at grapheme-cluster boundaries. Returns the input when it already fits.
    /// </summary>
    public (string Text, IReadOnlyList<TextRun> Runs) TruncateLine(string text, float fontSize, IReadOnlyList<TextRun> runs, float maxWidth, string ellipsis, TruncateSide side = TruncateSide.End)
    {
        var (cut, cutRuns) = TruncateIfWider(text, fontSize, runs, maxWidth, ellipsis, side);
        return (cut, cutRuns ?? runs.ToList());
    }

    /// <summary>TruncateLine without copying runs that already fit: returns the input text and null runs when it fits.</summary>
    internal (string Text, List<TextRun>? Runs) TruncateIfWider(string text, float fontSize, IReadOnlyList<TextRun> runs, float maxWidth, string ellipsis, TruncateSide side)
    {
        var shaped = ShapeLine(text, fontSize, runs);
        if (shaped.Width <= maxWidth + 0.01f) return (text, null);
        if (side == TruncateSide.End) return TruncateEnd(text, fontSize, runs, maxWidth, ellipsis, shaped);
        int[] bounds = [.. StringInfo.ParseCombiningCharacters(text), text.Length];
        float total = shaped.XForIndex(text.Length);
        var ell = ShapeLine(ellipsis, fontSize, [(runs.Count > 0 ? runs[0] : default) with { Length = ellipsis.Length }]);
        float limit = maxWidth - ell.Width;
        int prefixEnd = 0;
        if (side == TruncateSide.Middle)
            foreach (var b in bounds) { if (shaped.XForIndex(b) > limit / 2 + 0.01f) break; prefixEnd = b; }
        float rest = limit - shaped.XForIndex(prefixEnd);
        int suffixStart = text.Length;
        for (int i = bounds.Length - 1; i >= 0; i--)
        {
            int b = bounds[i];
            if (b < prefixEnd) break;
            if (total - shaped.XForIndex(b) > rest + 0.01f) break;
            suffixStart = b;
        }
        var outRuns = SliceRuns(runs, 0, prefixEnd);
        var suffix = SliceRuns(runs, suffixStart, text.Length);
        // The ellipsis takes the style of the text it replaces next to (last kept prefix run, else the first suffix run).
        var styleFrom = outRuns.Count > 0 ? outRuns[^1] : suffix.Count > 0 ? suffix[0] : runs.Count > 0 ? runs[0] : default;
        var ellRun = styleFrom with { Length = ellipsis.Length };
        outRuns.Add(ellRun);
        outRuns.AddRange(suffix);
        return (text[..prefixEnd] + ellipsis + text[suffixStart..], outRuns);
    }

    static List<TextRun> SliceRuns(IReadOnlyList<TextRun> runs, int start, int end)
    {
        var res = new List<TextRun>();
        int pos = 0;
        foreach (var r in runs)
        {
            int s = Math.Max(pos, start), e = Math.Min(pos + r.Length, end);
            if (e > s) res.Add(r with { Length = e - s });
            pos += r.Length;
            if (pos >= end) break;
        }
        return res;
    }

    (string Text, List<TextRun> Runs) TruncateEnd(string text, float fontSize, IReadOnlyList<TextRun> runs, float maxWidth, string ellipsis, ShapedLine shaped)
    {
        var lastRun = runs.Count > 0 ? runs[^1] : default;
        var ell = ShapeLine(ellipsis, fontSize, [lastRun with { Length = ellipsis.Length }]);
        float limit = maxWidth - ell.Width;
        int cut = 0;
        while (cut < text.Length)
        {
            int boundary = cut + StringInfo.GetNextTextElementLength(text, cut);
            if (boundary == text.Length || shaped.XForIndex(boundary) > limit + 0.01f) break;
            cut = boundary;
        }
        if (shaped.XForIndex(text.Length) <= limit + 0.01f) cut = text.Length;
        var outRuns = new List<TextRun>();
        int remaining = cut;
        foreach (var r in runs)
        {
            if (remaining <= 0) break;
            int take = Math.Min(r.Length, remaining);
            outRuns.Add(r with { Length = take });
            remaining -= take;
        }
        var ellRun = (outRuns.Count > 0 ? outRuns[^1] : lastRun) with { Length = ellipsis.Length };
        outRuns.Add(ellRun);
        return (text[..cut] + ellipsis, outRuns);
    }
}

/// <summary>Color/decoration for a range of a shaped line.</summary>
public readonly record struct DecorationRun(int Length, Rgba Color, Rgba? BackgroundColor, UnderlineStyle? Underline, StrikethroughStyle? Strikethrough);

/// <summary>A flattened glyph of a shaped line.</summary>
public readonly record struct LineGlyph(FontId FontId, GlyphId GlyphId, float X, float Y, int Index, bool IsEmoji);

/// <summary>A single shaped line with decorations (GPUI: ShapedLine). Indices are UTF-16 offsets.</summary>
public sealed class ShapedLine
{
    /// <summary>Creates a shaped line from its text, layout and decoration runs.</summary>
    public ShapedLine(string text, LineLayout layout, DecorationRun[] decorations)
        : this(text, layout, decorations.ToImmutableArray()) { }

    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    internal ShapedLine(string text, LineLayout layout, ImmutableArray<DecorationRun> decorations)
    {
        Text = text; Layout = layout; Decorations = decorations;
        var glyphs = new List<(LineGlyph G, bool Rtl)>();
        foreach (var run in layout.Runs)
        {
            bool rtl = RunIsRtl(run, text);
            foreach (var g in run.Glyphs)
                glyphs.Add((new LineGlyph(run.FontId, g.Id, g.Position.X, g.Position.Y, g.Index, g.IsEmoji), rtl));
        }
        glyphs.Sort((a, b) => a.G.Index != b.G.Index ? a.G.Index.CompareTo(b.G.Index) : a.G.X.CompareTo(b.G.X));
        Glyphs = glyphs.Select(g => g.G).ToImmutableArray();

        // Visual extent of each glyph: from its x to the next glyph's x in visual (x) order; the last one ends at Width.
        int n = Glyphs.Length;
        _right = new float[n];
        var visual = new int[n];
        for (int i = 0; i < n; i++) visual[i] = i;
        Array.Sort(visual, (a, b) => Glyphs[a].X != Glyphs[b].X ? Glyphs[a].X.CompareTo(Glyphs[b].X) : Glyphs[a].Index.CompareTo(Glyphs[b].Index));
        for (int k = 0; k < n; k++) _right[visual[k]] = k + 1 < n ? Glyphs[visual[k + 1]].X : MathF.Max(Width, Glyphs[visual[k]].X);

        // Clusters in logical order: glyphs sharing an Index; logical range [Start, next cluster's Start).
        var clusters = new List<Cluster>();
        for (int i = 0; i < n;)
        {
            int j = i; float left = float.MaxValue, right = float.MinValue; bool rtl = false;
            for (; j < n && Glyphs[j].Index == Glyphs[i].Index; j++) { left = MathF.Min(left, Glyphs[j].X); right = MathF.Max(right, _right[j]); rtl |= glyphs[j].Rtl; }
            clusters.Add(new Cluster(Glyphs[i].Index, j < n ? Glyphs[j].Index : Math.Max(text.Length, Glyphs[i].Index + 1), left, right, rtl));
            i = j;
        }
        _clusters = clusters.ToArray();
    }

    readonly float[] _right;
    readonly Cluster[] _clusters;
    // Device-pixel extent of the glyph sprites of the last full paint of this line through _inkText at _inkScale (see InkExtent).
    // WrappedLine.PaintVisible skips visual lines, and PaintSegment glyphs, whose sprites cannot reach the content mask.
    TextSystem? _inkText;
    float _inkScale;
    InkExtent _ink;
    float _minContentWidth = float.NaN;
    // Rounding of the baseline to device pixels moves a sprite by under a pixel; a subpixel variant moves its edges by one.
    const float VerticalSlack = 2, HorizontalSlack = 4;

    /// <summary>
    /// Where glyph sprites reach, in device pixels: Top and Bottom relative to the device baseline, Left and Right relative to each
    /// glyph's device pen position (empty when Top > Bottom).
    /// </summary>
    internal struct InkExtent
    {
        internal float Top, Bottom, Left, Right;
        internal static InkExtent Empty => new()
            { Top = float.PositiveInfinity, Bottom = float.NegativeInfinity, Left = float.PositiveInfinity, Right = float.NegativeInfinity };
        internal readonly bool IsEmpty => !(Top <= Bottom);
        internal void Add(float top, float bottom, float left, float right)
        {
            Top = MathF.Min(Top, top);
            Bottom = MathF.Max(Bottom, bottom);
            Left = MathF.Min(Left, left);
            Right = MathF.Max(Right, right);
        }
    }

    /// <summary>The ink extent of the last full paint of this line through text at scale, if there was one.</summary>
    internal bool TryGetInk(TextSystem text, float scale, out InkExtent ink)
    {
        ink = _ink;
        return ReferenceEquals(_inkText, text) && _inkScale.Equals(scale);
    }

    /// <summary>Records the ink extent of a paint that painted every glyph of this line through text at scale.</summary>
    internal void SetInk(TextSystem text, float scale, in InkExtent ink)
    {
        _inkText = text;
        _inkScale = scale;
        _ink = ink;
    }

    /// <summary>LineWrapper.MinContentWidth of this line, computed once.</summary>
    internal float MinContentWidth()
    {
        float width = _minContentWidth;
        if (float.IsNaN(width)) _minContentWidth = width = LineWrapper.MinContentWidth(Text, this);
        return width;
    }
    internal long ClusterVisits { get; private set; }
    internal long PaintGlyphVisits { get; private set; }
    // A cluster's caret edges: its logical start is the left edge in LTR text and the right edge in RTL text.
    readonly record struct Cluster(int Start, int End, float Left, float Right, bool Rtl)
    {
        public float StartX => Rtl ? Right : Left;
        public float EndX => Rtl ? Left : Right;
    }

    // A run is right-to-left when its cluster indices decrease with x; a one-cluster run uses the strong direction of its character.
    static bool RunIsRtl(ShapedRun run, string text)
    {
        if (run.Glyphs.Length == 0) return false;
        ShapedGlyph first = run.Glyphs[0], last = run.Glyphs[0];
        foreach (var g in run.Glyphs)
        {
            if (g.Position.X < first.Position.X) first = g;
            if (g.Position.X >= last.Position.X) last = g;
        }
        if (first.Index != last.Index) return first.Index > last.Index;
        int i = first.Index;
        if ((uint)i >= (uint)text.Length) return false;
        int cp = LineBreaker.CodePointAt(text, i);
        return cp is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EFFF;
    }
    /// <summary>The text of the line.</summary>
    public string Text { get; }
    /// <summary>The shaped glyph layout.</summary>
    public LineLayout Layout { get; }
    /// <summary>Color and decoration runs covering the text.</summary>
    public ImmutableArray<DecorationRun> Decorations { get; }
    /// <summary>Glyphs in logical (UTF-16 index) order.</summary>
    public ImmutableArray<LineGlyph> Glyphs { get; }
    /// <summary>Width in pixels.</summary>
    public float Width => Layout.Width;
    /// <summary>Length of the text in UTF-16 code units.</summary>
    public int Length => Text.Length;
    /// <summary>Ascent in pixels.</summary>
    public float Ascent => Layout.Ascent;
    /// <summary>Descent in pixels.</summary>
    public float Descent => Layout.Descent;

    /// <summary>
    /// X offset of the caret before UTF-16 index (GPUI: x_for_index). Direction-aware: the caret sits at the left edge of a left-to-right
    /// cluster and at the right edge of a right-to-left one (runs whose glyph indices decrease with x). An index inside a cluster maps
    /// to the next cluster; indices past the last cluster give the trailing edge of the logically last cluster (Width for LTR text).
    /// </summary>
    /// <param name="index">The UTF-16 offset into the line's text.</param>
    /// <returns>The caret x in logical px from the start of the line.</returns>
    public float XForIndex(int index) => CaretAtCluster(ClusterAt(index));

    float CaretAtCluster(int cluster) => cluster < _clusters.Length ? _clusters[cluster].StartX :
        _clusters.Length == 0 ? Width : _clusters[^1].EndX;

    /// <summary>
    /// The summed widths of the clusters that start before index: how wide text[..index] is on a line of its own. Line breaking
    /// measures this, not the caret x, which decreases with the index in right-to-left text. Walks on from the previous call's
    /// cluster and advance, so a caller passing increasing indices visits each cluster once.
    /// </summary>
    internal float LogicalAdvance(int index, ref int cluster, ref float advance)
    {
        int previous = cluster;
        for (; cluster < _clusters.Length && _clusters[cluster].Start < index; cluster++) advance += _clusters[cluster].Right - _clusters[cluster].Left;
        ClusterVisits += cluster - previous + 1;
        return advance;
    }

    /// <summary>Index of the first cluster (logical order) that starts at or after the UTF-16 index.</summary>
    internal int ClusterAt(int index)
    {
        int low = 0, high = _clusters.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (_clusters[mid].Start < index) low = mid + 1; else high = mid;
        }
        return low;
    }

    /// <summary>
    /// Where the visual line text[start..end) sits when it is drawn on its own (see <see cref="LinePlacement"/>). trimmedEnd excludes
    /// the line's trailing whitespace, which hangs past the line's edge: in right-to-left text it lies left of the words, so the
    /// line starts at its first word. A line whose clusters are not side by side in the paragraph (it mixes directions and the
    /// paragraph's other lines sit between them) is packed: its clusters keep their paragraph order, because UAX #9 reorders a
    /// line's levels the same way as the whole paragraph's (apart from rule L1 for trailing whitespace).
    /// </summary>
    internal LinePlacement Place(int start, int end, int trimmedEnd)
    {
        int first = ClusterAt(start), last = ClusterAt(end), content = ClusterAt(trimmedEnd);
        bool blank = content == first;
        if (blank) content = last;
        if (first == last) return new LinePlacement(0, 0, 0, null, null);
        float left = float.PositiveInfinity, right = float.NegativeInfinity, sum = 0, all = 0;
        for (int k = first; k < last; k++)
        {
            var c = _clusters[k];
            all = MathF.Max(all, c.Right);
            if (k >= content) continue;
            left = MathF.Min(left, c.Left); right = MathF.Max(right, c.Right); sum += c.Right - c.Left;
        }
        if (right - left <= sum + 0.01f) return new LinePlacement(left, all - left, blank ? 0 : right - left, null, null);
        // Packed: content clusters in visual order, each moved left by the clusters of other lines that lie before it.
        int n = content - first;
        var lefts = new float[n];
        var widths = new float[n];
        for (int k = 0; k < n; k++) { var c = _clusters[first + k]; lefts[k] = c.Left; widths[k] = c.Right - c.Left; }
        Array.Sort(lefts, widths);
        var shifts = new float[n];
        float packed = 0;
        for (int k = 0; k < n; k++) { shifts[k] = lefts[k] - packed; packed += widths[k]; }
        float trailing = 0;
        for (int k = content; k < last; k++) trailing += _clusters[k].Right - _clusters[k].Left;
        return new LinePlacement(lefts[0], packed + trailing, packed, lefts, shifts);
    }

    int FirstGlyph(int index)
    {
        int low = 0, high = Glyphs.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (Glyphs[mid].Index < index) low = mid + 1; else high = mid;
        }
        return low;
    }

    /// <summary>UTF-16 index of the glyph cluster under x (visual position), or null when x is outside the line (GPUI: index_for_x).</summary>
    public int? IndexForX(float x)
    {
        if (x < 0 || x >= Width) return null;
        for (int i = 0; i < Glyphs.Length; i++)
            if (x >= Glyphs[i].X && x < _right[i]) return Glyphs[i].Index;
        return null;
    }

    /// <summary>
    /// The caret index closest to x, including the end of the line (GPUI: closest_index_for_x). Candidates are every cluster's start and
    /// end caret (direction-aware, see <see cref="XForIndex"/>), so x in the right half of a right-to-left glyph picks its start index.
    /// </summary>
    /// <param name="x">The x position in logical px from the start of the line.</param>
    /// <returns>A UTF-16 caret offset from 0 to <see cref="Length"/>.</returns>
    public int ClosestIndexForX(float x)
    {
        int best = Length; float bestD = MathF.Abs(XForIndex(Length) - x);
        foreach (var c in _clusters)
        {
            float d = MathF.Abs(c.StartX - x);
            if (d < bestD) { bestD = d; best = c.Start; }
            if (c.End < Length) { d = MathF.Abs(c.EndX - x); if (d < bestD) { bestD = d; best = c.End; } }
        }
        return best;
    }

    /// <summary>Paints the line with its top-left at origin; the baseline is vertically centered in lineHeight.</summary>
    /// <param name="origin">The top-left corner, in window coordinates (logical px).</param>
    /// <param name="lineHeight">The line box height in logical px.</param>
    /// <param name="window">The window being painted.</param>
    /// <param name="cx">The app.</param>
    /// <exception cref="InvalidOperationException">Called outside the window's paint phase or off the UI thread, when the line has
    /// glyphs or decorations to paint.</exception>
    public void Paint(Point origin, float lineHeight, Window window, App cx)
    {
        var text = window.TextSystem;
        float scale = window.ScaleFactor;
        bool known = TryGetInk(text, scale, out _);
        long visits = PaintGlyphVisits;
        var ink = InkExtent.Empty;
        PaintSegment(origin, lineHeight, 0, Length, default, window, ref ink);
        if (!known && PaintGlyphVisits - visits == Glyphs.Length) SetInk(text, scale, ink);
    }

    /// <summary>
    /// Paints the glyphs with indices in [start, end) placed by place (paragraph x to line x). Once a full paint recorded the line's ink extent
    /// (SetInk), glyphs whose sprites cannot reach the content mask horizontally are skipped; otherwise the extent of each
    /// glyph sprite is added to ink.
    /// </summary>
    internal void PaintSegment(Point origin, float lineHeight, int start, int end, in LinePlacement place, Window window, ref InkExtent ink)
    {
        float padTop = (lineHeight - Layout.Ascent - Layout.Descent) / 2;
        float baseline = origin.Y + padTop + Layout.Ascent;
        float fontSize = Layout.FontSize;
        // Backgrounds, underlines and strikethroughs per decoration run (clipped to the segment).
        int ds = 0;
        foreach (var d in Decorations)
        {
            int rs = Math.Max(ds, start), re = Math.Min(ds + d.Length, end);
            ds += d.Length;
            if (rs >= re) continue;
            // Caret edges: a right-to-left range starts at its right edge, so the two ends are sorted.
            float xs = XForIndex(rs), xe = re == end && end == Length && (_clusters.Length == 0 || !_clusters[^1].Rtl) ? Width : XForIndex(re);
            float x0 = origin.X + place.ToLine(MathF.Min(xs, xe)), x1 = origin.X + place.ToLine(MathF.Max(xs, xe));
            if (d.BackgroundColor is { } bg && !bg.IsTransparent)
                window.PaintQuad(new PaintQuad(new Bounds(x0, origin.Y, x1 - x0, lineHeight), Corners.Zero, bg, Edges.Zero, Rgba.Transparent));
            if (d.Underline is { } u)
                window.PaintUnderline(new Point(x0, baseline + Layout.Descent * 0.618f), x1 - x0, u, d.Color);
            if (d.Strikethrough is { } st)
                window.PaintStrikethrough(new Point(x0, baseline - Layout.Ascent * 0.35f), x1 - x0, st, d.Color);
        }
        int first = start == 0 ? 0 : FirstGlyph(start), last = end == Length ? Glyphs.Length : FirstGlyph(end);
        PaintGlyphVisits += last - first;
        if (first >= last) return;
        var run = window.BeginGlyphRun();
        float scale = run.Scale, deviceBaseline = baseline * scale;
        // A glyph whose pen position puts its sprite left or right of the mask skips the raster and atlas lookups (a long line
        // in a narrow box, such as a text input).
        bool cull = TryGetInk(run.Text, scale, out var known) && !known.IsEmpty && run.Text.CullOffscreenLines;
        float before = run.Mask.Left - known.Right - HorizontalSlack, after = run.Mask.Right - known.Left + HorizontalSlack;
        // The color of each glyph's decoration run: glyphs are in logical order, so the runs are walked once.
        var decorations = Decorations;
        int decoration = 0, decorationEnd = decorations.Length > 0 ? decorations[0].Length : 0;
        var fallback = decorations.Length > 0 ? decorations[^1].Color : Rgba.Black;
        foreach (var g in Glyphs.AsSpan(first, last - first))
        {
            var p = new Point(origin.X + place.ToLine(g.X), baseline + g.Y);
            float pen = p.X * scale;
            if (cull && (pen <= before || pen >= after)) continue;
            Bounds raster;
            if (g.IsEmoji) window.PaintEmoji(run, p, g.FontId, g.GlyphId, fontSize, out raster);
            else
            {
                while (decoration < decorations.Length && g.Index >= decorationEnd)
                    if (++decoration < decorations.Length) decorationEnd += decorations[decoration].Length;
                var color = decoration < decorations.Length ? decorations[decoration].Color : fallback;
                window.PaintGlyph(run, p, g.FontId, g.GlyphId, fontSize, color, out raster);
            }
            if (!raster.IsEmpty) ink.Add(raster.Top - deviceBaseline, raster.Bottom - deviceBaseline, raster.Left - pen, raster.Right - pen);
        }
    }

    /// <summary>
    /// The vertical device extent, relative to the device baseline, that a paint of any part of this line at lineHeight can insert
    /// primitives in: glyph sprites as recorded by the last full paint through text at scale (false when there is none), and
    /// every decoration's background, underline and strikethrough.
    /// </summary>
    internal bool TryGetLineExtent(TextSystem text, float scale, float lineHeight, out float top, out float bottom)
    {
        top = float.PositiveInfinity;
        bottom = float.NegativeInfinity;
        if (!TryGetInk(text, scale, out var ink)) return false;
        if (!ink.IsEmpty) Add(ink.Top, ink.Bottom, ref top, ref bottom);
        float above = (lineHeight - Layout.Ascent - Layout.Descent) / 2 + Layout.Ascent;
        foreach (var d in Decorations)
        {
            if (d.BackgroundColor is { } bg && !bg.IsTransparent) Add(-above * scale, (lineHeight - above) * scale, ref top, ref bottom);
            if (d.Underline is { } u)
            {
                float y = Layout.Descent * 0.618f * scale;
                Add(y, y + (u.Wavy ? u.Thickness * 3 : u.Thickness) * scale, ref top, ref bottom);
            }
            if (d.Strikethrough is { } st)
            {
                float y = -Layout.Ascent * 0.35f * scale;
                Add(y, y + st.Thickness * scale, ref top, ref bottom);
            }
        }
        return true;

        static void Add(float a, float b, ref float top, ref float bottom)
        {
            top = MathF.Min(top, MathF.Min(a, b) - VerticalSlack);
            bottom = MathF.Max(bottom, MathF.Max(a, b) + VerticalSlack);
        }
    }
}

/// <summary>
/// Where a visual line is drawn: paragraph x to line x (<see cref="ShapedLine.Place"/>). Left is the paragraph x of the line's
/// left edge, Width its width with trailing whitespace, ContentWidth without. A line whose clusters are not side by side in the
/// paragraph also carries each cluster's paragraph left (visual order) and how far it moves; default is the identity.
/// </summary>
internal readonly struct LinePlacement(float left, float width, float contentWidth, float[]? lefts, float[]? shifts)
{
    public float Left => left;
    public float Width => width;
    public float ContentWidth => contentWidth;

    public float ToLine(float x) => lefts is null ? x - left : x - shifts![Last(lefts, null, x)];

    public float ToParagraph(float lineX) => lefts is null ? lineX + left : lineX + shifts![Last(lefts, shifts, lineX)];

    // The last cluster whose (packed, when shifts is given) left is at or before x, or 0.
    static int Last(float[] lefts, float[]? shifts, float x)
    {
        int low = 0, high = lefts.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (lefts[mid] - (shifts?[mid] ?? 0) <= x + 0.001f) low = mid + 1; else high = mid;
        }
        return Math.Max(0, low - 1);
    }
}

/// <summary>A paragraph line split into visual lines at wrap boundaries (GPUI: WrappedLine).</summary>
public sealed class WrappedLine
{
    LinePlacement[]? _placements; // per visual line, computed on first use

    /// <summary>Creates a wrapped line from an unwrapped shaped line and the indices where it wraps.</summary>
    public WrappedLine(ShapedLine unwrapped, int[] boundaries)
        : this(unwrapped, boundaries.ToImmutableArray()) { }

    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    internal WrappedLine(ShapedLine unwrapped, ImmutableArray<int> boundaries)
    {
        Unwrapped = unwrapped;
        WrapBoundaries = boundaries;
    }
    /// <summary>The line before wrapping.</summary>
    public ShapedLine Unwrapped { get; }
    /// <summary>The text of the line.</summary>
    public string Text => Unwrapped.Text;
    /// <summary>Length of the text in UTF-16 code units.</summary>
    public int Length => Unwrapped.Length;
    /// <summary>Text indices where a new visual line starts.</summary>
    public IReadOnlyList<int> WrapBoundaries { get; }
    /// <summary>Number of visual lines.</summary>
    public int LineCount => WrapBoundaries.Count + 1;

    (int Start, int End) Range(int i) => (i == 0 ? 0 : WrapBoundaries[i - 1], i < WrapBoundaries.Count ? WrapBoundaries[i] : Length);

    ref readonly LinePlacement Placement(int i)
    {
        var placements = _placements ??= new LinePlacement[LineCount];
        ref var p = ref placements[i];
        if (p.Width == 0 && p.Left == 0)
        {
            var (s, e) = Range(i);
            int te = e;
            while (te > s && char.IsWhiteSpace(Text[te - 1])) te--;
            p = Unwrapped.Place(s, e, te);
        }
        return ref p;
    }

    /// <summary>
    /// [start, end) UTF-16 range and x-range of visual line i in the unwrapped line's coordinates: StartX is where the line's left
    /// edge is, EndX - StartX its width with trailing whitespace. In right-to-left text the line's trailing whitespace lies left
    /// of StartX.
    /// </summary>
    public (int Start, int End, float StartX, float EndX) Segment(int i)
    {
        var (s, e) = Range(i);
        ref readonly var p = ref Placement(i);
        return (s, e, p.Left, p.Left + p.Width);
    }

    /// <summary>Visual width of segment i without trailing whitespace.</summary>
    public float SegmentWidth(int i) => Placement(i).ContentWidth;

    /// <summary>Widest visual line (trailing whitespace excluded).</summary>
    public float Width
    {
        get { float w = 0; for (int i = 0; i < LineCount; i++) w = MathF.Max(w, SegmentWidth(i)); return w; }
    }

    /// <summary>Size of all visual lines at the given line height.</summary>
    public Size Size(float lineHeight) => new(Width, LineCount * lineHeight);

    /// <summary>Caret position (top-left of the caret's line) for a UTF-16 index (GPUI: position_for_index).</summary>
    public Point? PositionForIndex(int index, float lineHeight)
    {
        if (index < 0 || index > Length) return null;
        for (int i = 0; i < LineCount; i++)
        {
            var (s, e) = Range(i);
            bool last = i == LineCount - 1;
            if (index >= s && (index < e || last && index <= e))
                return new Point(Placement(i).ToLine(Unwrapped.XForIndex(index)), i * lineHeight);
        }
        return null;
    }

    /// <summary>UTF-16 index of the glyph at a position (relative to the paragraph origin), or null (GPUI: index_for_position).</summary>
    public int? IndexForPosition(Point p, float lineHeight)
    {
        int line = (int)MathF.Floor(p.Y / lineHeight);
        if (line < 0 || line >= LineCount) return null;
        var (s, e) = Range(line);
        ref readonly var place = ref Placement(line);
        if (p.X < 0 || p.X >= place.Width) return null;
        var idx = Unwrapped.IndexForX(place.ToParagraph(p.X));
        return idx is { } v && v >= s && v < e ? v : null;
    }

    /// <summary>Closest caret index to a position, clamped to the paragraph (GPUI: closest_index_for_position).</summary>
    public int ClosestIndexForPosition(Point p, float lineHeight)
    {
        int line = Math.Clamp((int)MathF.Floor(p.Y / lineHeight), 0, LineCount - 1);
        var (s, e) = Range(line);
        ref readonly var place = ref Placement(line);
        int best = s; float bestD = float.MaxValue;
        foreach (var g in Unwrapped.Glyphs)
        {
            if (g.Index < s || g.Index >= e) continue;
            float d = MathF.Abs(place.ToLine(g.X) - p.X);
            if (d < bestD) { bestD = d; best = g.Index; }
        }
        if (MathF.Abs(place.Width - p.X) < bestD)
        {
            // End of a wrapped visual line maps to the position before the trailing boundary: the last cluster start on the line.
            best = line < LineCount - 1 && e > s ? e - 1 : e;
        }
        // A caret index is a cluster boundary; s is one (wrap boundaries are), so walking clusters from it finds them.
        int at = s;
        for (int next; at < best && (next = at + StringInfo.GetNextTextElementLength(Text, at)) <= best;) at = next;
        return at;
    }

    /// <summary>Paints all visual lines. alignWidth is the box width used for center/right alignment.</summary>
    public void Paint(Point origin, float lineHeight, TextAlign align, float? alignWidth, Window window, App cx) =>
        PaintAll(origin, lineHeight, align, alignWidth, window);

    // Paints every visual line and, when the line had no ink extent and every glyph was painted, records it.
    void PaintAll(Point origin, float lineHeight, TextAlign align, float? alignWidth, Window window)
    {
        var line = Unwrapped;
        var text = window.TextSystem;
        float scale = window.ScaleFactor;
        bool known = line.TryGetInk(text, scale, out _);
        long visits = line.PaintGlyphVisits;
        var ink = ShapedLine.InkExtent.Empty;
        for (int i = 0; i < LineCount; i++) PaintLine(i, origin, lineHeight, align, alignWidth, window, ref ink);
        if (!known && line.PaintGlyphVisits - visits == line.Glyphs.Length) line.SetInk(text, scale, ink);
    }

    void PaintLine(int i, Point origin, float lineHeight, TextAlign align, float? alignWidth, Window window, ref ShapedLine.InkExtent ink)
    {
        var (s, e) = Range(i);
        ref readonly var place = ref Placement(i);
        float dx = 0;
        if (align != TextAlign.Left && alignWidth is { } aw)
            dx = align == TextAlign.Center ? (aw - place.ContentWidth) / 2 : aw - place.ContentWidth;
        Unwrapped.PaintSegment(new Point(origin.X + dx, origin.Y + i * lineHeight), lineHeight, s, e, place, window, ref ink);
    }

    /// <summary>
    /// Paints like <see cref="Paint"/>, but skips the visual lines whose primitives all lie above or below deviceMask (the content
    /// mask in device pixels), which the scene would drop: the scene is the same as after Paint. The first paint of a line through a
    /// text system and scale paints every visual line and records the extent of its glyph sprites; later paints use that extent.
    /// </summary>
    internal void PaintVisible(Point origin, float lineHeight, TextAlign align, float? alignWidth, Window window, in Bounds deviceMask)
    {
        var line = Unwrapped;
        float scale = window.ScaleFactor;
        var text = window.TextSystem;
        if (!text.CullOffscreenLines || !line.TryGetLineExtent(text, scale, lineHeight, out float top, out float bottom))
        {
            PaintAll(origin, lineHeight, align, alignWidth, window);
            return;
        }
        float above = (lineHeight - line.Ascent - line.Descent) / 2 + line.Ascent;
        var unused = ShapedLine.InkExtent.Empty;
        for (int i = 0; i < LineCount; i++)
        {
            // Scene.Visible keeps a primitive only when Top < mask.Bottom and mask.Top < Bottom.
            float baseline = (origin.Y + i * lineHeight + above) * scale;
            if (baseline + bottom <= deviceMask.Top || baseline + top >= deviceMask.Bottom) continue;
            PaintLine(i, origin, lineHeight, align, alignWidth, window, ref unused);
        }
    }
}

/// <summary>
/// Line breaking (GPUI: LineWrapper): break opportunities by UAX #14 (LineBreaker), taken at grapheme-cluster starts; white
/// space at the end of a line hangs. A word longer than the line breaks at grapheme-cluster boundaries, never inside a cluster.
/// </summary>
internal static class LineWrapper
{
    /// <summary>True when the character at index hangs at the end of a line: white space that is not a no-break space (GL:
    /// U+00A0, U+2007, U+202F). Hanging space neither overflows the line nor counts toward the min-content width.</summary>
    public static bool Hangs(string text, int index) =>
        char.IsWhiteSpace(text[index]) && LineBreaker.ClassOf(text[index]) != LineBreakClass.GL;

    /// <summary>Width of the widest unbreakable segment (min-content width; trailing whitespace excluded).</summary>
    public static float MinContentWidth(string text, ShapedLine shaped)
    {
        if (text.Length == 0) return 0;
        var breaks = ArrayPool<byte>.Shared.Rent(text.Length);
        try
        {
            LineBreaker.Opportunities(text, breaks);
            // Walks grapheme clusters like StringInfo.ParseCombiningCharacters, without allocating the offsets.
            // Widths are measured in logical order (summed cluster widths): caret x runs backwards in right-to-left text.
            int cluster = 0;
            float best = 0, segStartX = 0, lastNonSpaceRight = 0, right = 0, advance = 0;
            for (int idx = 0, next; idx < text.Length; idx = next)
            {
                next = idx + StringInfo.GetNextTextElementLength(text.AsSpan(idx));
                if (breaks[idx] != LineBreaker.None)
                {
                    best = MathF.Max(best, lastNonSpaceRight - segStartX);
                    segStartX = right;
                    lastNonSpaceRight = segStartX;
                }
                right = shaped.LogicalAdvance(next, ref cluster, ref advance);
                if (!Hangs(text, idx)) lastNonSpaceRight = right;
            }
            return MathF.Max(best, lastNonSpaceRight - segStartX);
        }
        finally { ArrayPool<byte>.Shared.Return(breaks); }
    }

    /// <summary>Computes wrap boundaries (start index of each visual line after the first) for a shaped line.</summary>
    public static ImmutableArray<int> WrapBoundaries(string text, ShapedLine shaped, float wrapWidth, int maxLines = int.MaxValue)
    {
        if (maxLines <= 1 || text.Length == 0 || shaped.Width <= wrapWidth) return [];
        var starts = StringInfo.ParseCombiningCharacters(text);
        // Where each grapheme starts in logical order (summed cluster widths, see ShapedLine.LogicalAdvance).
        var positions = new float[starts.Length + 1];
        int cluster = 0;
        float advance = 0;
        for (int i = 0; i < starts.Length; i++) positions[i] = shaped.LogicalAdvance(starts[i], ref cluster, ref advance);
        positions[^1] = shaped.LogicalAdvance(text.Length, ref cluster, ref advance);
        var breaks = ArrayPool<byte>.Shared.Rent(text.Length);
        try
        {
            LineBreaker.Opportunities(text, breaks);
            var result = new List<int>();
            float lineStartX = 0;
            int lineStartCluster = 0;
            int lastCandidate = -1; // cluster index where a new line may start
            for (int ci = 0; ci < starts.Length; ci++)
            {
                int idx = starts[ci];
                if (ci > lineStartCluster && breaks[idx] != LineBreaker.None) lastCandidate = ci;
                float right = positions[ci + 1];
                if (!Hangs(text, idx) && right - lineStartX > wrapWidth + 0.01f && ci > lineStartCluster)
                {
                    int breakAt = lastCandidate > lineStartCluster ? lastCandidate : ci;
                    result.Add(starts[breakAt]);
                    if (result.Count == maxLines - 1) break;
                    lineStartCluster = breakAt;
                    lineStartX = positions[breakAt];
                    lastCandidate = -1;
                    ci = breakAt; // re-scan from the new line start
                    continue;
                }
            }
            return result.ToImmutableArray();
        }
        finally { ArrayPool<byte>.Shared.Return(breaks); }
    }
}
