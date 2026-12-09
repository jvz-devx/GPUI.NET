using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// Layout geometry for sizing / flex / gap / padding / margin / position combinations. Every expectation is hand-computed
/// from the CSS flexbox + block rules that Taffy (GPUI's layout engine) implements; window 400×300, rem 16, scale 1.
/// </summary>
static class LayoutMatrixTests
{
    static Div Row(float w, float h) => Ui.Div().Flex().W(w).H(h);

    public static void Register(TestRegistry t) => t.Group("layout", t =>
    {
        // ---- sizing ----
        t.Test("sizing: px, rems, fractions of a definite parent", () =>
        {
            var b = Layout(() => Ui.Div().Flex().W(400).H(300).ItemsStart()
                .Child(Ui.Div().W1_2().H1_4().Bg(C(1)))
                .Child(Ui.Div().W(Length.Rems(2)).H8().Bg(C(2)))
                .Child(Ui.Div().W(Length.Fraction(0.2f)).H(Length.Fraction(0.6f)).Bg(C(3))));
            Eq(new(0, 0, 200, 75), b(1)); Eq(new(200, 0, 32, 32), b(2)); Eq(new(232, 0, 80, 180), b(3));
        });
        t.Test("sizing: nested fractions and size_full", () =>
        {
            var b = Layout(() => Ui.Div().W(400).H(300).Child(Ui.Div().W1_2().H1_2().Child(Ui.Div().SizeFull().Bg(C(1)))));
            Eq(new(0, 0, 200, 150), b(1));
        });
        t.Test("sizing: min/max clamp (max_w, min_w, min_size)", () =>
        {
            var b = Layout(() => Row(400, 50).ItemsStart()
                .Child(Box(1, 500, 10).MaxW(200))
                .Child(Box(2, 50, 10).MinW(80))
                .Child(Ui.Div().W(10).H(10).MinSize(30).Bg(C(3))));
            Eq(new(0, 0, 200, 10), b(1)); Eq(new(200, 0, 80, 10), b(2)); Eq(new(280, 0, 30, 30), b(3));
        });
        t.Test("sizing: aspect ratio from width and from height", () =>
        {
            var b = Layout(() => Row(400, 300).ItemsStart().Child(Ui.Div().W(100).AspectRatio(2).Bg(C(1))).Child(Ui.Div().H(40).AspectSquare().Bg(C(2))));
            Eq(new(0, 0, 100, 50), b(1)); Eq(new(100, 0, 40, 40), b(2));
        });
        t.Test("sizing: rem size change rescales rem-based lengths", () =>
        {
            var b = Layout(() => { return Ui.Div().Flex().P4().Child(Ui.Div().W4().H4().Bg(C(1))); });
            Eq(new(16, 16, 16, 16), b(1));
            var (cx, _) = Open((v, w, c) => { w.RemSize = 20; return Ui.Div().Flex().P4().Child(Ui.Div().W4().H4().Bg(C(1))); });
            var s = cx.Scene()!; cx.Dispose();
            Eq(new(20, 20, 20, 20), QuadBounds(s, 1));
        });

        // ---- block / flex ----
        t.Test("block: children stack and stretch to the parent width", () =>
        {
            var b = Layout(() => Ui.Div().W(300).H(100).Child(Ui.Div().H(10).Bg(C(1))).Child(Ui.Div().H(10).Bg(C(2))));
            Eq(new(0, 0, 300, 10), b(1)); Eq(new(0, 10, 300, 10), b(2));
        });
        t.Test("flex row: cross-axis stretch by default", () =>
        {
            var b = Layout(() => Row(300, 100).Child(Ui.Div().W(10).Bg(C(1))));
            Eq(new(0, 0, 10, 100), b(1));
        });
        t.Test("flex col + items_center", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexCol().W(200).H(100).ItemsCenter().Child(Box(1, 50, 10)));
            Eq(new(75, 0, 50, 10), b(1));
        });
        t.Test("flex row: justify_start / end / center / between / around / evenly", () =>
        {
            foreach (var (name, apply, xs) in new (string, Func<Div, Div>, float[])[]
            {
                ("justify_start", d => d.JustifyStart(), [0, 50, 100]),
                ("justify_end", d => d.JustifyEnd(), [180, 230, 280]),
                ("justify_center", d => d.JustifyCenter(), [90, 140, 190]),
                ("justify_between", d => d.JustifyBetween(), [0, 140, 280]),
                ("justify_around", d => d.JustifyAround(), [30, 140, 250]),
                ("justify_evenly", d => d.JustifyEvenly(), [45, 140, 235]),
            })
            {
                var b = Layout(() => apply(Row(330, 10)).Child(Box(1, 50, 10)).Child(Box(2, 50, 10)).Child(Box(3, 50, 10)));
                for (int i = 0; i < 3; i++) Eq(new(xs[i], 0, 50, 10), b(i + 1), $"{name} child {i + 1}");
            }
        });
        t.Test("flex: row_reverse and col_reverse", () =>
        {
            var b = Layout(() => Row(300, 10).FlexRowReverse().Child(Box(1, 50, 10)).Child(Box(2, 50, 10)));
            Eq(new(250, 0, 50, 10), b(1)); Eq(new(200, 0, 50, 10), b(2));
            var c = Layout(() => Ui.Div().Flex().FlexColReverse().W(50).H(100).Child(Box(1, 50, 20)).Child(Box(2, 50, 20)));
            Eq(new(0, 80, 50, 20), c(1)); Eq(new(0, 60, 50, 20), c(2));
        });
        t.Test("flex: wrap with gap_x/gap_y", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexWrap().W(100).GapX(10).GapY(5).Child(Box(1, 40, 20)).Child(Box(2, 40, 20)).Child(Box(3, 40, 20)));
            Eq(new(0, 0, 40, 20), b(1)); Eq(new(50, 0, 40, 20), b(2)); Eq(new(0, 25, 40, 20), b(3));
        });
        t.Test("flex: wrap: text chips size to their text; the second line is inside the container height", () =>
        {
            // HeadlessTextSystem: advance 0.5em per grapheme; text_xs = 12px font, default line height = round(phi × 12)?
            // Chips: px_2 (8px) + text. Container 100 wide: "aaaa" chips are 8+24+8 = 40 wide, so two fit per line (gap_x_2 = 8).
            var s = Scene(() => Ui.Div().Flex().FlexCol().W(100).Child(Ui.Div().Flex().FlexWrap().GapX2().GapY1()
                .Child(Ui.Div().Px2().TextXs().Bg(C(1)).Child("aaaa"))
                .Child(Ui.Div().Px2().TextXs().Bg(C(2)).Child("bbbb"))
                .Child(Ui.Div().Px2().TextXs().Bg(C(3)).Child("cccc")))
                .Child(Ui.Div().H(10).Bg(C(4))));
            var a = QuadBounds(s, 1); var b = QuadBounds(s, 2); var c = QuadBounds(s, 3); var after = QuadBounds(s, 4);
            Assert.Equal(40f, a.Width, "chip width = padding + 4 × 6px");
            Assert.Equal(a.Height, b.Height, "same line, same height");
            Assert.True(a.Height < 25, $"a one-line xs chip is one text line tall, got {a.Height}; scene:\n{Snapshot.Text(s)}");
            Assert.Equal(48f, b.Left, "second chip after gap_x_2");
            Assert.Near(a.Height + 4, c.Top, 0.01f, "third chip wraps to the next line after gap_y_1");
            Assert.Near(c.Bottom, after.Top, 0.01f, "the wrap container's height includes the second line");
        });
        t.Test("flex: wrap + content_center distributes lines", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexWrap().W(100).H(100).ContentCenter().Child(Box(1, 60, 20)).Child(Box(2, 60, 20)));
            Eq(new(0, 30, 60, 20), b(1)); Eq(new(0, 50, 60, 20), b(2));
        });
        t.Test("flex: wrap_reverse stacks lines from the cross end", () =>
        {
            var b = Layout(() => Ui.Div().Flex().FlexWrapReverse().W(100).Child(Box(1, 60, 20)).Child(Box(2, 60, 20)));
            Eq(new(0, 20, 60, 20), b(1)); Eq(new(0, 0, 60, 20), b(2));
        });
        t.Test("flex: basis + grow share free space", () =>
        {
            var b = Layout(() => Row(300, 10).Child(Ui.Div().FlexBasis(100).FlexGrow().H(10).Bg(C(1))).Child(Ui.Div().FlexBasis(50).FlexGrow().H(10).Bg(C(2))));
            Eq(new(0, 0, 175, 10), b(1)); Eq(new(175, 0, 125, 10), b(2));
        });
        t.Test("flex: flex_1 ignores content size (basis 0)", () =>
        {
            var b = Layout(() => Row(300, 10).Child(Ui.Div().Flex1().H(10).Bg(C(1)).Child(Ui.Div().W(100).H(1))).Child(Ui.Div().Flex1().H(10).Bg(C(2))));
            Eq(new(0, 0, 150, 10), b(1)); Eq(new(150, 0, 150, 10), b(2));
        });
        t.Test("flex: flex_none does not shrink; default shrink does", () =>
        {
            var b = Layout(() => Row(100, 10).Child(Box(1, 80, 10).FlexNone()).Child(Box(2, 80, 10)));
            Eq(new(0, 0, 80, 10), b(1)); Eq(new(80, 0, 20, 10), b(2));
        });
        t.Test("flex: align_self end/center override items", () =>
        {
            var b = Layout(() => Row(100, 100).ItemsStart().Child(Box(1, 10, 10).SelfEnd()).Child(Box(2, 10, 10).SelfCenter()).Child(Box(3, 10, 10)));
            Eq(new(0, 90, 10, 10), b(1)); Eq(new(10, 45, 10, 10), b(2)); Eq(new(20, 0, 10, 10), b(3));
        });
        t.Test("flex: overflow_hidden lets an item shrink below its min-content", () =>
        {
            var visible = Layout(() => Row(100, 20).Child(Ui.Div().FlexGrow().H(20).Bg(C(1)).Child(Box(2, 300, 10))));
            Eq(new(0, 0, 300, 20), visible(1), "overflow visible: automatic min size = min-content");
            var hidden = Layout(() => Row(100, 20).Child(Ui.Div().FlexGrow().H(20).OverflowHidden().Bg(C(1)).Child(Box(2, 300, 10))));
            Eq(new(0, 0, 100, 20), hidden(1), "overflow hidden: automatic min size = 0");
        });
        t.Test("scrollbar_width reserves a gutter only on scrolling axes", () =>
        {
            var at = Layout(() => Ui.Div().Flex()
                .Child(Ui.Div().Id("s").W(100).H(50).OverflowYScroll().ScrollbarHidden().ScrollbarWidth(Length.Px(10)).Child(Ui.Div().H(20).Bg(C(1))))
                .Child(Ui.Div().W(100).H(50).OverflowHidden().ScrollbarWidth(Length.Px(10)).Child(Ui.Div().H(20).Bg(C(2)))));
            Eq(new Bounds(0, 0, 90, 20), at(1), "overflow_y_scroll: block child stops at the 10px gutter");
            Eq(new Bounds(100, 0, 100, 20), at(2), "overflow hidden: no gutter");
        });
        t.Test("display none takes no space; invisible keeps its space", () =>
        {
            var s = Scene(() => Row(300, 10).Child(Box(1, 50, 10).Hidden()).Child(Box(2, 50, 10)));
            Assert.False(HasQuad(s, 1)); Eq(new(0, 0, 50, 10), QuadBounds(s, 2));
            var v = Scene(() => Row(300, 10).Child(Box(1, 50, 10).Invisible()).Child(Box(2, 50, 10)));
            Assert.False(HasQuad(v, 1)); Eq(new(50, 0, 50, 10), QuadBounds(v, 2));
        });

        // ---- gaps / padding / borders / margins ----
        t.Test("gap: fixed and fractional (gap_x_1_4 of the container width)", () =>
        {
            var b = Layout(() => Row(400, 10).Gap2().Child(Box(1, 50, 10)).Child(Box(2, 50, 10)));
            Eq(new(58, 0, 50, 10), b(2));
            var c = Layout(() => Row(400, 10).GapX(Length.Fraction(0.25f)).Child(Box(1, 50, 10)).Child(Box(2, 50, 10)));
            Eq(new(150, 0, 50, 10), c(2));
        });
        t.Test("padding: spacing scale, per side, and % of the containing block width (also vertical)", () =>
        {
            var b = Layout(() => Ui.Div().Flex().P4().Child(Box(1, 10, 10)));
            Eq(new(16, 16, 10, 10), b(1));
            var c = Layout(() => Ui.Div().Flex().Pl(Length.Px(7)).Pt1().Child(Box(1, 10, 10)));
            Eq(new(7, 4, 10, 10), c(1));
            var d = Layout(() => Ui.Div().W(400).H(300).Child(Ui.Div().Flex().W(200).H(250).Pl(Length.Fraction(0.25f)).Pt(Length.Fraction(0.25f)).Child(Box(1, 10, 10))));
            Eq(new(100, 100, 10, 10), d(1));
        });
        t.Test("border widths offset content like padding", () =>
        {
            var b = Layout(() => Ui.Div().Flex().Border4().BorderL8().Child(Box(1, 10, 10)));
            Eq(new(8, 4, 10, 10), b(1));
        });
        t.Test("margin: fixed, negative, percentage", () =>
        {
            var b = Layout(() => Row(300, 50).ItemsStart().Child(Box(1, 50, 10)).Child(Box(2, 50, 10).Ml(-Length.Rems(0.5f))).Child(Box(3, 50, 10).Mt2()));
            Eq(new(42, 0, 50, 10), b(2)); Eq(new(92, 8, 50, 10), b(3));
            var c = Layout(() => Row(400, 10).Child(Box(1, 50, 10).Ml(Length.Fraction(0.25f))));
            Eq(new(100, 0, 50, 10), c(1));
        });
        t.Test("margin: auto pushes in a flex row; mx_auto centers in a block", () =>
        {
            var b = Layout(() => Row(300, 10).Child(Box(1, 50, 10).MlAuto()));
            Eq(new(250, 0, 50, 10), b(1));
            var c = Layout(() => Ui.Div().W(300).H(100).Child(Box(1, 100, 10).MxAuto()));
            Eq(new(100, 0, 100, 10), c(1));
        });

        // ---- position ----
        t.Test("absolute: insets resolve against the padding box", () =>
        {
            var b = Layout(() => Ui.Div().Relative().W(200).H(100).P(10)
                .Child(Box(1, 20, 20).Absolute().Top(5).Left(7))
                .Child(Box(2, 20, 20).Absolute().Right0().Bottom0())
                .Child(Ui.Div().Absolute().Inset0().Bg(C(3)))
                .Child(Box(4, 20, 20).Absolute().Left(-Length.Rems(0.5f)).Top0())
                .Child(Box(5, 20, 20).Absolute().Left(Length.Fraction(0.5f)).Top0()));
            Eq(new(7, 5, 20, 20), b(1)); Eq(new(180, 80, 20, 20), b(2)); Eq(new(0, 0, 200, 100), b(3));
            Eq(new(-8, 0, 20, 20), b(4)); Eq(new(100, 0, 20, 20), b(5));
        });
        t.Test("absolute: border of the containing block offsets insets", () =>
        {
            var b = Layout(() => Ui.Div().Relative().W(100).H(100).Border4().Child(Box(1, 10, 10).Absolute().Top0().Left0()));
            Eq(new(4, 4, 10, 10), b(1));
        });
        t.Test("absolute: does not take part in flex flow", () =>
        {
            var b = Layout(() => Row(300, 50).Child(Box(1, 50, 10).Absolute().Top(20)).Child(Box(2, 50, 10)));
            Eq(new(0, 0, 50, 10), b(2));
        });
        t.Test("relative: insets shift the element after layout without moving siblings", () =>
        {
            var b = Layout(() => Row(300, 50).ItemsStart().Child(Box(1, 50, 10).Relative().Top(10).Left(5)).Child(Box(2, 50, 10)));
            Eq(new(5, 10, 50, 10), b(1)); Eq(new(50, 0, 50, 10), b(2));
        });
    });
}
