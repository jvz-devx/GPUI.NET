using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>Style #7/#8 (B's coord/issues/B-style-7-8-12.md) on the Metal and CoreGraphics lanes: InsetShadow primitive, slash pattern,
/// checkerboard and Oklab gradients (quads and paths). Expected values follow the headless SoftwareRaster reference.</summary>
static class StyleRenderTests
{
    static readonly Rgba Red = new(1, 0, 0, 1), Blue = new(0, 0, 1, 1), White = Rgba.White;

    static void Near(RgbaImage img, int x, int y, Rgba c, int tol, string what)
    {
        var p = H.Px(img, x, y);
        if (Math.Abs(p.R - c.R * 255) > tol || Math.Abs(p.G - c.G * 255) > tol || Math.Abs(p.B - c.B * 255) > tol)
            Assert.Fail($"{what} at ({x},{y}): expected {c} ±{tol} got {p}");
    }

    static IEnumerable<(string Lane, RgbaImage Px)> Lanes(Scene s, string name)
    {
        yield return ("metal", H.Metal(s, name));
        yield return ("coregraphics", H.Cg(s, name));
    }

    static InsetShadow Inset(Bounds el, Bounds hole, Rgba color, float blur, float radius = 0) => new()
    {
        Bounds = el, CornerRadii = Corners.All(radius), ContentMask = H.Everything, Color = color, BlurRadius = blur,
        HoleBounds = hole, HoleCornerRadii = Corners.All(Math.Max(0, radius - 10)),
    };

    public static void Register(TestRegistry t) => t.Group("style", t =>
    {
        t.Test("inset shadow: band inside the element, hole left alone, nothing outside; paint order between background and border", () =>
        {
            var s = H.NewScene(120, 80, White);
            s.Insert(H.Quad(new Bounds(10, 10, 100, 60), Red));
            s.Insert(Inset(new Bounds(10, 10, 100, 60), new Bounds(20, 20, 80, 40), Blue, 0));
            s.Insert(H.Quad(new Bounds(10, 10, 100, 60), Rgba.Transparent, border: 2, borderColor: Rgba.Black));
            var blurred = H.NewScene(120, 80, White);
            blurred.Insert(H.Quad(new Bounds(10, 10, 100, 60), Red));
            blurred.Insert(Inset(new Bounds(10, 10, 100, 60), new Bounds(20, 20, 80, 40), Blue, 8, radius: 12));
            foreach (var (lane, px) in Lanes(s, "inset-hard"))
            {
                Near(px, 60, 40, Red, 3, lane + " hole");
                Near(px, 14, 40, Blue, 3, lane + " band");
                Near(px, 60, 15, Blue, 3, lane + " top band");
                Near(px, 5, 40, White, 3, lane + " outside the element");
                Near(px, 10, 40, Rgba.Black, 3, lane + " border on top of the shadow");
            }
            foreach (var (lane, px) in Lanes(blurred, "inset-blur"))
            {
                Near(px, 60, 40, Red, 6, lane + " hole centre");
                var edge = H.Px(px, 20, 40);   // the hole's edge: half blue, half red
                Assert.True(edge.B > 50 && edge.R > 50, $"{lane} blurred hole edge mixes {edge}");
                Near(px, 5, 40, White, 3, lane + " outside");
                Assert.True(H.Px(px, 10, 10).B < 40, $"{lane} the element's rounded corner clips the shadow {H.Px(px, 10, 10)}");
            }
        });

        t.Test("checkerboard and slash pattern backgrounds (quads and paths)", () =>
        {
            var s = H.NewScene(120, 60, White);
            s.Insert(new Quad { Bounds = new Bounds(10, 10, 40, 40), ContentMask = H.Everything, Background = Background.Checkerboard(Blue, 10) });
            s.Insert(new Quad { Bounds = new Bounds(60, 10, 40, 40), ContentMask = H.Everything, Background = Background.PatternSlash(Blue, 4, 4) });
            foreach (var (lane, px) in Lanes(s, "patterns"))
            {
                Near(px, 15, 15, White, 3, lane + " checker cell (0,0) even");
                Near(px, 25, 15, Blue, 3, lane + " checker cell (1,0) odd");
                Near(px, 25, 25, White, 3, lane + " checker cell (1,1) even");
                Near(px, 15, 45, Blue, 3, lane + " checker cell (0,3) odd");
                // Slash: stripe centres where (x + y) − (left + top) is a multiple of 8; gaps 4 px further along x.
                Near(px, 60, 10, Blue, 30, lane + " stripe at the origin");
                Near(px, 64, 10, White, 30, lane + " gap");
                Near(px, 60, 18, Blue, 30, lane + " next stripe (x + y equal)");
                Near(px, 72, 14, Blue, 30, lane + " stripe runs along x + y = const");
            }
            var p = H.NewScene(60, 60, White);
            var tri = new PathRenderTests.Tris().Contour((10, 10), (50, 10), (50, 50), (10, 50));
            PathRenderTests.Fill(p, tri, Background.Checkerboard(Blue, 10));
            foreach (var (lane, px) in Lanes(p, "path-checker"))
            {
                Near(px, 15, 15, White, 3, lane + " path checker even");
                Near(px, 25, 15, Blue, 3, lane + " path checker odd");
            }
        });

        t.Test("Oklab gradient midpoint ≈ #636363 (sRGB gradient stays #808080); Metal and CoreGraphics agree", () =>
        {
            var s = H.NewScene(200, 40, White);
            s.Insert(new Quad { Bounds = new Bounds(0, 0, 200, 20), ContentMask = H.Everything, Background = Background.LinearGradient(90, Rgba.Black, White).WithColorSpace(ColorSpace.Oklab) });
            s.Insert(new Quad { Bounds = new Bounds(0, 20, 200, 20), ContentMask = H.Everything, Background = Background.LinearGradient(90, Rgba.Black, White) });
            var images = Lanes(s, "oklab").ToList();
            foreach (var (lane, px) in images)
            {
                var ok = H.Px(px, 100, 10); var srgb = H.Px(px, 100, 30);
                Assert.True(Math.Abs(ok.R - 0x63) <= 6, $"{lane} Oklab mid {ok}");
                Assert.True(Math.Abs(srgb.R - 0x80) <= 4, $"{lane} sRGB mid {srgb}");
                Assert.True(H.Px(px, 2, 10).R < 10 && H.Px(px, 197, 10).R > 245, $"{lane} Oklab ends");
            }
            var (mean, over) = H.Diff(images[0].Px, images[1].Px, 8);
            Assert.True(mean < 1.5 && over < 0.02, $"metal vs coregraphics: mean {mean:F2}, {over:P1} > 8");
        });
    });
}
