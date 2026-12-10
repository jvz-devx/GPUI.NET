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
    });
}
