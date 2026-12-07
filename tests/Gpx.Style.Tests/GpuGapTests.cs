using Gpx.Testing;

namespace Gpx.StyleTests;

static class GpuGapTests
{
    const string Issue = "test-gap";
    const string ExpectedFailure = "band: expected #0000FFFF but got #FF0000FF";
    static RgbaImage Image() => new(2, 1, [255, 0, 0, 255, 0, 255, 0, 255]);
    static void CheckBand(RgbaImage image) => H.ColorNear(Rgba.FromRgb(0x0000FF), image.GetPixel(0, 0), msg: "band");
    static void CheckOtherPixel(RgbaImage image) => H.ColorNear(Rgba.FromRgb(0x0000FF), image.GetPixel(1, 0), msg: "other pixel");

    public static void Register(TestRegistry tests) => tests.Group("gpu gap boundary", tests =>
    {
        tests.Test("only the exact pixel mismatch skips in default mode", () =>
        {
            var skipped = Assert.Throws<TestSkippedException>(() => Gaps.CheckPixels(Issue, Image, CheckBand, ExpectedFailure, strict: false));
            Assert.Equal($"KNOWN GAP ({Issue}): {ExpectedFailure}", skipped.Message);
            var failure = Assert.Throws<AssertionException>(() => Gaps.CheckPixels(Issue, Image, CheckOtherPixel, ExpectedFailure, strict: false));
            Assert.True(failure.Message.StartsWith("other pixel:", StringComparison.Ordinal));
            Assert.Throws<AssertionException>(() => Gaps.CheckPixels(Issue, Image, CheckBand, strict: false));
            Gaps.CheckPixels(Issue, Image, image => H.ColorNear(Rgba.FromRgb(0xFF0000), image.GetPixel(0, 0)), ExpectedFailure, strict: false);
        });

        tests.Test("both pixel mismatches fail in strict mode", () =>
        {
            var failure = Assert.Throws<AssertionException>(() => Gaps.CheckPixels(Issue, Image, CheckBand, ExpectedFailure, strict: true));
            Assert.Equal(ExpectedFailure, failure.Message);
            Assert.Throws<AssertionException>(() => Gaps.CheckPixels(Issue, Image, CheckOtherPixel, ExpectedFailure, strict: true));
        });

        tests.Test("gpu gap boundary preserves setup failures", () =>
        {
            foreach (bool strict in new[] { false, true })
            {
                var failure = Assert.Throws<AssertionException>(() => Gaps.CheckPixels(Issue,
                    () => throw new AssertionException(ExpectedFailure), _ => Assert.Fail("pixel check ran"), ExpectedFailure, strict));
                Assert.Equal(ExpectedFailure, failure.Message);
                var missing = Assert.Throws<AssertionException>(() => Gaps.CheckPixels(Issue,
                    () => null, _ => Assert.Fail("pixel check ran"), "no frame presented", strict));
                Assert.Equal("no frame presented", missing.Message);
            }
        });
    });
}
