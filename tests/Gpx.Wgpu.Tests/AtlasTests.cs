using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>Atlas: caching by key, skyline packing without overlap, texture growth with content preserved, extra textures.</summary>
static class AtlasTests
{
    public static void Register(TestRegistry t) => t.Group("atlas", t =>
    {
        WgpuChecks.Native.Test(t, "GetOrInsertWith caches by key and keeps null results", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(8, 8), 1);
            var key = new AtlasKey(AtlasTextureKind.Monochrome, new RenderGlyphParams(new FontId(1), new GlyphId(7), 12, 0, 0, 1, false));
            int builds = 0;
            var a = r.Atlas.GetOrInsertWith(key, () => { builds++; return (new IntSize(3, 3), new byte[9]); });
            var b = r.Atlas.GetOrInsertWith(key, () => { builds++; return (new IntSize(3, 3), new byte[9]); });
            Assert.Equal(1, builds); Assert.Equal(a, b);
            var nkey = key with { Glyph = key.Glyph with { GlyphId = new GlyphId(8) } };
            Assert.Null(r.Atlas.GetOrInsertWith(nkey, () => { builds++; return null; }));
            Assert.Null(r.Atlas.GetOrInsertWith(nkey, () => { builds++; return null; }));
            Assert.Equal(2, builds);
        });

        t.Test("skyline packing: tiles never overlap", () =>
        {
            var sky = new AtlasSkyline(256, 256);
            var rects = new List<(int X, int Y, int W, int H)>();
            var rng = new Random(42);
            for (int i = 0; i < 400; i++)
            {
                int w = rng.Next(3, 30), h = rng.Next(3, 30);
                if (!sky.TryAllocate(w, h, out int x, out int y)) break;
                Assert.True(x >= 0 && y >= 0 && x + w <= 256 && y + h <= 256, "out of bounds");
                foreach (var o in rects)
                    Assert.False(x < o.X + o.W && o.X < x + w && y < o.Y + o.H && o.Y < y + h, $"overlap ({x},{y},{w},{h}) with {o}");
                rects.Add((x, y, w, h));
            }
            long area = rects.Sum(r => (long)r.W * r.H);
            Console.WriteLine($"    packed {rects.Count} tiles, {area * 100 / (256 * 256)}% of 256x256");
            Assert.True(area > 256 * 256 * 6 / 10, "packing efficiency below 60%");
        });

        // R12-ARCH: the Metal and wgpu atlases carried separate skyline copies; the shared packer must place every tile where the
        // Metal copy (MetalSkylineOracle below, verbatim) did, and Extend must keep earlier tiles valid.
        t.Test("skyline packing: the shared packer places tiles exactly as the Metal copy did and never overlaps", () =>
        {
            Prop.ForAll(g => (W: g.Int(16, 600), H: g.Int(16, 600), Seed: g.Int(0, int.MaxValue), Grow: g.Bool()), c =>
            {
                var rng = new Random(c.Seed);
                var shared = new AtlasSkyline(c.W, c.H);
                var oracle = new MetalSkylineOracle(c.W, c.H);
                int width = c.W, height = c.H;
                var rects = new List<(int X, int Y, int W, int H)>();
                for (int i = 0; i < 120; i++)
                {
                    if (c.Grow && i == 60)
                    {
                        width *= 2; height *= 2;
                        shared.Extend(width, height);
                    }
                    int w = rng.Next(1, Math.Max(2, width / 3)), h = rng.Next(1, Math.Max(2, height / 3));
                    bool ok = shared.TryAllocate(w, h, out int x, out int y);
                    if (!c.Grow || i < 60)
                    {
                        bool expected = oracle.TryAllocate(w, h, out int ox, out int oy);
                        Assert.Equal(expected, ok, $"tile {i} ({w}x{h}) fits");
                        if (ok) Assert.Equal((ox, oy), (x, y), $"tile {i} ({w}x{h}) position");
                    }
                    if (!ok) continue;
                    Assert.True(x >= 0 && y >= 0 && x + w <= width && y + h <= height, $"tile {i} ({x},{y},{w},{h}) out of {width}x{height}");
                    foreach (var o in rects)
                        Assert.False(x < o.X + o.W && o.X < x + w && y < o.Y + o.H && o.Y < y + h, $"tile {i} ({x},{y},{w},{h}) overlaps {o}");
                    rects.Add((x, y, w, h));
                }
            }, cases: 150);
        });

        WgpuChecks.Native.Test(t, "fitted 8000x6000 and 4096x4096 images upload", () =>
        {
            using var renderer = WgpuRenderer.CreateOffscreen(new IntSize(8, 8), 1);
            var atlas = renderer.Atlas;
            var pixels = new byte[8000 * 6000 * 4];
            foreach (var size in new[] { new IntSize(8000, 6000), new IntSize(4096, 4096) })
            {
                var image = new RgbaImage(size.Width, size.Height, pixels);
                var tile = atlas.GetOrInsertWith(AtlasKey.ForImage((ulong)size.Width), () => Window.BuildImageTile(image, atlas.MaxTileSize));
                var actual = (tile ?? throw new AssertionException("expected a fitted image tile")).Bounds;
                Assert.Equal(atlas.MaxTileSize, actual.Width);
                Assert.Equal((int)((long)size.Height * atlas.MaxTileSize / size.Width), actual.Height);
            }
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        WgpuChecks.Native.Test(t, "texture growth keeps earlier tiles intact (GPU copy)", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(64, 64), 1);
            var atlas = r.WgpuAtlas;
            // first tile: a 16x16 checker with known values
            var first = new byte[16 * 16];
            for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) first[y * 16 + x] = (byte)(((x / 4 + y / 4) & 1) == 0 ? 255 : 0);
            var t0 = atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(16, 16), first);
            Assert.Equal(WgpuAtlas.InitialSize, atlas.TextureSize(t0.TextureId).Width);
            // fill beyond 512x512 to force growth to 1024
            var filler = new byte[100 * 100];
            for (int i = 0; i < 30; i++) atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(100, 100), filler);
            Assert.True(atlas.GrowCount >= 1, "atlas did not grow");
            Assert.Equal(1, atlas.TextureCount(AtlasTextureKind.Monochrome));
            Assert.True(atlas.TextureSize(t0.TextureId).Width >= 1024);
            var s = NewScene(16, 16, Rgba.White);
            s.Insert(new MonochromeSprite { Bounds = new Bounds(0, 0, 16, 16), ContentMask = Everything, Color = Rgba.Black, Tile = t0 });
            var img = r.Render(s);
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
            for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
            {
                int expect = first[y * 16 + x] == 255 ? 0 : 255;
                Assert.True(Math.Abs(Px(img, x, y).R - expect) <= 2, $"tile pixel ({x},{y}) lost after growth: {Px(img, x, y)}");
            }
        });

        WgpuChecks.Native.Test(t, "full atlas adds another texture", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(8, 8), 1);
            var atlas = r.WgpuAtlas;
            int big = atlas.MaxSize - 1 - 8;   // fills nearly a whole max-size texture
            var a = atlas.Insert(AtlasTextureKind.Polychrome, new IntSize(big, big), new byte[big * big * 4]);
            var b = atlas.Insert(AtlasTextureKind.Polychrome, new IntSize(64, 64), new byte[64 * 64 * 4]);
            var c = atlas.Insert(AtlasTextureKind.Polychrome, new IntSize(big, big), new byte[big * big * 4]);
            Assert.Equal(0u, a.TextureId.Index);
            Assert.Equal(1u, b.TextureId.Index);   // texture 0 is full and already at MaxSize → a second texture
            Assert.Equal(2u, c.TextureId.Index);
            Assert.Equal(WgpuAtlas.InitialSize, atlas.TextureSize(b.TextureId).Width);
            Assert.Equal(3, atlas.TextureCount(AtlasTextureKind.Polychrome));
            GC.KeepAlive(a);
            GC.KeepAlive(b);
            GC.KeepAlive(c);
        });
    });
    // MetalAtlas.Skyline as it was before the packer moved to src/Gpx (R12-ARCH), kept verbatim as the oracle.
    sealed class MetalSkylineOracle(int width, int height)
    {
        readonly List<(int X, int Y, int W)> _nodes = [(0, 0, width)];

        public bool TryAllocate(int w, int h, out int x, out int y)
        {
            x = y = 0;
            int bestIndex = -1, bestY = int.MaxValue, bestW = int.MaxValue;
            for (int i = 0; i < _nodes.Count; i++)
            {
                int fy = Fit(i, w, h);
                if (fy < 0) continue;
                if (fy < bestY || (fy == bestY && _nodes[i].W < bestW))
                { bestIndex = i; bestY = fy; bestW = _nodes[i].W; x = _nodes[i].X; }
            }
            if (bestIndex < 0) return false;
            y = bestY;
            _nodes.Insert(bestIndex, (x, y + h, w));
            for (int i = bestIndex + 1; i < _nodes.Count; i++)
            {
                var prev = _nodes[i - 1];
                var n = _nodes[i];
                if (n.X >= prev.X + prev.W) break;
                int shrink = prev.X + prev.W - n.X;
                if (n.W - shrink <= 0) { _nodes.RemoveAt(i); i--; continue; }
                _nodes[i] = (n.X + shrink, n.Y, n.W - shrink);
                break;
            }
            for (int i = 0; i < _nodes.Count - 1; i++)
                if (_nodes[i].Y == _nodes[i + 1].Y) { _nodes[i] = (_nodes[i].X, _nodes[i].Y, _nodes[i].W + _nodes[i + 1].W); _nodes.RemoveAt(i + 1); i--; }
            return true;
        }

        int Fit(int index, int w, int h)
        {
            int x = _nodes[index].X;
            if (x + w > width) return -1;
            int remaining = w, y = 0, i = index;
            while (remaining > 0)
            {
                if (i >= _nodes.Count) return -1;
                y = Math.Max(y, _nodes[i].Y);
                if (y + h > height) return -1;
                remaining -= _nodes[i].W;
                i++;
            }
            return y;
        }
    }
}
