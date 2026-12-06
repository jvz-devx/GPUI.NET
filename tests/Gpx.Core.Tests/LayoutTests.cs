using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class LayoutTests
{
    static readonly Rgba[] Palette = Enumerable.Range(1, 32).Select(i => new Rgba(i / 64f, 0.5f, 0.25f, 1)).ToArray();
    static Rgba C(int i) => Palette[i];

    /// <summary>Renders root inside a 400×300 window and returns the logical bounds of the quad painted with color C(i).</summary>
    static Func<int, Bounds> Layout(Func<Div> root, float w = 400, float h = 300, float scale = 1)
    {
        var (cx, _) = H.Window((v, win, c) => root(), w, h, scale);
        var scene = cx.Scene()!;
        cx.Dispose();
        return i =>
        {
            foreach (var q in scene.Quads.AsSpan())
                if (q.Background.Color0 == C(i)) return new Bounds(q.Bounds.Left / scale, q.Bounds.Top / scale, q.Bounds.Width / scale, q.Bounds.Height / scale);
            throw new AssertionException($"no quad with color #{i}");
        };
    }

    static Div Box(int i, float w, float h) => Ui.Div().W(w).H(h).Bg(C(i));
    static void Eq(Bounds expected, Bounds actual, string? msg = null)
    {
        if (MathF.Abs(expected.Left - actual.Left) > 0.01f || MathF.Abs(expected.Top - actual.Top) > 0.01f ||
            MathF.Abs(expected.Width - actual.Width) > 0.01f || MathF.Abs(expected.Height - actual.Height) > 0.01f)
            throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}expected {expected} but got {actual}");
    }

    public static void Register(TestRegistry t) => t.Group("layout", t =>
    {
        t.Test("row with gap", () =>
        {
            var b = Layout(() => Ui.Div().Flex().Gap(10).Child(Box(1, 50, 20)).Child(Box(2, 50, 20)).Child(Box(3, 50, 20)));
            Eq(new(0, 0, 50, 20), b(1)); Eq(new(60, 0, 50, 20), b(2)); Eq(new(120, 0, 50, 20), b(3));
        });
        t.Test("flex-1 splits evenly", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(300).H(10).Bg(C(0)).Children(Enumerable.Range(1, 3).Select(i => Ui.Div().Flex1().Bg(C(i)))));
            Eq(new(0, 0, 100, 10), b(1)); Eq(new(100, 0, 100, 10), b(2)); Eq(new(200, 0, 100, 10), b(3));
        });
        t.Test("grow fills remaining space", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(300).H(10).Child(Box(1, 100, 10)).Child(Ui.Div().FlexGrow().H(10).Bg(C(2))));
            Eq(new(100, 0, 200, 10), b(2));
        });
        t.Test("grow factors 1:3", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(400).H(10).Child(Ui.Div().FlexGrow(1).H(10).Bg(C(1))).Child(Ui.Div().FlexGrow(3).H(10).Bg(C(2))));
            Eq(new(0, 0, 100, 10), b(1)); Eq(new(100, 0, 300, 10), b(2));
        });
        t.Test("shrink proportional to basis + rounding", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(200).H(10).Child(Box(1, 100, 10)).Child(Box(2, 100, 10)).Child(Box(3, 100, 10)));
            Eq(new(0, 0, 67, 10), b(1)); Eq(new(67, 0, 66, 10), b(2)); Eq(new(133, 0, 67, 10), b(3));
        });
        t.Test("flex-shrink-0 overflows", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(100).H(10).Child(Box(1, 80, 10).FlexShrink0()).Child(Box(2, 80, 10)));
            Eq(new(0, 0, 80, 10), b(1)); Eq(new(80, 0, 20, 10), b(2));
        });
        t.Test("center both axes", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexCol().SizeFull().ItemsCenter().JustifyCenter().Child(Box(1, 100, 50)));
            Eq(new(150, 125, 100, 50), b(1));
        });
        t.Test("padding + border; size-full child", () =>
        {
            var b = Layout(() => Ui.Div().SizeFull().P(10).Border(2).Child(Ui.Div().SizeFull().Bg(C(1))));
            Eq(new(12, 12, 376, 276), b(1));
        });
        t.Test("rem spacing scale (P4 = 1rem = 16px)", () =>
        {
            var b = Layout(() => Ui.Div().Flex().P4().Gap2().Child(Box(1, 10, 10)).Child(Box(2, 10, 10)));
            Eq(new(16, 16, 10, 10), b(1)); Eq(new(34, 16, 10, 10), b(2));
        });
        t.Test("percent width", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(400).Child(Ui.Div().W(Units.Relative(0.5f)).H(10).Bg(C(1))).Child(Ui.Div().W1_4().H(10).Bg(C(2))));
            Eq(new(0, 0, 200, 10), b(1)); Eq(new(200, 0, 100, 10), b(2));
        });
        t.Test("absolute with insets", () =>
        {
            var b = Layout(() => Ui.Div().Relative().SizeFull().Child(Ui.Div().Absolute().Top(5).Right(10).W(20).H(20).Bg(C(1)))
                .Child(Ui.Div().Absolute().Left(0).Right(0).Bottom(0).H(30).Bg(C(2))));
            Eq(new(370, 5, 20, 20), b(1)); Eq(new(0, 270, 400, 30), b(2));
        });
        t.Test("absolute children don't take flow space", () =>
        {
            var b = Layout(() => Ui.Div().Flex().Child(Ui.Div().Absolute().W(50).H(50).Bg(C(1))).Child(Box(2, 10, 10)));
            Eq(new(0, 0, 10, 10), b(2));
        });
        t.Test("wrap", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexWrap().W(100).Child(Box(1, 40, 10)).Child(Box(2, 40, 15)).Child(Box(3, 40, 10)));
            Eq(new(0, 0, 40, 10), b(1)); Eq(new(40, 0, 40, 15), b(2)); Eq(new(0, 15, 40, 10), b(3));
        });
        t.Test("wrap with gap-x/gap-y", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexWrap().ContentStart().GapX(10).GapY(5).W(100).Child(Box(1, 45, 10)).Child(Box(2, 45, 10)).Child(Box(3, 45, 10)));
            Eq(new(55, 0, 45, 10), b(2)); Eq(new(0, 15, 45, 10), b(3));
        });
        t.Test("margin auto pushes right; mx-auto centers", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(300).Child(Box(1, 50, 10)).Child(Box(2, 50, 10).MlAuto()));
            Eq(new(250, 0, 50, 10), b(2));
            var c = Layout(() => Ui.Div().Flex().FlexCol().W(300).Child(Box(1, 100, 10).MxAuto()));
            Eq(new(100, 0, 100, 10), c(1));
        });
        t.Test("margins offset and reserve space", () =>
        {
            var b = Layout(() => Ui.Div().Flex().Child(Box(1, 10, 10).M(5)).Child(Box(2, 10, 10)));
            Eq(new(5, 5, 10, 10), b(1)); Eq(new(20, 0, 10, 10), b(2));
        });
        t.Test("max-width clamps grow and redistributes", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(300).H(10).Child(Ui.Div().Flex1().MaxW(50).H(10).Bg(C(1))).Child(Ui.Div().Flex1().H(10).Bg(C(2))));
            Eq(new(0, 0, 50, 10), b(1)); Eq(new(50, 0, 250, 10), b(2));
        });
        t.Test("min-width prevents shrink", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(100).H(10).Child(Box(1, 100, 10).MinW(80)).Child(Box(2, 100, 10)));
            Eq(new(0, 0, 80, 10), b(1)); Eq(new(80, 0, 20, 10), b(2));
        });
        t.Test("justify between/around/evenly/end", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(100).JustifyBetween().Child(Box(1, 10, 10)).Child(Box(2, 10, 10)).Child(Box(3, 10, 10)));
            Eq(new(45, 0, 10, 10), b(2)); Eq(new(90, 0, 10, 10), b(3));
            var e = Layout(() => Ui.Div().Flex().W(100).JustifyEvenly().Child(Box(1, 20, 10)).Child(Box(2, 20, 10)));
            Eq(new(20, 0, 20, 10), e(1)); Eq(new(60, 0, 20, 10), e(2));
            var a = Layout(() => Ui.Div().Flex().W(100).JustifyAround().Child(Box(1, 20, 10)).Child(Box(2, 20, 10)));
            Eq(new(15, 0, 20, 10), a(1)); Eq(new(65, 0, 20, 10), a(2));
            var en = Layout(() => Ui.Div().Flex().W(100).JustifyEnd().Child(Box(1, 20, 10)));
            Eq(new(80, 0, 20, 10), en(1));
        });
        t.Test("align items start/end/stretch, align-self", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(100).H(50).ItemsEnd().Child(Box(1, 10, 10)).Child(Ui.Div().W(10).SelfStretch().Bg(C(2))).Child(Box(3, 10, 10).SelfCenter()));
            Eq(new(0, 40, 10, 10), b(1)); Eq(new(10, 0, 10, 50), b(2)); Eq(new(20, 20, 10, 10), b(3));
        });
        t.Test("default stretch in row fills cross axis", () =>
        {
            var b = Layout(() => Ui.Div().Flex().H(40).Child(Ui.Div().W(10).Bg(C(1))));
            Eq(new(0, 0, 10, 40), b(1));
        });
        t.Test("block display stacks children full width", () =>
        {
            var b = Layout(() => Ui.Div().W(200).Child(Ui.Div().H(10).Bg(C(1))).Child(Ui.Div().H(20).Bg(C(2))));
            Eq(new(0, 0, 200, 10), b(1)); Eq(new(0, 10, 200, 20), b(2));
        });
        t.Test("row-reverse and column-reverse", () =>
        {
            var b = Layout(() => Ui.Div().FlexRowReverse().W(100).Child(Box(1, 10, 10)).Child(Box(2, 10, 10)));
            Eq(new(90, 0, 10, 10), b(1)); Eq(new(80, 0, 10, 10), b(2));
            var c = Layout(() => Ui.Div().FlexColReverse().H(100).W(10).Child(Box(1, 10, 10)).Child(Box(2, 10, 10)));
            Eq(new(0, 90, 10, 10), c(1));
        });
        t.Test("display none takes no space and is not painted", () =>
        {
            var b = Layout(() => Ui.Div().Flex().Child(Box(1, 10, 10).Hidden()).Child(Box(2, 10, 10)));
            Eq(new(0, 0, 10, 10), b(2));
            Assert.Throws<AssertionException>(() => b(1));
        });
        t.Test("invisible takes space but is not painted", () =>
        {
            var b = Layout(() => Ui.Div().Flex().Child(Box(1, 10, 10).Invisible()).Child(Box(2, 10, 10)));
            Eq(new(10, 0, 10, 10), b(2));
            Assert.Throws<AssertionException>(() => b(1));
        });
        t.Test("auto-sized container fits content", () =>
        {
            var b = Layout(() => Ui.Div().Flex().ItemsStart().Child(Ui.Div().Flex().P(5).Gap(5).Bg(C(1)).Child(Box(2, 10, 10)).Child(Box(3, 20, 30))));
            Eq(new(0, 0, 45, 40), b(1));
        });
        t.Test("aspect ratio", () =>
        {
            var b = Layout(() => Ui.Div().Flex().ItemsStart().Child(Ui.Div().W(100).AspectRatio(2).Bg(C(1))));
            Eq(new(0, 0, 100, 50), b(1));
        });
        t.Test("scale factor 2 rounds to device pixels", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(100).H(10).Children(Enumerable.Range(1, 3).Select(i => Ui.Div().Flex1().Bg(C(i)))), scale: 2);
            // 33.333 → device 66.67 → rounded edges at 67/133 device px → 33.5 / 66.5 logical
            Eq(new(0, 0, 33.5f, 10), b(1)); Eq(new(33.5f, 0, 33f, 10), b(2)); Eq(new(66.5f, 0, 33.5f, 10), b(3));
        });
        t.Test("nested flex: column with header/body/footer", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexCol().SizeFull()
                .Child(Ui.Div().H(30).Bg(C(1))).Child(Ui.Div().Flex1().Bg(C(2))).Child(Ui.Div().H(20).Bg(C(3))));
            Eq(new(0, 0, 400, 30), b(1)); Eq(new(0, 30, 400, 250), b(2)); Eq(new(0, 280, 400, 20), b(3));
        });
        t.Test("text min-content prevents shrinking below longest word", () =>
        {
            // headless: 8px per char at 16px. "abcdefgh ij" longest word = 64px.
            var b = Layout(() => Ui.Div().Flex().W(40).Child(Ui.Div().Bg(C(1)).Child("abcdefgh ij")));
            Assert.Near(64, b(1).Width);
        });
        t.Test("text wraps to container width", () =>
        {
            // 'aaaa bbbb cccc' = 14 chars; width 80 fits 10 chars → 2 lines of 26px.
            var b = Layout(() => Ui.Div().Flex().FlexCol().W(80).Child(Ui.Div().Bg(C(1)).Child("aaaa bbbb cccc")));
            Eq(new(0, 0, 80, 52), b(1));
        });
    });
}
