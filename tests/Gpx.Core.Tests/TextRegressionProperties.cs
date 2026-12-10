using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Seeded property tests that pin text bugs fixed in the past. Each names the fixing commit; it fails with that fix reverted.
static class TextRegressionProperties
{
    // UTF-16 text built from whole tokens, so lone surrogates, pairs, RTL and LTR scalars all occur next to each other.
    static string Tokens(Gen g, int min, int max, params string[] tokens) =>
        string.Concat(g.List(min, max, g => g.Pick(tokens)));

    static ShapedLine OneGlyph(string text, int index) => new(text, new LineLayout(12, 6, 9.6f, 2.4f,
        [new ShapedRun(new FontId(0), [new ShapedGlyph(new GlyphId(1), Point.Zero, index, false)])], text.Length),
        [new DecorationRun(text.Length, Rgba.Black, null, null, null)]);

    static bool IsRtlScalar(int cp) => cp is >= 0x0590 and <= 0x08FF or >= 0x10800 and <= 0x10FFF;

    // Windows sharing one glyph raster cache: each window draws its live glyphs (keys window * 10000 + i) every time it draws,
    // after New fresh glyphs when it paints new ones; Rounds lists the draws of each round in order. Stop and Close name a
    // window and the round after which it stops drawing or closes (-1: never).
    sealed record RasterCase(int[] Live, int[] New, List<List<int>> Rounds, (int Window, int Round) Stop, (int Window, int Round) Close)
    {
        public override string ToString() => $"live [{string.Join(",", Live)}], new [{string.Join(",", New)}], stop {Stop}, close {Close}, " +
            $"rounds {string.Join(" | ", Rounds.Select(r => string.Join("", r)))}";
    }

    static RasterCase RandomRasterCase(Gen g)
    {
        // Live sets fill all but 96 of the 1024 slots, and new glyphs take at most 48 per round, so every live glyph fits as
        // long as no window's glyphs age more than one round between its draws.
        int windows = g.Int(2, 3);
        var live = new int[windows];
        for (int w = 0, left = 928; w < windows; w++)
            left -= live[w] = w == windows - 1 ? left : g.Int(150, left - 150 * (windows - 1 - w));
        var perRound = Enumerable.Range(0, windows).Select(_ => g.Int(1, 4)).ToArray();
        var fresh = Enumerable.Range(0, windows).Select(_ => g.Chance(0.8) ? g.Int(1, 4) : 0).ToArray();
        var rounds = new List<List<int>>();
        for (int round = 0, count = g.Int(20, 40); round < count; round++)
        {
            var draws = Enumerable.Range(0, windows).SelectMany(w => Enumerable.Repeat(w, perRound[w])).ToList();
            for (int i = draws.Count - 1; i > 0; i--) { int j = g.Int(0, i); (draws[i], draws[j]) = (draws[j], draws[i]); }
            rounds.Add(draws);
        }
        (int, int) Event() => g.Chance(0.5) ? (g.Int(0, windows - 1), g.Int(0, 3)) : (-1, -1);
        return new(live, fresh, rounds, Event(), Event());
    }

    static RenderGlyphParams Glyph(FontId font, int index) => new(font, new GlyphId((uint)index), 12, 0, 0, 1, false);

    public static void Register(TestRegistry tests) => tests.Group("regress", tests =>
    {
        // 638df07
        tests.Test("run direction: a one-glyph run takes the direction of its scalar, and a lone surrogate is left to right", () =>
            Prop.ForAll(g =>
            {
                var text = Tokens(g, 1, 6, "\uD83D", "\uDE00", "x", "א", "\U00010900", "\U0001F600");
                return (Text: text, Index: g.Int(0, text.Length - 1));
            }, input =>
            {
                var (text, i) = input;
                int cp = char.IsSurrogatePair(text, i) ? char.ConvertToUtf32(text, i) : text[i];
                Assert.Equal(IsRtlScalar(cp) ? 6f : 0f, OneGlyph(text, i).XForIndex(i), "caret before the glyph");
            }));

        // 2d977da
        tests.Test("standalone shaping: without frames, a key shaped 512 or more distinct keys ago is evicted and the newest stays cached", () =>
            Prop.ForAll(g => (Count: g.Int(512, 900), Wrap: g.Bool(), Seed: g.Int(0, 1000)), input =>
            {
                var text = new TextSystem(new HeadlessTextSystem());
                var font = new Font(Font.SystemUi);
                // Distinct keys: a wrap width per call for ShapeText, a run color per call for ShapeLine.
                object Shape(int i)
                {
                    const string value = "abc def ghi";
                    if (input.Wrap) return text.ShapeText(value, 16, [new TextRun(value.Length, font, Rgba.Black)], 20 + input.Seed + i);
                    return text.ShapeLine(value, 16, [new TextRun(value.Length, font, Rgba.FromRgb((uint)(input.Seed * 1000 + i)))]);
                }
                var first = Shape(0);
                for (int i = 1; i < input.Count; i++) Shape(i);
                var last = Shape(input.Count);
                Assert.True(ReferenceEquals(last, Shape(input.Count)), "the newest key is still cached");
                Assert.False(ReferenceEquals(first, Shape(0)), $"a key shaped {input.Count} keys ago was evicted");
            }, cases: 30));

        // 8949e7e
        tests.Test("glyph rasters: windows drawing at any ratio keep every live glyph cached once drawn, after any other window stops or closes", () =>
            Prop.ForAll(RandomRasterCase, c =>
            {
                var text = new TextSystem(new HeadlessTextSystem()) { RasterCacheLimit = 1024 };
                var font = text.ResolveFont(new Font(Font.SystemUi));
                // Start from a cache full of stale glyphs, so every new glyph has to replace one.
                for (int i = 0; i < 1024; i++) text.Raster(Glyph(font, 900_000 + i));
                for (int i = 0; i < 3; i++) text.FinishFrame();
                var frames = c.Live.Select(_ => new TextSystem.LineFrame()).ToArray();
                var gone = new bool[frames.Length];
                var builds = new Dictionary<int, object>();
                int fresh = 500_000;
                for (int round = 0; round < c.Rounds.Count; round++)
                {
                    foreach (int w in c.Rounds[round])
                    {
                        if (gone[w]) continue;
                        var previous = text.SetLineFrame(frames[w]);
                        try
                        {
                            for (int i = 0; i < c.New[w]; i++) text.Raster(Glyph(font, fresh++));
                            for (int i = 0; i < c.Live[w]; i++)
                            {
                                int key = w * 10_000 + i;
                                object build = text.Raster(Glyph(font, key)).Build;
                                if (builds.TryGetValue(key, out var cached))
                                    Assert.True(ReferenceEquals(cached, build), $"window {w} rasterized live glyph {i} again in round {round}");
                                builds[key] = build;
                            }
                            text.FinishFrame(paintOnly: false);
                        }
                        finally
                        {
                            text.DiscardCurrentLines(frames[w]);
                            text.SetLineFrame(previous);
                        }
                    }
                    if (c.Stop.Round == round) gone[c.Stop.Window] = true;
                    if (c.Close.Round == round && !frames[c.Close.Window].Released)
                    {
                        text.ReleaseLineFrame(frames[c.Close.Window]);
                        gone[c.Close.Window] = true;
                    }
                }
            }, cases: 60));

        // R11-INV counterexample: the step back from a wrapped line's end took one UTF-16 unit (two for a surrogate pair), so a line
        // ending in "e\u0301", a skin-tone emoji or a flag gave an index inside that cluster.
        tests.Test("wrapped hit test: the closest index is a grapheme boundary, also at the end of a wrapped line", () =>
        {
            var ts = new TextSystem(new HeadlessTextSystem());
            Prop.ForAll(g => (Text: Tokens(g, 1, 14, "a", " ", "-", "漢", "e\u0301", "\U0001F44D\U0001F3FD", "\U0001F1F3\U0001F1F1", "\u1100\u1161"),
                Wrap: g.Float(4, 60), X: g.Float(-5, 80), Y: g.Float(-5, 200)), x =>
            {
                var line = ts.ShapeText(x.Text, 10, [new TextRun(x.Text.Length, new Font(Font.SystemUi), Rgba.Black)], x.Wrap)[0];
                int i = line.ClosestIndexForPosition(new Point(x.X, x.Y), 20);
                var boundaries = System.Globalization.StringInfo.ParseCombiningCharacters(x.Text).Append(x.Text.Length);
                Assert.True(boundaries.Contains(i), $"index {i} splits a grapheme cluster");
            });
        });
    });
}
