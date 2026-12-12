namespace Gpx.Core.Tests;

static class GlyphRasterCacheTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Group("regress", RegisterRegressions);
        tests.Group("glyph raster cache", RegisterCache);
    }

    static void RegisterRegressions(TestRegistry tests)
    {
        // Each window draws with its own line frame, as Window.DrawFrame does, in the same order every round; the cache starts
        // full of stale keys, and the live glyphs fill all but a fortieth of it. Some windows draw several frames per round
        // (hover, animation). Ageing once per frame of either window, or once per repeated frame, evicted all of a window's live
        // glyphs in some rounds. Every tenth case is one of the 4,000-glyph examples this property replaced.
        // 8949e7e
        tests.Test("text: windows drawing at any ratio and order miss only their new glyphs after the first round", () =>
            Prop.ForAll(g =>
            {
                if (g.Chance(0.1))
                {
                    var (ratio, newIn, perDraw) = g.Pick((1, 0, 100), (1, 1, 100), (2, 1, 100), (3, 1, 100), (5, 1, 100), (3, 0, 10), (5, 0, 10));
                    return (Limit: 8192, Live: 4000, Draws: Enumerable.Repeat(0, ratio).Append(1).ToList(), NewIn: newIn, PerDraw: perDraw, NewAfter: false);
                }
                int windows = g.Int(2, 3);
                var draws = g.List(0, 6, g => g.Int(0, windows - 1));
                for (int window = 0; window < windows; window++)
                    if (!draws.Contains(window)) draws.Insert(g.Int(0, draws.Count), window);
                int newWindow = g.Int(0, windows - 1);
                return (Limit: 1024, Live: 1000 / windows, Draws: draws, NewIn: newWindow, PerDraw: g.Int(0, 12 / draws.Count(w => w == newWindow)), NewAfter: g.Bool());
            }, c =>
            {
                var platform = new CountingText();
                var text = new TextSystem(platform) { RasterCacheLimit = c.Limit };
                var font = text.ResolveFont(new Font(Font.SystemUi));
                int windows = c.Draws.Max() + 1;
                var lines = Enumerable.Range(0, windows).Select(_ => new TextSystem.LineFrame()).ToArray();
                for (int index = 0; index < c.Limit; index++) text.Raster(Glyph(font, 900_000 + index));
                for (int frame = 0; frame < 3; frame++) text.FinishFrame();
                int fresh = 500_000;
                void New() { for (int index = 0; index < c.PerDraw; index++) text.Raster(Glyph(font, fresh++)); }
                var misses = new List<long>();
                for (int round = 0; round < 30; round++)
                {
                    long before = platform.Bounds;
                    foreach (int window in c.Draws)
                        DrawWindow(text, lines[window], () =>
                        {
                            if (window == c.NewIn && !c.NewAfter) New();
                            for (int index = 0; index < c.Live; index++) text.Raster(Glyph(font, window * 10_000 + index));
                            if (window == c.NewIn && c.NewAfter) New();
                        });
                    misses.Add(platform.Bounds - before);
                }
                long perRound = (long)c.PerDraw * c.Draws.Count(w => w == c.NewIn);
                string schedule = $"limit {c.Limit}, draws [{string.Join(",", c.Draws)}], {c.PerDraw} new in {c.NewIn} {(c.NewAfter ? "after" : "before")} {c.Live} live";
                Assert.Equal((long)c.Live * windows + perRound, misses[0], schedule);
                Assert.SequenceEqual(Enumerable.Repeat(perRound, misses.Count - 1), misses.Skip(1), schedule);
            }, cases: 100));

        // Window A keeps drawing its live glyphs plus new ones each frame, each new set reused for 20 frames (more than the cache
        // holds with every live set), while window B stops drawing or closes, between draws or inside one of A's draws (before or
        // after A paints its live glyphs); a third window keeps drawing when present. Ending the round that waited on B must not
        // age out the glyphs A painted before it ended: A missed 3,872 of 4,000 live glyphs in one frame (1,872 of 2,000 with
        // three windows), and 1,408 of 4,000 when B closed inside A's draw after A painted them. The 8,192-slot examples this
        // property replaced run first, every one of them; every tenth generated case is one of them again.
        // 036392c, ec0b581
        tests.Test("text: a window keeps its live glyphs when another window stops drawing or closes, also inside its draw", () =>
        {
            // B closes inside A's draw in frame 0 to 5, before or after A's live glyphs (2 windows of 4,000 glyphs).
            foreach (bool afterLive in new[] { false, true })
                for (int close = 0; close < 6; close++) KeepsLive((8192, 2, 4000, 100, close, true, afterLive));
            // B stops drawing (-1) or closes before the first frame, with 2 windows of 4,000 or 3 of 2,000 glyphs.
            foreach (int windows in new[] { 2, 3 })
                foreach (int close in new[] { -1, 0 }) KeepsLive((8192, windows, windows == 2 ? 4000 : 2000, 100, close, false, false));
            Prop.ForAll(g =>
            {
                if (g.Chance(0.1))
                {
                    bool inside = g.Bool();
                    int windows = inside ? 2 : g.Int(2, 3);
                    return (Limit: 8192, Windows: windows, Own: windows == 2 ? 4000 : 2000, PerSet: 100,
                        Close: inside ? g.Int(0, 5) : g.Pick(-1, 0), Inside: inside, AfterLive: g.Bool());
                }
                int count = g.Int(2, 3);
                int close = g.Chance(0.25) ? -1 : g.Int(0, 10);
                return (Limit: 1024, Windows: count, Own: count == 2 ? 500 : 250, PerSet: 12, Close: close, Inside: close >= 0 && g.Bool(), AfterLive: g.Bool());
            }, KeepsLive, cases: 100);

            static void KeepsLive((int Limit, int Windows, int Own, int PerSet, int Close, bool Inside, bool AfterLive) c)
            {
                var platform = new CountingText();
                var text = new TextSystem(platform) { RasterCacheLimit = c.Limit };
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var lines = Enumerable.Range(0, c.Windows).Select(_ => new TextSystem.LineFrame()).ToArray();
                void Live(int window) { for (int index = 0; index < c.Own; index++) text.Raster(Glyph(font, window * 10_000 + index)); }
                for (int app = 0; app < 5; app++)
                    for (int window = 0; window < c.Windows; window++) DrawWindow(text, lines[window], () => Live(window));
                var liveMisses = new List<long>();
                for (int frame = 0; frame < 60; frame++)
                {
                    bool closeNow = frame == c.Close;
                    if (closeNow && !c.Inside) text.ReleaseLineFrame(lines[1]);
                    void New() { for (int set = Math.Max(0, frame - 19); set <= frame; set++) for (int index = 0; index < c.PerSet; index++) text.Raster(Glyph(font, 600_000 + set * c.PerSet + index)); }
                    DrawWindow(text, lines[0], () =>
                    {
                        if (frame % 2 == 0) New();
                        if (closeNow && c.Inside && !c.AfterLive) text.ReleaseLineFrame(lines[1]);
                        long before = platform.Bounds;
                        Live(0);
                        liveMisses.Add(platform.Bounds - before);
                        if (closeNow && c.Inside && c.AfterLive) text.ReleaseLineFrame(lines[1]);
                        if (frame % 2 == 1) New();
                    });
                    for (int window = 2; window < c.Windows; window++) DrawWindow(text, lines[window], () => Live(window));
                }
                Assert.SequenceEqual(Enumerable.Repeat(0L, liveMisses.Count), liveMisses, $"{c}");
            }
        });
    }

    static void RegisterCache(TestRegistry tests)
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
    }

    /// <summary>Draws like Window.DrawFrame: the window's line frame is active while it paints and finishes.</summary>
    internal static void DrawWindow(TextSystem text, TextSystem.LineFrame lines, Action paint)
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

    internal static RenderGlyphParams Glyph(FontId font, int index) => new(font, new GlyphId((uint)index), 12, 0, 0, 1, false);

    static object? RasterReleased(TextSystem text) => typeof(TextSystem)
        .GetField("_rasterReleased", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text);

    static int RasterCount(TextSystem text) => ((System.Collections.IDictionary)typeof(TextSystem)
        .GetField("_rasters", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(text)!).Count;

    internal sealed class CountingText(bool recordMisses = false) : IPlatformTextSystem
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
        public IntBounds GlyphRasterBounds(in RenderGlyphParams p)
        {
            Bounds++;
            if (recordMisses) Missed.Add(p);
            return _inner.GlyphRasterBounds(p);
        }
        public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds) => _inner.RasterizeGlyph(p, rasterBounds);
        public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs) => _inner.LayoutLine(text, fontSize, runs);
    }
}
