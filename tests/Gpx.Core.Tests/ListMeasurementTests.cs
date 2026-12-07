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
    });
}
