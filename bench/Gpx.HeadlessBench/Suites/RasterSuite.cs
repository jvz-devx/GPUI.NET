using Gpx.Headless;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// CPU raster of hand-built scenes through the public Gpx.Headless.SoftwareRaster, at 1280x720 and 2560x1600. One step is one
/// full frame; the checksum is the RGBA output. The scene shapes follow the earlier raster probes (4,000 quads on an 80x50 grid,
/// 500 blurred shadows, a text-heavy app frame) so numbers stay comparable with those reports.
/// </summary>
static class RasterSuite
{
    static readonly (int Width, int Height, int Divisor)[] Sizes = [(1280, 720, 5), (2560, 1600, 10)];

    public static IEnumerable<Scenario> Scenarios()
    {
        foreach (var (w, h, divisor) in Sizes)
        {
            yield return Make("solid-quads", w, h, divisor, SolidQuads);
            yield return Make("alpha-quads", w, h, divisor, AlphaQuads);
            yield return Make("rounded-border-quads", w, h, divisor, RoundedBorderQuads);
            yield return Make("shadows", w, h, divisor, Shadows);
            yield return Make("mixed-text-quads", w, h, divisor, MixedTextQuads);
        }
    }

    static Scenario Make(string kind, int w, int h, int divisor, Action<Scene, HeadlessAtlas, List<AtlasTile>, int, int> fill) =>
        new("raster", $"{kind}-{w}x{h}", () =>
        {
            var atlas = new HeadlessAtlas();
            var tiles = new List<AtlasTile>();   // keeps the sprite tiles alive for the life of the run
            var scene = new Scene { ViewportSize = new IntSize(w, h), ClearColor = Rgba.White, ScaleFactor = 1 };
            fill(scene, atlas, tiles, w, h);
            int primitives = scene.PrimitiveCount;
            RgbaImage? last = null;
            return new ScenarioRun
            {
                Step = () => last = SoftwareRaster.Render(scene, atlas),
                CanonicalSteps = 1,
                Checksum = () =>
                {
                    var image = last ?? SoftwareRaster.Render(scene, atlas);   // the picture the canonical step made
                    var hash = Fnv64.New();
                    hash.Add(image.Width); hash.Add(image.Height);
                    hash.Add(image.Pixels);
                    return hash.Value;
                },
                Detail = () => $"prims={primitives} {SceneHash.Counts(scene)}",
                Picture = () => last,
                Cleanup = () => { GC.KeepAlive(last); GC.KeepAlive(tiles); },
            };
        }, divisor);

    static Rgba Col(int i, float alpha = 1) => new((i * 37 % 255) / 255f, (i * 91 % 255) / 255f, (i * 53 % 255) / 255f, alpha);

    static void SolidQuads(Scene scene, HeadlessAtlas atlas, List<AtlasTile> tiles, int w, int h)
    {
        var mask = new Bounds(0, 0, w, h);
        float cw = w / 80f, ch = h / 50f;
        for (int i = 0; i < 4000; i++)
            scene.Insert(new Quad { Bounds = new Bounds(i % 80 * cw, i / 80 * ch, cw - 1, ch - 1), ContentMask = mask, Background = Background.Solid(Col(i)) });
    }

    static void AlphaQuads(Scene scene, HeadlessAtlas atlas, List<AtlasTile> tiles, int w, int h)
    {
        var mask = new Bounds(0, 0, w, h);
        float cw = w / 80f, ch = h / 50f;
        for (int i = 0; i < 4000; i++)
            scene.Insert(new Quad { Bounds = new Bounds(i % 80 * cw, i / 80 * ch, cw * 1.5f, ch * 1.5f), ContentMask = mask, Background = Background.Solid(Col(i, 0.5f)) });
    }

    static void RoundedBorderQuads(Scene scene, HeadlessAtlas atlas, List<AtlasTile> tiles, int w, int h)
    {
        var mask = new Bounds(0, 0, w, h);
        float cw = w / 80f, ch = h / 50f;
        for (int i = 0; i < 4000; i++)
            scene.Insert(new Quad
            {
                Bounds = new Bounds(i % 80 * cw, i / 80 * ch, cw - 1, ch - 1), ContentMask = mask, Background = Background.Solid(Col(i)),
                CornerRadii = Corners.All(4), BorderWidths = Edges.All(1), BorderColor = Rgba.Black,
            });
    }

    static void Shadows(Scene scene, HeadlessAtlas atlas, List<AtlasTile> tiles, int w, int h)
    {
        var mask = new Bounds(0, 0, w, h);
        for (int i = 0; i < 500; i++)
            scene.Insert(new Shadow
            {
                Bounds = new Bounds(i % 25 * w / 25f, i / 25 * h / 20f, w / 30f, h / 24f), ContentMask = mask,
                BlurRadius = 8, CornerRadii = Corners.All(6), Color = new Rgba(0, 0, 0, 0.3f),
            });
    }

    /// <summary>A text-heavy app frame: page background, 300 cards with a drop shadow and a border, and two thirds of the
    /// 8x14 glyph grid (capped at 12,000 cells) drawn from 300 distinct coverage tiles.</summary>
    static void MixedTextQuads(Scene scene, HeadlessAtlas atlas, List<AtlasTile> tiles, int w, int h)
    {
        var mask = new Bounds(0, 0, w, h);
        GlyphTiles(atlas, tiles, 300);
        scene.Insert(new Quad { Bounds = new Bounds(0, 0, w, h), ContentMask = mask, Background = Background.Solid(new Rgba(0.95f, 0.95f, 0.96f, 1)) });
        for (int i = 0; i < 300; i++)
        {
            var card = new Bounds(i % 15 * w / 15f + 4, i / 15 * h / 20f + 4, w / 15f - 8, h / 20f - 8);
            scene.Insert(new Shadow { Bounds = card, ContentMask = mask, BlurRadius = 4, CornerRadii = Corners.All(4), Color = new Rgba(0, 0, 0, 0.2f) });
            scene.Insert(new Quad
            {
                Bounds = card, ContentMask = mask, Background = Background.Solid(Rgba.White),
                CornerRadii = Corners.All(4), BorderWidths = Edges.All(1), BorderColor = new Rgba(0.8f, 0.8f, 0.8f, 1),
            });
        }
        int cols = w / 8, rows = h / 14, n = 0;
        var ink = new Rgba(0.1f, 0.1f, 0.1f, 1);
        for (int r = 0; r < rows && n < 12000; r++)
            for (int c = 0; c < cols && n < 12000; c++, n++)
                if ((c / 9 + r) % 3 != 0)
                    scene.Insert(new MonochromeSprite { Bounds = new Bounds(c * 8, r * 14, 7, 12), ContentMask = mask, Color = ink, Tile = tiles[n % tiles.Count] });
    }

    /// <summary>7x12 coverage tiles with a fixed pseudo-random mix of empty, full and partial pixels, like rasterized glyphs.</summary>
    internal static void GlyphTiles(HeadlessAtlas atlas, List<AtlasTile> tiles, int count)
    {
        var rng = new Rng(7);
        for (int i = 0; i < count; i++)
        {
            var pixels = new byte[7 * 12];
            for (int k = 0; k < pixels.Length; k++)
            {
                int r = rng.Int(10);
                pixels[k] = r < 6 ? (byte)0 : r < 8 ? (byte)255 : (byte)(1 + rng.Int(254));
            }
            var key = new AtlasKey(AtlasTextureKind.Monochrome, new RenderGlyphParams(new FontId(3), new GlyphId((uint)(i + 1)), 12, 0, 0, 1, false));
            var tile = atlas.GetOrInsertWith(in key, () => (new IntSize(7, 12), pixels))
                ?? throw new InvalidOperationException("the headless atlas refused a glyph tile");
            tiles.Add(tile);
        }
    }
}
