using System.Runtime.InteropServices;
using Gpx.Rendering;

namespace Gpx.Core.Tests;

// The parts the X11, Wayland and GDI software presenters share. SoftwarePixels: the selected, scalar and 128-bit paths must match the
// scalar formulas for every byte value, tail length and buffer offset, and write nothing outside the destination.
// SoftwarePresenterCore: frames are reused between draws, so a capture has to be a copy that later frames leave alone.
static class SoftwarePresenterTests
{
    delegate void Bgrx(ReadOnlySpan<byte> rgba, Span<uint> destination, byte fourth);
    delegate void Premultiplied(ReadOnlySpan<byte> rgba, Span<uint> destination);

    // The 128-bit paths write bytes, so they are tested only where words are little-endian (every supported host).
    static (string Name, Bgrx Pack)[] BgrxPaths() => BitConverter.IsLittleEndian
        ? [("selected", SoftwarePixels.PackBgrx), ("scalar", SoftwarePixels.PackBgrxScalar), ("128-bit", SoftwarePixels.PackBgrxVector128)]
        : [("selected", SoftwarePixels.PackBgrx), ("scalar", SoftwarePixels.PackBgrxScalar)];
    static (string Name, Premultiplied Pack)[] PremultipliedPaths() => BitConverter.IsLittleEndian
        ? [("selected", SoftwarePixels.PackPremultipliedBgra), ("scalar", SoftwarePixels.PackPremultipliedBgraScalar), ("128-bit", SoftwarePixels.PackPremultipliedBgraVector128)]
        : [("selected", SoftwarePixels.PackPremultipliedBgra), ("scalar", SoftwarePixels.PackPremultipliedBgraScalar)];

    public static void Register(TestRegistry t) => t.Group("software presenter", t =>
    {
        t.Test("web/surface sprites use the latest CPU upload and disappear when released", () =>
        {
            var core = new SoftwarePresenterCore("software-test", "test presenter");
            var scene = new Scene { ClearColor = Rgba.White, ViewportSize = new(2, 1) };
            scene.Insert(new SurfaceSprite { Bounds = new(0, 0, 1, 1), ContentMask = new(0, 0, 2, 1),
                SurfaceId = new(7), Opacity = 1 });
            byte[] pixels = [255, 0, 0, 255];
            (IntSize, byte[])? Lookup(SurfaceId id) => id.Value == 7 ? (new IntSize(1, 1), pixels) : null;
            core.Render(scene, Lookup);
            core.Show();
            var first = Assert.NotNull(core.Capture());
            Assert.SequenceEqual(new byte[] { 255, 0, 0, 255, 255, 255, 255, 255 }, first.Pixels);
            pixels[0] = 0;
            core.Render(scene, Lookup);
            core.Show();
            Assert.Equal(Rgba.Black, Assert.NotNull(core.Capture()).GetPixel(0, 0));
            core.Render(scene);
            core.Show();
            Assert.Equal(Rgba.White, Assert.NotNull(core.Capture()).GetPixel(0, 0));
            Assert.Equal((byte)255, first.Pixels[0]);
        });

        t.Test("premultiply equals (c * a + 127) / 255 for all 65,536 channel and alpha pairs, and opaque packing keeps every channel", () =>
        {
            // Pixel k holds c = k % 256 in red, 255 - c in green and a spread of c in blue, with alpha k / 256.
            var rgba = new byte[65536 * 4];
            for (int k = 0; k < 65536; k++)
            {
                int c = k & 255;
                rgba[k * 4] = (byte)c; rgba[k * 4 + 1] = (byte)(255 - c); rgba[k * 4 + 2] = (byte)(c * 7 + 3); rgba[k * 4 + 3] = (byte)(k >> 8);
            }
            var packed = new uint[65536];
            foreach (var (name, pack) in PremultipliedPaths())
            {
                pack(rgba, packed);
                for (int k = 0; k < packed.Length; k++)
                    if (packed[k] != Premultiply(rgba, k))
                        Assert.Fail($"{name} premultiplied pixel {k} (c={k & 255}, a={k >> 8}): expected {Premultiply(rgba, k):x8}, got {packed[k]:x8}");
            }
            foreach (var (name, pack) in BgrxPaths())
                foreach (byte fourth in new byte[] { 0, 0xFF })
                {
                    pack(rgba, packed, fourth);
                    for (int k = 0; k < packed.Length; k++)
                        if (packed[k] != Opaque(rgba, k, fourth))
                            Assert.Fail($"{name} fourth={fourth} pixel {k}: expected {Opaque(rgba, k, fourth):x8}, got {packed[k]:x8}");
                }
        });

        t.Test("every path matches the scalar formulas at every tail length, source offset and destination offset, and writes only its destination", () =>
        {
            var random = new Random(20261209);
            var pixelCounts = Enumerable.Range(0, 71).Concat([127, 128, 129, 1021, 1280 * 3, 257 * 13]).ToArray();
            var source = new byte[(pixelCounts.Max() + 1) * 4 + 3];
            random.NextBytes(source);
            // Transparent and opaque runs, so the premultiply sees both ends in vector steps and in tails.
            for (int k = 0; k < 8; k++) { source[k * 4 + 3] = 0; source[(k + 8) * 4 + 3] = 255; }
            foreach (int pixels in pixelCounts)
                for (int sourceOffset = 0; sourceOffset < 4; sourceOffset++)
                {
                    var rgba = source.AsSpan(sourceOffset, pixels * 4);
                    // A destination may start at any byte (the packers never need aligned words), with guard bytes on both sides.
                    for (int targetOffset = 0; targetOffset < 4; targetOffset++)
                    {
                        string at = $"at {pixels} pixels, source offset {sourceOffset}, destination offset {targetOffset}";
                        foreach (var (name, pack) in BgrxPaths())
                            foreach (byte fourth in new byte[] { 0, 0xFF })
                                Check($"{name} fourth={fourth} {at}", rgba, targetOffset, (r, d) => pack(r, d, fourth), (r, k) => Opaque(r, k, fourth));
                        foreach (var (name, pack) in PremultipliedPaths())
                            Check($"{name} premultiplied {at}", rgba, targetOffset, pack, Premultiply);
                    }
                }
        });

        t.Test("source alpha never reaches opaque output and every colour byte keeps its value at every position of a vector step", () =>
        {
            if (!BitConverter.IsLittleEndian) throw new TestSkippedException("byte order of the packed words is little-endian");
            // One pixel per value of each channel, at every position of a 4-pixel vector step.
            var rgba = new byte[256 * 4 * 4];
            for (int value = 0; value < 256; value++)
                for (int channel = 0; channel < 4; channel++)
                    rgba[(value * 4 + channel) * 4 + channel] = (byte)value;
            var packed = new uint[rgba.Length / 4];
            foreach (var (name, pack) in BgrxPaths())
                foreach (byte fourth in new byte[] { 0, 0xFF })
                {
                    Array.Fill(packed, 0x5A5A5A5Au);
                    pack(rgba, packed, fourth);
                    var bytes = MemoryMarshal.AsBytes(packed.AsSpan());
                    for (int pixel = 0; pixel < packed.Length; pixel++)
                    {
                        int k = pixel * 4;
                        Assert.Equal(rgba[k + 2], bytes[k], $"{name}: blue of pixel {pixel}");
                        Assert.Equal(rgba[k + 1], bytes[k + 1], $"{name}: green of pixel {pixel}");
                        Assert.Equal(rgba[k], bytes[k + 2], $"{name}: red of pixel {pixel}");
                        Assert.Equal(fourth, bytes[k + 3], $"{name}: fourth byte of pixel {pixel}");
                    }
                }
        });

        t.Test("mismatched and partial-pixel lengths are rejected on every path before any byte is written", () =>
        {
            (int Bytes, int Words)[] cases = [(16, 3), (15, 4), (16, 5), (17, 4), (36, 8), (28, 8), (30, 8), (30, 7)];
            foreach (var (bytes, words) in cases)
            {
                foreach (var (name, pack) in BgrxPaths())
                {
                    var target = new uint[words];
                    Assert.Throws<ArgumentException>(() => pack(new byte[bytes], target, 0xFF));
                    Assert.True(target.All(value => value == 0), $"{name}: a rejected {bytes}-byte call left {words} words untouched");
                }
                foreach (var (name, pack) in PremultipliedPaths())
                {
                    var target = new uint[words];
                    Assert.Throws<ArgumentException>(() => pack(new byte[bytes], target));
                    Assert.True(target.All(value => value == 0), $"{name}: a rejected {bytes}-byte call left {words} words untouched");
                }
            }
        });

        t.Test("captures keep their pixels while later frames reuse the presenter's frames, single- and double-buffered", () =>
        {
            foreach (bool doubleBuffered in new[] { false, true })
            {
                var core = new SoftwarePresenterCore("software-test", "test presenter", doubleBuffered);
                Assert.Equal(new RendererInfo("software-test", "None", "CPU: Gpx SoftwareRaster", "Cpu", true, "test presenter"), core.Info);
                Assert.Null(core.Capture(), "no capture before the first frame is shown");
                Assert.Null(core.Shown);
                var scene = new Scene { ClearColor = new(1, 0, 0, 1), ViewportSize = new(6, 4) };
                core.Render(scene);
                Assert.Null(core.Capture(), "a rendered frame is not captured before it is shown");
                core.Show();
                var red = Assert.NotNull(core.Capture());
                Assert.True(ReferenceEquals(red, core.Capture()), "a second capture of the same frame reuses the copy");
                var captures = new List<(RgbaImage Image, byte[] Pixel)> { (red, [255, 0, 0, 255]) };
                (Rgba Color, byte[] Pixel)[] next = [(new(0, 0, 1, 1), [0, 0, 255, 255]), (new(0, 1, 0, 1), [0, 255, 0, 255]), (new(1, 1, 1, 1), [255, 255, 255, 255])];
                foreach (var (color, pixel) in next)
                {
                    scene.ClearColor = color;
                    var frame = core.Render(scene);
                    core.Show();
                    Assert.True(ReferenceEquals(frame, core.Shown), "Show marks the rendered frame as shown");
                    var image = Assert.NotNull(core.Capture());
                    Assert.False(captures.Any(c => ReferenceEquals(c.Image, image)), "every frame returns a new capture");
                    captures.Add((image, pixel));
                }
                foreach (var (image, pixel) in captures)
                {
                    Assert.Equal(6, image.Width);
                    Assert.Equal(4, image.Height);
                    for (int k = 0; k < image.Pixels.Length; k += 4)
                        Assert.SequenceEqual(pixel, image.Pixels.Skip(k).Take(4), $"doubleBuffered={doubleBuffered}: capture of {string.Join(",", pixel)} at byte {k}");
                }

                // A frame that is rendered but never shown (a present that failed) leaves the shown frame and its capture alone when
                // double-buffered; single-buffered, the next capture copies the newly rendered pixels.
                var shown = core.Shown;
                var white = Assert.NotNull(core.Capture());
                scene.ClearColor = new(0, 0, 0, 1);
                var back = core.Render(scene);
                Assert.True(ReferenceEquals(white, core.Capture()), "an unshown frame does not replace the capture");
                Assert.True(ReferenceEquals(shown, core.Shown), "an unshown frame does not change the shown frame");
                Assert.Equal(doubleBuffered, !ReferenceEquals(back, shown), "double-buffered presenters render into the frame that is not shown");
                if (doubleBuffered)
                {
                    Assert.True(ReferenceEquals(back, core.Render(scene)), "a failed present reuses the same back frame");
                    Assert.SequenceEqual(new byte[] { 255, 255, 255, 255 }, core.Shown!.Snapshot().Pixels.Take(4), "the shown frame keeps its pixels");
                }

                core.Release();
                Assert.Null(core.Capture(), "no capture after release");
                Assert.Null(core.Shown);
            }
        });

        t.Test("steady frames of one size reuse the presenter's pixels instead of allocating a frame each", () =>
        {
            foreach (bool doubleBuffered in new[] { false, true })
            {
                var core = new SoftwarePresenterCore("software-test", "test presenter", doubleBuffered);
                var scene = new Scene { ClearColor = new(0.2f, 0.4f, 0.6f, 1), ViewportSize = new(256, 256) };
                for (int i = 0; i < 4; i++) { core.Render(scene); core.Show(); }
                long allocated = Alloc.Measure(() => { for (int i = 0; i < 10; i++) { core.Render(scene); core.Show(); } });
                Assert.True(allocated < 256 * 256 * 4, $"doubleBuffered={doubleBuffered}: 10 frames of 256x256 allocated {allocated} bytes, at least one frame's worth");
                core.Release();
            }
        });
    });

    // The scalar formulas the presenters started with: X11 (fourth 0) and Wayland opaque / GDI (fourth 255) ...
    static uint Opaque(ReadOnlySpan<byte> rgba, int pixel, byte fourth)
    {
        int k = pixel * 4;
        return (uint)fourth << 24 | (uint)(rgba[k] << 16 | rgba[k + 1] << 8 | rgba[k + 2]);
    }

    // ... and Wayland's premultiplied ARGB8888.
    static uint Premultiply(ReadOnlySpan<byte> rgba, int pixel)
    {
        int k = pixel * 4, a = rgba[k + 3];
        int r = (rgba[k] * a + 127) / 255, g = (rgba[k + 1] * a + 127) / 255, b = (rgba[k + 2] * a + 127) / 255;
        return (uint)a << 24 | (uint)r << 16 | (uint)g << 8 | (uint)b;
    }

    delegate uint Expected(ReadOnlySpan<byte> rgba, int pixel);

    static void Check(string what, ReadOnlySpan<byte> rgba, int targetOffset, Premultiplied pack, Expected expected)
    {
        int pixels = rgba.Length / 4;
        var target = new byte[targetOffset + pixels * 4 + 7];
        Array.Fill(target, (byte)0xA5);
        var words = MemoryMarshal.Cast<byte, uint>(target.AsSpan(targetOffset, pixels * 4));
        pack(rgba, words);
        for (int k = 0; k < pixels; k++)
            if (words[k] != expected(rgba, k)) Assert.Fail($"{what}: pixel {k} expected {expected(rgba, k):x8}, got {words[k]:x8}");
        Assert.True(target.AsSpan(0, targetOffset).IndexOfAnyExcept((byte)0xA5) < 0 && target.AsSpan(targetOffset + pixels * 4).IndexOfAnyExcept((byte)0xA5) < 0,
            $"{what}: wrote outside the destination");
    }
}
