using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>Offscreen Metal pixel tests (real pipelines, offscreen MTLTexture, blit readback). No window, no permissions.</summary>
static class MetalTests
{
    static readonly Rgba Red = new(1, 0, 0, 1), Blue = new(0, 0, 1, 1), Green = new(0, 1, 0, 1);

    public static void Register(TestRegistry t) => t.Group("metal", t =>
    {
#if !GPX_STANDALONE
        t.Test("atlas page sizing preserves shared pages and fits dedicated images", () =>
        {
            Assert.Equal(new IntSize(1024, 1024), MetalAtlas.PageSizeFor(new(1023, 1023)));
            IntSize[] sizes = [new(1024, 768), new(1024, 1024), new(1025, 16), new(1920, 1080), new(2100, 100), new(3000, 2000), new(6000, 4000), new(9000, 200), new(16383, 16383)];
            foreach (var size in sizes)
                Assert.Equal(new IntSize(size.Width + 1, size.Height + 1), MetalAtlas.PageSizeFor(size));
        });
#endif

        t.Test("device", () => Assert.True(H.Renderer.Context.DeviceName.Length > 0, "no device name"));

        t.Test("clear color", () =>
        {
            var img = H.Metal(H.NewScene(16, 8, new Rgba(0.2f, 0.4f, 0.6f, 1)), "clear");
            Assert.Equal(16, img.Width); Assert.Equal(8, img.Height);
            H.Color(img, 0, 0, 51, 102, 153); H.Color(img, 15, 7, 51, 102, 153);
        });

        t.Test("quad fill exact pixel edges", () =>
        {
            var s = H.NewScene(40, 40);
            s.Insert(H.Quad(new Bounds(10, 10, 20, 20), Red));
            var img = H.Metal(s, "quad-fill");
            H.Color(img, 10, 10, 255, 0, 0); H.Color(img, 29, 29, 255, 0, 0); H.Color(img, 20, 20, 255, 0, 0);
            H.Color(img, 9, 10, 255, 255, 255); H.Color(img, 30, 29, 255, 255, 255); H.Color(img, 10, 30, 255, 255, 255);
        });

        t.Test("translucent blending is premultiplied over", () =>
        {
            var s = H.NewScene(20, 20, Rgba.White);
            s.Insert(H.Quad(new Bounds(0, 0, 20, 20), new Rgba(0, 0, 1, 0.5f)));
            var img = H.Metal(s);
            H.Color(img, 10, 10, 127, 127, 255, 255, 2);
        });

        t.Test("transparent clear keeps straight alpha", () =>
        {
            var s = H.NewScene(10, 10, Rgba.Transparent);
            s.Insert(H.Quad(new Bounds(0, 0, 10, 10), new Rgba(1, 0, 0, 0.5f)));
            var img = H.Metal(s);
            H.Color(img, 5, 5, 255, 0, 0, 128, 2);
        });

        t.Test("rounded corner antialiasing", () =>
        {
            var s = H.NewScene(60, 60);
            s.Insert(H.Quad(new Bounds(10, 10, 40, 40), Blue, radius: 12));
            var img = H.Metal(s, "rounded");
            H.Color(img, 10, 10, 255, 255, 255, what: "corner outside radius");
            H.Color(img, 30, 10, 0, 0, 255, what: "top edge middle");
            H.Color(img, 30, 30, 0, 0, 255, what: "center");
            // On the 45° diagonal the arc crosses at 12 - 12/√2 ≈ 3.5 px from the corner: pixel (13,13) is cut by the edge.
            var p = H.Px(img, 13, 13);
            Assert.True(p.R > 10 && p.R < 245, $"expected partial coverage at the arc, got {p}");
            H.Color(img, 16, 16, 0, 0, 255, tol: 3, what: "inside arc");
        });

        t.Test("borders: ring over background, inner fill", () =>
        {
            var s = H.NewScene(40, 40);
            s.Insert(H.Quad(new Bounds(5, 5, 30, 30), Blue, border: 4, borderColor: Red));
            var img = H.Metal(s, "border");
            H.Color(img, 6, 20, 255, 0, 0, what: "left border");
            H.Color(img, 20, 33, 255, 0, 0, what: "bottom border");
            H.Color(img, 20, 20, 0, 0, 255, what: "inside");
            H.Color(img, 9, 20, 0, 0, 255, what: "first inner pixel");
        });

        t.Test("per-side border widths", () =>
        {
            var s = H.NewScene(40, 40);
            var q = H.Quad(new Bounds(0, 0, 40, 40), Rgba.White, borderColor: Green);
            q.BorderWidths = new Edges(Top: 0, Right: 10, Bottom: 0, Left: 2);
            s.Insert(q);
            var img = H.Metal(s);
            H.Color(img, 1, 20, 0, 255, 0); H.Color(img, 2, 20, 255, 255, 255);
            H.Color(img, 31, 20, 0, 255, 0); H.Color(img, 29, 20, 255, 255, 255); H.Color(img, 20, 0, 255, 255, 255);
        });

        t.Test("dashed border has gaps", () =>
        {
            var s = H.NewScene(60, 20, Rgba.White);
            var q = H.Quad(new Bounds(0, 0, 60, 20), Rgba.White, border: 2, borderColor: Rgba.Black);
            q.BorderStyle = BorderStyle.Dashed;
            s.Insert(q);
            var img = H.Metal(s, "dashed");
            int dark = 0, light = 0;
            for (int x = 6; x < 54; x++) { if (H.Px(img, x, 0).R < 60) dark++; else if (H.Px(img, x, 0).R > 200) light++; }
            Assert.True(dark > 10 && light > 10, $"top edge should alternate (dark={dark}, light={light})");
        });

        t.Test("linear gradient direction", () =>
        {
            var s = H.NewScene(100, 10);
            var q = H.Quad(new Bounds(0, 0, 100, 10), Rgba.Black);
            q.Background = Background.LinearGradient(90, Red, Blue);   // left → right
            s.Insert(q);
            var img = H.Metal(s, "gradient");
            var l = H.Px(img, 0, 5); var r = H.Px(img, 99, 5); var m = H.Px(img, 50, 5);
            Assert.True(l.R > 245 && l.B < 10, $"left {l}"); Assert.True(r.B > 245 && r.R < 10, $"right {r}");
            Assert.True(Math.Abs(m.R - 127) < 6 && Math.Abs(m.B - 127) < 6, $"middle {m}");
            var s2 = H.NewScene(10, 100);
            q.Bounds = new Bounds(0, 0, 10, 100); q.Background = Background.LinearGradient(0, Red, Blue);   // bottom → top
            s2.Insert(q);
            var img2 = H.Metal(s2);
            Assert.True(H.Px(img2, 5, 99).R > 245 && H.Px(img2, 5, 0).B > 245, "angle 0 runs bottom (from) to top (to)");
        });

        t.Test("content mask clips every kind", () =>
        {
            var s = H.NewScene(40, 40);
            var mask = new Bounds(10, 10, 10, 10);
            s.Insert(new Shadow { Bounds = new Bounds(0, 0, 40, 40), BlurRadius = 0, ContentMask = mask, Color = Rgba.Black });
            s.Insert(H.Quad(new Bounds(0, 0, 40, 40), Red, mask: mask));
            s.Insert(new Underline { Bounds = new Bounds(0, 14, 40, 2), ContentMask = mask, Color = Blue, Thickness = 2 });
            var img = H.Metal(s, "clip");
            H.Color(img, 9, 15, 255, 255, 255); H.Color(img, 20, 15, 255, 255, 255); H.Color(img, 15, 9, 255, 255, 255);
            H.Color(img, 15, 20, 255, 255, 255);
            H.Color(img, 10, 10, 255, 0, 0); H.Color(img, 19, 19, 255, 0, 0); H.Color(img, 15, 14, 0, 0, 255);
        });

        t.Test("shadow is blurred and fades outward", () =>
        {
            var s = H.NewScene(80, 80);
            s.Insert(new Shadow { Bounds = new Bounds(20, 20, 40, 40), BlurRadius = 10, ContentMask = H.Everything, Color = Rgba.Black, CornerRadii = Corners.All(4) });
            var img = H.Metal(s, "shadow");
            int center = H.Px(img, 40, 40).R, edge = H.Px(img, 20, 40).R, outside = H.Px(img, 12, 40).R, far = H.Px(img, 2, 40).R;
            Assert.True(center < 5, $"center should be dark ({center})");
            Assert.True(edge > 100 && edge < 155, $"edge ≈ 50% ({edge})");
            Assert.True(outside > edge && outside < 250, $"outside lighter but still shaded ({outside})");
            Assert.True(far > 250, $"far away untouched ({far})");
            int top = H.Px(img, 40, 20).R, above = H.Px(img, 40, 2).R;
            Assert.True(top > 100 && top < 155, $"top edge ≈ 50% ({top})");
            Assert.True(above > 250, $"far above untouched ({above})");
        });

        t.Test("underline straight and wavy", () =>
        {
            var s = H.NewScene(60, 30);
            s.Insert(new Underline { Bounds = new Bounds(0, 2, 60, 2), ContentMask = H.Everything, Color = Rgba.Black, Thickness = 2 });
            s.Insert(new Underline { Bounds = new Bounds(0, 14, 60, 8), ContentMask = H.Everything, Color = Red, Thickness = 2, Wavy = 1 });
            var img = H.Metal(s, "underline");
            H.Color(img, 30, 2, 0, 0, 0); H.Color(img, 30, 3, 0, 0, 0); H.Color(img, 30, 4, 255, 255, 255);
            // Wavy: the red line passes different rows at different x.
            int RowOfMaxRed(int x) { int best = -1, bv = -1; for (int y = 14; y < 22; y++) { var p = H.Px(img, x, y); int v = p.R - p.G; if (v > bv) { bv = v; best = y; } } return best; }
            var rows = new HashSet<int>(); for (int x = 0; x < 60; x += 2) rows.Add(RowOfMaxRed(x));
            Assert.True(rows.Count >= 3, $"wavy underline should span several rows, got {string.Join(",", rows)}");
        });

        t.Test("z-order across kinds follows paint order", () =>
        {
            var s = H.NewScene(30, 30);
            s.Insert(H.Quad(new Bounds(0, 0, 20, 20), Red));                                     // 0
            s.Insert(new Shadow { Bounds = new Bounds(5, 5, 20, 20), ContentMask = H.Everything, Color = Blue });  // 1 (over red)
            s.Insert(H.Quad(new Bounds(10, 10, 20, 20), Green));                                 // 2 (over shadow)
            s.Insert(new Underline { Bounds = new Bounds(0, 12, 30, 2), ContentMask = H.Everything, Color = Rgba.Black, Thickness = 2 }); // 3
            var img = H.Metal(s, "zorder");
            H.Color(img, 2, 2, 255, 0, 0); H.Color(img, 7, 7, 0, 0, 255); H.Color(img, 15, 15, 0, 255, 0); H.Color(img, 15, 12, 0, 0, 0);
            Assert.Equal(4, H.Renderer.LastBatchCount, "4 batches");
        });

        t.Test("monochrome glyph sprite coverage", () =>
        {
            var font = H.Text.ResolveFont(new Font(Font.SystemUi, FontWeight.Bold));
            var glyph = H.Text.GlyphForChar(font, 'H') ?? throw new AssertionException("no glyph for H");
            var (tile, rb) = H.GlyphTile(font, glyph, 32, 1, false) ?? throw new AssertionException("no tile");
            var s = H.NewScene(48, 48);
            var origin = new Point(8, 38);
            s.Insert(new MonochromeSprite
            {
                Bounds = new Bounds(origin.X + rb.X, origin.Y + rb.Y, rb.Width, rb.Height), ContentMask = H.Everything,
                Color = Blue, Tile = tile,
            });
            var img = H.Metal(s, "glyph");
            int blue = 0, partial = 0;
            for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++)
            { var p = H.Px(img, x, y); if (p.R < 10 && p.B > 245) blue++; else if (p.R < 245 && p.B > 245) partial++; }
            Assert.True(blue > 60, $"solid glyph pixels: {blue}");
            Assert.True(partial > 5, $"antialiased glyph pixels: {partial}");
            // The H's crossbar gap: above the bar between the stems is background.
            Assert.True(H.Px(img, (int)origin.X + (int)(rb.X + rb.Width / 2), (int)origin.Y - 20).R > 200, "counter of H is empty");
        });

        t.Test("emoji polychrome sprite has color", () =>
        {
            var line = H.Text.LayoutLine("😀", 32, [new FontRun(2, H.Text.ResolveFont(new Font(Font.SystemUi)))]);
            var g = line.Runs.SelectMany(r => r.Glyphs.Select(gl => (r.FontId, gl))).Single();
            Assert.True(g.gl.IsEmoji, "😀 should be shaped as emoji");
            var (tile, rb) = H.GlyphTile(g.FontId, g.gl.Id, 32, 1, true) ?? throw new AssertionException("no emoji tile");
            Assert.Equal(AtlasTextureKind.Polychrome, tile.TextureId.Kind);
            var s = H.NewScene(48, 48);
            s.Insert(new PolychromeSprite
            {
                Bounds = new Bounds(4 + rb.X, 38 + rb.Y, rb.Width, rb.Height), ContentMask = H.Everything, Opacity = 1, Tile = tile,
            });
            var img = H.Metal(s, "emoji");
            int yellowish = 0;
            for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++) { var p = H.Px(img, x, y); if (p.R > 200 && p.G > 140 && p.B < 100) yellowish++; }
            Assert.True(yellowish > 50, $"expected yellow emoji pixels, got {yellowish}");
            // grayscale flag removes chroma
            var s2 = H.NewScene(48, 48);
            s2.Insert(new PolychromeSprite { Bounds = new Bounds(4 + rb.X, 38 + rb.Y, rb.Width, rb.Height), ContentMask = H.Everything, Opacity = 1, Grayscale = 1, Tile = tile });
            var img2 = H.Metal(s2);
            for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++) { var p = H.Px(img2, x, y); Assert.True(Math.Abs(p.R - p.B) <= 2, $"gray at {x},{y}: {p}"); }
        });

        t.Test("polychrome opacity and rounded corners", () =>
        {
            var pixels = new byte[16 * 16 * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 255; pixels[i + 1] = 0; pixels[i + 2] = 0; pixels[i + 3] = 255; } // BGRA blue
            var tile = H.Renderer.Atlas.Insert(AtlasTextureKind.Polychrome, new IntSize(16, 16), pixels);
            var s = H.NewScene(16, 16, Rgba.White);
            s.Insert(new PolychromeSprite { Bounds = new Bounds(0, 0, 16, 16), ContentMask = H.Everything, Opacity = 0.5f, CornerRadii = Corners.All(8), Tile = tile });
            var img = H.Metal(s);
            H.Color(img, 8, 8, 127, 127, 255, tol: 3, what: "50% blue over white");
            H.Color(img, 0, 0, 255, 255, 255, what: "corner cut");
        });

        t.Test("HiDPI scale 2 renders device pixels", () =>
        {
            float scale = 2;
            var s = H.NewScene(40, 40, Rgba.White, scale);
            s.Insert(H.Quad(new Bounds(5, 5, 10, 10).Scale(scale), Red, radius: 2 * scale));
            var img = H.Metal(s, "hidpi");
            Assert.Equal(40, img.Width);
            H.Color(img, 11, 20, 255, 0, 0); H.Color(img, 28, 20, 255, 0, 0); H.Color(img, 9, 20, 255, 255, 255); H.Color(img, 30, 20, 255, 255, 255);
            // HiDPI glyph: raster bounds scale with the factor.
            var font = H.Text.ResolveFont(new Font(Font.SystemUi));
            var g = H.Text.GlyphForChar(font, 'M')!.Value;
            var b1 = H.Text.GlyphRasterBounds(new RenderGlyphParams(font, g, 16, 0, 0, 1, false));
            var b2 = H.Text.GlyphRasterBounds(new RenderGlyphParams(font, g, 16, 0, 0, 2, false));
            Assert.True(b2.Height >= 2 * b1.Height - 3 && b2.Width >= 2 * b1.Width - 3, $"@2x {b2} vs @1x {b1}");
        });

        t.Test("many quads in one instanced batch", () =>
        {
            var s = H.NewScene(100, 100, Rgba.Black);
            for (int y = 0; y < 100; y += 2) for (int x = 0; x < 100; x += 2) s.Insert(H.Quad(new Bounds(x, y, 1, 1), Rgba.White));
            var img = H.Metal(s);
            Assert.Equal(1, H.Renderer.LastBatchCount);
            H.Color(img, 0, 0, 255, 255, 255); H.Color(img, 1, 0, 0, 0, 0); H.Color(img, 98, 98, 255, 255, 255); H.Color(img, 99, 99, 0, 0, 0);
        });

        t.Test("atlas packs without overlap and grows", () =>
        {
            var atlas = H.Renderer.Atlas;
            int before = atlas.TextureCount(AtlasTextureKind.Monochrome);
            var tiles = new List<AtlasTile>();
            var rnd = new Random(7);
            for (int i = 0; i < 1200; i++)
            {
                int w = rnd.Next(4, 60), h = rnd.Next(4, 60);
                tiles.Add(atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(w, h), new byte[w * h]));
            }
            foreach (var group in tiles.GroupBy(t => t.TextureId.Index))
            {
                var list = group.ToList();
                for (int i = 0; i < list.Count; i++)
                {
                    var a = list[i].Bounds;
                    Assert.True(a.X >= 0 && a.Y >= 0 && a.X + a.Width <= MetalAtlas.TextureSize && a.Y + a.Height <= MetalAtlas.TextureSize, $"tile in texture {a}");
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        var b = list[j].Bounds;
                        bool overlap = a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
                        Assert.False(overlap, $"tiles overlap: {a} {b}");
                    }
                }
            }
            Assert.True(atlas.TextureCount(AtlasTextureKind.Monochrome) > before, "1200 random tiles should need a new texture");
            var big = atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(1500, 20), new byte[1500 * 20]);
            Assert.Equal(1500, big.Bounds.Width);
        });

        t.Test("glyph cache hit returns same tile", () =>
        {
            var font = H.Text.ResolveFont(new Font(Font.SystemUi));
            var g = H.Text.GlyphForChar(font, 'x')!.Value;
            var a = H.GlyphTile(font, g, 14, 2, false)!.Value.Tile;
            var b = H.GlyphTile(font, g, 14, 2, false)!.Value.Tile;
            Assert.Equal(a, b);
            var space = H.Text.GlyphForChar(font, ' ')!.Value;
            Assert.Null(H.GlyphTile(font, space, 14, 2, false), "space has no tile");
        });

        t.Test("metal vs coregraphics agreement", () =>
        {
            var s = H.NewScene(120, 90, new Rgba(0.95f, 0.95f, 0.97f, 1));
            s.Insert(H.Quad(new Bounds(5, 5, 50, 30), Red));
            s.Insert(H.Quad(new Bounds(60, 5, 50, 30), Blue, radius: 8));
            s.Insert(H.Quad(new Bounds(5, 40, 50, 40), new Rgba(1, 1, 0, 1), radius: 6, border: 3, borderColor: Rgba.Black));
            var g = H.Quad(new Bounds(60, 40, 50, 40), Rgba.Black); g.Background = Background.LinearGradient(90, Red, Blue); s.Insert(g);
            s.Insert(H.Quad(new Bounds(0, 0, 120, 90), new Rgba(0, 0.5f, 0, 0.3f), mask: new Bounds(20, 20, 30, 30)));
            s.Insert(new Underline { Bounds = new Bounds(10, 85, 100, 2), ContentMask = H.Everything, Color = Rgba.Black, Thickness = 2 });
            var font = H.Text.ResolveFont(new Font(Font.SystemUi));
            var line = H.Text.LayoutLine("Gpx", 20, [new FontRun(3, font)]);
            foreach (var run in line.Runs)
                foreach (var gl in run.Glyphs)
                    if (H.GlyphTile(run.FontId, gl.Id, 20, 1, false) is { } t2)
                        s.Insert(new MonochromeSprite { Bounds = new Bounds(70 + gl.Position.X + t2.Raster.X, 30 + t2.Raster.Y, t2.Raster.Width, t2.Raster.Height), ContentMask = H.Everything, Color = Rgba.White, Tile = t2.Tile });
            var metal = H.Metal(s, "agreement"); var cg = H.Cg(s, "agreement");
            var (mean, over) = H.Diff(metal, cg, 48);
            Assert.True(mean < 1.5, $"mean abs diff {mean:F3}");
            Assert.True(over < 0.02, $"{over:P2} of pixels differ by more than 48");
            H.Color(cg, 10, 10, 255, 0, 0, what: "cg solid");
        });

        t.Test("shadow agreement metal vs cg (loose)", () =>
        {
            var s = H.NewScene(80, 80);
            s.Insert(new Shadow { Bounds = new Bounds(20, 20, 40, 40), BlurRadius = 8, ContentMask = H.Everything, Color = new Rgba(0, 0, 0, 0.6f) });
            var (mean, _) = H.Diff(H.Metal(s, "shadow-agree"), H.Cg(s, "shadow-agree"), 40);
            Assert.True(mean < 4, $"shadow mean diff {mean:F2}");
        });

        t.Test("IRenderer offscreen adapters (metal + coregraphics)", () =>
        {
            foreach (var cg in new[] { false, true })
            {
                using var r = new NativeRendererFactory(cg).CreateOffscreen(new IntSize(20, 20), 1);
                Assert.Equal(cg ? "coregraphics" : "metal", r.Info.Renderer);
                Assert.Equal(cg, r.Info.IsSoftware);
                var s = new Scene { ClearColor = Rgba.White };
                s.Insert(H.Quad(new Bounds(5, 5, 10, 10), Red));
                r.Draw(s);
                var img = r.Capture() ?? throw new AssertionException("no capture");
                H.Color(img, 10, 10, 255, 0, 0); H.Color(img, 2, 2, 255, 255, 255);
            }
            var info = H.Renderer.Context.Info;
            Assert.True(info.Backend == "Metal" && info.Adapter.Length > 0 && !info.IsSoftware, info.ToString());
        });

        t.Test("gpu timing reported", () =>
        {
            var s = H.NewScene(64, 64); s.Insert(H.Quad(new Bounds(0, 0, 64, 64), Red));
            H.Metal(s);
            var st = H.Renderer.LastStats;
            Assert.True(st.GpuEnd >= st.GpuStart && st.GpuStart > 0, $"gpu {st.GpuStart}..{st.GpuEnd}");
        });
    });
}
