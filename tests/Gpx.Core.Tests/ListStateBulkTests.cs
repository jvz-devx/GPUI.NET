using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>ListState sets its unmeasured items in one pass (constructor and Reset); the items must be the ones adding each gave.</summary>
static class ListStateBulkTests
{
    public static void Register(TestRegistry tests) => tests.Group("list state bulk", group =>
    {
        group.Test("a new state of 100,000 items holds 100,000 unmeasured items", () =>
        {
            var state = new ListState(100_000);
            Assert.Equal(100_000, state.ItemCount);
            Assert.Equal(0, state.MeasuredCount);
            for (int index = 0; index < state.ItemCount; index++)
                if (state.HeightOf(index) is not null) Assert.Fail($"item {index} has a height");
            Assert.Equal(0, new ListState(0).ItemCount);
            Assert.Equal(0, new ListState(-5).ItemCount, "a negative count gives no items");
        });

        group.Test("reset forgets measured heights whether it shrinks, keeps or grows the count", () =>
        {
            foreach (int count in new[] { 40, 100, 250, 0, -3 })
            {
                var state = new ListState(100);
                for (int index = 0; index < 100; index += 3) state.SetHeight(index, 10 + index);
                Assert.Equal(34, state.MeasuredCount);
                state.Reset(count);
                Assert.Equal(Math.Max(0, count), state.ItemCount, $"count {count}");
                Assert.Equal(0, state.MeasuredCount, $"count {count}: measured");
                Assert.Equal(24f, state.Estimate(), $"count {count}: estimate without measured items");
                for (int index = 0; index < state.ItemCount; index++)
                    if (state.HeightOf(index) is not null) Assert.Fail($"count {count}: item {index} kept a height");
                state.Splice(0, 0, 2);
                Assert.Equal(Math.Max(0, count) + 2, state.ItemCount, $"count {count}: splice after reset");
                Assert.Null(state.HeightOf(1), $"count {count}: spliced items are unmeasured");
            }
        });

        group.Test("a list over a new state of 100,000 items scrolls, jumps and splices like one built by splicing", () =>
        {
            var built = new ListState(100_000);
            // Inserting after the first item leaves the scroll position on item 0 (inserting at 0 would move it past them).
            var spliced = new ListState(1);
            spliced.Splice(1, 0, 99_999);
            var windows = new[] { Open(built), Open(spliced) };
            try
            {
                var steps = new (string Label, Action<ListState> Act)[]
                {
                    ("first frame", _ => { }),
                    ("scroll by 1,000,000 px", s => s.ScrollBy(1_000_000)),
                    ("jump to item 50,000", s => s.ScrollTo(new ListOffset(50_000, 7))),
                    ("splice above the viewport", s => s.Splice(10, 0, 5)),
                    ("scroll back 37 px", s => s.ScrollBy(-37)),
                    ("remeasure", s => s.Remeasure()),
                    ("reset", s => s.Reset(100_000)),
                    ("scroll by 12,345 px", s => s.ScrollBy(12_345)),
                };
                foreach (var (label, act) in steps)
                {
                    foreach (var (cx, state) in windows)
                    {
                        act(state);
                        cx.RunUntilParked();
                    }
                    var (a, b) = (windows[0].State, windows[1].State);
                    Assert.Equal(b.ItemCount, a.ItemCount, $"{label}: count");
                    Assert.Equal(b.LogicalScrollTop, a.LogicalScrollTop, $"{label}: scroll top");
                    Assert.Equal(b.VisibleRange, a.VisibleRange, $"{label}: visible range");
                    Assert.Equal(b.MeasuredCount, a.MeasuredCount, $"{label}: measured");
                    for (int index = b.VisibleRange.Start; index < b.VisibleRange.End; index++)
                        Assert.Equal(b.BoundsForItem(index), a.BoundsForItem(index), $"{label}: item {index}");
                }
            }
            finally
            {
                foreach (var (cx, _) in windows) cx.Dispose();
            }
        });
    });

    static (TestAppContext Cx, ListState State) Open(ListState state)
    {
        var (cx, _) = H.Window((_, _, _) => Ui.Div().Size(Units.Px(200)).H(Units.Px(100)).Child(
            Ui.List(state, (index, _, _) => Ui.Div().W(Units.Px(200)).H(Units.Px(10 + index % 4 * 7))).SizeFull()), 200, 100);
        return (cx, state);
    }
}
