global using Gpx.TestShared;
using Gpx.Platform.Mac;

namespace Gpx.TestShared;

/// <summary>Scene construction, pixel probes and CoreText glyphs for the native renderer suites.</summary>
static partial class H
{
    static MacTextSystem? s_text;
    public static MacTextSystem Text => s_text ??= new MacTextSystem();
    static readonly string? DumpDir = Environment.GetEnvironmentVariable("GPX_RENDER_DUMP");
    public static readonly Rgba Red = new(1, 0, 0, 1), Blue = new(0, 0, 1, 1), Green = new(0, 1, 0, 1);

    public static Scene NewScene(int w, int h, Rgba? clear = null, float scale = 1)
        => new() { ViewportSize = new IntSize(w, h), ClearColor = clear ?? Rgba.White, ScaleFactor = scale };

    public static Bounds Everything => new(-1e6f, -1e6f, 2e6f, 2e6f);

    public static Quad Quad(Bounds b, Rgba color, float radius = 0, Bounds? mask = null, float border = 0, Rgba? borderColor = null)
        => new()
        {
            Bounds = b, ContentMask = mask ?? Everything, Background = Background.Solid(color),
            CornerRadii = Corners.All(radius), BorderWidths = Edges.All(border), BorderColor = borderColor ?? Rgba.Transparent,
        };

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
        Assert.Equal(a.Width, b.Width);
        Assert.Equal(a.Height, b.Height);
        long sum = 0;
        int over = 0, max = 0;
        for (int i = 0; i < a.Pixels.Length; i += 4)
        {
            int m = 0;
            for (int c = 0; c < 4; c++)
            {
                int d = Math.Abs(a.Pixels[i + c] - b.Pixels[i + c]);
                sum += d;
                m = Math.Max(m, d);
            }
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
}
