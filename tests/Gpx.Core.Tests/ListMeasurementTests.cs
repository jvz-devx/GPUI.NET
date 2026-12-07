using Gpx.Testing;

namespace Gpx.Core.Tests;

static class ListMeasurementTests
{
    public static void Register(TestRegistry tests) => tests.Group("list measurements", group =>
    {
        group.Test("wheel estimate reads no row heights", () =>
        {
            var state = new ListState(100_000);
            state.SetHeight(0, 10);
            state.SetHeight(1, 20);
            state.SetHeight(1, 30);
            state.ScrollBy(1);
            Assert.Equal(1L, state.ScrollRowVisits);
            Assert.Near(20, state.Estimate());
            state.Splice(0, 1, 2);
            Assert.Equal(1, state.MeasuredCount);
            Assert.Near(30, state.Estimate());
            state.RemeasureItems(new ItemRange(2, 3));
            Assert.Equal(0, state.MeasuredCount);
            Assert.Near(24, state.Estimate());
        });
        group.Test("non-finite wheel deltas leave the scroll position unchanged", () =>
        {
            var state = new ListState(100_000);
            state.ScrollBy(17 * 24);
            var before = state.LogicalScrollTop;
            state.ScrollBy(float.NaN);
            state.ScrollBy(float.PositiveInfinity);
            state.ScrollBy(float.NegativeInfinity);
            Assert.Equal(before, state.LogicalScrollTop);
        });
        group.Test("remeasure items preserves unrelated heights", () =>
        {
            var state = new ListState(10);
            float changedHeight = 20;
            var (cx, _) = H.Window((view, window, app) => Ui.List(state, (index, w, c) =>
                Ui.Div().H(Units.Px(index == 1 ? changedHeight : 20))).SizeFull(), 200, 80);
            using (cx)
            {
                Assert.Near(40, state.BoundsForItem(2)!.Value.Top);
                changedHeight = 32;
                state.RemeasureItems(new ItemRange(1, 2));
                Assert.Null(state.HeightOf(1));
                Assert.Near(20, state.HeightOf(0)!.Value);
                Assert.Near(20, state.HeightOf(2)!.Value);
                cx.RunUntilParked();
                Assert.Near(32, state.BoundsForItem(1)!.Value.Height);
                Assert.Near(52, state.BoundsForItem(2)!.Value.Top);
            }
        });
    });
}
