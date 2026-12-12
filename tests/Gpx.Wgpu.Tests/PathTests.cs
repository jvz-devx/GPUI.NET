using static Gpx.TestShared.PathChecks;
using static Gpx.TestShared.H;

namespace Gpx.Wgpu.Tests;

/// <summary>W2: PathPrimitive (PARITY 2.13) on the wgpu lane: 4x MSAA winding pre-pass + composite, the same method as A's Metal lane.
/// Shapes and probe points follow tests/Gpx.Render.Tests/PathRenderTests.cs (A) so both GPU lanes are held to one behavior, plus a
/// pixel diff against the Metal lane on the same scene.</summary>
static class PathTests
{
    static IEnumerable<(string Lane, RgbaImage Px)> Lanes(Scene s, string name)
    {
        yield return ("wgpu", W(s, name));
    }

    static void SameAsMetal(Scene s, string name, double maxMean = 1.0, double maxOver = 0.01)
    {
        // The Metal lane exists only on macOS; elsewhere the wgpu-only checks of the test still run and this comparison is noted.
        if (!IsMac) { Console.WriteLine($"    {name}: Metal comparison not run ({NeedsMetalLane})"); return; }
        var (max, mean, over) = Diff(W(s, name), M(s, name), 40);
        Assert.True(mean < maxMean && over < maxOver, $"{name}: wgpu vs metal mean {mean:F3}, {over:P2} of pixels differ by > 40 (max {max})");
    }

    public static void Register(TestRegistry t) => t.Group("path", t =>
    {
        var checks = new PathChecks(Lanes, (scene, name) => SameAsMetal(scene, name));
        t.Test("fill: triangle interior only; reversed inner contour cuts a hole; same winding twice stays filled", checks.Winding);

        t.Test("fill: a quadratic curve bulges past its chord with antialiased edges", checks.Curve);

        t.Test("separate paths keep separate winding; paint order with quads holds", checks.PaintOrder);

        t.Test("content mask clips; gradient and patterns sampled over the path bounds", () =>
        {
            checks.Gradient();

            var c = NewScene(60, 60, Rgba.Transparent);
            Fill(c, new Tris().Contour((10, 10), (50, 10), (50, 50), (10, 50)), Background.Checkerboard(Blue, 10));
            var px = W(c, "path-checker");
            Clear(px, 15, 15, "checkerboard cell (0,0)");
            Is(px, 25, 15, Blue, "checkerboard cell (1,0)");
        });

        t.MacOnly("star and curves match the Metal lane; 256 paths pack into shelves; paths inside a frame with other primitives", NeedsMetalLane, () =>
        {
            var s = Star();
            Is(W(s, "path-star"), 64, 64, new Rgba(0.9f, 0.6f, 0.1f, 1), "star centre (winding 2)");
            SameAsMetal(s, "path-star");

            var many = Many();
            long skippedBefore = WR.PathsSkipped;
            var mp = W(many, "path-many");
            Assert.Equal(skippedBefore, WR.PathsSkipped);
            CheckGrid(mp);
            SameAsMetal(many, "path-many");
        });

        t.Test("PathBuilder fill, quadratic, cubic and stroke coverage", () =>
        {
            var scene = NewScene(112, 64, Rgba.Transparent);
            void FillPath(PathBuilder path, Rgba color) => scene.Insert(
                new PathPrimitive { ContentMask = Everything, Color = Background.Solid(color) }, path.Vertices.ToArray());

            FillPath(new PathBuilder(new(4, 8)).LineTo(new(28, 8)).LineTo(new(4, 32)).Close(), Red);
            // The arches share a chord at y=36. Their midpoints reach y=20 and y=12 respectively.
            FillPath(new PathBuilder(new(32, 36)).CurveTo(new(64, 36), new(48, 4)).Close(), Green);
            FillPath(new PathBuilder(new(72, 36)).CubicTo(new(104, 36), new(72, 4), new(104, 4)).Close(), Blue);
            FillPath(PathBuilder.Stroke([new(8, 52), new(100, 52)], 6), Rgba.Black);

            var image = W(scene, "path-builder-coverage");
            Is(image, 8, 12, Red, "inside triangle");
            Clear(image, 25, 28, "outside triangle");
            Is(image, 48, 21, Green, "quadratic bulge");
            Clear(image, 48, 18, "above quadratic midpoint");
            Clear(image, 34, 22, "outside quadratic flank");
            Is(image, 88, 13, Blue, "cubic bulge");
            Clear(image, 88, 10, "above cubic midpoint");
            Clear(image, 73, 16, "outside cubic flank");
            Is(image, 54, 49, Rgba.Black, "first stroke row");
            Is(image, 54, 54, Rgba.Black, "last stroke row");
            Clear(image, 54, 48, "above stroke");
            Clear(image, 54, 55, "below stroke");
            Clear(image, 101, 52, "beyond butt cap");
        });

        t.MacOnly("PathBuilder fill, quadratic, cubic and stroke render like the Metal lane; timed frames include the path pass", NeedsMetalLane, () =>
        {
            var s = NewScene(160, 120, Rgba.White);
            void Add(PathBuilder b, Rgba c)
            {
                var v = b.Vertices.ToArray();
                s.Insert(new PathPrimitive { ContentMask = Everything, Color = Background.Solid(c) }, v);
            }
            Add(new PathBuilder(new Point(10, 10)).LineTo(new Point(70, 10)).CurveTo(new Point(70, 70), new Point(100, 40)).LineTo(new Point(10, 70)).Close(), Red);
            Add(new PathBuilder(new Point(90, 80)).CubicTo(new Point(150, 80), new Point(100, 20), new Point(140, 140)).Close(), Blue);
            Add(PathBuilder.Stroke([new Point(10, 100), new Point(60, 90), new Point(120, 110)], 4), Green);
            SameAsMetal(s, "path-builder");
            var r = WR;
            r.Draw(s);
            r.WaitForFrameTimings(TimeSpan.FromSeconds(2));
            if (r.GpuTimingSupported) Assert.True(r.LastGpuMs is > 0, $"gpu_ms over path pre-pass + main pass: {r.LastGpuMs}");
        });
    });
}
