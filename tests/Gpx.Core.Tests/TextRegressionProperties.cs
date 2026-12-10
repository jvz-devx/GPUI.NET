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
    });
}
