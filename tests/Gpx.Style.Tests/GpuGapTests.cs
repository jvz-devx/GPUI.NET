using Gpx.Testing;

namespace Gpx.StyleTests;

static class GpuGapTests
{
    public static void Register(TestRegistry tests) => tests.Test("gpu gap boundary preserves setup failures", () =>
    {
        var failure = Assert.Throws<AssertionException>(() => Gaps.CheckPixels("test-gap",
            () => throw new AssertionException("no frame presented"), _ => Assert.Fail("pixel check ran")));
        Assert.Equal("no frame presented", failure.Message);
    });
}
