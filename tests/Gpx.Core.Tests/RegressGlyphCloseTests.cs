using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Pins the close half of 036392c (TextSystem.ReleaseLineFrame takes a closed window out of the glyph raster round), which the
// regress/text and regress/glyph rasters properties do not reach: in them a window closes once and the window left draws its
// live set unchanged, so a round held open by the closed window ends early at no cost to that live set. The second property pins
// the raster cache contract (TextSystem.Raster) for short-lived windows beside a steady one.
static class RegressGlyphCloseTests
{
    public static void Register(TestRegistry t) => t.Group("regress/glyph rounds", t =>
    {
        // 036392c (ReleaseLineFrame half). Windows open one after another, each drawing its own glyphs for a few frames before it
        // closes. A closed window must not hold the round open: when it did, the next windows' glyphs met a cache full of
        // current-epoch glyphs and missed again in their later frames (the example "short-lived windows keep their glyphs while
        // they draw" counts 16,384 such misses). Every tenth case is that example (8,192 slots, 20 windows of 2,000 glyphs for
        // 5 frames).
        t.Test("windows that open, draw and close one after another miss their own glyphs only in their first frame", () =>
            Prop.ForAll(g =>
            {
                if (g.Chance(0.1)) return (Limit: 8192, Windows: 20, Own: 2000, Frames: 5);
                int limit = g.Pick(256, 512, 1024);
                return (Limit: limit, Windows: g.Int(2, 12), Own: g.Int(limit / 8, limit * 3 / 8), Frames: g.Int(2, 6));
            }, c =>
            {
                var platform = new CountingText();
                var text = new TextSystem(platform) { RasterCacheLimit = c.Limit };
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var repeated = new List<long>();
                for (int window = 0; window < c.Windows; window++)
                {
                    var lines = new TextSystem.LineFrame();
                    for (int frame = 0; frame < c.Frames; frame++)
                    {
                        long before = platform.Bounds;
                        DrawWindow(text, lines, () => { for (int i = 0; i < c.Own; i++) text.Raster(Glyph(font, (1 + window) * 10_000 + i)); });
                        if (frame > 0) repeated.Add(platform.Bounds - before);
                    }
                    text.ReleaseLineFrame(lines);
                }
                Assert.SequenceEqual(Enumerable.Repeat(0L, repeated.Count), repeated, "own glyphs missed again after a window's first frame");
            }, cases: 100));

        // The TextSystem raster cache contract (036392c, ec0b581), for short-lived windows that open, draw and close one after
        // another while a steady window draws after each of their frames. Retention: a window that draws every round never
        // misses a glyph its last draw left cached. Admission: a miss whose sweep meets RasterSweep (8) recently used slots is
        // turned away uncached and misses again in the next draw, even with stale slots elsewhere in the cache. Here the hand
        // meets recent slots only in the steady window's run (the short windows' glyphs sit just behind the hand, where it
        // freed their slots), so when two epochs of glyphs fit (2 * Own + Steady <= Limit) a draw turns away at most
        // Steady / 8 of them. Every tenth case is the R12-SUSPECTS draft that failed the stricter "no repeat misses" property:
        // window 6's first draw turned 5 glyphs away after meeting 40 of the steady window's slots, and its second draw missed
        // them again. None of them had been cached, so none was evicted.
        t.Test("short-lived windows beside a steady window miss again only glyphs their last draw turned away, at most Steady/8 per draw", () =>
            Prop.ForAll(g =>
            {
                if (g.Chance(0.1)) return (Limit: 1024, Windows: 12, Own: 164, Frames: 4, Steady: 46);
                int limit = g.Pick(256, 512, 1024);
                return (Limit: limit, Windows: g.Int(2, 14), Own: g.Int(limit / 16, limit * 5 / 8), Frames: g.Int(2, 6), Steady: g.Int(0, limit / 2));
            }, c =>
            {
                var platform = new CountingText();
                var text = new TextSystem(platform) { RasterCacheLimit = c.Limit };
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var cached = (System.Collections.IDictionary)typeof(TextSystem)
                    .GetField("_rasters", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text)!;
                bool fits = 2 * c.Own + c.Steady <= c.Limit;
                var steady = new TextSystem.LineFrame();
                HashSet<int>? steadyTurned = null;
                // Draws the window's glyphs, checks its repeat misses against what its last draw turned away, and returns the
                // glyphs this draw turned away.
                HashSet<int> Draw(TextSystem.LineFrame lines, int first, int count, HashSet<int>? turned, string who)
                {
                    platform.Missed.Clear();
                    DrawWindow(text, lines, () => { for (int i = 0; i < count; i++) text.Raster(Glyph(font, first + i)); });
                    if (turned is not null)
                        foreach (var p in platform.Missed)
                            Assert.True(turned.Contains((int)p.GlyphId.Value), $"{who} rasterized glyph {p.GlyphId.Value} again although its last draw cached it");
                    var now = Enumerable.Range(first, count).Where(i => !cached.Contains(Glyph(font, i))).ToHashSet();
                    if (fits) Assert.True(now.Count <= c.Steady / 8, $"{who} turned away {now.Count} glyphs, more than Steady / 8 = {c.Steady / 8}");
                    return now;
                }
                for (int window = 0; window < c.Windows; window++)
                {
                    var lines = new TextSystem.LineFrame();
                    HashSet<int>? turned = null;
                    for (int frame = 0; frame < c.Frames; frame++)
                    {
                        turned = Draw(lines, (1 + window) * 10_000, c.Own, turned, $"window {window} frame {frame}");
                        steadyTurned = Draw(steady, 0, c.Steady, steadyTurned, $"the steady window after window {window} frame {frame}");
                    }
                    text.ReleaseLineFrame(lines);
                }
            }, cases: 100));
    });

    // Draws like Window.DrawFrame (as GlyphRasterCacheTests.DrawWindow): the window's line frame is active while it paints and finishes.
    static void DrawWindow(TextSystem text, TextSystem.LineFrame lines, Action paint)
    {
        var previous = text.SetLineFrame(lines);
        try
        {
            paint();
            text.FinishFrame(paintOnly: false);
        }
        finally
        {
            text.DiscardCurrentLines(lines);
            text.SetLineFrame(previous);
        }
    }

    static RenderGlyphParams Glyph(FontId font, int index) => new(font, new GlyphId((uint)index), 12, 0, 0, 1, false);

    sealed class CountingText : IPlatformTextSystem
    {
        readonly HeadlessTextSystem _inner = new();
        public long Bounds;
        public readonly List<RenderGlyphParams> Missed = [];
        public void AddFonts(IEnumerable<byte[]> fonts) => _inner.AddFonts(fonts);
        public IReadOnlyList<string> AllFontNames() => _inner.AllFontNames();
        public FontId ResolveFont(Font font) => _inner.ResolveFont(font);
        public FontMetrics GetFontMetrics(FontId font) => _inner.GetFontMetrics(font);
        public float Advance(FontId font, GlyphId glyph, float fontSize) => _inner.Advance(font, glyph, fontSize);
        public GlyphId? GlyphForChar(FontId font, int codePoint) => _inner.GlyphForChar(font, codePoint);
        public IntBounds GlyphRasterBounds(in RenderGlyphParams p) { Bounds++; Missed.Add(p); return _inner.GlyphRasterBounds(p); }
        public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds) => _inner.RasterizeGlyph(p, rasterBounds);
        public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs) => _inner.LayoutLine(text, fontSize, runs);
    }
}
