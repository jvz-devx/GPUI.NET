using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.7.4 (GPUI: UniformList::with_sizing_behavior / with_horizontal_sizing_behavior / with_width_from_item).
static class UniformListSizingTests
{
    static (TestAppContext Cx, Window W) Open(Func<IIntoElement> build, float w = 300, float h = 200)
    {
        var cx = TestAppContext.New(new Size(w, h));
        var win = cx.OpenWindow(() => new FnView((v, ww, c) => build())).Window;
        cx.RunUntilParked();
        return (cx, win);
    }

    static IEnumerable<IIntoElement> Rows(ItemRange r) => r.Select(i => (IIntoElement)Ui.Div().H(20).Child("row " + i));

    public static void Register(TestRegistry t) => t.Group("uniform-list-sizing", t =>
    {
        t.Test("Infer (Gpx default): height = rows × row height, capped at the definite available height; Auto: only the list's own size", () =>
        {
            var many = new UniformListScrollHandle(); var few = new UniformListScrollHandle();
            // As the window's root element the list gets the definite 100 px viewport height as available space.
            var (cx, w) = Open(() => Ui.UniformList("many", 20, (r, _, _) => Rows(r)).TrackScroll(many), 100, 100);
            using var _ = cx;
            var (cx1, w1) = Open(() => Ui.Div().W(100).H(100).Flex().FlexCol().Child(Ui.UniformList("few", 3, (r, _, _) => Rows(r)).TrackScroll(few)));
            using var _1 = cx1;
            Assert.Near(100, many.Base.Bounds.Height, msg: "20 rows × 20 px capped at the 100 px available");
            Assert.Equal(new ItemRange(0, 5), many.VisibleRange, "only the rows that fit are rendered");
            Assert.Near(300, many.Base.MaxOffset.Height, msg: "the rest scrolls");
            Assert.Near(60, few.Base.Bounds.Height, msg: "3 rows × 20 px");

            var auto = new UniformListScrollHandle(); var sized = new UniformListScrollHandle();
            var (cx2, w2) = Open(() => Ui.Div().Flex().Children(
                Ui.Div().W(100).H(100).Flex().FlexCol().Child(Ui.UniformList("auto", 20, (r, _, _) => Rows(r)).WithSizingBehavior(ListSizingBehavior.Auto).TrackScroll(auto)),
                Ui.Div().W(100).H(100).Flex().FlexCol().Child(Ui.UniformList("sized", 20, (r, _, _) => Rows(r)).WithSizingBehavior(ListSizingBehavior.Auto).H(40).TrackScroll(sized))));
            using var _2 = cx2;
            Assert.Near(0, auto.Base.Bounds.Height, msg: "Auto without a size takes no height (as GPUI)");
            Assert.Equal(0, auto.VisibleRange.Count, "nothing rendered");
            Assert.Near(40, sized.Base.Bounds.Height, msg: "Auto with .H(40)");
            Assert.Equal(new ItemRange(0, 2), sized.VisibleRange);
        });

        t.Test("horizontal sizing: FitList rows are as wide as the list; Unconstrained rows take the widest measured row and scroll sideways; WithWidthFromItem picks the row to measure", () =>
        {
            var red = Rgba.FromRgb(0xff0000);
            IEnumerable<IIntoElement> Wide(ItemRange r) => r.Select(i => (IIntoElement)Ui.Div().Id(("row", i)).H(20).Flex()
                .Child(Ui.Div().W(i == 2 ? 500 : 300).H(20).Bg(i == 0 ? red : Rgba.FromRgb(0x00ff00))));
            var fit = new UniformListScrollHandle(); var wide = new UniformListScrollHandle();
            var (cx, w) = Open(() => Ui.Div().Flex().FlexCol().Children(
                Ui.UniformList("fit", 5, (r, _, _) => Wide(r)).W(100).H(60).TrackScroll(fit),
                Ui.UniformList("wide", 5, (r, _, _) => Wide(r)).WithHorizontalSizingBehavior(ListHorizontalSizingBehavior.Unconstrained).W(100).H(60).TrackScroll(wide)), 400, 200);
            using var _ = cx;
            Assert.Near(0, fit.Base.MaxOffset.Width, msg: "FitList: no horizontal scroll range");
            Assert.Near(300, wide.Base.ContentSize.Width, msg: "Unconstrained: content as wide as the measured row 0");
            Assert.Near(200, wide.Base.MaxOffset.Width, msg: "can scroll 200 px sideways");
            float RedLeft(float top) => H.Quads(cx.Scene()!).Where(q => q.Background.Color0 == red && q.Bounds.Top >= top && q.Bounds.Top < top + 60).Min(q => q.Bounds.Left);
            float before = RedLeft(60);
            cx.SimulateScroll(new Point(50, 90), new Point(-50, 0));
            cx.RunUntilParked();
            Assert.Near(50, MathF.Abs(wide.Offset.X), msg: "horizontal wheel scrolls the Unconstrained list");
            Assert.Near(50, MathF.Abs(RedLeft(60) - before), msg: "rows move sideways with the scroll offset");

            var picked = new UniformListScrollHandle();
            var (cx2, w2) = Open(() => Ui.UniformList("picked", 5, (r, _, _) => Wide(r)).WithHorizontalSizingBehavior(ListHorizontalSizingBehavior.Unconstrained)
                .WithWidthFromItem(2).W(100).H(60).TrackScroll(picked), 400, 200);
            using var _2 = cx2;
            Assert.Near(500, picked.Base.ContentSize.Width, msg: "WithWidthFromItem(2) measures the 500 px row");
        });
    });
}
