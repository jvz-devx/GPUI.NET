using Gpx.Testing;

namespace Gpx.Core.Tests;

// Window.BuildImageTile turns a decoded image into the premultiplied BGRA pixels of its atlas tile, scaled down when the atlas
// asks for a smaller tile. These tests pin its bytes to the per-pixel loop it used before it got a column table and a vector
// premultiply: the same source pixel for every output pixel, and (c * a + 127) / 255 for every color byte.
static class ImageTileParityTests
{
    static (IntSize Size, byte[] Pixels) Reference(RgbaImage image, int maxTileSize)
    {
        int edge = Math.Max(image.Width, image.Height);
        if (edge <= maxTileSize) return (new(image.Width, image.Height), image.ToPremultipliedBgra());

        int width = Math.Max(1, (int)((long)image.Width * maxTileSize / edge));
        int height = Math.Max(1, (int)((long)image.Height * maxTileSize / edge));
        var pixels = new byte[checked(width * height * 4)];
        int dest = 0;
        for (int row = 0; row < height; row++)
        {
            int sourceRow = (int)(((2L * row + 1) * image.Height) / (2L * height)) * image.Width;
            for (int col = 0; col < width; col++)
            {
                int source = (sourceRow + (int)(((2L * col + 1) * image.Width) / (2L * width))) * 4;
                int alpha = image.Pixels[source + 3];
                pixels[dest++] = (byte)((image.Pixels[source + 2] * alpha + 127) / 255);
                pixels[dest++] = (byte)((image.Pixels[source + 1] * alpha + 127) / 255);
                pixels[dest++] = (byte)((image.Pixels[source] * alpha + 127) / 255);
                pixels[dest++] = (byte)alpha;
            }
        }
        return (new(width, height), pixels);
    }

    /// <summary>Random pixels. Translucent images mix alpha 0, 1, 254 and 255 in with random alpha.</summary>
    static RgbaImage Noise(int width, int height, int seed, bool opaque, int extraBytes = 0)
    {
        var random = new Random(seed);
        var pixels = new byte[width * height * 4 + extraBytes];
        random.NextBytes(pixels);
        ReadOnlySpan<byte> edges = [0, 1, 254, 255];
        for (int index = 3; index < width * height * 4; index += 4)
        {
            if (opaque) pixels[index] = 255;
            else if (pixels[index] % 3 == 0) pixels[index] = edges[pixels[index] % 4];
        }
        return new RgbaImage(width, height, pixels);
    }

    static void Same(RgbaImage image, int maxTileSize, string what)
    {
        var expected = Reference(image, maxTileSize);
        var actual = Window.BuildImageTile(image, maxTileSize);
        Assert.Equal(expected.Size, actual.Size, what);
        if (!expected.Pixels.AsSpan().SequenceEqual(actual.Pixels))
        {
            int at = expected.Pixels.AsSpan().CommonPrefixLength(actual.Pixels);
            Assert.Fail($"{what}: byte {at} of {expected.Pixels.Length} differs" +
                (at < Math.Min(expected.Pixels.Length, actual.Pixels.Length) ? $" (expected {expected.Pixels[at]}, got {actual.Pixels[at]})" : $" (got {actual.Pixels.Length} bytes)"));
        }
    }

    public static void Register(TestRegistry tests) => tests.Group("image tiles", group =>
    {
        group.Test("every color and alpha pair premultiplies to (c * a + 127) / 255", () =>
        {
            // 256 x 256 pixels: each of the three color bytes meets each alpha once.
            var pixels = new byte[256 * 256 * 4];
            for (int value = 0; value < 256; value++)
                for (int alpha = 0; alpha < 256; alpha++)
                {
                    int offset = (value * 256 + alpha) * 4;
                    pixels[offset] = (byte)value; pixels[offset + 1] = (byte)(255 - value); pixels[offset + 2] = (byte)(value * 7 + alpha); pixels[offset + 3] = (byte)alpha;
                }
            var (size, tile) = Window.BuildImageTile(new RgbaImage(256, 256, pixels), 256);
            Assert.Equal(new IntSize(256, 256), size);
            Assert.Equal(pixels.Length, tile.Length);
            for (int offset = 0; offset < pixels.Length; offset += 4)
            {
                int alpha = pixels[offset + 3];
                bool same = tile[offset] == (pixels[offset + 2] * alpha + 127) / 255 && tile[offset + 1] == (pixels[offset + 1] * alpha + 127) / 255
                    && tile[offset + 2] == (pixels[offset] * alpha + 127) / 255 && tile[offset + 3] == alpha;
                if (!same) Assert.Fail($"pixel {offset / 4} ({pixels[offset]}, {pixels[offset + 1]}, {pixels[offset + 2]}, {alpha}) became ({tile[offset + 2]}, {tile[offset + 1]}, {tile[offset]}, {tile[offset + 3]})");
            }
            // The same grid scaled down keeps the pairs it samples exact as well.
            foreach (int maxTileSize in new[] { 255, 128, 100, 85, 3 }) Same(new RgbaImage(256, 256, pixels), maxTileSize, $"grid at {maxTileSize}");
        });

        group.Test("full-size tiles are ToPremultipliedBgra byte for byte, with every vector tail and stray trailing bytes", () =>
        {
            for (int count = 0; count <= 37; count++)
                for (int extra = 0; extra <= 3; extra++)
                    foreach (bool opaque in new[] { false, true })
                    {
                        var image = Noise(count, 1, count * 8 + extra, opaque, extra);
                        var (size, tile) = Window.BuildImageTile(image, Math.Max(1, count));
                        Assert.Equal(new IntSize(count, 1), size);
                        Assert.SequenceEqual(image.ToPremultipliedBgra(), tile, $"{count} pixels and {extra} stray bytes");
                    }
            // A whole extra pixel past width x height is converted too, as ToPremultipliedBgra does.
            var long5 = Noise(3, 3, 99, false, 5);
            Assert.SequenceEqual(long5.ToPremultipliedBgra(), Window.BuildImageTile(long5, 3).Pixels);
            var image2 = Noise(64, 48, 5, false);
            Assert.False(ReferenceEquals(image2.Pixels, Window.BuildImageTile(image2, 64).Pixels), "the tile owns a new array");
        });

        group.Test("downsampled tiles match the per-pixel reference for odd shapes, ratios and alpha", () =>
        {
            (int Width, int Height)[] shapes =
            [
                (1, 2), (2, 1), (1, 9), (9, 1), (2, 2), (3, 5), (5, 3), (16, 16), (17, 31), (33, 64), (64, 33), (255, 257),
                (640, 480), (1023, 3), (3, 1023), (1280, 720), (701, 1999),
            ];
            var random = new Random(17);
            int checkedTiles = 0;
            foreach (var (width, height) in shapes)
                foreach (bool opaque in new[] { false, true })
                {
                    var image = Noise(width, height, width * 7919 + height, opaque);
                    int edge = Math.Max(width, height);
                    int[] sizes = [1, 2, 3, 4, 5, 7, 8, 9, edge / 3, edge / 2, edge * 2 / 3, edge - 1, 1 + random.Next(edge), 1 + random.Next(edge)];
                    foreach (int maxTileSize in sizes)
                    {
                        if (maxTileSize < 1 || maxTileSize >= edge) continue;
                        Same(image, maxTileSize, $"{width}x{height} {(opaque ? "opaque" : "translucent")} at {maxTileSize}");
                        checkedTiles++;
                    }
                }
            Assert.True(checkedTiles > 300, $"only {checkedTiles} tiles were compared");
            // Tile sizes at and above the image edge take the full-size path.
            var small = Noise(40, 30, 3, false);
            foreach (int maxTileSize in new[] { 40, 41, 4096, int.MaxValue }) Same(small, maxTileSize, $"40x30 at {maxTileSize}");
        });

        group.Test("an image whose pixel array is too short fails like the per-pixel loop", () =>
        {
            // The constructor refuses a short array (R13-SUSPECTS); a `with` expression is not checked again, so the tile builder
            // must still fail like the per-pixel loop for one made that way.
            Assert.Throws<ArgumentException>(() => new RgbaImage(8, 8, new byte[100]));
            var truncated = new RgbaImage(8, 8, new byte[256]) with { Pixels = new byte[100] };
            Assert.Throws<IndexOutOfRangeException>(() => Reference(truncated, 4));
            Assert.Throws<IndexOutOfRangeException>(() => Window.BuildImageTile(truncated, 4));
            Assert.SequenceEqual(truncated.ToPremultipliedBgra(), Window.BuildImageTile(truncated, 8).Pixels);
            var empty = new RgbaImage(0, 5, []);
            Assert.Throws<IndexOutOfRangeException>(() => Reference(empty, 2));
            Assert.Throws<IndexOutOfRangeException>(() => Window.BuildImageTile(empty, 2));
            // 40 of 64 rows present: the third of four output rows reads past the end.
            var partial = new RgbaImage(64, 64, new byte[64 * 64 * 4]) with { Pixels = Noise(64, 40, 1, false).Pixels };
            Assert.Throws<IndexOutOfRangeException>(() => Window.BuildImageTile(partial, 4));
        });

        group.Test("building a tile allocates its pixels and no source-sized scratch", () =>
        {
            var image = Noise(1024, 1024, 21, false);
            foreach (int maxTileSize in new[] { 300, 1024 })
            {
                for (int warmup = 0; warmup < 3; warmup++) Window.BuildImageTile(image, maxTileSize);
                byte[] pixels = [];
                long allocated = Alloc.Measure(() => (_, pixels) = Window.BuildImageTile(image, maxTileSize));
                Assert.True(allocated <= pixels.Length + 256, $"a {maxTileSize} px tile of {pixels.Length} bytes allocated {allocated} bytes");
            }
        });
    });
}
