using Gpx.Platform.Mac;

namespace Gpx.TestShared;

static partial class H
{
    static WgpuRenderer? s_wgpu;
    static OffscreenRenderer? s_metal;
    /// <summary>One long-lived offscreen wgpu renderer (resized per scene).</summary>
    public static WgpuRenderer WR => s_wgpu ??= WgpuRenderer.CreateOffscreen(new IntSize(64, 64), 1);
    public static OffscreenRenderer MR => s_metal ??= new OffscreenRenderer();
    /// <summary>Disposes the shared offscreen renderer (lifecycle tests); the next access creates a new one.</summary>
    public static void ResetWgpu() { s_wgpu?.Dispose(); s_wgpu = null; WgpuContext.ResetVulkanDemotion(); }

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
