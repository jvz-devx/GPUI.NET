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

        // Window A keeps drawing its live glyphs plus 100 new ones per frame, each new set reused for 20 frames (more than the
        // cache holds with both live sets), while window B stops drawing or closes; a third window keeps drawing when present.
        // Ending the round that waited on B must not age out the glyphs A painted before it ended (on main, A missed all its
        // live glyphs in one frame: 3,872 of 4,000, or 1,872 of 2,000 with three windows).
        foreach (var (windows, own, closes) in new[] { (2, 4000, false), (2, 4000, true), (3, 2000, false), (3, 2000, true) })
            tests.Test($"a window keeps its live glyphs after another window {(closes ? "closes" : "stops drawing")} ({windows} windows of {own} glyphs)", () =>
            {
                var platform = new CountingText();
                var text = new TextSystem(platform);
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var lines = Enumerable.Range(0, windows).Select(_ => new TextSystem.LineFrame()).ToArray();
                void Live(int window) { for (int index = 0; index < own; index++) text.Raster(Glyph(font, window * 10_000 + index)); }
                for (int app = 0; app < 5; app++)
                    for (int window = 0; window < windows; window++) DrawWindow(text, lines[window], () => Live(window));
                if (closes) text.ReleaseLineFrame(lines[1]);
                var liveMisses = new List<long>();
                for (int frame = 0; frame < 60; frame++)
                {
                    void New() { for (int set = Math.Max(0, frame - 19); set <= frame; set++) for (int index = 0; index < 100; index++) text.Raster(Glyph(font, 600_000 + set * 100 + index)); }
                    DrawWindow(text, lines[0], () =>
                    {
                        if (frame % 2 == 0) New();
                        long before = platform.Bounds;
                        Live(0);
                        liveMisses.Add(platform.Bounds - before);
                        if (frame % 2 == 1) New();
                    });
                    for (int window = 2; window < windows; window++) DrawWindow(text, lines[window], () => Live(window));
                }
                Assert.SequenceEqual(Enumerable.Repeat(0L, liveMisses.Count), liveMisses);
            });

        // As above, but B closes inside one of A's draws, before or after A paints its live glyphs. When the close ends the round
        // after A painted them, A's finish of that draw must not end the next round too: that aged them out at once, and A missed
        // 1,408 of its 4,000 live glyphs in its next frame.
        tests.Test("a window keeps its live glyphs when another window closes inside its draw", () =>
        {
            foreach (bool afterLive in new[] { false, true })
                for (int closeFrame = 0; closeFrame < 6; closeFrame++)
                {
                    var platform = new CountingText();
                    var text = new TextSystem(platform);
                    var font = text.ResolveFont(new Font(Font.SystemUi));
                    var (a, b) = (new TextSystem.LineFrame(), new TextSystem.LineFrame());
                    void Live(int window) { for (int index = 0; index < 4000; index++) text.Raster(Glyph(font, window * 10_000 + index)); }
                    for (int app = 0; app < 5; app++)
                    {
                        DrawWindow(text, a, () => Live(0));
                        DrawWindow(text, b, () => Live(1));
                    }
                    var liveMisses = new List<long>();
                    for (int frame = 0; frame < 30; frame++)
                    {
                        void New() { for (int set = Math.Max(0, frame - 19); set <= frame; set++) for (int index = 0; index < 100; index++) text.Raster(Glyph(font, 600_000 + set * 100 + index)); }
                        DrawWindow(text, a, () =>
                        {
                            if (frame % 2 == 0) New();
                            if (frame == closeFrame && !afterLive) text.ReleaseLineFrame(b);
                            long before = platform.Bounds;
                            Live(0);
                            liveMisses.Add(platform.Bounds - before);
                            if (frame == closeFrame && afterLive) text.ReleaseLineFrame(b);
                            if (frame % 2 == 1) New();
                        });
                    }
                    Assert.SequenceEqual(Enumerable.Repeat(0L, liveMisses.Count), liveMisses, $"B closed in frame {closeFrame} {(afterLive ? "after" : "before")} A's live glyphs");
                }
        });

        // Twenty windows open one after another, each drawing its own 2,000 glyphs for five frames before it closes. A closed
        // window must not hold the round open: on main the rounds waited on closed windows until the cache turned misses away,
        // and later windows missed their own glyphs again in their second to fifth frames (16,384 misses in all).
        tests.Test("short-lived windows keep their glyphs while they draw", () =>
        {
            var platform = new CountingText();
            var text = new TextSystem(platform);
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var repeated = new List<long>();
            for (int window = 0; window < 20; window++)
            {
                var lines = new TextSystem.LineFrame();
                for (int frame = 0; frame < 5; frame++)
                {
                    long before = platform.Bounds;
                    DrawWindow(text, lines, () => { for (int index = 0; index < 2000; index++) text.Raster(Glyph(font, (1 + window) * 10_000 + index)); });
                    if (frame > 0) repeated.Add(platform.Bounds - before);
                }
                text.ReleaseLineFrame(lines);
            }
            Assert.SequenceEqual(Enumerable.Repeat(0L, repeated.Count), repeated);
        });

        tests.Test("closing a window that never drew or closing one twice leaves the rounds alone", () =>
        {
            long[] Run(bool extraCloses)
            {
                var platform = new CountingText();
                var text = new TextSystem(platform) { RasterCacheLimit = 64 };
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var (a, b) = (new TextSystem.LineFrame(), new TextSystem.LineFrame());
                for (int app = 0; app < 3; app++)
                {
                    DrawWindow(text, a, () => { for (int index = 0; index < 32; index++) text.Raster(Glyph(font, index)); });
                    DrawWindow(text, b, () => { for (int index = 0; index < 32; index++) text.Raster(Glyph(font, 100 + index)); });
                }
                if (extraCloses) text.ReleaseLineFrame(new TextSystem.LineFrame());
                text.ReleaseLineFrame(b);
                if (extraCloses) text.ReleaseLineFrame(b);
                var misses = new List<long>();
                for (int app = 0; app < 5; app++)
                {
                    long before = platform.Bounds;
                    DrawWindow(text, a, () => { for (int index = 0; index < 64; index++) text.Raster(Glyph(font, index < 32 ? index : 1000 + index)); });
                    misses.Add(platform.Bounds - before);
                }
                return misses.ToArray();
            }
            // The new glyphs miss uncached until B's glyphs are two epochs old, then replace them, except the first 4, whose
            // sweeps meet only A's slots (as when B stops drawing, above).
            Assert.SequenceEqual(new long[] { 32, 32, 32, 4, 0 }, Run(extraCloses: false));
            Assert.SequenceEqual(Run(extraCloses: false), Run(extraCloses: true));
        });

        // The line frame whose draw ends a round early is remembered until that draw finishes; a draw that throws never finishes,
        // so closing the window must drop the reference (or the closed window's line frame stays reachable from the text system).
        tests.Test("closing a window whose draw ended a round early and then threw drops the text system's reference to it", () =>
        {
            var text = new TextSystem(new CountingText()) { RasterCacheLimit = 64 };
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var (a, b) = (new TextSystem.LineFrame(), new TextSystem.LineFrame());
            void Own(int first) { for (int index = 0; index < 32; index++) text.Raster(Glyph(font, first + index)); }
            for (int app = 0; app < 3; app++)
            {
                DrawWindow(text, a, () => Own(0));
                DrawWindow(text, b, () => Own(100));
            }
            // B stops drawing; A draws its glyphs and 32 new ones, which miss uncached while B's glyphs are recent.
            for (int app = 0; app < 2; app++) DrawWindow(text, a, () => { Own(0); Own(1000 + app * 100); });
            Assert.Null(RasterReleased(text), "no round has ended early yet");
            Assert.Throws<InvalidOperationException>(() => DrawWindow(text, a, () =>
            {
                Own(0);
                Own(1200);
                throw new InvalidOperationException("paint failed");
            }));
            Assert.True(ReferenceEquals(a, RasterReleased(text)), "the failed draw ended the round that waited on B");
            text.ReleaseLineFrame(a);
            Assert.Null(RasterReleased(text), "closing A drops the reference");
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

    static object? RasterReleased(TextSystem text) => typeof(TextSystem)
        .GetField("_rasterReleased", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text);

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
