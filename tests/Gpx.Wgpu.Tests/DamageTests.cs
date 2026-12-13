using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

/// <summary>Partial redraw (WgpuRenderer.Damage.cs): a renderer that redraws only the damage of each frame over its retained
/// previous frame gives the same pixels as one that redraws every frame in full. Linked into Gpx.Linux.Tests, whose X11 window
/// test runs <see cref="Differential"/> through a swapchain (the retained texture copied into each presented image).</summary>
static class DamageTests
{
    const int Width = 64, Height = 48;
    static readonly Bounds Everything = new(-1e6f, -1e6f, 2e6f, 2e6f);

    enum Kind { Quad, Shadow, InsetShadow, Underline, Mono, Poly }

    sealed record Item(Kind Kind, Bounds Bounds, Bounds Mask, Rgba Color, float Radius, float Border, float Blur, int Tile);

    public static void Register(TestRegistry t) => t.Group("partial redraw", t =>
    {
        t.Test("animation patches and retained glyphs match full pixels across grid cells and glyph edits", () =>
        {
            using var partial = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            using var full = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            partial.PartialRedraw = true;
            full.PartialRedraw = false;
            var scene = NewScene(Width, Height, Rgba.White);
            var tile = Tile(partial.Atlas, false, 1)!.Value;
            var reference = Tile(full.Atlas, false, 1)!.Value;
            for (int frame = 0; frame < 16; frame++)
            {
                scene.BeginAnimation();
                var fresh = NewScene(Width, Height, Rgba.White);
                Paint(scene, tile, frame);
                Paint(fresh, reference, frame);
                var actual = partial.Render(scene);
                if (FirstDifference(full.Render(fresh), actual) is { } at)
                    Assert.Fail($"frame {frame}: pixel ({at.X},{at.Y}) differs from a full redraw");
                if (frame > 0) Assert.True(scene.Patched > 0, "frame went through full coalescing");
            }
            Assert.Equal(15L, partial.PartialFrames);

            static void Paint(Scene s, AtlasTile tile, int frame)
            {
                for (int i = 0; i < 10; i++)
                {
                    var box = new Bounds(i % 5 * 12, i / 5 * 12, 10, 10);
                    s.Insert(Quad(box, Rgba.White));
                    var color = i == 2 && frame >= 8 ? new Rgba(1, 0, 0, 1) : Rgba.Black;
                    s.Insert(new MonochromeSprite { Bounds = box, ContentMask = Everything, Color = color, Tile = tile });
                }
                s.Insert(Quad(new Bounds(3 + 3 * frame, 36, 8, 6), Rgba.Black));
            }
        });

        t.Test("differential: partial redraws over random scene edits equal full redraws pixel for pixel", () =>
        {
            using var partial = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            using var full = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            Differential(partial, full, new IntSize(Width, Height), s => partial.Render(s), cases: 60);
        });

        t.Test("differential: partial redraws across primitives that appear and disappear equal full redraws pixel for pixel", () =>
        {
            using var partial = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            using var full = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            Differential(partial, full, new IntSize(Width, Height), s => partial.Render(s), cases: 60, appearDisappear: true);
        });

        t.Test("differential: partial redraws of batch-coalesced scenes (Order rewritten) equal full redraws pixel for pixel", () =>
        {
            using var partial = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            using var full = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            Differential(partial, full, new IntSize(Width, Height), s => partial.Render(s), cases: 60, appearDisappear: true, coalesce: true);
        });

        t.Test("a primitive that disappears or appears mid-scene redraws only its rectangle, though later Orders move", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            using var full = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            r.PartialRedraw = true;
            full.PartialRedraw = false;
            Scene Frame(bool bar, IPlatformAtlas atlas)
            {
                var s = NewScene(Width, Height, Rgba.White);
                s.Insert(Quad(new Bounds(0, 0, Width, Height), new Rgba(0.9f, 0.9f, 0.9f, 1)));
                s.Insert(Quad(new Bounds(4, 4, 8, 8), new Rgba(1, 0, 0, 1)));
                if (bar) s.Insert(Quad(new Bounds(20, 10, 8, 4), new Rgba(0, 0, 1, 1)));   // like a progress bar clipped out of view
                s.Insert(Quad(new Bounds(40, 30, 8, 8), new Rgba(0, 1, 0, 1)));
                s.Insert(new MonochromeSprite { Bounds = new Bounds(50, 4, 8, 8), ContentMask = Everything, Color = new Rgba(0, 0, 0, 1), Tile = Tile(atlas, false, 1)!.Value });
                return s;
            }
            r.Render(Frame(true, r.Atlas));
            foreach (bool bar in new[] { false, true, false })
            {
                var img = r.Render(Frame(bar, r.Atlas));
                Assert.Equal(new IntBounds(19, 9, 10, 6), r.LastDamage, bar ? "the bar appears" : "the bar disappears");
                if (FirstDifference(full.Render(Frame(bar, full.Atlas)), img) is { } at) Assert.Fail($"pixel ({at.X},{at.Y}) differs from a full redraw");
            }
            Assert.Equal(3L, r.PartialFrames);
        });

        t.Test("Order moves that change the paint order of kept primitives redraw in full", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            using var full = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            r.PartialRedraw = true;
            full.PartialRedraw = false;
            // Frame 1 paints two small quads, a red quad, then a glyph over it. Frame 2 paints one small quad elsewhere, the glyph,
            // then the red quad over it: the red quad keeps its Order and bytes, the glyph's Order moves by -2 past it, and the
            // small quads' rectangles are the only damage. The overlap must still change.
            var atlasTile = Tile(r.Atlas, false, 1)!.Value;
            var fullTile = Tile(full.Atlas, false, 1)!.Value;
            Scene Frame(bool second, AtlasTile tile)
            {
                var s = NewScene(Width, Height, Rgba.White);
                var red = Quad(new Bounds(20, 20, 12, 12), new Rgba(1, 0, 0, 1));
                var glyph = new MonochromeSprite { Bounds = new Bounds(22, 22, 8, 8), ContentMask = Everything, Color = new Rgba(0, 0, 0, 1), Tile = tile };
                if (!second)
                {
                    s.Insert(Quad(new Bounds(2, 2, 4, 4), new Rgba(0, 0, 1, 1)));
                    s.Insert(Quad(new Bounds(8, 2, 4, 4), new Rgba(0, 0, 1, 1)));
                    s.Insert(red);
                    s.Insert(glyph);
                }
                else
                {
                    s.Insert(Quad(new Bounds(2, 40, 4, 4), new Rgba(0, 1, 0, 1)));
                    s.Insert(glyph);
                    s.Insert(red);
                }
                return s;
            }
            r.Render(Frame(false, atlasTile));
            full.Render(Frame(false, fullTile));
            var img = r.Render(Frame(true, atlasTile));
            if (FirstDifference(full.Render(Frame(true, fullTile)), img) is { } at)
                Assert.Fail($"pixel ({at.X},{at.Y}) differs from a full redraw (damage {r.LastDamage?.ToString() ?? "full"})");
            Assert.True(r.LastDamage is null, $"drawn in full, not with damage {r.LastDamage}");
        });

        t.Test("a moved quad redraws only its old and new rectangle; an unchanged frame draws nothing", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(Width, Height), 1);
            r.PartialRedraw = true;
            Scene At(float x)
            {
                var s = NewScene(Width, Height, Rgba.White);
                s.Insert(Quad(new Bounds(0, 0, Width, Height), new Rgba(0.9f, 0.9f, 0.9f, 1)));
                s.Insert(Quad(new Bounds(x, 10, 8, 4), new Rgba(0, 0, 1, 1)));
                return s;
            }
            r.Render(At(4));
            Assert.True(r.LastDamage is null, "the first frame is drawn in full");
            r.Render(At(4));
            Assert.Equal(new IntBounds(0, 0, 0, 0), r.LastDamage, "an unchanged frame");
            var img = r.Render(At(20));
            Assert.Equal(new IntBounds(3, 9, 26, 6), r.LastDamage, "damage of a quad moved from x 4 to x 20");
            Assert.Equal(2L, r.PartialFrames);
            Assert.Equal(new Rgba(0, 0, 1, 1), img.GetPixel(21, 11), "the quad at its new place");
        });
    });

    /// <summary>Draws random scenes, each edited over 2 to 7 frames, with partial redraw on <paramref name="partial"/> (through
    /// <paramref name="draw"/>, which returns the frame it drew) and off on <paramref name="full"/> (offscreen). Requires the same
    /// pixels every frame, and partial redraws in more than a quarter of the frames.</summary>
    internal static void Differential(WgpuRenderer partial, WgpuRenderer full, IntSize size, Func<Scene, RgbaImage> draw, int cases,
        bool appearDisappear = false, bool coalesce = false)
    {
        partial.PartialRedraw = true;
        full.PartialRedraw = false;
        long frames = 0, coalesced = 0, partialBefore = partial.PartialFrames;
        Prop.ForAll(g => (Seed: g.Int(0, int.MaxValue), Frames: g.Int(2, 7)), c =>
        {
            var rng = new Random(c.Seed);
            var items = new List<Item>();
            int count = rng.Next(1, 14);
            for (int i = 0; i < count; i++) items.Add(NewItem(rng, size));
            var clear = PickClear(rng);
            for (int frame = 0; frame < c.Frames; frame++)
            {
                if (frame > 0) Edit(rng, items, size, ref clear, appearDisappear);
                var expected = full.Render(Build(items, clear, size, full.Atlas, coalesce));
                var scene = Build(items, clear, size, partial.Atlas, coalesce);
                var actual = draw(scene);
                frames++;
                if (scene.Coalescer is { } co && co.LastBatches < co.LastRuns) coalesced++;
                var errors = WgpuContext.DrainErrors();
                Assert.True(errors.Length == 0, "wgpu reported errors: " + string.Join(" | ", errors));
                if (FirstDifference(expected, actual) is { } at)
                    Assert.Fail($"frame {frame}: pixel ({at.X},{at.Y}) is {Pixel(actual, at)} after a partial redraw, {Pixel(expected, at)} in full " +
                        $"(damage {partial.LastDamage?.ToString() ?? "full"}, items [{string.Join("; ", items)}])");
            }
        }, cases: cases);
        // The property holds trivially if nothing was drawn partially.
        long partialFrames = partial.PartialFrames - partialBefore;
        Assert.True(partialFrames > frames / 4, $"only {partialFrames} of {frames} frames were partial redraws ({partial.PartialUnavailableReason ?? "available"})");
        Assert.Equal(0L, full.PartialFrames, "the full renderer drew a partial frame");
        if (coalesce) Assert.True(coalesced > frames / 4, $"only {coalesced} of {frames} frames were reordered by batch coalescing");
    }

    static Scene NewScene(int w, int h, Rgba clear) => new() { ViewportSize = new IntSize(w, h), ClearColor = clear, ScaleFactor = 1 };

    static Quad Quad(Bounds b, Rgba color, float radius = 0, Bounds? mask = null, float border = 0) => new()
    {
        Bounds = b, ContentMask = mask ?? Everything, Background = Background.Solid(color),
        CornerRadii = Corners.All(radius), BorderWidths = Edges.All(border), BorderColor = new Rgba(0, 1, 0, 1),
    };

    static Item NewItem(Random rng, IntSize size)
    {
        var kind = (Kind)rng.Next(6);
        int w = size.Width, h = size.Height;
        var bounds = new Bounds(Coord(rng, -8, w), Coord(rng, -8, h), Coord(rng, 0, 36), Coord(rng, 0, 24));
        var mask = rng.Next(3) == 0 ? new Bounds(Coord(rng, -4, w), Coord(rng, -4, h), Coord(rng, 0, w), Coord(rng, 0, h)) : Everything;
        var color = new Rgba(rng.Next(5) / 4f, rng.Next(5) / 4f, rng.Next(5) / 4f, rng.Next(2) == 0 ? 1 : rng.Next(1, 5) / 4f);
        return new(kind, bounds, mask, color, rng.Next(3) == 0 ? rng.Next(1, 8) : 0, rng.Next(3) == 0 ? rng.Next(1, 4) : 0,
            rng.Next(4) * 2.5f, rng.Next(3));
    }

    // Whole, half and quarter pixels: antialiased edges as well as exact ones.
    static float Coord(Random rng, int min, int max) => min + rng.Next((max - min) * 4 + 1) / 4f;

    static Rgba PickClear(Random rng) => rng.Next(4) switch
    {
        0 => Rgba.White,
        1 => Rgba.Transparent,
        2 => new Rgba(0.2f, 0.4f, 0.6f, 1),
        _ => new Rgba(1, 0, 0, 0.5f),
    };

    // One frame's edits: mostly changes that keep every list's length, sometimes ones that do not. With appearDisappear, most
    // edits insert or remove primitives (one or a few), which moves the Order of everything painted after them.
    static void Edit(Random rng, List<Item> items, IntSize size, ref Rgba clear, bool appearDisappear = false)
    {
        int edits = rng.Next(0, 3);
        for (int e = 0; e < edits && items.Count > 0; e++)
        {
            int i = rng.Next(items.Count);
            var item = items[i];
            if (appearDisappear && rng.Next(3) > 0)
            {
                for (int n = rng.Next(1, 4); n > 0; n--)
                    if (rng.Next(2) == 0) items.Insert(Math.Min(i, items.Count), NewItem(rng, size));
                    else if (items.Count > 1) items.RemoveAt(Math.Min(i, items.Count - 1));
                continue;
            }
            switch (rng.Next(9))
            {
                case 0: case 1:
                    items[i] = item with { Bounds = new Bounds(item.Bounds.Left + Coord(rng, -6, 6), item.Bounds.Top + Coord(rng, -6, 6), item.Bounds.Size.Width, item.Bounds.Size.Height) };
                    break;
                case 2: items[i] = item with { Bounds = item.Bounds with { Size = new Size(Coord(rng, 0, 36), Coord(rng, 0, 24)) } }; break;
                case 3: items[i] = item with { Color = NewItem(rng, size).Color }; break;
                case 4: items[i] = item with { Mask = NewItem(rng, size).Mask }; break;
                case 5:
                    // Two neighbours swap paint order (of the same kind or not): same counts, different Order values.
                    if (i + 1 < items.Count) (items[i], items[i + 1]) = (items[i + 1], items[i]);
                    break;
                case 6: items[i] = item with { Blur = rng.Next(4) * 2.5f, Radius = rng.Next(0, 8), Tile = rng.Next(3) }; break;
                case 7: if (rng.Next(2) == 0) items.Insert(i, NewItem(rng, size)); else items.RemoveAt(i); break;
                default: if (rng.Next(4) == 0) clear = PickClear(rng); break;
            }
        }
    }

    // coalesce: every scene goes through BatchCoalescer (Scene.Finish), which rewrites Order to its draw order.
    static Scene Build(List<Item> items, Rgba clear, IntSize size, IPlatformAtlas atlas, bool coalesce = false)
    {
        var s = NewScene(size.Width, size.Height, clear);
        if (coalesce) s.CoalesceMinBatches = 0;
        foreach (var item in items)
        {
            var b = item.Bounds;
            switch (item.Kind)
            {
                case Kind.Quad:
                    s.Insert(Quad(b, item.Color, item.Radius, item.Mask, item.Border));
                    break;
                case Kind.Shadow:
                    s.Insert(new Shadow { Bounds = b, ContentMask = item.Mask, Color = item.Color, BlurRadius = item.Blur, CornerRadii = Corners.All(item.Radius) });
                    break;
                case Kind.InsetShadow:
                    s.Insert(new InsetShadow
                    {
                        Bounds = b, ContentMask = item.Mask, Color = item.Color with { A = 1 }, BlurRadius = item.Blur, CornerRadii = Corners.All(item.Radius),
                        HoleBounds = new Bounds(b.Left + 3, b.Top + 3, Math.Max(0, b.Size.Width - 6), Math.Max(0, b.Size.Height - 6)),
                    });
                    break;
                case Kind.Underline:
                    s.Insert(new Underline { Bounds = b with { Size = b.Size with { Height = Math.Min(b.Size.Height, 6) } }, ContentMask = item.Mask, Color = item.Color, Thickness = 1, Wavy = item.Tile == 0 ? 1u : 0u });
                    break;
                case Kind.Mono or Kind.Poly:
                    bool poly = item.Kind == Kind.Poly;
                    if (Tile(atlas, poly, item.Tile) is not { } tile) break;
                    var sprite = new Bounds(b.Left, b.Top, 8, 8);
                    if (poly) s.Insert(new PolychromeSprite { Bounds = sprite, ContentMask = item.Mask, Tile = tile, Opacity = item.Color.A, CornerRadii = Corners.All(item.Radius / 2) });
                    else s.Insert(new MonochromeSprite { Bounds = sprite, ContentMask = item.Mask, Color = item.Color, Tile = tile });
                    break;
            }
        }
        return s;
    }

    static AtlasTile? Tile(IPlatformAtlas atlas, bool poly, int seed)
    {
        var p = new RenderGlyphParams(new FontId(-2000 - seed), new GlyphId((uint)seed), 10, 0, 0, 1, poly);
        return atlas.GetOrInsertWith(new AtlasKey(poly ? AtlasTextureKind.Polychrome : AtlasTextureKind.Monochrome, p), () =>
        {
            const int Side = 8;
            var px = new byte[Side * Side * (poly ? 4 : 1)];
            for (int i = 0; i < px.Length; i++) px[i] = (byte)(poly ? (i % 4 == 3 ? 255 : (i * 37 + seed * 11) & 0xFF) : (i * 29 + seed * 53) & 0xFF);
            return (new IntSize(Side, Side), px);
        });
    }

    static (int X, int Y)? FirstDifference(RgbaImage a, RgbaImage b)
    {
        Assert.Equal(a.Width, b.Width); Assert.Equal(a.Height, b.Height);
        for (int i = 0; i < a.Width * a.Height * 4; i++)
            if (a.Pixels[i] != b.Pixels[i]) return ((i / 4) % a.Width, (i / 4) / a.Width);
        return null;
    }

    static string Pixel(RgbaImage img, (int X, int Y) at)
    {
        int i = (at.Y * img.Width + at.X) * 4;
        return $"({img.Pixels[i]},{img.Pixels[i + 1]},{img.Pixels[i + 2]},{img.Pixels[i + 3]})";
    }
}
