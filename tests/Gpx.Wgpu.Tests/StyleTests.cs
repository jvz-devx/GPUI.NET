using System.Runtime.CompilerServices;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>W2: style primitives from coord/issues/B-style-7-8-12.md on the wgpu lane: InsetShadow (S #7), background kinds
/// PatternSlash / Checkerboard / LinearGradientOklab (S #8). Paths: PathTests.
/// Expected values follow the headless reference (src/Gpx.Platform.Headless/SoftwareRaster.cs).</summary>
static class StyleTests
{
    static InsetShadow Inset(Bounds element, Bounds hole, Rgba color, float blur, float radius = 0, float holeRadius = 0) => new()
    {
        BlurRadius = blur, Bounds = element, CornerRadii = Corners.All(radius), ContentMask = Everything, Color = color,
        HoleBounds = hole, HoleCornerRadii = Corners.All(holeRadius),
    };

    public static void Register(TestRegistry t) => t.Group("style", t =>
    {
        t.Test("InsetShadow layout is the 104-byte GInsetShadow stride of gpx.wgsl", () =>
        {
            Assert.Equal(104, Unsafe.SizeOf<InsetShadow>());
        });
        WgpuChecks.Native.Register(t, false, null, Pixels);
    });

    static void Pixels(TestRegistry t)
    {
        t.Test("inset shadow paints the band inside the element and leaves the hole (blur 0)", () =>
        {
            var s = NewScene(100, 80);
            s.Insert(Quad(new Bounds(20, 20, 60, 40), Red));
            s.Insert(Inset(new Bounds(20, 20, 60, 40), new Bounds(30, 30, 40, 20), Blue, 0));
            var img = W(s, "inset-hard");
            Color(img, 50, 40, 255, 0, 0, what: "hole shows the element background");
            Color(img, 24, 40, 0, 0, 255, what: "left band");
            Color(img, 50, 24, 0, 0, 255, what: "top band");
            Color(img, 75, 55, 0, 0, 255, what: "bottom-right band");
            Color(img, 10, 40, 255, 255, 255, what: "outside the element stays untouched");
            Color(img, 85, 40, 255, 255, 255, what: "never paints past the element");
        });

        t.Test("inset shadow blur ramps across the hole edge; rounded element clips the band", () =>
        {
            var s = NewScene(120, 100);
            s.Insert(Inset(new Bounds(10, 10, 100, 80), new Bounds(30, 30, 60, 40), new Rgba(0, 0, 0, 1), 12, radius: 20));
            var img = W(s, "inset-blur");
            var edge = Px(img, 30, 50).R;          // on the hole's left edge: about half covered
            var inside = Px(img, 60, 50).R;        // hole center: almost white
            var band = Px(img, 14, 50).R;          // deep in the band: almost black
            Assert.True(edge is > 70 and < 190, $"hole edge {edge}");
            Assert.True(inside > 240, $"hole center {inside}");
            Assert.True(band < 30, $"band {band}");
            Color(img, 11, 11, 255, 255, 255, what: "outside the rounded corner");
        });

        t.Test("inset shadows are clipped to the content mask and keep paint order with quads", () =>
        {
            var s = NewScene(60, 40);
            var i = Inset(new Bounds(0, 0, 60, 40), new Bounds(20, 10, 20, 20), Blue, 0);
            i.ContentMask = new Bounds(0, 0, 30, 40);
            s.Insert(i);
            s.Insert(Quad(new Bounds(0, 0, 10, 10), Green));   // later order: on top of the band
            var img = W(s, "inset-mask");
            Color(img, 15, 35, 0, 0, 255, what: "band inside the mask");
            Color(img, 45, 35, 255, 255, 255, what: "band outside the mask");
            Color(img, 5, 5, 0, 255, 0, what: "quad painted after the inset shadow");
        });

        t.Test("checkerboard background: odd cells Color0, even cells transparent, origin at the quad", () =>
        {
            var s = NewScene(60, 60);
            var q = Quad(new Bounds(10, 10, 40, 40), Blue);
            q.Background = Background.Checkerboard(Blue, 10);
            s.Insert(q);
            var img = W(s, "checker");
            Color(img, 15, 15, 255, 255, 255, what: "cell (0,0)");
            Color(img, 25, 15, 0, 0, 255, what: "cell (1,0)");
            Color(img, 15, 25, 0, 0, 255, what: "cell (0,1)");
            Color(img, 25, 25, 255, 255, 255, what: "cell (1,1)");
            Color(img, 45, 35, 0, 0, 255, what: "cell (3,2)");
        });

        t.Test("slash pattern background: stripes along x + y, width and gap measured along x", () =>
        {
            var s = NewScene(60, 60);
            var q = Quad(new Bounds(10, 10, 40, 40), Blue);
            q.Background = Background.PatternSlash(Blue, 4, 4);
            s.Insert(q);
            var img = W(s, "slash");
            Color(img, 10, 10, 0, 0, 255, tol: 26, what: "stripe at the origin");
            Color(img, 14, 10, 255, 255, 255, tol: 26, what: "gap");
            Color(img, 10, 18, 0, 0, 255, tol: 26, what: "stripe (x + y equal)");
            Color(img, 18, 10, 0, 0, 255, tol: 26, what: "next stripe (period 8 along x)");
            Color(img, 5, 5, 255, 255, 255, what: "outside the quad");
        });

        t.Test("Oklab gradient midpoint is about #636363; the sRGB gradient stays #808080", () =>
        {
            var s = NewScene(200, 40);
            var a = Quad(new Bounds(0, 0, 200, 20), Rgba.White);
            a.Background = Background.LinearGradient(90, Rgba.Black, Rgba.White).WithColorSpace(ColorSpace.Oklab);
            var b = Quad(new Bounds(0, 20, 200, 20), Rgba.White);
            b.Background = Background.LinearGradient(90, Rgba.Black, Rgba.White);
            s.Insert(a); s.Insert(b);
            var img = W(s, "oklab");
            var ok = Px(img, 100, 10); var srgb = Px(img, 100, 30);
            Assert.True(Math.Abs(ok.R - 99) <= 6, $"Oklab mid {ok}");
            Assert.True(Math.Abs(srgb.R - 128) <= 3, $"sRGB mid {srgb}");
            Assert.True(Px(img, 1, 10).R < 8 && Px(img, 198, 10).R > 247, "Oklab ends");
            // Oklab red -> blue stays more saturated in the middle than sRGB's muddy purple: green channel ~0 and R, B both high.
            var s2 = NewScene(200, 20);
            var c = Quad(new Bounds(0, 0, 200, 20), Rgba.White);
            c.Background = Background.LinearGradient(90, Red, Blue).WithColorSpace(ColorSpace.Oklab);
            s2.Insert(c);
            var mid = Px(W(s2, "oklab-rb"), 100, 10);
            Assert.True(mid.R > 100 && mid.B > 150, $"Oklab red/blue mid {mid}");
        });
    }
}
