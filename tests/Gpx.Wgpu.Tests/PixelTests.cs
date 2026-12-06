using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>Offscreen wgpu pixel tests for every primitive, clipping, ordering, alpha, HiDPI. Expected values are the same as
/// the Metal lane's own tests (tests/Gpx.Render.Tests/MetalTests.cs) so both lanes are held to one behavior.</summary>
static class PixelTests
{
    public static void Register(TestRegistry t) => t.Group("pixels", t =>
    {
        t.Test("clear color", () =>
        {
            var img = W(NewScene(16, 8, new Rgba(0.2f, 0.4f, 0.6f, 1)), "clear");
            Assert.Equal(16, img.Width); Assert.Equal(8, img.Height);
            Color(img, 0, 0, 51, 102, 153); Color(img, 15, 7, 51, 102, 153);
        });

        t.Test("quad fill exact pixel edges", () =>
        {
            var s = NewScene(40, 40);
            s.Insert(Quad(new Bounds(10, 10, 20, 20), Red));
            var img = W(s, "quad-fill");
            Color(img, 10, 10, 255, 0, 0); Color(img, 29, 29, 255, 0, 0); Color(img, 20, 20, 255, 0, 0);
            Color(img, 9, 10, 255, 255, 255); Color(img, 30, 29, 255, 255, 255); Color(img, 10, 30, 255, 255, 255);
        });

        t.Test("translucent blending is premultiplied over", () =>
        {
            var s = NewScene(20, 20, Rgba.White);
            s.Insert(Quad(new Bounds(0, 0, 20, 20), new Rgba(0, 0, 1, 0.5f)));
            var img = W(s);
            Color(img, 10, 10, 127, 127, 255, 255, 2);
        });

        t.Test("transparent clear keeps straight alpha on readback", () =>
        {
            var s = NewScene(10, 10, Rgba.Transparent);
            s.Insert(Quad(new Bounds(0, 0, 10, 10), new Rgba(1, 0, 0, 0.5f)));
            var img = W(s);
            Color(img, 5, 5, 255, 0, 0, 128, 2);
        });

        t.Test("sRGB-encoded values pass through unchanged (no linearization)", () =>
        {
            var s = NewScene(4, 4, new Rgba(0.5f, 0.5f, 0.5f, 1));
            var img = W(s);
            Color(img, 1, 1, 128, 128, 128, 255, 1);
        });

        t.Test("rounded corner antialiasing", () =>
        {
            var s = NewScene(60, 60);
            s.Insert(Quad(new Bounds(10, 10, 40, 40), Blue, radius: 12));
            var img = W(s, "rounded");
            Color(img, 10, 10, 255, 255, 255, what: "corner outside radius");
            Color(img, 30, 10, 0, 0, 255, what: "top edge middle");
            Color(img, 30, 30, 0, 0, 255, what: "center");
            var p = Px(img, 13, 13);
            Assert.True(p.R > 10 && p.R < 245, $"expected partial coverage at the arc, got {p}");
            Color(img, 16, 16, 0, 0, 255, tol: 3, what: "inside arc");
        });

        t.Test("borders: ring over background, inner fill", () =>
        {
            var s = NewScene(40, 40);
            s.Insert(Quad(new Bounds(5, 5, 30, 30), Blue, border: 4, borderColor: Red));
            var img = W(s, "border");
            Color(img, 6, 20, 255, 0, 0, what: "left border");
            Color(img, 20, 33, 255, 0, 0, what: "bottom border");
            Color(img, 20, 20, 0, 0, 255, what: "inside");
            Color(img, 9, 20, 0, 0, 255, what: "first inner pixel");
        });

        t.Test("per-side border widths", () =>
        {
            var s = NewScene(40, 40);
            var q = Quad(new Bounds(0, 0, 40, 40), Rgba.White, borderColor: Green);
            q.BorderWidths = new Edges(Top: 0, Right: 10, Bottom: 0, Left: 2);
            s.Insert(q);
            var img = W(s);
            Color(img, 1, 20, 0, 255, 0); Color(img, 2, 20, 255, 255, 255);
            Color(img, 31, 20, 0, 255, 0); Color(img, 29, 20, 255, 255, 255); Color(img, 20, 0, 255, 255, 255);
        });

        t.Test("dashed border alternates dash and gap", () =>
        {
            var s = NewScene(60, 30);
            var q = Quad(new Bounds(0, 0, 60, 30), Rgba.White, border: 2, borderColor: Red);
            q.BorderStyle = BorderStyle.Dashed;
            s.Insert(q);
            var img = W(s, "dashed");
            // top edge: dash = 4 px, gap = 4 px, starting at x = 0
            Color(img, 9, 0, 255, 0, 0, what: "dash");      // 8..11 dash (period 8: [0,4) dash, [4,8) gap)
            Color(img, 13, 0, 255, 255, 255, what: "gap");
            Color(img, 30, 15, 255, 255, 255, what: "inside");
        });

        t.Test("linear gradient 90deg goes left to right", () =>
        {
            var s = NewScene(100, 10);
            var q = Quad(new Bounds(0, 0, 100, 10), Rgba.White);
            q.Background = Background.LinearGradient(90, Red, Blue);
            s.Insert(q);
            var img = W(s, "gradient");
            var l = Px(img, 0, 5); var r = Px(img, 99, 5); var m = Px(img, 50, 5);
            Assert.True(l.R > 245 && l.B < 10, $"left {l}");
            Assert.True(r.B > 245 && r.R < 10, $"right {r}");
            Assert.True(Math.Abs(m.R - 125) < 8 && Math.Abs(m.B - 130) < 8, $"middle {m}");
        });

        t.Test("shadow: blurred falloff under the shape", () =>
        {
            var s = NewScene(80, 80);
            s.Insert(new Shadow { Bounds = new Bounds(20, 20, 40, 40), BlurRadius = 10, ContentMask = Everything, Color = new Rgba(0, 0, 0, 1), CornerRadii = Corners.All(4) });
            var img = W(s, "shadow");
            int c = Px(img, 40, 40).R, edge = Px(img, 20, 40).R, out1 = Px(img, 14, 40).R, out2 = Px(img, 8, 40).R;
            Assert.True(c < 10, $"center should be ~black, got {c}");
            Assert.True(edge > 90 && edge < 165, $"edge should be ~50% (got {edge})");
            Assert.True(out1 > edge && out2 > out1 && out2 > 240, $"monotonic falloff expected: {edge} < {out1} < {out2}");
        });

        t.Test("underline straight and wavy", () =>
        {
            var s = NewScene(80, 20);
            s.Insert(new Underline { Bounds = new Bounds(0, 2, 80, 2), ContentMask = Everything, Color = Red, Thickness = 2 });
            s.Insert(new Underline { Bounds = new Bounds(0, 8, 80, 8), ContentMask = Everything, Color = Blue, Thickness = 1.5f, Wavy = 1 });
            var img = W(s, "underline");
            Color(img, 40, 2, 255, 0, 0); Color(img, 40, 3, 255, 0, 0); Color(img, 40, 4, 255, 255, 255); Color(img, 40, 1, 255, 255, 255);
            // wavy: the stroke's row changes along x (crest at x = h/2 = 4 → y ≈ 8 + 4 + amplitude)
            int RowOfInk(int x) { int best = -1, bestR = 256; for (int y = 8; y < 16; y++) { int r = Px(img, x, y).R; if (r < bestR) { bestR = r; best = y; } } return best; }
            int y1 = RowOfInk(4), y2 = RowOfInk(12);
            Assert.True(Math.Abs(y1 - y2) >= 3, $"wavy line should move vertically: row {y1} at x=4 vs {y2} at x=12");
        });

        t.Test("content mask clips every primitive kind", () =>
        {
            var s = NewScene(60, 60);
            var mask = new Bounds(10, 10, 20, 20);
            s.Insert(new Shadow { Bounds = new Bounds(0, 0, 60, 60), BlurRadius = 0, ContentMask = mask, Color = Green });
            s.Insert(Quad(new Bounds(0, 0, 60, 60), Red, mask: mask));
            s.Insert(new Underline { Bounds = new Bounds(0, 15, 60, 2), ContentMask = mask, Color = Blue, Thickness = 2 });
            var px = new byte[60 * 60]; Array.Fill(px, (byte)255);
            var tile = WR.WgpuAtlas.Insert(AtlasTextureKind.Monochrome, new IntSize(60, 60), px);
            s.Insert(new MonochromeSprite { Bounds = new Bounds(0, 40, 60, 10), ContentMask = new Bounds(10, 40, 5, 10), Color = Blue, Tile = tile });
            var img = W(s, "mask");
            Color(img, 9, 20, 255, 255, 255, what: "left of mask"); Color(img, 30, 20, 255, 255, 255, what: "right of mask (half-open)");
            Color(img, 10, 10, 255, 0, 0, what: "mask origin"); Color(img, 29, 29, 255, 0, 0, what: "mask last pixel");
            Color(img, 20, 15, 0, 0, 255, what: "underline inside"); Color(img, 35, 15, 255, 255, 255, what: "underline outside");
            Color(img, 12, 45, 0, 0, 255, what: "sprite inside"); Color(img, 20, 45, 255, 255, 255, what: "sprite outside");
        });

        t.Test("z-order across kinds follows paint order", () =>
        {
            var s = NewScene(40, 40);
            var px = new byte[20 * 20]; Array.Fill(px, (byte)255);
            var tile = WR.WgpuAtlas.Insert(AtlasTextureKind.Monochrome, new IntSize(20, 20), px);
            s.Insert(Quad(new Bounds(0, 0, 30, 30), Red));                                                                 // 0
            s.Insert(new MonochromeSprite { Bounds = new Bounds(10, 10, 20, 20), ContentMask = Everything, Color = Green, Tile = tile }); // 1
            s.Insert(Quad(new Bounds(20, 20, 20, 20), Blue));                                                              // 2
            s.Insert(new Shadow { Bounds = new Bounds(25, 0, 10, 10), ContentMask = Everything, Color = new Rgba(0, 0, 0, 1) });     // 3
            var batches = s.Batches().Count();
            var img = W(s, "zorder");
            Assert.Equal(4, batches);
            Assert.Equal(4, WR.LastBatchCount);
            Color(img, 5, 5, 255, 0, 0, what: "quad 0");
            Color(img, 15, 15, 0, 255, 0, what: "sprite over quad");
            Color(img, 25, 25, 0, 0, 255, what: "quad 2 over sprite");
            Color(img, 30, 5, 0, 0, 0, what: "shadow over quad 0");
        });

        t.Test("monochrome sprite: A8 coverage tinted", () =>
        {
            var px = new byte[4 * 2] { 255, 128, 0, 255, 255, 255, 255, 255 };
            var tile = WR.WgpuAtlas.Insert(AtlasTextureKind.Monochrome, new IntSize(4, 2), px);
            var s = NewScene(8, 4, Rgba.White);
            s.Insert(new MonochromeSprite { Bounds = new Bounds(2, 1, 4, 2), ContentMask = Everything, Color = Blue, Tile = tile });
            var img = W(s);
            Color(img, 2, 1, 0, 0, 255); Color(img, 3, 1, 127, 127, 255, tol: 3); Color(img, 4, 1, 255, 255, 255); Color(img, 5, 2, 0, 0, 255);
        });

        t.Test("polychrome sprite: premultiplied BGRA, opacity, grayscale, rounded corners", () =>
        {
            // 8x8 opaque pure red tile (BGRA: 0,0,255,255)
            var px = new byte[8 * 8 * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = 0; px[i + 1] = 0; px[i + 2] = 255; px[i + 3] = 255; }
            var tile = WR.WgpuAtlas.Insert(AtlasTextureKind.Polychrome, new IntSize(8, 8), px);
            var s = NewScene(40, 20, Rgba.White);
            s.Insert(new PolychromeSprite { Bounds = new Bounds(0, 0, 8, 8), ContentMask = Everything, Tile = tile, Opacity = 1 });
            s.Insert(new PolychromeSprite { Bounds = new Bounds(10, 0, 8, 8), ContentMask = Everything, Tile = tile, Opacity = 0.5f });
            s.Insert(new PolychromeSprite { Bounds = new Bounds(20, 0, 8, 8), ContentMask = Everything, Tile = tile, Opacity = 1, Grayscale = 1 });
            s.Insert(new PolychromeSprite { Bounds = new Bounds(0, 10, 8, 8), ContentMask = Everything, Tile = tile, Opacity = 1, CornerRadii = Corners.All(4) });
            var img = W(s, "poly");
            Color(img, 4, 4, 255, 0, 0, what: "opaque");
            Color(img, 14, 4, 255, 127, 127, tol: 3, what: "opacity 0.5 over white");
            Color(img, 24, 4, 54, 54, 54, tol: 3, what: "grayscale (Rec.709 luma of red)");
            Color(img, 0, 10, 255, 255, 255, tol: 40, what: "rounded corner cut");
            Color(img, 4, 14, 255, 0, 0, what: "rounded center");
        });

        t.Test("HiDPI scale 2: device-pixel geometry", () =>
        {
            var s = NewScene(80, 80, Rgba.White, scale: 2);
            s.Insert(Quad(new Bounds(10, 10, 20, 20).Scale(2), Red, radius: 4 * 2, border: 1 * 2, borderColor: Blue));
            var img = W(s, "hidpi");
            Assert.Equal(80, img.Width);
            Assert.Equal(2f, WR.ScaleFactor);
            Color(img, 40, 20, 0, 0, 255, what: "2 px border (device) row 1");
            Color(img, 40, 21, 0, 0, 255, what: "2 px border (device) row 2");
            Color(img, 40, 22, 255, 0, 0, what: "fill starts after 2 device px");
            Color(img, 40, 19, 255, 255, 255, what: "above quad");
            Color(img, 19, 40, 255, 255, 255, what: "left of quad");
            Color(img, 59, 40, 0, 0, 255, what: "right border last pixel");
            Color(img, 60, 40, 255, 255, 255, what: "right of quad");
        });

        t.MacOnly("real CoreText glyphs through the wgpu atlas", H.NeedsCoreText, () =>
        {
            var s = NewScene(200, 50, Rgba.White, scale: 2);
            InsertText(s, WR.Atlas, "Hg Ab 123", 10, 34, 14, 2, Rgba.Black);
            Assert.True(s.MonochromeSprites.Count >= 7, $"expected glyph sprites, got {s.MonochromeSprites.Count}");
            var img = W(s, "glyphs");
            int dark = 0, mid = 0;
            for (int i = 0; i < img.Pixels.Length; i += 4) { int v = img.Pixels[i]; if (v < 60) dark++; else if (v < 200) mid++; }
            Assert.True(dark > 150, $"expected solid glyph stems, got {dark} dark px");
            Assert.True(mid > 30, $"expected antialiased edges, got {mid} mid-tone px");
            // H stem: the first glyph's raster starts near x=10; some column in [10,20) must be dark at mid-height of a cap.
            bool stem = false;
            for (int x = 10; x < 22 && !stem; x++) if (Px(img, x, 25).R < 60) stem = true;
            Assert.True(stem, "no dark H stem found");
        });

        t.MacOnly("emoji (color glyph) through the polychrome atlas", H.NeedsCoreText, () =>
        {
            var s = NewScene(80, 60, Rgba.White, scale: 2);
            InsertText(s, WR.Atlas, "😀", 10, 44, 18, 2, Rgba.Black);
            Assert.True(s.PolychromeSprites.Count == 1, $"expected 1 emoji sprite, got {s.PolychromeSprites.Count}");
            var img = W(s, "emoji");
            int colored = 0;
            for (int i = 0; i < img.Pixels.Length; i += 4) { var (r, g, b) = (img.Pixels[i], img.Pixels[i + 1], img.Pixels[i + 2]); if (r > 180 && g > 120 && b < 90) colored++; }
            Assert.True(colored > 100, $"expected yellow-ish emoji pixels, got {colored}");
        });

        t.Test("synthetic polychrome glyph blends four BGRA quadrants", () =>
        {
            // Opaque red, opaque blue, half-alpha red, and transparent. Each texel is a quadrant.
            var tile = WR.WgpuAtlas.Insert(AtlasTextureKind.Polychrome, new IntSize(2, 2),
                [0, 0, 255, 255, 255, 0, 0, 255, 0, 0, 128, 128, 0, 0, 0, 0]);
            var scene = NewScene(6, 6, Green);
            scene.Insert(new PolychromeSprite { Bounds = new Bounds(2, 2, 2, 2), ContentMask = Everything, Tile = tile, Opacity = 1 });
            var image = W(scene, "synthetic-polychrome");
            Color(image, 2, 2, 255, 0, 0, tol: 0);
            Color(image, 3, 2, 0, 0, 255, tol: 0);
            Color(image, 2, 3, 128, 127, 0, tol: 0);
            Color(image, 3, 3, 0, 255, 0, tol: 0);
            Color(image, 1, 2, 0, 255, 0, tol: 0);
        });

        t.Test("resize offscreen target", () =>
        {
            var a = W(NewScene(30, 20, Red));
            var b = W(NewScene(70, 10, Blue));
            Assert.Equal(30, a.Width); Assert.Equal(70, b.Width); Assert.Equal(10, b.Height);
            Color(b, 69, 9, 0, 0, 255);
        });

        t.Test("10k quads in one frame (instance buffer growth)", () =>
        {
            var s = NewScene(500, 400);
            for (int i = 0; i < 10_000; i++) s.Insert(Quad(new Bounds(i % 100 * 5, i / 100 * 4, 4, 3), new Rgba((i % 7) / 7f, 0.3f, 0.6f, 1), radius: 1));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var img = W(s);
            Console.WriteLine($"    10k quads render+readback {sw.Elapsed.TotalMilliseconds:F1} ms, encode {WR.LastCpuMs:F2} ms");
            Color(img, 2, 1, 0, 77, 153, tol: 2);
            Color(img, 497, 397, (int)MathF.Round(9999 % 7 / 7f * 255), 77, 153, tol: 2);
        });
    });
}
