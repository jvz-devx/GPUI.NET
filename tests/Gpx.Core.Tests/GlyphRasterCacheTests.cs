using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class GlyphRasterCacheTests
{
    public static void Register(TestRegistry tests) => tests.Group("glyph raster cache", tests =>
    {
        tests.Test("reuses all recipes in a 3000-glyph working set", () =>
        {
            var platform = new CountingText();
            var text = new TextSystem(platform);
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var keys = Enumerable.Range(0, 3000).Select(index => Glyph(font, index)).ToArray();
            var warm = keys.Select(glyph => text.Raster(glyph).Build).ToArray();
            text.FinishFrame();
            long bounds = platform.Bounds;
            for (int frame = 0; frame < 40; frame++)
            {
                for (int index = 0; index < keys.Length; index++)
                    Assert.True(ReferenceEquals(warm[index], text.Raster(keys[index]).Build));
                text.FinishFrame();
            }
            Assert.Equal(bounds, platform.Bounds);
        });

        tests.Test("retains a frequently used recipe through 30000 new keys", () =>
        {
            var text = new TextSystem(new HeadlessTextSystem());
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var hot = Glyph(font, 0);
            var recipe = text.Raster(hot).Build;
            for (int index = 1; index <= 30_000; index++)
            {
                text.Raster(Glyph(font, index));
                Assert.True(ReferenceEquals(recipe, text.Raster(hot).Build));
            }
        });

        tests.Test("keeps most of a working set larger than the cache", () =>
        {
            var platform = new CountingText();
            var text = new TextSystem(platform) { RasterCacheLimit = 64 };
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var misses = new List<long>();
            for (int frame = 0; frame < 6; frame++)
            {
                long before = platform.Bounds;
                for (int index = 0; index < 72; index++) text.Raster(Glyph(font, index));
                text.FinishFrame();
                misses.Add(platform.Bounds - before);
            }
            // A least-recently-used cache misses all 72 keys every frame; this one misses only the 8 that do not fit.
            Assert.SequenceEqual(new long[] { 72, 8, 8, 8, 8, 8 }, misses);
        });

        tests.Test("replaces recipes unused for two frames", () =>
        {
            var platform = new CountingText();
            var text = new TextSystem(platform) { RasterCacheLimit = 64 };
            var font = text.ResolveFont(new Font(Font.SystemUi));
            for (int frame = 0; frame < 2; frame++)
            {
                for (int index = 0; index < 64; index++) text.Raster(Glyph(font, index));
                text.FinishFrame();
            }
            var misses = new List<long>();
            for (int frame = 0; frame < 4; frame++)
            {
                long before = platform.Bounds;
                for (int index = 1000; index < 1064; index++) text.Raster(Glyph(font, index));
                text.FinishFrame();
                misses.Add(platform.Bounds - before);
            }
            // The first frame of the new set cannot evict keys the previous frame used; the next one replaces them all.
            Assert.SequenceEqual(new long[] { 64, 64, 0, 0 }, misses);
        });

        tests.Test("never holds more recipes than its limit", () =>
        {
            var text = new TextSystem(new HeadlessTextSystem()) { RasterCacheLimit = 64 };
            var font = text.ResolveFont(new Font(Font.SystemUi));
            for (int frame = 0; frame < 200; frame++)
            {
                for (int index = 0; index < 10; index++) text.Raster(Glyph(font, frame * 10 + index));
                text.FinishFrame();
                Assert.True(RasterCount(text) <= 64, $"{RasterCount(text)} recipes after frame {frame}");
            }
            Assert.Equal(64, RasterCount(text));
            text.ClearRasterCache();
            Assert.Equal(0, RasterCount(text));
        });

        // Each window draws once per app frame with its own line frame, as Window.DrawFrame does. The cache starts full of
        // stale keys, and each app frame paints 100 never-seen glyphs before one window's 4,000 live glyphs.
        foreach (int newIn in new[] { 0, 1 })
            tests.Test($"two windows drawing every frame keep each other's live glyphs (new glyphs in window {(newIn == 0 ? "A" : "B")})", () =>
            {
                var platform = new CountingText();
                var text = new TextSystem(platform);
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var windows = new[] { new TextSystem.LineFrame(), new TextSystem.LineFrame() };
                for (int index = 0; index < 8192; index++) text.Raster(Glyph(font, 900_000 + index));
                for (int frame = 0; frame < 3; frame++) text.FinishFrame();
                int fresh = 500_000;
                var misses = new List<long>();
                for (int app = 0; app < 30; app++)
                {
                    long before = platform.Bounds;
                    for (int window = 0; window < windows.Length; window++)
                        DrawWindow(text, windows[window], () =>
                        {
                            if (window == newIn)
                                for (int index = 0; index < 100; index++) text.Raster(Glyph(font, fresh++));
                            for (int index = 0; index < 4000; index++) text.Raster(Glyph(font, window * 10_000 + index));
                        });
                    misses.Add(platform.Bounds - before);
                }
                // The first app frame fills the cache with both live sets; after that only the new glyphs miss.
                Assert.Equal(8100L, misses[0]);
                Assert.SequenceEqual(Enumerable.Repeat(100L, misses.Count - 1), misses.Skip(1));
            });

        // Window A draws several frames for each frame of window B (hover, animation), with the same full cache as above. The
        // epoch must not age B's live glyphs between B's frames, wherever the new glyphs are painted. (Ageing once per frame of
        // either window, or once per repeated frame, evicted all 4,000 of B's glyphs in some rounds of each of these cases.)
        foreach (var (ratio, newIn, perDraw) in new[] { (2, 1, 100), (3, 1, 100), (5, 1, 100), (3, 0, 10), (5, 0, 10) })
            tests.Test($"a window drawing {ratio} frames per frame of another keeps both live sets ({perDraw} new glyphs per frame of window {(newIn == 0 ? "A" : "B")})", () =>
            {
                var platform = new CountingText();
                var text = new TextSystem(platform);
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var windows = new[] { new TextSystem.LineFrame(), new TextSystem.LineFrame() };
                for (int index = 0; index < 8192; index++) text.Raster(Glyph(font, 900_000 + index));
                for (int frame = 0; frame < 3; frame++) text.FinishFrame();
                int fresh = 500_000;
                var misses = new List<long>();
                for (int round = 0; round < 30; round++)
                {
                    long before = platform.Bounds;
                    for (int draw = 0; draw <= ratio; draw++)
                    {
                        int window = draw < ratio ? 0 : 1;
                        DrawWindow(text, windows[window], () =>
                        {
                            if (window == newIn)
                                for (int index = 0; index < perDraw; index++) text.Raster(Glyph(font, fresh++));
                            for (int index = 0; index < 4000; index++) text.Raster(Glyph(font, window * 10_000 + index));
                        });
                    }
                    misses.Add(platform.Bounds - before);
                }
                long perRound = newIn == 0 ? (long)perDraw * ratio : perDraw;
                Assert.Equal(8000L + perRound, misses[0]);
                Assert.SequenceEqual(Enumerable.Repeat(perRound, misses.Count - 1), misses.Skip(1));
            });

        tests.Test("three windows whose glyphs overflow the cache miss only the overflow", () =>
        {
            var platform = new CountingText();
            var text = new TextSystem(platform) { RasterCacheLimit = 64 };
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var windows = new[] { new TextSystem.LineFrame(), new TextSystem.LineFrame(), new TextSystem.LineFrame() };
            var misses = new List<long>();
            for (int app = 0; app < 8; app++)
            {
                long before = platform.Bounds;
                for (int window = 0; window < windows.Length; window++)
                    DrawWindow(text, windows[window], () =>
                    {
                        for (int index = 0; index < 24; index++) text.Raster(Glyph(font, window * 100 + index));
                    });
                misses.Add(platform.Bounds - before);
            }
            // 72 glyphs over 64 slots: the 8 that do not fit miss in every app frame, and the cached 64 stay cached.
            Assert.SequenceEqual(new long[] { 72, 8, 8, 8, 8, 8, 8, 8 }, misses);
        });

        tests.Test("glyphs of a window that stops drawing age out while another window draws", () =>
        {
            var platform = new CountingText();
            var text = new TextSystem(platform) { RasterCacheLimit = 64 };
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var (busy, idle) = (new TextSystem.LineFrame(), new TextSystem.LineFrame());
            for (int app = 0; app < 3; app++)
            {
                DrawWindow(text, busy, () => { for (int index = 0; index < 32; index++) text.Raster(Glyph(font, index)); });
                DrawWindow(text, idle, () => { for (int index = 0; index < 32; index++) text.Raster(Glyph(font, 100 + index)); });
            }
            var misses = new List<long>();
            for (int app = 0; app < 6; app++)
            {
                long before = platform.Bounds;
                DrawWindow(text, busy, () => { for (int index = 0; index < 64; index++) text.Raster(Glyph(font, index < 32 ? index : 1000 + index)); });
                misses.Add(platform.Bounds - before);
            }
            // The idle window's glyphs are kept through the epoch after its last draw, so the 32 new glyphs miss uncached twice.
            // In the third frame they replace the idle glyphs, except the first 4, whose sweeps meet only the busy window's own
            // slots; those replace the rest in the fourth frame.
            Assert.SequenceEqual(new long[] { 32, 32, 32, 4, 0, 0 }, misses);
            Assert.Equal(64, RasterCount(text));
        });
    });

    /// <summary>Draws like Window.DrawFrame: the window's line frame is active while it paints and finishes.</summary>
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

    static int RasterCount(TextSystem text) => ((System.Collections.IDictionary)typeof(TextSystem)
        .GetField("_rasters", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text)!).Count;

    sealed class CountingText : IPlatformTextSystem
    {
        readonly HeadlessTextSystem _inner = new();
        public long Bounds;
        public void AddFonts(IEnumerable<byte[]> fonts) => _inner.AddFonts(fonts);
        public IReadOnlyList<string> AllFontNames() => _inner.AllFontNames();
        public FontId ResolveFont(Font font) => _inner.ResolveFont(font);
        public FontMetrics GetFontMetrics(FontId font) => _inner.GetFontMetrics(font);
        public float Advance(FontId font, GlyphId glyph, float fontSize) => _inner.Advance(font, glyph, fontSize);
        public GlyphId? GlyphForChar(FontId font, int codePoint) => _inner.GlyphForChar(font, codePoint);
        public IntBounds GlyphRasterBounds(in RenderGlyphParams p) { Bounds++; return _inner.GlyphRasterBounds(p); }
        public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds) => _inner.RasterizeGlyph(p, rasterBounds);
        public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs) => _inner.LayoutLine(text, fontSize, runs);
    }
}
