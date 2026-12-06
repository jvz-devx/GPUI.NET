using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// Text-style inheritance through nested divs (GPUI: Style.text refinements pushed on the window text style stack) and
/// typography helpers as observed in the scene. Headless text metrics: advance = 0.5em per grapheme.
/// </summary>
static class TextStyleTests
{
    static MonochromeSprite[] Glyphs(Scene s) => s.MonochromeSprites.AsSpan().ToArray().OrderBy(g => g.Order).ToArray();
    static readonly Rgba Red = Rgba.FromRgb(0xFF0000), Blue = Rgba.FromRgb(0x0000FF), Green = Rgba.FromRgb(0x00FF00);

    public static void Register(TestRegistry t) => t.Group("text", t =>
    {
        t.Test("color and size inherit through nested divs", () =>
        {
            var s = Scene(() => Ui.Div().TextColor(Red).TextSize(Length.Px(20)).Child(Ui.Div().Child(Ui.Div().Child("ab"))));
            var g = Glyphs(s);
            Assert.Equal(2, g.Length);
            Assert.Equal(Red, g[0].Color); Assert.Equal(Red, g[1].Color);
            Assert.Near(10, g[1].Bounds.Left - g[0].Bounds.Left, 0.01f, "20px font → 10px advance");
        });
        t.Test("a nearer refinement overrides only the fields it sets", () =>
        {
            var s = Scene(() => Ui.Div().TextColor(Red).TextSize(Length.Px(20))
                .Child(Ui.Div().TextColor(Blue).Child("a"))
                .Child(Ui.Div().Child("b")));
            var g = Glyphs(s);
            Assert.Equal(2, g.Length);
            Assert.Equal(Blue, g[0].Color); Assert.Equal(Red, g[1].Color);
            Assert.Near(10, g[0].Bounds.Width, 0.01f, "size still inherited from the outer div");
        });
        t.Test("rem-based text size follows the window rem size", () =>
        {
            var (cx, _) = Open((v, w, c) => { w.RemSize = 24; return Ui.Div().TextXs().Child("ab"); });
            var g = Glyphs(cx.Scene()!); cx.Dispose();
            Assert.Near(9f, g[1].Bounds.Left - g[0].Bounds.Left, 0.01f, "text_xs = 0.75rem = 18px at rem 24 → 9px advance");
        });
        t.Test("underline inherits and uses the text color when no decoration color is set", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Underline().TextColor(Green).TextSize(Length.Px(16)).Child(Ui.Div().Child("abc")));
            var u = s.Underlines.AsSpan().ToArray();
            Assert.Equal(1, u.Length);
            Assert.Equal(Green, u[0].Color); Assert.Near(1, u[0].Thickness); Assert.Near(24, u[0].Bounds.Width, 0.01f); Assert.Equal(0u, u[0].Wavy);
        });
        t.Test("decoration helpers: wavy 2px with decoration color", () =>
        {
            var s = Scene(() => Ui.Div().Flex().TextColor(Green).TextDecorationWavy().TextDecoration2().TextDecorationColor(Blue).Child("ab"));
            var u = s.Underlines.AsSpan().ToArray();
            Assert.Equal(1, u.Length);
            Assert.Equal(Blue, u[0].Color); Assert.Near(2, u[0].Thickness); Assert.Equal(1u, u[0].Wavy);
        });
        t.Test("line_through paints a strikethrough line", () =>
        {
            var s = Scene(() => Ui.Div().Flex().LineThrough().TextColor(Red).Child("ab"));
            var u = s.Underlines.AsSpan().ToArray();
            Assert.Equal(1, u.Length); Assert.Equal(Red, u[0].Color);
            var g = Glyphs(s);
            Assert.True(u[0].Bounds.Top > g[0].Bounds.Top && u[0].Bounds.Bottom < g[0].Bounds.Bottom, $"strike {u[0].Bounds} should be inside glyph box {g[0].Bounds}");
        });
        t.Test("line height: explicit px and the default (phi × font size)", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexCol().Child(Ui.Div().LineHeight(Length.Px(30)).TextSize(Length.Px(10)).Child("ab")).Child(Box(1, 10, 10)));
            Eq(new(0, 30, 10, 10), b(1));
            var d = Layout(() => Ui.Div().Flex().FlexCol().Child(Ui.Div().Child("ab")).Child(Box(1, 10, 10)));
            Eq(new(0, 26, 10, 10), d(1), "1.618 × 16px ≈ 25.9 → 26 after pixel snapping");
        });
        t.Test("text_center / text_right offset lines inside the box", () =>
        {
            float X(Func<Div, Div> f) { var s = Scene(() => Ui.Div().Flex().Child(f(Ui.Div().W(100).TextSize(Length.Px(10))).Child("ab"))); return Glyphs(s)[0].Bounds.Left; }
            float left = X(d => d);
            Assert.Near(45, X(d => d.TextCenter()) - left, 0.51f);
            Assert.Near(90, X(d => d.TextRight()) - left, 0.51f);
        });
        t.Test("whitespace_nowrap keeps one line; normal wraps at the width", () =>
        {
            float[] Ys(Func<Div, Div> f) => Glyphs(Scene(() => Ui.Div().Flex().Child(f(Ui.Div().W(30).TextSize(Length.Px(10))).Child("aaa bbb")))).Select(g => g.Bounds.Top).Distinct().ToArray();
            Assert.Equal(2, Ys(d => d).Length, "normal: wraps into two lines");
            Assert.Equal(1, Ys(d => d.WhitespaceNowrap()).Length, "nowrap: one line");
        });
        t.Test("truncate: one line, ellipsis, glyphs stay inside the width", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Child(Ui.Div().W(40).Truncate().TextSize(Length.Px(10)).Child("abcdefghij")));
            var g = Glyphs(s);
            Assert.True(g.Length is > 1 and < 10, $"expected a truncated run, got {g.Length} glyphs");
            Assert.True(g.All(x => x.Bounds.Right <= 40.01f), "all glyphs within 40px");
            Assert.Equal(1, g.Select(x => x.Bounds.Top).Distinct().Count());
        });
        t.Test("line_clamp(2) limits the text height to two lines", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexCol().Child(Ui.Div().W(30).LineHeight(Length.Px(12)).TextSize(Length.Px(10)).LineClamp(2).Child("aaa bbb ccc ddd")).Child(Box(1, 10, 10)));
            Eq(new(0, 24, 10, 10), b(1));
        });
    });
}
