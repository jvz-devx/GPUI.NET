using System.Runtime.InteropServices;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>PARITY 2.13 (A part): PathPrimitive rendering on the Metal lane (4x MSAA winding pre-pass + composite) and the
/// CoreGraphics lane (CPU winding at the same sample positions). Vertices are built here (fan + Loop-Blinn curve triangles) so the
/// standalone harness needs no core; PathCoreTests covers PathBuilder output.</summary>
static class PathRenderTests
{
    internal static readonly Rgba Red = new(1, 0, 0, 1), Blue = new(0, 0, 1, 1), Green = new(0, 1, 0, 1);

    internal sealed class Tris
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

    internal static void Fill(Scene s, Tris t, Background bg, Bounds? mask = null)
        => s.Insert(new PathPrimitive { ContentMask = mask ?? H.Everything, Color = bg }, CollectionsMarshal.AsSpan(t.V));

    internal static IEnumerable<(string Lane, RgbaImage Px)> Lanes(Scene s, string name)
    {
        yield return ("metal", H.Metal(s, name));
        yield return ("coregraphics", H.Cg(s, name));
    }

    static bool IsColor(RgbaImage img, int x, int y, Rgba c, int tol = 3)
    {
        var p = H.Px(img, x, y);
        return Math.Abs(p.R - c.R * 255) <= tol && Math.Abs(p.G - c.G * 255) <= tol && Math.Abs(p.B - c.B * 255) <= tol && Math.Abs(p.A - c.A * 255) <= tol;
    }

    internal static void Is(RgbaImage img, int x, int y, Rgba c, string what)
    {
        if (!IsColor(img, x, y, c)) Assert.Fail($"{what} at ({x},{y}): expected {c} got {H.Px(img, x, y)}");
    }

    internal static void Clear(RgbaImage img, int x, int y, string what)
    {
        if (H.Px(img, x, y).A != 0) Assert.Fail($"{what} at ({x},{y}): expected transparent got {H.Px(img, x, y)}");
    }

    static Scene CurveScene()
    {
        // Chord (10,50)→(90,50) bulging up to y=30 through control (50,10), plus a body below the chord.
        var s = H.NewScene(100, 100, Rgba.Transparent);
        Fill(s, new Tris().Curve((10, 50), (50, 10), (90, 50)).Contour((10, 50), (90, 50), (90, 90), (10, 90)), Background.Solid(Red));
        return s;
    }

    public static void Register(TestRegistry t) => t.Group("path", t =>
    {
        t.Test("fill: triangle interior only; reversed inner contour cuts a hole; same winding twice stays filled (metal and coregraphics)", () =>
        {
            var tri = H.NewScene(100, 100, Rgba.Transparent);
            Fill(tri, new Tris().Contour((10, 10), (90, 10), (10, 90)), Background.Solid(Red));
            var ring = H.NewScene(100, 100, Rgba.Transparent);
            Fill(ring, new Tris().Contour((10, 10), (90, 10), (90, 90), (10, 90)).Contour((30, 30), (30, 70), (70, 70), (70, 30)), Background.Solid(Blue));
            var twice = H.NewScene(100, 100, Rgba.Transparent);
            Fill(twice, new Tris().Contour((10, 10), (90, 10), (90, 90), (10, 90)).Contour((30, 30), (70, 30), (70, 70), (30, 70)), Background.Solid(Blue));
            foreach (var (lane, px) in Lanes(tri, "path-triangle"))
            {
                Is(px, 20, 20, Red, lane + " inside the triangle");
                Clear(px, 80, 80, lane + " other half of the square");
                Clear(px, 5, 5, lane + " outside the bounds");
            }
            foreach (var (lane, px) in Lanes(ring, "path-ring"))
            {
                Is(px, 15, 50, Blue, lane + " ring");
                Clear(px, 50, 50, lane + " hole from the opposite winding");
            }
            foreach (var (lane, px) in Lanes(twice, "path-twice")) Is(px, 50, 50, Blue, lane + " non-zero, not even-odd");
        });

        t.Test("fill: a quadratic curve bulges past its chord with antialiased edges (metal and coregraphics)", () =>
        {
            foreach (var (lane, px) in Lanes(CurveScene(), "path-curve"))
            {
                Is(px, 50, 35, Red, lane + " between chord and apex");
                Clear(px, 50, 25, lane + " above the apex (y=30)");
                Clear(px, 15, 35, lane + " outside the curve near its end");
                Is(px, 50, 70, Red, lane + " body");
                // Across pixel (20,40) the curve falls from y≈41.25 to y≈40.5: one of its four samples is inside.
                var edge = H.Px(px, 20, 40);
                Assert.True(edge.A > 20 && edge.A < 235, $"{lane} curve edge pixel is antialiased, got {edge}");
            }
        });

        t.Test("separate paths keep separate winding; paint order with quads holds", () =>
        {
            var s = H.NewScene(100, 100, Rgba.Transparent);
            s.Insert(H.Quad(new Bounds(20, 20, 10, 10), Green));                                         // below the first path
            Fill(s, new Tris().Contour((10, 10), (60, 10), (60, 60), (10, 60)), Background.Solid(Red));      // +1
            Fill(s, new Tris().Contour((40, 40), (40, 90), (90, 90), (90, 40)), Background.Solid(Blue));     // −1, overlaps the first
            s.Insert(H.Quad(new Bounds(75, 75, 10, 10), Green));                                         // above the second path
            foreach (var (lane, px) in Lanes(s, "path-order"))
            {
                Is(px, 25, 25, Red, lane + " quad painted before the path is covered");
                Is(px, 50, 50, Blue, lane + " overlap: later path on top, windings not mixed");
                Is(px, 20, 50, Red, lane + " first path");
                Is(px, 70, 60, Blue, lane + " second path");
                Is(px, 80, 80, Green, lane + " quad painted after the path is on top");
            }
        });

        t.Test("content mask clips; gradient sampled over the path bounds", () =>
        {
            var s = H.NewScene(100, 100, Rgba.Transparent);
            Fill(s, new Tris().Contour((0, 0), (100, 0), (100, 100), (0, 100)), Background.LinearGradient(90, Red, Blue), mask: new Bounds(0, 0, 50, 100));
            foreach (var (lane, px) in Lanes(s, "path-gradient-mask"))
            {
                var l = H.Px(px, 10, 50); var m = H.Px(px, 45, 50);
                Assert.True(l.R > 200 && l.B < 60 && l.A == 255, $"{lane} left is red {l}");
                Assert.True(m.R > 100 && m.R < 180 && m.B > 80 && m.B < 160, $"{lane} x=45 is mid-gradient {m}");
                Clear(px, 60, 50, lane + " clipped by the content mask");
            }
        });

        t.Test("Metal and CoreGraphics agree on a star and curves; many paths pack into shelves", () =>
        {
            var s = H.NewScene(128, 128, Rgba.White);
            // Five-point star as one self-intersecting contour: its centre has winding 2 (non-zero → filled).
            var star = new List<(float, float)>();
            for (int i = 0; i < 5; i++) { double a = -Math.PI / 2 + i * 4 * Math.PI / 5; star.Add(((float)(64 + 50 * Math.Cos(a)), (float)(64 + 50 * Math.Sin(a)))); }
            Fill(s, new Tris().Contour(star.ToArray()), Background.Solid(new Rgba(0.9f, 0.6f, 0.1f, 1)));
            Fill(s, new Tris().Curve((10, 120), (64, 80), (118, 120)), Background.Solid(new Rgba(0.2f, 0.3f, 0.8f, 0.7f)));
            var metal = H.Metal(s, "path-star"); var cg = H.Cg(s, "path-star");
            Is(metal, 64, 64, new Rgba(0.9f, 0.6f, 0.1f, 1), "metal star centre (winding 2)");
            var (mean, over) = H.Diff(metal, cg, 40);
            Assert.True(mean < 1.0 && over < 0.01, $"metal vs coregraphics: mean {mean:F3}, {over:P2} of pixels differ by > 40");

            var many = H.NewScene(256, 256, Rgba.Transparent);
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    Fill(many, new Tris().Contour((x * 16 + 2, y * 16 + 2), (x * 16 + 14, y * 16 + 2), (x * 16 + 2, y * 16 + 14)), Background.Solid(Red));
            Assert.Equal(256, many.Paths.Count);
            var mp = H.Metal(many, "path-many");
            for (int y = 0; y < 16; y += 5)
                for (int x = 0; x < 16; x += 5)
                {
                    Is(mp, x * 16 + 5, y * 16 + 5, Red, $"metal path {x},{y}");
                    Clear(mp, x * 16 + 12, y * 16 + 12, $"metal path {x},{y} outside");
                }
        });

        t.Test("window: paths present through the drawable (metal pre-pass on the window command buffer)", () =>
        {
            var w = (MacWindow)WindowTests.P.OpenWindow(new WindowOptions { Title = "gpx path test", Bounds = new Bounds(90, 90, 120, 100) });
            try
            {
                var scale = w.ScaleFactor; var size = w.ContentSize;
                Scene Make()
                {
                    var s = new Scene { ScaleFactor = scale, ViewportSize = new IntSize((int)(size.Width * scale), (int)(size.Height * scale)), ClearColor = Rgba.White };
                    Fill(s, new Tris().Contour((10 * scale, 10 * scale), (90 * scale, 10 * scale), (10 * scale, 90 * scale)), Background.Solid(Red));
                    return s;
                }
                w.OnRequestFrame = _ => w.Draw(Make());
                w.Draw(Make());
                var img = w.CaptureFrame() ?? throw new AssertionException("capture failed");
                H.Color(img, (int)(20 * scale), (int)(20 * scale), 255, 0, 0, tol: 3, what: w.RendererName + " inside");
                H.Color(img, (int)(80 * scale), (int)(80 * scale), 255, 255, 255, tol: 3, what: w.RendererName + " outside");
            }
            finally { w.Dispose(); }
        });
    });
}
