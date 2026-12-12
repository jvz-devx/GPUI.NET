using static Gpx.TestShared.H;
using static Gpx.TestShared.PathChecks;
using static Gpx.Render.Tests.PathRenderTests;

namespace Gpx.Render.Tests;

/// <summary>PARITY 2.13: real core PathBuilder output (B) through both Mac renderers.</summary>
static class PathCoreTests
{
    static Scene Paint(PathBuilder pb, Rgba color)
    {
        var s = H.NewScene(100, 100, Rgba.White);
        var t = new Tris();
        t.V.AddRange(pb.Vertices);   // logical px == device px at scale 1
        Fill(s, t, Background.Solid(color));
        return s;
    }

    public static void Register(TestRegistry t) => t.Group("path", t =>
    {
        t.Test("core PathBuilder: fill, quadratic, cubic and stroke render the same shapes as the headless reference", () =>
        {
            var ring = Paint(new PathBuilder(new Point(10, 10)).LineTo(new(90, 10)).LineTo(new(90, 90)).LineTo(new(10, 90)).Close()
                .MoveTo(new(30, 30)).LineTo(new(30, 70)).LineTo(new(70, 70)).LineTo(new(70, 30)).Close(), Blue);
            var curve = Paint(new PathBuilder(new Point(10, 50)).CurveTo(new(90, 50), new(50, 10)).LineTo(new(90, 90)).LineTo(new(10, 90)).Close(), Red);
            var cubic = Paint(new PathBuilder(new Point(10, 90)).CubicTo(new(90, 90), new(10, 10), new(90, 10)).Close(), Blue);
            var stroke = Paint(PathBuilder.Stroke([new(10, 10), new(50, 10), new(50, 50)], 4), Red);
            foreach (var (lane, px) in Lanes(ring, "core-ring")) { Is(px, 15, 50, Blue, lane + " ring"); Is(px, 50, 50, Rgba.White, lane + " hole"); }
            foreach (var (lane, px) in Lanes(curve, "core-curve"))
            {
                Is(px, 50, 35, Red, lane + " under the apex"); Is(px, 50, 25, Rgba.White, lane + " above the apex"); Is(px, 15, 35, Rgba.White, lane + " outside");
            }
            foreach (var (lane, px) in Lanes(cubic, "core-cubic")) { Is(px, 50, 34, Blue, lane + " below the midpoint"); Is(px, 50, 26, Rgba.White, lane + " above it"); }
            foreach (var (lane, px) in Lanes(stroke, "core-stroke"))
            {
                Is(px, 30, 10, Red, lane + " horizontal"); Is(px, 50, 30, Red, lane + " vertical"); Is(px, 51, 11, Red, lane + " joint"); Is(px, 30, 20, Rgba.White, lane + " off the line");
            }
        });
    });
}
