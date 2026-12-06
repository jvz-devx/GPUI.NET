using System.Runtime.InteropServices;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>W2: PathPrimitive (PARITY 2.13) on the wgpu lane: 4x MSAA winding pre-pass + composite, the same method as A's Metal lane.
/// Shapes and probe points follow tests/Gpx.Render.Tests/PathRenderTests.cs (A) so both GPU lanes are held to one behavior, plus a
/// pixel diff against the Metal lane on the same scene.</summary>
static class PathTests
{
    sealed class Tris
    {
        public readonly List<PathVertex> V = new();
        static readonly Point Solid = new(0, 1);
        public Tris Contour(params (float X, float Y)[] pts)
        {
            for (int i = 1; i + 1 < pts.Length; i++)
            {
                V.Add(new(new(pts[0].X, pts[0].Y), Solid)); V.Add(new(new(pts[i].X, pts[i].Y), Solid)); V.Add(new(new(pts[i + 1].X, pts[i + 1].Y), Solid));
            }
            return this;
        }
        public Tris Curve((float X, float Y) from, (float X, float Y) control, (float X, float Y) to)
        {
            V.Add(new(new(from.X, from.Y), new(0, 0))); V.Add(new(new(control.X, control.Y), new(0.5f, 0))); V.Add(new(new(to.X, to.Y), new(1, 1)));
            return this;
        }
    }

    static void Fill(Scene s, Tris t, Background bg, Bounds? mask = null)
        => s.Insert(new PathPrimitive { ContentMask = mask ?? Everything, Color = bg }, CollectionsMarshal.AsSpan(t.V));

    static void Is(RgbaImage img, int x, int y, Rgba c, string what, int tol = 3)
    {
        var p = Px(img, x, y);
        if (Math.Abs(p.R - c.R * 255) > tol || Math.Abs(p.G - c.G * 255) > tol || Math.Abs(p.B - c.B * 255) > tol || Math.Abs(p.A - c.A * 255) > tol)
            Assert.Fail($"{what} at ({x},{y}): expected {c} got {p}");
    }
    static void Clear(RgbaImage img, int x, int y, string what)
    {
        if (Px(img, x, y).A != 0) Assert.Fail($"{what} at ({x},{y}): expected transparent got {Px(img, x, y)}");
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
        t.Test("fill: triangle interior only; reversed inner contour cuts a hole; same winding twice stays filled", () =>
        {
            var tri = NewScene(100, 100, Rgba.Transparent);
            Fill(tri, new Tris().Contour((10, 10), (90, 10), (10, 90)), Background.Solid(Red));
            var px = W(tri, "path-triangle");
            Is(px, 20, 20, Red, "inside the triangle");
            Clear(px, 80, 80, "other half of the square");
            Clear(px, 5, 5, "outside the bounds");
            SameAsMetal(tri, "path-triangle");

            var ring = NewScene(100, 100, Rgba.Transparent);
            Fill(ring, new Tris().Contour((10, 10), (90, 10), (90, 90), (10, 90)).Contour((30, 30), (30, 70), (70, 70), (70, 30)), Background.Solid(Blue));
            px = W(ring, "path-ring");
            Is(px, 15, 50, Blue, "ring");
            Clear(px, 50, 50, "hole from the opposite winding");

            var twice = NewScene(100, 100, Rgba.Transparent);
            Fill(twice, new Tris().Contour((10, 10), (90, 10), (90, 90), (10, 90)).Contour((30, 30), (70, 30), (70, 70), (30, 70)), Background.Solid(Blue));
            Is(W(twice, "path-twice"), 50, 50, Blue, "non-zero, not even-odd");
        });

        t.Test("fill: a quadratic curve bulges past its chord with antialiased edges", () =>
        {
            var s = NewScene(100, 100, Rgba.Transparent);
            Fill(s, new Tris().Curve((10, 50), (50, 10), (90, 50)).Contour((10, 50), (90, 50), (90, 90), (10, 90)), Background.Solid(Red));
            var px = W(s, "path-curve");
            Is(px, 50, 35, Red, "between chord and apex");
            Clear(px, 50, 25, "above the apex (y=30)");
            Clear(px, 15, 35, "outside the curve near its end");
            Is(px, 50, 70, Red, "body");
            var edge = Px(px, 20, 40);
            Assert.True(edge.A > 20 && edge.A < 235, $"curve edge pixel is antialiased, got {edge}");
            SameAsMetal(s, "path-curve");
        });

        t.Test("separate paths keep separate winding; paint order with quads holds", () =>
        {
            var s = NewScene(100, 100, Rgba.Transparent);
            s.Insert(Quad(new Bounds(20, 20, 10, 10), Green));
            Fill(s, new Tris().Contour((10, 10), (60, 10), (60, 60), (10, 60)), Background.Solid(Red));
            Fill(s, new Tris().Contour((40, 40), (40, 90), (90, 90), (90, 40)), Background.Solid(Blue));
            s.Insert(Quad(new Bounds(75, 75, 10, 10), Green));
            var px = W(s, "path-order");
            Is(px, 25, 25, Red, "quad painted before the path is covered");
            Is(px, 50, 50, Blue, "overlap: later path on top, windings not mixed");
            Is(px, 20, 50, Red, "first path");
            Is(px, 70, 60, Blue, "second path");
            Is(px, 80, 80, Green, "quad painted after the path is on top");
        });

        t.Test("content mask clips; gradient and patterns sampled over the path bounds", () =>
        {
            var s = NewScene(100, 100, Rgba.Transparent);
            Fill(s, new Tris().Contour((0, 0), (100, 0), (100, 100), (0, 100)), Background.LinearGradient(90, Red, Blue), mask: new Bounds(0, 0, 50, 100));
            var px = W(s, "path-gradient-mask");
            var l = Px(px, 10, 50); var m = Px(px, 45, 50);
            Assert.True(l.R > 200 && l.B < 60 && l.A == 255, $"left is red {l}");
            Assert.True(m.R > 100 && m.R < 180 && m.B > 80 && m.B < 160, $"x=45 is mid-gradient {m}");
            Clear(px, 60, 50, "clipped by the content mask");

            var c = NewScene(60, 60, Rgba.Transparent);
            Fill(c, new Tris().Contour((10, 10), (50, 10), (50, 50), (10, 50)), Background.Checkerboard(Blue, 10));
            px = W(c, "path-checker");
            Clear(px, 15, 15, "checkerboard cell (0,0)");
            Is(px, 25, 15, Blue, "checkerboard cell (1,0)");
        });

        t.MacOnly("star and curves match the Metal lane; 256 paths pack into shelves; paths inside a frame with other primitives", NeedsMetalLane, () =>
        {
            var s = NewScene(128, 128, Rgba.White);
            var star = new List<(float, float)>();
            for (int i = 0; i < 5; i++) { double a = -Math.PI / 2 + i * 4 * Math.PI / 5; star.Add(((float)(64 + 50 * Math.Cos(a)), (float)(64 + 50 * Math.Sin(a)))); }
            Fill(s, new Tris().Contour(star.ToArray()), Background.Solid(new Rgba(0.9f, 0.6f, 0.1f, 1)));
            Fill(s, new Tris().Curve((10, 120), (64, 80), (118, 120)), Background.Solid(new Rgba(0.2f, 0.3f, 0.8f, 0.7f)));
            Is(W(s, "path-star"), 64, 64, new Rgba(0.9f, 0.6f, 0.1f, 1), "star centre (winding 2)");
            SameAsMetal(s, "path-star");

            var many = NewScene(256, 256, Rgba.Transparent);
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    Fill(many, new Tris().Contour((x * 16 + 2, y * 16 + 2), (x * 16 + 14, y * 16 + 2), (x * 16 + 2, y * 16 + 14)), Background.Solid(Red));
            Assert.Equal(256, many.Paths.Count);
            long skippedBefore = WR.PathsSkipped;
            var mp = W(many, "path-many");
            Assert.Equal(skippedBefore, WR.PathsSkipped);
            for (int y = 0; y < 16; y += 5)
                for (int x = 0; x < 16; x += 5)
                {
                    Is(mp, x * 16 + 5, y * 16 + 5, Red, $"path {x},{y}");
                    Clear(mp, x * 16 + 12, y * 16 + 12, $"path {x},{y} outside");
                }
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
