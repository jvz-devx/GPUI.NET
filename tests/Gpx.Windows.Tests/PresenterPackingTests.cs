using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>The software presenter's RGBA to BGRX packing (OS-independent; runs on every host).</summary>
static class PresenterPackingTests
{
    public static void Register(TestRegistry suite) => suite.Group("portable/presenter/packing", tests =>
    {
        tests.Test("the scalar and 128-bit paths write B,G,R,255 byte for byte for every tail length and buffer offset", () =>
        {
            var random = new Random(20261209);
            var pixelCounts = Enumerable.Range(0, 71).Concat([127, 128, 129, 1021, 1280 * 3, 257 * 13]);
            foreach (int pixels in pixelCounts)
                foreach (int offset in new[] { 0, 1, 2, 3 })
                {
                    int length = pixels * 4;
                    var source = new byte[offset + length + 5];
                    random.NextBytes(source);
                    var rgba = source.AsSpan(offset, length);
                    var expected = Reference(rgba);
                    Check("scalar", BgrxPacker.PackScalar, rgba, expected, offset, pixels);
                    Check("128-bit", BgrxPacker.PackVector128, rgba, expected, offset, pixels);
                    Check("selected", BgrxPacker.Pack, rgba, expected, offset, pixels);
                }
        });

        tests.Test("source alpha never reaches the output and every colour byte keeps its value", () =>
        {
            // One pixel per value of each channel, at every position of a 4-pixel vector step.
            var rgba = new byte[256 * 4 * 4];
            for (int value = 0; value < 256; value++)
                for (int channel = 0; channel < 4; channel++)
                    rgba[(value * 4 + channel) * 4 + channel] = (byte)value;
            var packed = new byte[rgba.Length];
            foreach (var pack in new Packer[] { BgrxPacker.PackScalar, BgrxPacker.PackVector128, BgrxPacker.Pack })
            {
                Array.Fill(packed, (byte)0x5A);
                pack(rgba, packed);
                for (int pixel = 0; pixel < packed.Length / 4; pixel++)
                {
                    int at = pixel * 4;
                    Assert.Equal(rgba[at + 2], packed[at], $"blue of pixel {pixel}");
                    Assert.Equal(rgba[at + 1], packed[at + 1], $"green of pixel {pixel}");
                    Assert.Equal(rgba[at], packed[at + 2], $"red of pixel {pixel}");
                    Assert.Equal((byte)255, packed[at + 3], $"padding byte of pixel {pixel}");
                }
            }
        });

        tests.Test("mismatched and partial-pixel lengths are rejected before any byte is written", () =>
        {
            foreach (var pack in new Packer[] { BgrxPacker.PackScalar, BgrxPacker.PackVector128, BgrxPacker.Pack })
            {
                var target = new byte[32];
                Assert.Throws<ArgumentException>(() => pack(new byte[36], target));
                Assert.Throws<ArgumentException>(() => pack(new byte[28], target));
                Assert.Throws<ArgumentException>(() => pack(new byte[30], new byte[30]));
                Assert.True(target.All(value => value == 0), "a rejected call left the destination untouched");
            }
        });
    });

    delegate void Packer(ReadOnlySpan<byte> rgba, Span<byte> bgrx);

    /// <summary>The presenter's original per-pixel loop.</summary>
    static byte[] Reference(ReadOnlySpan<byte> rgba)
    {
        var bgrx = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4) { bgrx[i] = rgba[i + 2]; bgrx[i + 1] = rgba[i + 1]; bgrx[i + 2] = rgba[i]; bgrx[i + 3] = 255; }
        return bgrx;
    }

    static void Check(string path, Packer pack, ReadOnlySpan<byte> rgba, byte[] expected, int offset, int pixels)
    {
        // Guard bytes on both sides show a write outside the destination.
        var target = new byte[offset + rgba.Length + 7];
        Array.Fill(target, (byte)0xA5);
        pack(rgba, target.AsSpan(offset, rgba.Length));
        Assert.True(target.AsSpan(offset, rgba.Length).SequenceEqual(expected), $"{path} path differs from the reference at {pixels} pixels, offset {offset}");
        Assert.True(target.AsSpan(0, offset).IndexOfAnyExcept((byte)0xA5) < 0 && target.AsSpan(offset + rgba.Length).IndexOfAnyExcept((byte)0xA5) < 0,
            $"{path} path wrote outside the destination at {pixels} pixels, offset {offset}");
    }
}
