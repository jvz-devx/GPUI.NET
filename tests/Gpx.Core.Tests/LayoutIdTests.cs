using Gpx.Testing;

namespace Gpx.Core.Tests;

static class LayoutIdTests
{
    public static void Register(TestRegistry tests) => tests.Group("layout id", group =>
    {
        group.Test("out-of-range ids report the supplied id and active pass range", () =>
        {
            var engine = new LayoutEngine();
            var root = engine.RequestLayout(new Style(), 16, []);
            var discarded = engine.RequestLayout(new Style(), 16, []);
            engine.Truncate(1);
            foreach (var invalid in new[] { discarded, new LayoutId(-1), new LayoutId(int.MaxValue) })
            {
                var error = Assert.Throws<ArgumentOutOfRangeException>(() => engine.LayoutBounds(invalid));
                Assert.Equal("id", error.ParamName);
                Assert.Equal(invalid.Value, error.ActualValue);
                Assert.True(error.Message.Contains("[0, 1)", StringComparison.Ordinal), error.Message);
                Assert.True(error.Message.Contains("current layout pass", StringComparison.Ordinal), error.Message);
                var computeError = Assert.Throws<ArgumentOutOfRangeException>(() => engine.ComputeLayout(invalid, AvailableSize.MaxContent, 1));
                Assert.Equal(error.Message, computeError.Message);
            }
            engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
            Assert.Equal(new Size(0, 0), engine.LayoutBounds(root).Size);
        });
    });
}
