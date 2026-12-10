using System.Runtime.InteropServices;
using Gpx.Rendering;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// SoftwareRaster against the frozen per-pixel reference (ReferenceSoftwareRaster): the RGBA bytes must be identical for every
// primitive kind, for random and adversarial scenes, at sizes that leave vector tails, and through a presenter's reused frame.
// SoftwareRaster draws in bands of about 1 MiB of float pixels (16 bytes each), so frames up to 65,536 pixels are one band and
// the wide sizes here (640, 1024, 1500 and 2048 columns: 102, 64, 43 and 32 rows per band) cross several band edges.
static class SoftwareRasterParityTests
{
    static readonly (int W, int H)[] Sizes = [(1, 1), (3, 2), (7, 5), (64, 48), (97, 61), (333, 101), (320, 200), (640, 360), (2048, 100)];

    public static void Register(TestRegistry t) => t.Group("software raster", t =>
    {
        t.Test("every primitive kind matches the per-pixel reference byte for byte at nine sizes, in one band and in many", () =>
        {
            var fx = new Fixture();
            foreach (var (w, h) in Sizes)
            {
                var scene = KitchenSink(w, h, fx);
                var image = Same(scene, fx, $"{w}x{h}");
                if (w >= 64) Assert.True(Distinct(image) > 40, $"{w}x{h}: the scene should paint many distinct colors");
            }
        });

        t.Test("random scenes with fractional, clipped, degenerate and non-finite inputs match the reference", () =>
        {
            var fx = new Fixture();
            int seed = 0;
            foreach (var (w, h) in new[] { (17, 13), (97, 61), (333, 101), (256, 256), (1500, 120), (640, 360) })
                for (int i = 0; i < 6; i++, seed++)
                {
                    Same(RandomScene(w, h, seed, fx, adversarial: false), fx, $"seed {seed} {w}x{h}");
                    Same(RandomScene(w, h, 1000 + seed, fx, adversarial: true), fx, $"adversarial seed {1000 + seed} {w}x{h}");
                }
        });

        t.Test("paths with fans, curves, slivers, overlaps and both windings match the reference", () =>
        {
            var fx = new Fixture();
            foreach (var (w, h) in new[] { (7, 5), (97, 61), (333, 101), (400, 300), (1024, 200) })
            {
                Same(PathScene(w, h, fx, seed: w), fx, $"paths {w}x{h}");
                for (int seed = 0; seed < 4; seed++) Same(RandomPaths(w, h, seed), fx, $"random paths seed {seed} {w}x{h}");
            }
        });

        t.Test("float to byte conversion matches for NaN, infinities, ties and out-of-range values", () =>
        {
            var fx = new Fixture();
            float[] special = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e30f, -1e30f, 2f, -0f, 0f, 1f,
                0.5f / 255, 1.5f / 255, 2.5f / 255, 254.5f / 255, BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(0.5f / 255) + 1),
                BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(0.5f / 255) - 1), float.Epsilon, -float.Epsilon, 1e-30f, 3e38f];
            for (int clear = 0; clear < special.Length; clear++)
                foreach (var (w, h) in new[] { (1, 1), (7, 3), (33, 9) })
                {
                    float v = special[clear];
                    var scene = new Scene { ViewportSize = new(w, h), ClearColor = new Rgba(v, special[(clear + 3) % special.Length], 0.25f, v) };
                    // Touch every other row with 1×1 opaque quads holding special values, some with special alpha.
                    for (int y = 0; y < h; y += 2)
                        for (int x = 0; x < w; x++)
                        {
                            float r = special[(x + y) % special.Length], g = special[(x * 3 + y + 1) % special.Length];
                            float b = (x + y) / 255f + 0.5f / 255, a = x % 5 == 4 ? special[(x + clear) % special.Length] : 1;
                            Add(scene, new Quad { Bounds = new(x, y, 1, 1), ContentMask = new(0, 0, w, h), Background = Background.Solid(new(r, g, b, a)) });
                        }
                    Same(scene, fx, $"clear {v} {w}x{h}");
                }
            var ramp = new Scene { ViewportSize = new(256, 4), ClearColor = Rgba.Black };
            for (int k = 0; k < 256; k++)
                for (int row = 0; row < 4; row++)
                {
                    float v = (k + row * 0.25f) / 255f;
                    Add(ramp, new Quad { Bounds = new(k, row, 1, 1), ContentMask = new(0, 0, 256, 4), Background = Background.Solid(new(v, v, v, 1)) });
                }
            Same(ramp, fx, "quarter-step ramp");
        });

        t.Test("a reused frame matches fresh renders across resizes and its snapshots stay unchanged", () =>
        {
            var fx = new Fixture();
            var frame = new SoftwareFrame();
            var kept = new List<(RgbaImage Snapshot, byte[] Expected)>();
            (int W, int H, int Seed)[] frames = [(97, 61, 1), (97, 61, 2), (40, 30, 3), (40, 30, 4), (97, 61, 5), (333, 101, 6), (333, 101, 7),
                (2048, 100, 8), (2048, 100, 9), (640, 360, 10)];
            ReadOnlySpan<byte> previous = default;
            foreach (var (w, h, seed) in frames)
            {
                // A presenter frame draws no surfaces; the reference skips them too when it has no lookup.
                var scene = RandomScene(w, h, seed, fx, adversarial: seed % 2 == 0);
                var expected = ReferenceSoftwareRaster.Render(scene, fx.Atlas).Pixels;
                SoftwareRaster.Render(scene, fx.Atlas, frame);
                Assert.Equal(w, frame.Width); Assert.Equal(h, frame.Height);
                Compare(expected, frame.Pixels, w, $"frame seed {seed}");
                bool sameSize = previous.Length == frame.Pixels.Length;
                if (!previous.IsEmpty) Assert.Equal(sameSize, previous.Overlaps(frame.Pixels), $"seed {seed}: pixels are reused exactly when the size stays");
                previous = frame.Pixels;
                kept.Add((frame.Snapshot(), expected));
            }
            foreach (var (snapshot, expected) in kept) Compare(expected, snapshot.Pixels, snapshot.Width, "snapshot after later frames");

            var steady = KitchenSink(320, 200, fx);
            for (int i = 0; i < 3; i++) SoftwareRaster.Render(steady, fx.Atlas, frame);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4; i++) SoftwareRaster.Render(steady, fx.Atlas, frame);
            long perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / 4;
            Assert.True(perFrame < 16 * 1024, $"a steady 320x200 frame allocated {perFrame} B; its pixels alone are 256 KB");
            frame.Release();
            Assert.Equal(0, frame.Width);
            Assert.Equal(0, frame.Pixels.Length);
        });

        t.Test("a render that throws leaves the reused frame unchanged and the next render is exact", () =>
        {
            var fx = new Fixture();
            var frame = new SoftwareFrame();
            var good = KitchenSink(97, 61, fx);
            SoftwareRaster.Render(good, fx.Atlas, frame);
            var kept = frame.Pixels.ToArray();
            foreach (var (w, h) in new[] { (97, 61), (50, 40) })
            {
                var bad = KitchenSink(w, h, fx);
                Add(bad, new PathPrimitive { ContentMask = new(0, 0, w, h), Color = Background.Solid(Rgba.Black) },
                    [new(new(1, 1), new(0, 1)), new(new(30, 2), new(0, 1)), new(new(3, 30), new(0, 1))]);
                bad.Paths.ItemRef(bad.Paths.Count - 1).VertexCount = 3 * 10_000; // reads past the vertex list
                Assert.Throws<IndexOutOfRangeException>(() => SoftwareRaster.Render(bad, fx.Atlas, frame));
                Assert.Equal(97, frame.Width);
                Compare(kept, frame.Pixels, 97, $"frame after a failed {w}x{h} render");
            }
            var next = RandomScene(64, 48, 99, fx, adversarial: false);
            SoftwareRaster.Render(next, fx.Atlas, frame);
            Compare(ReferenceSoftwareRaster.Render(next, fx.Atlas).Pixels, frame.Pixels, 64, "render after the failures");
        });

        t.Test("tiles and surface images smaller than their size fail as the reference does and leave the reused frame unchanged", () =>
        {
            // Drawn in bands, a failure in a lower band would come after the upper bands were written to the frame; a short tile
            // or image makes the frame one band, so the failure comes before any byte is written.
            var fx = new Fixture();
            const int w = 2048, h = 100;
            var all = new Bounds(0, 0, w, h);
            var monoKey = new AtlasKey(AtlasTextureKind.Monochrome, new RenderGlyphParams(new FontId(6), new GlyphId(1), 12, 0, 0, 1, false));
            var shortMono = fx.Atlas.GetOrInsertWith(in monoKey, () => (new IntSize(16, 16), new byte[100]))!.Value;
            var polyKey = AtlasKey.ForImage(9000);
            var shortPoly = fx.Atlas.GetOrInsertWith(in polyKey, () => (new IntSize(8, 8), new byte[100]))!.Value;
            var frame = new SoftwareFrame();
            SoftwareRaster.Render(KitchenSink(w, h, fx), fx.Atlas, frame);
            var kept = frame.Pixels.ToArray();
            Action<Scene, Bounds>[] sprites =
            [
                (s, mask) => s.Insert(new MonochromeSprite { Bounds = new(10, 60, 16, 16), ContentMask = mask, Color = Rgba.Black, Tile = shortMono }),
                (s, mask) => s.Insert(new PolychromeSprite { Bounds = new(10, 60, 16, 16), ContentMask = mask, Opacity = 1, Tile = shortPoly }),
            ];
            foreach (var sprite in sprites)
            {
                var bad = KitchenSink(w, h, fx);
                sprite(bad, all);
                Assert.Throws<IndexOutOfRangeException>(() => ReferenceSoftwareRaster.Render(bad, fx.Atlas));
                Assert.Throws<IndexOutOfRangeException>(() => SoftwareRaster.Render(bad, fx.Atlas));
                Assert.Throws<IndexOutOfRangeException>(() => SoftwareRaster.Render(bad, fx.Atlas, frame));
                Compare(kept, frame.Pixels, w, "frame after a sprite with a short tile");
                // Clipped to rows that stay inside the pixels it has, the same sprite draws as the reference does.
                var fine = KitchenSink(w, h, fx);
                sprite(fine, new Bounds(0, 60, w, 1));
                Same(fine, fx, "a short tile read only where it has pixels");
            }
            var surfaces = new Dictionary<SurfaceId, (IntSize Size, byte[] Pixels)>(fx.Surfaces)
            {
                [new SurfaceId(50)] = (new IntSize(0, 4), []),
                [new SurfaceId(51)] = (new IntSize(8, 8), new byte[10]),
            };
            foreach (ulong id in new ulong[] { 50, 51 })
            {
                var scene = KitchenSink(w, h, fx);
                scene.Insert(new SurfaceSprite { Bounds = new(30, 70, 20, 20), ContentMask = all, Opacity = 1, SurfaceId = new SurfaceId(id) });
                var expected = Catch(() => ReferenceSoftwareRaster.Render(scene, fx.Atlas, surfaces, Lookup));
                var actual = Catch(() => SoftwareRaster.Render(scene, fx.Atlas, surfaces, Lookup));
                Assert.True(expected is not null, $"surface {id}: the reference throws");
                Assert.Equal(expected!.GetType(), actual?.GetType(), $"surface {id}");
            }
        });
    });

    static Exception? Catch(Action action)
    {
        try { action(); return null; }
        catch (Exception e) { return e; }
    }

    static (IntSize Size, byte[] Pixels)? Lookup(Dictionary<SurfaceId, (IntSize Size, byte[] Pixels)> surfaces, SurfaceId id) =>
        surfaces.TryGetValue(id, out var image) ? image : null;

    static RgbaImage Same(Scene scene, Fixture fx, string what)
    {
        var expected = ReferenceSoftwareRaster.Render(scene, fx.Atlas, fx.Surfaces, Lookup);
        var actual = SoftwareRaster.Render(scene, fx.Atlas, fx.Surfaces, Lookup);
        Assert.Equal(expected.Width, actual.Width, what);
        Assert.Equal(expected.Height, actual.Height, what);
        Compare(expected.Pixels, actual.Pixels, expected.Width, what);
        return actual;
    }

    static void Compare(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, int width, string what)
    {
        Assert.Equal(expected.Length, actual.Length, $"{what}: byte count");
        int first = expected.CommonPrefixLength(actual);
        if (first == expected.Length) return;
        int differ = 0;
        for (int i = first; i < expected.Length; i++) if (expected[i] != actual[i]) differ++;
        int pixel = first / 4;
        Assert.Fail($"{what}: {differ} bytes differ; first at pixel ({pixel % width}, {pixel / width}) channel {first % 4}: " +
            $"expected {expected[first]}, got {actual[first]}");
    }

    static int Distinct(RgbaImage image) => MemoryMarshal.Cast<byte, uint>(image.Pixels.AsSpan()).ToArray().Distinct().Count();

    static void Add(Scene s, Quad q) => s.Insert(q);
    static void Add(Scene s, PathPrimitive p, ReadOnlySpan<PathVertex> v) => s.Insert(p, v);

    // Atlas tiles and surface images shared by the scenes: glyph coverage with 0, 255 and partial values, BGRA images with
    // transparent, opaque and partial alpha, and ids that resolve to nothing.
    sealed class Fixture
    {
        internal readonly SoftwareAtlas Atlas = new();
        internal readonly AtlasTile[] Glyphs, Images;
        internal readonly AtlasTile Missing = new(new AtlasTextureId(0, AtlasTextureKind.Monochrome), uint.MaxValue - 7, 0, new IntBounds(0, 0, 5, 5));
        internal readonly Dictionary<SurfaceId, (IntSize Size, byte[] Pixels)> Surfaces = new();

        internal Fixture()
        {
            var rng = new Random(42);
            (int W, int H)[] glyphSizes = [(1, 1), (7, 12), (9, 9), (13, 4), (16, 20)];
            Glyphs = new AtlasTile[glyphSizes.Length * 3];
            for (int i = 0; i < Glyphs.Length; i++)
            {
                var (gw, gh) = glyphSizes[i % glyphSizes.Length];
                var px = new byte[gw * gh];
                for (int k = 0; k < px.Length; k++) { int r = rng.Next(10); px[k] = r < 4 ? (byte)0 : r < 7 ? (byte)255 : (byte)rng.Next(1, 255); }
                var key = new AtlasKey(AtlasTextureKind.Monochrome, new RenderGlyphParams(new FontId(5), new GlyphId((uint)(i + 1)), 12, 0, 0, 1, false));
                Glyphs[i] = Atlas.GetOrInsertWith(in key, () => (new IntSize(gw, gh), px))!.Value;
            }
            (int W, int H)[] imageSizes = [(1, 1), (5, 3), (16, 16), (32, 20)];
            Images = new AtlasTile[imageSizes.Length * 2];
            for (int i = 0; i < Images.Length; i++)
            {
                var (iw, ih) = imageSizes[i % imageSizes.Length];
                var px = new byte[iw * ih * 4];
                rng.NextBytes(px);
                for (int k = 3; k < px.Length; k += 16) px[k] = 0;
                for (int k = 7; k < px.Length; k += 16) px[k] = 255;
                var key = AtlasKey.ForImage((ulong)(5000 + i));
                Images[i] = Atlas.GetOrInsertWith(in key, () => (new IntSize(iw, ih), px))!.Value;
            }
            for (int i = 0; i < 3; i++)
            {
                int sw = 3 + i * 7, sh = 2 + i * 5;
                var px = new byte[sw * sh * 4];
                rng.NextBytes(px);
                Surfaces[new SurfaceId((ulong)(i + 1))] = (new IntSize(sw, sh), px);
            }
        }
    }

    // Every primitive kind and background, laid out relative to the viewport so each size exercises them.
    static Scene KitchenSink(int w, int h, Fixture fx)
    {
        var s = new Scene { ViewportSize = new(w, h), ClearColor = new Rgba(0.9f, 0.85f, 0.8f, 1) };
        var all = new Bounds(0, 0, w, h);
        Bounds B(float x, float y, float bw, float bh) => new(x * w, y * h, bw * w, bh * h);
        Rgba C(int i, float a = 1) => new((i * 37 % 255) / 255f, (i * 91 % 255) / 255f, (i * 53 % 255) / 255f, a);

        s.Insert(new Quad { Bounds = all, ContentMask = all, Background = Background.Solid(new Rgba(0.95f, 0.95f, 0.96f, 1)) });
        s.Insert(new Quad { Bounds = B(0.02f, 0.03f, 0.3f, 0.25f), ContentMask = all, Background = Background.Solid(C(1)) });
        s.Insert(new Quad { Bounds = B(0.12f, 0.1f, 0.3f, 0.25f), ContentMask = all, Background = Background.Solid(C(2, 0.5f)) });
        s.Insert(new Quad { Bounds = B(0.2f, 0.15f, 0.3f, 0.3f), ContentMask = all, Background = Background.Solid(C(3, 0.37f)), CornerRadii = Corners.All(6.5f),
            BorderWidths = new Edges(1, 2.5f, 3, 0.5f), BorderColor = C(4) });
        s.Insert(new Quad { Bounds = B(0.55f, 0.05f, 0.4f, 0.3f), ContentMask = B(0.5f, 0, 0.4f, 0.32f), Background = Background.LinearGradient(90, C(5), C(6, 0.4f)),
            CornerRadii = new Corners(0, 12, 3.3f, 30), BorderWidths = Edges.All(2), BorderColor = C(7, 0.6f) });
        float[] angles = [0, 33.3f, 45, 180, 270, -90.5f];
        for (int i = 0; i < angles.Length; i++)
            s.Insert(new Quad { Bounds = B(0.02f + i * 0.16f, 0.36f, 0.15f, 0.12f), ContentMask = all,
                Background = (i % 2 == 0 ? Background.LinearGradient(angles[i], C(10 + i), C(20 + i, 0.2f)) : Background.LinearGradient(angles[i], C(10 + i), C(20 + i)).WithColorSpace(ColorSpace.Oklab)),
                CornerRadii = Corners.All(i * 2.25f) });
        s.Insert(new Quad { Bounds = B(0.05f, 0.5f, 0.25f, 0.2f), ContentMask = all, Background = Background.PatternSlash(C(30, 0.8f), 3, 2.5f), CornerRadii = Corners.All(4) });
        s.Insert(new Quad { Bounds = B(0.32f, 0.5f, 0.25f, 0.2f), ContentMask = all, Background = Background.Checkerboard(C(31), 3.5f), BorderWidths = Edges.All(1), BorderColor = C(32) });
        s.Insert(new Quad { Bounds = B(0.6f, 0.5f, 0.3f, 0.2f), ContentMask = all, Background = Background.Solid(new Rgba(1.4f, -0.3f, 0.5f, 0.7f)), CornerRadii = Corners.All(500) });
        s.Insert(new Quad { Bounds = B(0.4f, 0.4f, 0.1f, 0.1f), ContentMask = all, Background = Background.Solid(C(33)), BorderWidths = Edges.All(40), BorderColor = C(34, 0.9f) });
        s.Insert(new Quad { Bounds = B(0.45f, 0.45f, 0.2f, 0.2f), ContentMask = all, Background = Background.Solid(C(35)), BorderWidths = Edges.All(2), BorderColor = Rgba.Transparent, CornerRadii = Corners.All(3) });
        s.Insert(new Shadow { Bounds = B(0.1f, 0.72f, 0.2f, 0.15f), ContentMask = all, BlurRadius = 6, CornerRadii = Corners.All(4), Color = new Rgba(0, 0, 0, 0.4f) });
        s.Insert(new InsetShadow { Bounds = B(0.35f, 0.72f, 0.25f, 0.2f), ContentMask = all, BlurRadius = 3, CornerRadii = Corners.All(5), Color = new Rgba(0.1f, 0, 0.3f, 0.8f),
            HoleBounds = B(0.37f, 0.75f, 0.2f, 0.14f), HoleCornerRadii = Corners.All(2) });
        s.Insert(new InsetShadow { Bounds = B(0.62f, 0.72f, 0.15f, 0.2f), ContentMask = all, BlurRadius = 0, Color = new Rgba(0.6f, 0.2f, 0, 1),
            HoleBounds = B(0.64f, 0.74f, 0.1f, 0.1f), HoleCornerRadii = Corners.All(1) });
        s.Insert(new Underline { Bounds = B(0.05f, 0.9f, 0.5f, 0.02f), ContentMask = all, Color = C(40), Thickness = 1 });
        for (int i = 0; i < 40; i++)
        {
            var tile = i % 9 == 8 ? fx.Missing : fx.Glyphs[i % fx.Glyphs.Length];
            float gx = (i % 10) * w / 10f + (i % 3) * 0.3f, gy = (i / 10) * h / 8f + h * 0.05f;
            s.Insert(new MonochromeSprite { Bounds = new(gx, gy, tile.Bounds.Width, tile.Bounds.Height), ContentMask = i % 7 == 0 ? B(0, 0, 0.5f, 0.5f) : all,
                Color = i % 4 == 0 ? new Rgba(0.1f, 0.1f, 0.1f, 1) : C(50 + i, i % 3 == 0 ? 0.55f : 1), Tile = tile });
        }
        for (int i = 0; i < 6; i++)
        {
            var tile = i == 5 ? fx.Missing with { TextureId = new AtlasTextureId(0, AtlasTextureKind.Polychrome) } : fx.Images[i % fx.Images.Length];
            s.Insert(new PolychromeSprite { Bounds = B(0.05f + i * 0.15f, 0.55f + (i % 2) * 0.1f, 0.13f, 0.2f), ContentMask = all,
                Opacity = i == 3 ? 0.5f : 1, Grayscale = i == 2 ? 1u : 0u, CornerRadii = Corners.All(i * 1.5f), Tile = tile });
        }
        for (int i = 0; i < 4; i++)
            s.Insert(new SurfaceSprite { Bounds = B(0.7f + (i % 2) * 0.12f, 0.75f + (i / 2) * 0.1f, 0.11f, 0.09f), ContentMask = all,
                Opacity = i == 1 ? 0.6f : 1, CornerRadii = Corners.All(i), SurfaceId = new SurfaceId((ulong)i) });
        s.Insert(new PathPrimitive { ContentMask = all, Color = Background.Solid(C(60, 0.8f)) },
            [new(new(0.1f * w, 0.1f * h), new(0, 1)), new(new(0.5f * w, 0.15f * h), new(0, 1)), new(new(0.2f * w, 0.6f * h), new(0, 1)),
             new(new(0.5f * w, 0.15f * h), new(0, 0)), new(new(0.7f * w, 0.05f * h), new(0.5f, 0)), new(new(0.9f * w, 0.3f * h), new(1, 1))]);
        s.Insert(new PathPrimitive { ContentMask = B(0.5f, 0.5f, 0.5f, 0.5f), Color = Background.LinearGradient(45, C(61), C(62, 0.3f)) }, Fan(0.75f * w, 0.75f * h, 0.2f * h, 24, reverse: false));
        s.Insert(new Quad { Bounds = B(0.8f, 0.02f, 0.15f, 0.15f), ContentMask = new Bounds(0.85f * w, 0.05f * h, 0, 0), Background = Background.Solid(C(63)) });
        return s;
    }

    static PathVertex[] Fan(float cx, float cy, float radius, int count, bool reverse)
    {
        var v = new PathVertex[count * 3];
        for (int k = 0; k < count; k++)
        {
            double a0 = k * Math.PI * 2 / count, a1 = (k + 1) * Math.PI * 2 / count;
            if (reverse) (a0, a1) = (a1, a0);
            v[k * 3] = new(new(cx, cy), new(0, 1));
            v[k * 3 + 1] = new(new(cx + radius * (float)Math.Cos(a0), cy + radius * (float)Math.Sin(a0)), new(0, 1));
            v[k * 3 + 2] = new(new(cx + radius * (float)Math.Cos(a1), cy + radius * (float)Math.Sin(a1)), new(0, 1));
        }
        return v;
    }

    // Fans, a reversed fan over a forward one (winding cancels), curve triangles, slivers, collinear triangles, far and
    // huge vertices, and explicit bounds larger or smaller than the vertices.
    static Scene PathScene(int w, int h, Fixture fx, int seed)
    {
        var s = new Scene { ViewportSize = new(w, h), ClearColor = Rgba.White };
        var all = new Bounds(0, 0, w, h);
        s.Insert(new PathPrimitive { ContentMask = all, Color = Background.Solid(new Rgba(0.2f, 0.4f, 0.8f, 1)) }, Fan(w * 0.3f, h * 0.5f, h * 0.45f, 60, reverse: false));
        var both = Fan(w * 0.6f, h * 0.5f, h * 0.4f, 30, reverse: false).Concat(Fan(w * 0.6f, h * 0.5f, h * 0.2f, 30, reverse: true)).ToArray();
        s.Insert(new PathPrimitive { ContentMask = all, Color = Background.Solid(new Rgba(0.8f, 0.2f, 0.1f, 0.6f)) }, both);
        s.Insert(new PathPrimitive { ContentMask = all, Color = Background.LinearGradient(10, new Rgba(0, 0, 0, 1), new Rgba(1, 1, 0, 0.5f)).WithColorSpace(ColorSpace.Oklab) },
            [new(new(0, 0), new(0, 0)), new(new(w * 0.5f, h), new(0.5f, 0)), new(new(w, 0), new(1, 1)),
             new(new(0, h), new(0.3f, -2)), new(new(w * 0.2f, 0), new(-1.5f, 0.25f)), new(new(w * 0.9f, h * 0.7f), new(2, 1))]);
        s.Insert(new PathPrimitive { ContentMask = all, Color = Background.Solid(new Rgba(0, 0.6f, 0, 1)) },
            [new(new(0, h * 0.3f), new(0, 1)), new(new(w, h * 0.3001f), new(0, 1)), new(new(w * 0.5f, h * 0.3000004f), new(0, 1)),
             new(new(0, h * 0.8f), new(0, 1)), new(new(w, h * 0.8f), new(0, 1)), new(new(w * 0.5f, h * 0.8f), new(0, 1)),
             new(new(-1e6f, -1e6f), new(0, 1)), new(new(1e6f, -1e6f + 3), new(0, 1)), new(new(0.5f * w, 1e6f), new(0, 1)),
             new(new(1e-30f, 0), new(0, 1)), new(new(0, 1e-30f), new(0, 1)), new(new(1e-30f, 1e-30f), new(0, 1))]);
        s.Insert(new PathPrimitive { Bounds = new(-10, -10, w + 20, h + 20), ContentMask = all, Color = Background.Solid(new Rgba(0.5f, 0, 0.5f, 0.5f)) },
            [new(new(w * 0.1f, h * 0.1f), new(0, 1)), new(new(w * 0.2f, h * 0.1f), new(0, 1)), new(new(w * 0.15f, h * 0.3f), new(0, 1))]);
        s.Insert(new PathPrimitive { Bounds = new(w * 0.4f, h * 0.4f, w * 0.1f, h * 0.1f), ContentMask = all, Color = Background.Solid(new Rgba(1, 0.5f, 0, 1)) },
            Fan(w * 0.45f, h * 0.45f, h * 0.3f, 12, reverse: true));
        var rng = new Random(seed);
        var thin = new PathVertex[30];
        for (int k = 0; k < 30; k += 3)
        {
            float x0 = (float)rng.NextDouble() * w, y0 = (float)rng.NextDouble() * h, dx = (float)rng.NextDouble() * w - x0, dy = (float)rng.NextDouble() * h - y0;
            float t = (float)rng.NextDouble(), eps = k % 2 == 0 ? 1e-4f : 0;
            thin[k] = new(new(x0, y0), new(0, 1));
            thin[k + 1] = new(new(x0 + dx, y0 + dy), new(0, 1));
            thin[k + 2] = new(new(x0 + dx * t + eps, y0 + dy * t - eps), new(0, 1));
        }
        s.Insert(new PathPrimitive { ContentMask = all, Color = Background.Solid(new Rgba(0, 0, 0, 1)) }, thin);
        return s;
    }

    static Scene RandomPaths(int w, int h, int seed)
    {
        var rng = new Random(seed * 7919 + w);
        var s = new Scene { ViewportSize = new(w, h), ClearColor = new Rgba(1, 1, 1, 0.5f) };
        float F(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
        for (int p = 0; p < 8; p++)
        {
            int tris = rng.Next(1, 25);
            var v = new PathVertex[tris * 3];
            float cx = F(-0.2f * w, 1.2f * w), cy = F(-0.2f * h, 1.2f * h), spread = F(1, Math.Max(w, h));
            for (int k = 0; k < v.Length; k++)
            {
                var st = rng.Next(4) switch { 0 => new Point(0, 0), 1 => new Point(0.5f, 0), 2 => new Point(1, 1), _ => new Point(0, 1) };
                v[k] = new(new(cx + F(-spread, spread), cy + F(-spread, spread)), st);
                if (rng.Next(6) == 0) v[k].Xy = new(MathF.Round(v[k].Xy.X) + 0.5f, MathF.Round(v[k].Xy.Y));
            }
            var color = rng.Next(3) == 0 ? Background.LinearGradient(F(0, 360), new Rgba(F(0, 1), F(0, 1), F(0, 1), F(0, 1)), new Rgba(F(0, 1), F(0, 1), F(0, 1), 1))
                : Background.Solid(new Rgba(F(0, 1), F(0, 1), F(0, 1), F(0.2f, 1)));
            var mask = rng.Next(3) == 0 ? new Bounds(F(0, w / 2f), F(0, h / 2f), F(0, w), F(0, h)) : new Bounds(0, 0, w, h);
            s.Insert(new PathPrimitive { ContentMask = mask, Color = color }, v);
        }
        return s;
    }

    // Random primitives of every kind in random paint order. Adversarial scenes also put NaN, infinities, huge, tiny, negative
    // and zero values into bounds, masks, radii, borders, colors, opacities and blur radii, after Scene.Insert's own checks.
    static Scene RandomScene(int w, int h, int seed, Fixture fx, bool adversarial)
    {
        var rng = new Random(seed);
        float F(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
        float[] odd = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e30f, -1e30f, 1e-30f, -3, 0, -0f, 0.5f, 1e7f];
        float Odd(float normal) => adversarial && rng.Next(12) == 0 ? odd[rng.Next(odd.Length)] : normal;
        float Snap(float v) => rng.Next(4) switch { 0 => MathF.Round(v), 1 => MathF.Round(v) + 0.5f, _ => v };
        Bounds RB() => new(Odd(Snap(F(-0.2f * w, w))), Odd(Snap(F(-0.2f * h, h))), Odd(Snap(F(0, w * 0.7f))), Odd(Snap(F(0, h * 0.7f))));
        Bounds Mask() => rng.Next(4) == 0 ? RB() : new Bounds(0, 0, w, h);
        Rgba RC() => new(Odd(F(-0.1f, 1.1f)), Odd(F(0, 1)), Odd(F(0, 1)), Odd(rng.Next(4) switch { 0 => 1, 1 => 0.5f, 2 => F(-0.2f, 1.2f), _ => F(0, 1) }));
        Corners RR() => rng.Next(3) == 0 ? Corners.Zero : new(Odd(Snap(F(0, 20))), Odd(F(0, 20)), Odd(F(0, 40)), Odd(F(0, 8)));
        Edges RE() => rng.Next(2) == 0 ? Edges.Zero : new(Odd(Snap(F(0, 6))), Odd(F(0, 6)), Odd(F(0, 6)), Odd(F(0, 12)));
        Background RBg() => rng.Next(7) switch
        {
            0 => Background.LinearGradient(Odd(F(-360, 360)), RC(), RC()),
            1 => Background.LinearGradient(F(0, 360), RC(), RC()).WithColorSpace(ColorSpace.Oklab),
            2 => Background.PatternSlash(RC(), Odd(F(0, 5)), F(0, 5)),
            3 => Background.Checkerboard(RC(), Odd(F(0.5f, 6))),
            _ => Background.Solid(RC()),
        };

        var s = new Scene { ViewportSize = new(w, h), ClearColor = adversarial && rng.Next(3) == 0 ? new Rgba(Odd(1), F(0, 1), Odd(F(0, 1)), Odd(1)) : RC() };
        int count = rng.Next(20, 80);
        for (int i = 0; i < count; i++)
        {
            switch (rng.Next(8))
            {
                case 0:
                case 1:
                    s.Insert(new Quad { Bounds = new(1, 1, 2, 2), ContentMask = new(0, 0, w, h) });
                    ref var q = ref s.Quads.ItemRef(s.Quads.Count - 1);
                    q.Bounds = RB(); q.ContentMask = Mask(); q.Background = RBg(); q.CornerRadii = RR(); q.BorderWidths = RE();
                    q.BorderColor = rng.Next(2) == 0 ? RC() : Rgba.Transparent;
                    break;
                case 2:
                    s.Insert(new Shadow { Bounds = new(1, 1, 2, 2), ContentMask = new(0, 0, w, h) });
                    ref var sh = ref s.Shadows.ItemRef(s.Shadows.Count - 1);
                    sh.Bounds = RB(); sh.ContentMask = Mask(); sh.BlurRadius = Odd(F(0, 8)); sh.CornerRadii = RR(); sh.Color = RC();
                    break;
                case 3:
                    s.Insert(new InsetShadow { Bounds = new(1, 1, 2, 2), ContentMask = new(0, 0, w, h), Color = Rgba.Black });
                    ref var ins = ref s.InsetShadows.ItemRef(s.InsetShadows.Count - 1);
                    ins.Bounds = RB(); ins.ContentMask = Mask(); ins.BlurRadius = Odd(F(-1, 6)); ins.CornerRadii = RR(); ins.Color = RC();
                    ins.HoleBounds = RB(); ins.HoleCornerRadii = RR();
                    break;
                case 4:
                    s.Insert(new Underline { Bounds = new(1, 1, 2, 2), ContentMask = new(0, 0, w, h) });
                    ref var u = ref s.Underlines.ItemRef(s.Underlines.Count - 1);
                    u.Bounds = RB(); u.ContentMask = Mask(); u.Color = RC();
                    break;
                case 5:
                {
                    var tile = rng.Next(8) == 0 ? fx.Missing : fx.Glyphs[rng.Next(fx.Glyphs.Length)];
                    int runs = rng.Next(1, 12);
                    var color = RC();
                    float gx = Snap(F(-10, w)), gy = Snap(F(-10, h));
                    for (int k = 0; k < runs; k++)
                    {
                        s.Insert(new MonochromeSprite { Bounds = new(1, 1, 2, 2), ContentMask = new(0, 0, w, h) });
                        ref var m = ref s.MonochromeSprites.ItemRef(s.MonochromeSprites.Count - 1);
                        m.Bounds = new(Odd(gx + k * 6.5f), Odd(gy), Odd(tile.Bounds.Width), tile.Bounds.Height);
                        m.ContentMask = Mask(); m.Color = rng.Next(4) == 0 ? RC() : color; m.Tile = tile;
                    }
                    break;
                }
                case 6:
                {
                    s.Insert(new PolychromeSprite { Bounds = new(1, 1, 2, 2), ContentMask = new(0, 0, w, h) });
                    ref var p = ref s.PolychromeSprites.ItemRef(s.PolychromeSprites.Count - 1);
                    p.Bounds = RB(); p.ContentMask = Mask(); p.CornerRadii = RR(); p.Opacity = Odd(rng.Next(2) == 0 ? 1 : F(0, 1));
                    p.Grayscale = (uint)rng.Next(2); p.Tile = rng.Next(8) == 0 ? fx.Missing : fx.Images[rng.Next(fx.Images.Length)];
                    break;
                }
                default:
                {
                    s.Insert(new SurfaceSprite { Bounds = new(1, 1, 2, 2), ContentMask = new(0, 0, w, h) });
                    ref var sf = ref s.Surfaces.ItemRef(s.Surfaces.Count - 1);
                    sf.Bounds = RB(); sf.ContentMask = Mask(); sf.CornerRadii = RR(); sf.Opacity = Odd(F(0, 1));
                    sf.SurfaceId = new SurfaceId((ulong)rng.Next(5));
                    break;
                }
            }
        }
        return s;
    }
}
