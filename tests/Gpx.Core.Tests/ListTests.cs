using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.7: variable-height list + ListState.
static class ListTests
{
    static float Hgt(int ix) => 10 + (ix % 3) * 10; // 10, 20, 30, 10, 20, 30, ...

    static (TestAppContext Cx, WindowHandle<FnView> H, ListState S, List<int> Rendered) Make(int count, ListAlignment align = ListAlignment.Top, float height = 100, Func<int, float>? hf = null)
    {
        var state = new ListState(count, align);
        var rendered = new List<int>();
        hf ??= Hgt;
        var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(Units.Px(200)).H(Units.Px(height)).Child(
            Ui.List(state, (ix, ww, app) => { rendered.Add(ix); return Ui.Div().W(Units.Px(200)).H(Units.Px(hf(ix))); }).SizeFull()), 200, height);
        return (cx, h, state, rendered);
    }

    public static void Register(TestRegistry t) => t.Group("list", t =>
    {
        t.Test("only items around the viewport are rendered and measured", () =>
        {
            var (cx, h, s, rendered) = Make(100_000);
            using var _ = cx;
            Assert.Equal(new ItemRange(0, 6), s.VisibleRange, "10+20+30+10+20+30 = 120 > 100");
            Assert.True(s.MeasuredCount <= 6, "measured " + s.MeasuredCount);
            Assert.True(rendered.Distinct().Count() <= 6);
            Assert.Equal(new Bounds(0, 30, 200, 30), s.BoundsForItem(2)!.Value);
            Assert.True(h.Window.Diagnostics.LayoutNodes < 30, "bounded layout nodes: " + h.Window.Diagnostics.LayoutNodes);
        });

        t.Test("ScrollBy moves the logical top across items with different heights (paint-only frame)", () =>
        {
            var (cx, h, s, _) = Make(1000);
            using var _c = cx;
            long layouts = h.Window.Diagnostics.LayoutPasses;
            s.ScrollBy(25);
            cx.RunUntilParked();
            Assert.Equal(new ListOffset(1, 15), s.LogicalScrollTop);
            Assert.Equal(-15f, s.BoundsForItem(1)!.Value.Top, "15px of item 1 scrolled out");
            Assert.Equal(layouts, h.Window.Diagnostics.LayoutPasses, "scrolling does not re-layout the window");
            s.ScrollBy(-100);
            cx.RunUntilParked();
            Assert.Equal(new ListOffset(0, 0), s.LogicalScrollTop, "clamped at the start");
        });

        t.Test("splice above the viewport keeps the visible item in place", () =>
        {
            var (cx, h, s, _) = Make(1000);
            using var _c = cx;
            s.ScrollTo(new ListOffset(5, 4));
            cx.RunUntilParked();
            var before = s.BoundsForItem(5)!.Value;
            s.Splice(0, 0, 3);
            cx.RunUntilParked();
            Assert.Equal(new ListOffset(8, 4), s.LogicalScrollTop);
            Assert.Equal(1003, s.ItemCount);
            Assert.Equal(before.Top, s.BoundsForItem(8)!.Value.Top);
            Assert.Throws<ArgumentOutOfRangeException>(() => s.Splice(2000, 1, 0));
        });

        t.Test("scrolling past the end clamps so the last item ends at the bottom", () =>
        {
            var (cx, h, s, _) = Make(50);
            using var _c = cx;
            s.ScrollBy(1e6f);
            cx.RunUntilParked();
            var last = s.BoundsForItem(49)!.Value;
            Assert.Equal(100f, last.Bottom);
            Assert.Equal(50, s.VisibleRange.End);
        });

        t.Test("scroll to reveal item puts it fully in view with minimal scrolling", () =>
        {
            var (cx, h, s, _) = Make(1000);
            using var _c = cx;
            s.ScrollToRevealItem(40);
            cx.RunUntilParked();
            Assert.Equal(100f, s.BoundsForItem(40)!.Value.Bottom, "revealed at the bottom edge");
            s.ScrollToRevealItem(3);
            cx.RunUntilParked();
            Assert.Equal(0f, s.BoundsForItem(3)!.Value.Top, "revealed at the top edge");
        });

        t.Test("bottom alignment: short content sits at the bottom; appended items are followed only while at the end", () =>
        {
            var (cx, h, s, _) = Make(3, ListAlignment.Bottom, hf: _ => 20);
            using var _c = cx;
            Assert.Equal(new Bounds(0, 40, 200, 20), s.BoundsForItem(0)!.Value);
            Assert.Equal(100f, s.BoundsForItem(2)!.Value.Bottom);
            s.Splice(3, 0, 10);
            cx.RunUntilParked();
            Assert.Equal(100f, s.BoundsForItem(12)!.Value.Bottom, "follows the tail");
            Assert.True(s.IsFollowingTail);
            s.ScrollBy(-30);
            cx.RunUntilParked();
            var topBefore = s.LogicalScrollTop;
            s.Splice(13, 0, 5);
            cx.RunUntilParked();
            Assert.False(s.IsFollowingTail);
            Assert.Equal(topBefore, s.LogicalScrollTop, "no jump when not at the end");
        });

        t.Test("wheel scroll over the list scrolls it", () =>
        {
            var (cx, h, s, _) = Make(1000);
            using var _c = cx;
            cx.PlatformWindow(h.Window).SimulateInput(new ScrollWheelEvent(new Point(50, 50), new ScrollDelta(new Point(0, -30), true), default));
            cx.RunUntilParked();
            Assert.Equal(new ListOffset(2, 0), s.LogicalScrollTop, "30px = item 0 (10) + item 1 (20)");
        });

        t.Test("width change remeasures (wrapped text gets taller)", () =>
        {
            var state = new ListState(100);
            var (cx, h) = H.Window((v, w, c) => Ui.List(state, (ix, ww, app) => Ui.Div().Child("word word word word word word word word")).SizeFull(), 400, 100);
            using var _ = cx;
            float before = state.BoundsForItem(0)!.Value.Height;
            cx.PlatformWindow(h.Window).SimulateResize(new Size(100, 100), 1);
            cx.RunUntilParked();
            Assert.True(state.BoundsForItem(0)!.Value.Height > before, $"{before} -> {state.BoundsForItem(0)!.Value.Height}");
            Assert.True(state.MeasuredCount < 20, "only visible items re-measured");
        });
    });
}
