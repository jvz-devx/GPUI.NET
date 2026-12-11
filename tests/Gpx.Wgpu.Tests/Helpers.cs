using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

static class H
{
    static WgpuRenderer? s_wgpu;
    static OffscreenRenderer? s_metal;
    static MacTextSystem? s_text;
    /// <summary>One long-lived offscreen wgpu renderer (resized per scene).</summary>
    public static WgpuRenderer WR => s_wgpu ??= WgpuRenderer.CreateOffscreen(new IntSize(64, 64), 1);
    public static OffscreenRenderer MR => s_metal ??= new OffscreenRenderer();
    public static MacTextSystem Text => s_text ??= new MacTextSystem();
    /// <summary>Disposes the shared offscreen renderer (lifecycle tests); the next access creates a new one.</summary>
    public static void ResetWgpu() { s_wgpu?.Dispose(); s_wgpu = null; WgpuContext.ResetVulkanDemotion(); }
    public static string? DumpDir = Environment.GetEnvironmentVariable("GPX_RENDER_DUMP");
    public static readonly Rgba Red = new(1, 0, 0, 1), Blue = new(0, 0, 1, 1), Green = new(0, 1, 0, 1);

    public static Scene NewScene(int w, int h, Rgba? clear = null, float scale = 1)
        => new() { ViewportSize = new IntSize(w, h), ClearColor = clear ?? Rgba.White, ScaleFactor = scale };

    public static Bounds Everything => new(-1e6f, -1e6f, 2e6f, 2e6f);

    // Lane TX1: what exists only on macOS. A's Metal OffscreenRenderer (MR) and the CoreText text system (Text) both live in
    // gpx_native; off macOS a test that needs them is a SKIP with the reason instead of a DllNotFoundException.
    public const string NeedsMetalLane = "macOS only: compares with A's Metal OffscreenRenderer (gpx_native)";
    public const string NeedsCoreText = "macOS only: glyphs come from CoreText (MacTextSystem, gpx_native)";
    public static bool IsMac => OperatingSystem.IsMacOS();

    /// <summary>Registers body on macOS; elsewhere a SKIP with reason.</summary>
    public static void MacOnly(this TestRegistry t, string name, string reason, Action body)
    {
        if (IsMac) t.Test(name, body); else t.Skip(name, reason);
    }

    /// <summary>Off macOS (no CoreText): one synthetic monochrome (A8) and one polychrome (BGRA) tile through the atlas, inserted as
    /// sprites, so the sprite pipelines and atlas textures still take part. Tiles are keyed by seed (distinct per call site).</summary>
    public static void InsertSyntheticSprites(Scene s, IPlatformAtlas atlas, int seed, float x, float y)
    {
        foreach (var emoji in new[] { false, true })
        {
            const int Side = 8;
            var p = new RenderGlyphParams(new FontId(-1000 - seed), new GlyphId((uint)seed), 10, 0, 0, 1, emoji);
            var tile = atlas.GetOrInsertWith(new AtlasKey(emoji ? AtlasTextureKind.Polychrome : AtlasTextureKind.Monochrome, p), () =>
            {
                var px = new byte[Side * Side * (emoji ? 4 : 1)];
                for (int i = 0; i < px.Length; i++) px[i] = (byte)(emoji ? (i % 4 == 3 ? 255 : (i * 37 + seed) & 0xFF) : (i * 29 + seed) & 0xFF);
                return (new IntSize(Side, Side), px);
            });
            if (tile is not { } t) continue;
            var b = new Bounds(x + (emoji ? Side + 2 : 0), y, Side, Side);
            if (emoji) s.Insert(new PolychromeSprite { Bounds = b, ContentMask = Everything, Tile = t, Opacity = 1 });
            else s.Insert(new MonochromeSprite { Bounds = b, ContentMask = Everything, Color = Rgba.Black, Tile = t });
        }
    }

    public static Quad Quad(Bounds b, Rgba color, float radius = 0, Bounds? mask = null, float border = 0, Rgba? borderColor = null)
        => new()
        {
            Bounds = b, ContentMask = mask ?? Everything, Background = Background.Solid(color),
            CornerRadii = Corners.All(radius), BorderWidths = Edges.All(border), BorderColor = borderColor ?? Rgba.Transparent,
        };

    public static RgbaImage W(Scene s, string? name = null)
    {
        var img = WR.Render(s);
        var errors = WgpuContext.DrainErrors();
        if (errors.Length > 0) Assert.Fail("wgpu reported errors: " + string.Join(" | ", errors));
        Dump(img, name, "wgpu");
        return img;
    }

    public static RgbaImage M(Scene s, string? name = null)
    {
        var img = MR.RenderMetal(s);
        Dump(img, name, "metal");
        return img;
    }

    public static void Dump(RgbaImage img, string? name, string suffix)
    {
        if (DumpDir is null || name is null) return;
        Directory.CreateDirectory(DumpDir);
        ImageFiles.WritePng(Path.Combine(DumpDir, $"{name.Replace('/', '_')}-{suffix}.png"), img);
    }

    public static (int R, int G, int B, int A) Px(RgbaImage img, int x, int y)
    {
        int i = (y * img.Width + x) * 4;
        var p = img.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    public static void Color(RgbaImage img, int x, int y, int r, int g, int b, int a = 255, int tol = 2, string? what = null)
    {
        var p = Px(img, x, y);
        if (Math.Abs(p.R - r) > tol || Math.Abs(p.G - g) > tol || Math.Abs(p.B - b) > tol || Math.Abs(p.A - a) > tol)
            Assert.Fail($"{what ?? "pixel"} at ({x},{y}): expected rgba({r},{g},{b},{a}) ±{tol} but got rgba({p.R},{p.G},{p.B},{p.A})");
    }

    /// <summary>Max channel difference, mean absolute channel difference, and fraction of pixels whose max channel diff exceeds threshold.</summary>
    public static (int Max, double Mean, double FractionOver) Diff(RgbaImage a, RgbaImage b, int threshold)
    {
        Assert.Equal(a.Width, b.Width); Assert.Equal(a.Height, b.Height);
        long sum = 0; int over = 0, max = 0;
        for (int i = 0; i < a.Pixels.Length; i += 4)
        {
            int m = 0;
            for (int c = 0; c < 4; c++) { int d = Math.Abs(a.Pixels[i + c] - b.Pixels[i + c]); sum += d; m = Math.Max(m, d); }
            max = Math.Max(max, m);
            if (m > threshold) over++;
        }
        return (max, sum / (double)a.Pixels.Length, over / (double)(a.Width * a.Height));
    }

    /// <summary>Rasterizes a glyph with the real CoreText system into the given atlas, as the core Window does.</summary>
    public static (AtlasTile Tile, IntBounds Raster)? GlyphTile(IPlatformAtlas atlas, FontId font, GlyphId glyph, float size, float scale, bool emoji)
    {
        var p = new RenderGlyphParams(font, glyph, size, 0, 0, scale, emoji);
        var rb = Text.GlyphRasterBounds(p);
        var kind = emoji ? AtlasTextureKind.Polychrome : AtlasTextureKind.Monochrome;
        var tile = atlas.GetOrInsertWith(new AtlasKey(kind, p), () =>
        {
            var px = Text.RasterizeGlyph(p, rb);
            return px is null ? null : (rb.Size, px);
        });
        return tile is { } t ? (t, rb) : null;
    }

    /// <summary>Lays out a line with CoreText and inserts its glyph sprites (mono or emoji) at baseline origin (device px).</summary>
    public static void InsertText(Scene s, IPlatformAtlas atlas, string text, float x, float baseline, float fontSize, float scale, Rgba color, Bounds? mask = null)
    {
        var font = Text.ResolveFont(new Font(Font.SystemUi));
        var line = Text.LayoutLine(text, fontSize, [new FontRun(text.Length, font)]);
        foreach (var run in line.Runs)
            foreach (var g in run.Glyphs)
            {
                var t = GlyphTile(atlas, run.FontId, g.Id, fontSize, scale, g.IsEmoji);
                if (t is not { } tile) continue;
                var origin = new Point(x + g.Position.X * scale + tile.Raster.X, baseline + g.Position.Y * scale + tile.Raster.Y);
                var b = new Bounds(origin, new Size(tile.Raster.Width, tile.Raster.Height));
                if (g.IsEmoji)
                    s.Insert(new PolychromeSprite { Bounds = b, ContentMask = mask ?? Everything, Tile = tile.Tile, Opacity = 1 });
                else
                    s.Insert(new MonochromeSprite { Bounds = b, ContentMask = mask ?? Everything, Color = color, Tile = tile.Tile });
            }
    }
}
