using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>
/// Same scene through agent A's Metal OffscreenRenderer (baseline lane) and through wgpu, compared pixel by pixel.
/// Tolerance (stated in docs/WGPU.md): per pixel, max channel difference ≤ 3 for ≥ 99.5% of pixels, and mean absolute channel
/// difference ≤ 0.5. Sprite scenes are built twice (once per atlas) so each lane samples its own atlas textures.
/// </summary>
static class ParityTests
{
    const int Threshold = 3;
    const double MaxFractionOver = 0.005, MaxMean = 0.5;

    static void Compare(string name, Func<IPlatformAtlas, Scene> build)
    {
        var metal = M(build(MR.Atlas), "parity-" + name);
        var wgpu = W(build(WR.Atlas), "parity-" + name);
        var (max, mean, over) = Diff(metal, wgpu, Threshold);
        Console.WriteLine($"    {name}: max diff {max}, mean {mean:F4}, pixels over {Threshold}: {over * 100:F3}%");
        Assert.True(over <= MaxFractionOver && mean <= MaxMean, $"{name}: wgpu differs from Metal (max {max}, mean {mean:F3}, {over * 100:F2}% > {Threshold})");
    }

    public static Scene Composite(IPlatformAtlas atlas, float scale)
    {
        int w = (int)(360 * scale), h = (int)(240 * scale);
        var s = NewScene(w, h, new Rgba(0.96f, 0.96f, 0.97f, 1), scale);
        Bounds L(float x, float y, float bw, float bh) => new Bounds(x, y, bw, bh).Scale(scale);
        s.Insert(new Shadow { Bounds = L(20, 20, 150, 90), BlurRadius = 12 * scale, CornerRadii = Corners.All(10 * scale), ContentMask = Everything, Color = new Rgba(0, 0, 0, 0.35f) });
        var card = Quad(L(20, 20, 150, 90), Rgba.White, radius: 10 * scale, border: 1 * scale, borderColor: new Rgba(0.8f, 0.8f, 0.85f, 1));
        s.Insert(card);
        var grad = Quad(L(190, 20, 150, 40), Rgba.White, radius: 6 * scale);
        grad.Background = Background.LinearGradient(90, new Rgba(0.2f, 0.4f, 0.9f, 1), new Rgba(0.9f, 0.3f, 0.5f, 1));
        s.Insert(grad);
        var grad2 = Quad(L(190, 70, 150, 40), Rgba.White, radius: 20 * scale);
        grad2.Background = Background.LinearGradient(30, new Rgba(0.1f, 0.8f, 0.4f, 0.9f), new Rgba(0.9f, 0.9f, 0.1f, 0.6f));
        s.Insert(grad2);
        var dashed = Quad(L(20, 130, 150, 50), new Rgba(1, 1, 1, 0), radius: 8 * scale, border: 2 * scale, borderColor: new Rgba(0.3f, 0.3f, 0.3f, 1));
        dashed.BorderStyle = BorderStyle.Dashed;
        s.Insert(dashed);
        var sides = Quad(L(190, 130, 150, 50), new Rgba(0.95f, 0.9f, 0.8f, 1), borderColor: new Rgba(0.8f, 0.4f, 0.1f, 1));
        sides.BorderWidths = new Edges(1, 4, 2, 8).Scale(scale);
        sides.CornerRadii = new Corners(0, 12, 4, 20).Scale(scale);
        s.Insert(sides);
        InsertText(s, atlas, "Gpx wgpu ✓ Ünïcödé 漢字 😀", 30 * scale, 60 * scale, 13, scale, new Rgba(0.1f, 0.1f, 0.15f, 1), L(25, 25, 140, 80));
        s.Insert(new Underline { Bounds = L(30, 66, 120, 1.5f), ContentMask = Everything, Color = new Rgba(0.2f, 0.4f, 0.9f, 1), Thickness = 1.5f * scale });
        s.Insert(new Underline { Bounds = L(30, 80, 120, 5), ContentMask = Everything, Color = new Rgba(0.9f, 0.2f, 0.2f, 1), Thickness = 1 * scale, Wavy = 1 });
        // clipped scroll-like column
        var clip = L(20, 190, 320, 40);
        for (int i = 0; i < 12; i++)
            s.Insert(Quad(L(20 + i * 30, 185 + (i % 3) * 8, 26, 26), new Rgba(i / 12f, 0.5f, 1 - i / 12f, 0.8f), radius: 4 * scale, mask: clip));
        return s;
    }

    public static void Register(TestRegistry t) => t.Group("parity", t =>
    {
        t.MacOnly("quads, borders, radii", NeedsMetalLane, () => Compare("quads", _ =>
        {
            var s = NewScene(120, 80);
            s.Insert(Quad(new Bounds(5, 5, 50, 30), Red, radius: 6));
            s.Insert(Quad(new Bounds(60, 5, 50, 30), new Rgba(0, 0, 1, 0.5f), radius: 15, border: 3, borderColor: Green));
            var q = Quad(new Bounds(5, 40, 105, 35), new Rgba(0.9f, 0.9f, 0.2f, 1), border: 2, borderColor: Red);
            q.BorderStyle = BorderStyle.Dashed; q.CornerRadii = new Corners(10, 0, 5, 0);
            s.Insert(q);
            return s;
        }));
        t.MacOnly("shadows", NeedsMetalLane, () => Compare("shadows", _ =>
        {
            var s = NewScene(120, 80);
            s.Insert(new Shadow { Bounds = new Bounds(15, 15, 40, 40), BlurRadius = 8, CornerRadii = Corners.All(6), ContentMask = Everything, Color = new Rgba(0, 0, 0, 0.6f) });
            s.Insert(new Shadow { Bounds = new Bounds(70, 20, 30, 30), BlurRadius = 2, ContentMask = Everything, Color = new Rgba(0.2f, 0.2f, 0.8f, 1) });
            return s;
        }));
        t.MacOnly("underlines", NeedsMetalLane, () => Compare("underlines", _ =>
        {
            var s = NewScene(120, 30);
            s.Insert(new Underline { Bounds = new Bounds(5, 5, 100, 2), ContentMask = Everything, Color = Red, Thickness = 2 });
            s.Insert(new Underline { Bounds = new Bounds(5, 12, 100, 8), ContentMask = Everything, Color = Blue, Thickness = 1.5f, Wavy = 1 });
            return s;
        }));
        t.MacOnly("text and emoji (CoreText glyphs)", NeedsMetalLane + "; " + NeedsCoreText, () => Compare("text", atlas =>
        {
            var s = NewScene(300, 60, Rgba.White, 2);
            InsertText(s, atlas, "The quick brown fox 😀 漢字", 8, 40, 12, 2, new Rgba(0.1f, 0.1f, 0.1f, 1));
            return s;
        }));
        t.Test("composite UI pixels at 2x without platform fonts", () =>
        {
            const int scale = 2;
            var size = new IntSize(80 * scale, 60 * scale);
            using var renderer = WgpuRenderer.CreateOffscreen(size, scaleFactor: scale);
            Bounds Device(float x, float y, float w, float h) => new Bounds(x, y, w, h).Scale(scale);
            var scene = NewScene(size.Width, size.Height, Rgba.White, scale);
            var bounds = Device(12, 10, 52, 40);
            scene.Insert(new Shadow { Bounds = bounds, ContentMask = Everything, BlurRadius = 5 * scale,
                CornerRadii = Corners.All(6 * scale), Color = Rgba.Black });
            var card = Quad(bounds, Blue, radius: 6 * scale, borderColor: Green);
            card.BorderWidths = new Edges(1, 3, 2, 4).Scale(scale);
            scene.Insert(card);

            var mask = Device(19, 16, 36, 24);
            var gradient = Quad(Device(19, 18, 40, 6), Red, mask: mask);
            gradient.Background = Background.LinearGradient(90, Red, Blue);
            scene.Insert(gradient);
            var tile = renderer.WgpuAtlas.Insert(AtlasTextureKind.Monochrome, new IntSize(2, 2), [255, 0, 255, 0]);
            scene.Insert(new MonochromeSprite { Bounds = Device(24, 28, 1, 1), Tile = tile, Color = Rgba.White, ContentMask = mask });
            scene.Insert(Quad(Device(32, 28, 8, 6), new Rgba(1, 0, 0, 0.5f), mask: mask));

            var image = renderer.Render(scene);
            Assert.Equal(160, image.Width);
            Assert.Equal(120, image.Height);
            Color(image, 2, 2, 255, 255, 255, what: "outside shadow");
            var shadow = Px(image, 21, 60);
            Assert.True(shadow.R < 245 && shadow.R > 0 && shadow.R == shadow.G && shadow.G == shadow.B && shadow.A == 255, $"shadow {shadow}");
            var corner = Px(image, 24, 20);
            Assert.True(corner.R == corner.G && corner.G == corner.B && corner.A == 255, $"rounded corner exposes shadow {corner}");
            foreach (var (x, y) in new[] { (72, 21), (122, 60), (72, 96), (31, 60) })
                Color(image, x, y, 0, 255, 0, what: "last device pixel of border");
            foreach (var (x, y) in new[] { (72, 22), (121, 60), (72, 95), (32, 60) })
                Color(image, x, y, 0, 0, 255, what: "first device pixel inside border");
            Color(image, 38, 40, 253, 0, 2, what: "gradient start");
            Color(image, 78, 40, 126, 0, 129, what: "gradient midpoint");
            Color(image, 109, 40, 27, 0, 228, what: "last visible gradient pixel");
            Color(image, 110, 40, 0, 0, 255, what: "overflow clipped at mask edge");
            Color(image, 48, 56, 255, 255, 255, what: "glyph stem");
            Color(image, 49, 56, 0, 0, 255, what: "transparent glyph texel");
            Color(image, 68, 60, 128, 0, 127, tol: 1, what: "half-alpha red over blue");
            var errors = WgpuContext.DrainErrors();
            Assert.True(errors.Length == 0, string.Join(" | ", errors));
        });
        t.MacOnly("composite UI scene @1x", NeedsMetalLane, () => Compare("composite1x", a => Composite(a, 1)));
        t.MacOnly("composite UI scene @2x (HiDPI)", NeedsMetalLane, () => Compare("composite2x", a => Composite(a, 2)));
    });
}
