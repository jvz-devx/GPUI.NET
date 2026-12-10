using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Property tests for bugs fixed in src/Gpx/Scene (batch coalescing, pixel footprints). Each test names the commit whose fix it
// pins; with that fix reverted the property fails.
static class SceneRegressionProperties
{
    public static void Register(TestRegistry suite) => suite.Group("regress", t =>
    {
        // 2cb598f: the footprint used min(r, mask right) as the right edge, but SoftwareRaster fills up to l + (r - l), which rounds
        // above r in float32 when the clip starts left of 0, so coalescing could move a pixel.
        t.Test("pixel footprint: PixelRect.Of covers every pixel SoftwareRaster fills for bounds and clip", () =>
            Prop.ForAll(g =>
            {
                // Integral bounds edges with a fractional clip edge before them hit the rounding; any floats cover the rest.
                float Edge() => g.Chance(0.5) ? g.Int(-4000, 2000) : g.Float(-4000, 2000);
                float Len() => g.Chance(0.5) ? g.Int(0, 6000) : g.Float(0, 6000);
                var b = new Bounds(Edge(), Edge(), Len(), Len());
                float Clip(float edge) => g.Chance(0.7) ? edge + g.Float(0, 3000) : edge - g.Float(0, 100);
                return (B: b, M: new Bounds(Clip(b.Left), Clip(b.Top), 1e5f, 1e5f));
            }, x =>
            {
                var clip = x.B.Intersect(x.M);
                int x0 = (int)MathF.Floor(clip.Left), y0 = (int)MathF.Floor(clip.Top);
                int x1 = (int)MathF.Ceiling(clip.Right), y1 = (int)MathF.Ceiling(clip.Bottom);
                if (x0 >= x1 || y0 >= y1) return;
                var r = PixelRect.Of(x.B, x.M);
                Assert.True(r.X0 <= x0 && r.Y0 <= y0 && r.X1 >= x1 && r.Y1 >= y1, $"footprint {r} misses raster rect [{x0},{y0})-[{x1},{y1})");
            }, cases: 2000));

        // 2cb598f: the overlap search did not count its grid inserts, so a primitive that landed above every layer at its first
        // cell inserted all its cells for one step of budget, and hundreds of full-viewport layers coalesced at great cost.
        t.Test("coalescer budget: a scene that got layers inserted no more grid cells than its work budget", () =>
            Prop.ForAll(g =>
            {
                int small = g.Int(20, 400), large = g.Int(0, 300);
                var prims = new List<(bool Quad, Bounds B)>();
                for (int i = 0; i < small; i++) prims.Add((g.Bool(), new Bounds(g.Int(0, 3800), g.Int(0, 2100), g.Int(1, 40), g.Int(1, 40))));
                for (int i = 0; i < large; i++) prims.Add(((i & 1) == 0, new Bounds(g.Int(-50, 400), g.Int(-50, 400), g.Int(2000, 4000), g.Int(1000, 2500))));
                return prims;
            }, prims =>
            {
                var view = new Bounds(0, 0, 3840, 2160);
                var s = new Scene { ViewportSize = new IntSize(3840, 2160) };
                foreach (var (quad, b) in prims)
                    if (quad) s.Insert(new Quad { Bounds = b, ContentMask = view, Background = new Rgba(0, 0, 0, 0.1f) });
                    else s.Insert(new Underline { Bounds = b, ContentMask = view, Color = new Rgba(1, 0, 0, 0.1f), Thickness = 1 });
                s.Finish();
                if (s.Coalescer is not { LastMaxLayer: > 0 }) return;
                long cells = 0;
                foreach (var p in s.Quads.AsSpan()) cells += Cells(PixelRect.Of(p.Bounds, p.ContentMask));
                foreach (var p in s.Underlines.AsSpan()) cells += Cells(PixelRect.Of(p.Bounds, p.ContentMask));
                long budget = 64L * s.PrimitiveCount + (1 << 16);
                Assert.True(cells <= budget, $"layers assigned after inserting {cells} grid cells, budget {budget}");
            }, cases: 60));

        // ea3427c (Clear) and 95b8de2 (SwapItems): a cleared list, and the scratch array SwapItems hands back, kept their sprites,
        // so atlas leases stayed reachable and the atlas could not retire tiles the scene no longer drew.
        t.Test("primitive list: no slot past Count, and no slot of the swapped-out array, keeps an atlas lease", () =>
            Prop.ForAll(g => g.List(1, 40, g => (Op: g.Int(0, 3), N: g.Int(0, 150))), ops =>
            {
                var list = new PrimitiveList<MonochromeSprite>();
                var scratch = Array.Empty<MonochromeSprite>();
                foreach (var (op, n) in ops)
                {
                    switch (op)
                    {
                        case 0: list.Clear(); break;
                        case 1:
                            scratch = new MonochromeSprite[list.Items.Length];
                            for (int i = 0; i < list.Count; i++) scratch[i] = list[list.Count - 1 - i];
                            list.SwapItems(ref scratch);
                            foreach (var sprite in scratch) Assert.Null(sprite.Tile.Lease, "the array SwapItems handed back holds a lease");
                            break;
                        default: for (int i = 0; i < n; i++) list.Add(Sprite(i)); break;
                    }
                    for (int i = list.Count; i < list.Items.Length; i++) Assert.Null(list.Items[i].Tile.Lease, $"slot {i} past Count {list.Count} holds a lease");
                }
            }));

        // 8312005: capture storage reused across frames must not keep the previous capture's sprites past the new count.
        t.Test("replay capture: reused storage equals a fresh capture and keeps no lease past its count", () =>
            Prop.ForAll(g => (Before: g.Int(0, 40), After: g.Int(0, 80), Stale: g.Int(0, 160)), x =>
            {
                var s = new Scene { ViewportSize = new IntSize(100, 100) };
                for (int i = 0; i < x.Before; i++) s.Insert(Sprite(i));
                var mark = s.Mark();
                for (int i = 0; i < x.After; i++) s.Insert(Sprite(1000 + i));
                var owned = new SceneRange { MonochromeSprites = Enumerable.Range(0, x.Stale).Select(i => Sprite(5000 + i)).ToArray() };
                var fresh = s.Capture(mark);
                var reused = s.Capture(mark, owned);
                Assert.Equal(fresh.PrimitiveCount, reused.PrimitiveCount);
                for (int i = 0; i < x.After; i++)
                    Assert.True(fresh.MonochromeSprites[i].Order == reused.MonochromeSprites[i].Order &&
                        fresh.MonochromeSprites[i].Tile.TileId == reused.MonochromeSprites[i].Tile.TileId, $"sprite {i} differs");
                for (int i = x.After; i < reused.MonochromeSprites.Length; i++)
                    Assert.Null(reused.MonochromeSprites[i].Tile.Lease, $"slot {i} past the captured {x.After} keeps a stale lease");
            }));

        // 0a47d49 and 1413b2a: tiles of the presented scene past the residency's warm budget were held only weakly (by id), and the
        // headless atlas registered its maintenance under the inner atlas, so a GC between frames rebuilt tiles the next frame drew.
        t.Test("software atlas: tiles of the presented scene survive a GC before the next frame", () =>
            Prop.ForAll(g => (Count: 1024 + g.Int(64, 600), Seed: g.NextULong()), x =>
            {
                var atlas = new HeadlessAtlas();
                var kept = Present(atlas, x.Count, x.Seed);
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                int builds = atlas.BuildCount;
                foreach (int i in kept) atlas.GetOrInsertWith(GlyphKey(i), () => (new IntSize(2, 2), new byte[4]));
                Assert.Equal(builds, atlas.BuildCount, $"glyphs of the presented scene rebuilt after a GC ({kept.Count} kept of {x.Count})");
            }, cases: 8));
    });

    // Grid cells a footprint occupies in the coalescer's 32 px grid over a 3840 x 2160 viewport (120 x 68 cells).
    static long Cells(PixelRect r)
    {
        if (r.IsEmpty) return 0;
        static int Cell(long v, int last) => (int)Math.Clamp(v >> 5, 0, last);
        return (long)(Cell(r.X1 - 1, 119) - Cell(r.X0, 119) + 1) * (Cell(r.Y1 - 1, 67) - Cell(r.Y0, 67) + 1);
    }

    static int s_tile;

    static MonochromeSprite Sprite(int i)
    {
        var tile = new AtlasTile(new AtlasTextureId(0, AtlasTextureKind.Monochrome), (uint)Interlocked.Increment(ref s_tile), 0, new IntBounds(0, 0, 2, 2));
        return new MonochromeSprite { Bounds = new Bounds(i % 90, i / 90 % 90, 4, 4), ContentMask = new Bounds(0, 0, 100, 100), Color = Rgba.Black,
            Tile = tile with { Lease = new AtlasTileLease(tile) } };
    }

    static AtlasKey GlyphKey(int i) =>
        new(AtlasTextureKind.Monochrome, new RenderGlyphParams(new FontId(77), new GlyphId((uint)i + 1), 12, 0, 0, 1, false));

    // Builds count glyph tiles, presents a scene that draws a random subset of them and drops the scene; returns the subset.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<int> Present(HeadlessAtlas atlas, int count, ulong seed)
    {
        var g = new Gen(seed);
        var scene = new Scene { ViewportSize = new IntSize(100, 100) };
        var kept = new List<int>();
        for (int i = 0; i < count; i++)
        {
            var tile = atlas.GetOrInsertWith(GlyphKey(i), () => (new IntSize(2, 2), new byte[4])) ?? throw new AssertionException("no tile");
            if (!g.Chance(0.3)) continue;
            kept.Add(i);
            scene.Insert(new MonochromeSprite { Bounds = new Bounds(1, 1, 2, 2), ContentMask = new Bounds(0, 0, 100, 100), Color = Rgba.Black, Tile = tile });
        }
        AtlasMaintenance.Collect(atlas, scene);
        return kept;
    }
}
