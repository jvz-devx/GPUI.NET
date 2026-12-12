using static Gpx.TestShared.PathChecks;
using static Gpx.TestShared.H;

namespace Gpx.Render.Tests;

/// <summary>PARITY 2.13 (A part): PathPrimitive rendering on the Metal lane (4x MSAA winding pre-pass + composite) and the
/// CoreGraphics lane (CPU winding at the same sample positions). Vertices are built here (fan + Loop-Blinn curve triangles);
/// PathCoreTests covers PathBuilder output.</summary>
static class PathRenderTests
{
    internal static IEnumerable<(string Lane, RgbaImage Px)> Lanes(Scene s, string name)
    {
        yield return ("metal", H.Metal(s, name));
        yield return ("coregraphics", H.Cg(s, name));
    }

    public static void Register(TestRegistry t) => t.Group("path", t =>
    {
        var checks = new PathChecks(Lanes);
        t.Test("fill: triangle interior only; reversed inner contour cuts a hole; same winding twice stays filled (metal and coregraphics)", checks.Winding);

        t.Test("fill: a quadratic curve bulges past its chord with antialiased edges (metal and coregraphics)", checks.Curve);

        t.Test("separate paths keep separate winding; paint order with quads holds", checks.PaintOrder);

        t.Test("content mask clips; gradient sampled over the path bounds", checks.Gradient);

        t.Test("Metal and CoreGraphics agree on a star and curves; many paths pack into shelves", () =>
        {
            var s = Star();
            var metal = H.Metal(s, "path-star"); var cg = H.Cg(s, "path-star");
            Is(metal, 64, 64, new Rgba(0.9f, 0.6f, 0.1f, 1), "metal star centre (winding 2)");
            var (_, mean, over) = H.Diff(metal, cg, 40);
            Assert.True(mean < 1.0 && over < 0.01, $"metal vs coregraphics: mean {mean:F3}, {over:P2} of pixels differ by > 40");

            var many = Many();
            var mp = H.Metal(many, "path-many");
            CheckGrid(mp);
        });

        t.Test("window: paths present through the drawable (metal pre-pass on the window command buffer)", () =>
        {
            using var w = (MacWindow)WindowTests.P.OpenWindow(new WindowOptions { Title = "gpx path test", Bounds = new Bounds(90, 90, 120, 100) });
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
        });
    });
}
