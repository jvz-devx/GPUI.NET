using System.Buffers.Binary;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Imaging;
using Gpx.Testing;
using static Gpx.Testing.FuzzImages;

namespace Gpx.Windows.Tests;

// Fuzzing of the Windows clipboard codec, the SVG preprocessor and WIC decoding (R12-FUZZ). The clipboard and SVG properties call
// managed code only and run everywhere; the WIC ones need Windows. Contract: null (or the documented result), never an exception,
// never a hang.
#pragma warning disable CA1416 // the WIC bodies run only on Windows; the rest call managed helpers
static class FuzzTests
{
    static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);

    public static void Register(TestRegistry t)
    {
        t.Test("fuzz/clipboard: DibToBmp takes any block and returns null or the block behind a file header with an unwrapped pixel offset", () =>
            Prop.ForAll(g => g.Chance(0.2) ? new Case(Fuzz.Bytes(g, g.Int(0, 80)), false) : DibCase(g), c =>
            {
                var dib = c.Bytes;
                var bmp = Fuzz.NoThrow(Fuzz.Run(() => ClipboardCodec.DibToBmp(dib), Hang), 4L * dib.Length + 4096, "DibToBmp");
                uint header = dib.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(dib) : 0;
                if (dib.Length < 40 || header < 40 || header > dib.Length) { Assert.Null(bmp, "a block without a whole header"); return; }
                int bits = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
                uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(16)), used = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(32));
                ulong table = bits <= 8 ? (used == 0 ? 1UL << bits : used) * 4UL : header == 40 && compression is 3 ? 12UL : header == 40 && compression is 6 ? 16UL : 0;
                ulong offset = 14UL + header + table;
                if (offset > uint.MaxValue) { Assert.Null(bmp, $"pixel offset {offset} does not fit the file header"); return; }
                Assert.NotNull(bmp, "a block with a whole header");
                Assert.True(bmp![0] == 'B' && bmp[1] == 'M', "BM signature");
                Assert.Equal((uint)(14 + dib.Length), BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(2)), "file size");
                Assert.Equal((uint)offset, BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(10)), "pixel offset");
                Assert.True(bmp.AsSpan(14).SequenceEqual(dib), "the block follows the file header unchanged");
            }, cases: 500, seed: 0x52313246555a5a30));

        t.Test("fuzz/clipboard: ReadWireText and HashMatches take any clipboard data", () =>
            Prop.ForAll(g => (Text: g.String(0, 40, "ab\r\n\0 𐀀é"), Hash: Fuzz.Bytes(g, g.Pick(0, 7, 8, 9, 16))), c =>
            {
                var text = Fuzz.NoThrow(Fuzz.Run(() => ClipboardCodec.ReadWireText(c.Text.AsSpan()), Hang), 64L * c.Text.Length + 4096, "ReadWireText")!;
                Assert.False(text.Contains('\0'), "read text stops at the first NUL");
                Fuzz.NoThrow(Fuzz.Run(() => ClipboardCodec.HashMatches(c.Hash, text), Hang), 64L * text.Length + 4096, "HashMatches");
            }, cases: 300, seed: 0x52313246555a5a31));

        t.Test("fuzz/svg: Parse takes damaged SVG text and returns null or an svg root sized to the viewport", () =>
            Prop.ForAll(SvgText, c =>
            {
                var xml = Fuzz.NoThrow(Fuzz.Run(() => D2DSvgRasterizer.Parse(c.Svg, c.W, c.H), Hang), 64L * c.Svg.Length + (1 << 20), "D2DSvgRasterizer.Parse");
                if (xml is null) return;
                var root = System.Xml.Linq.XElement.Parse(System.Text.Encoding.UTF8.GetString(xml));
                Assert.Equal("svg", root.Name.LocalName, "root");
                Assert.Equal("none", root.Attribute("preserveAspectRatio")?.Value, "preserveAspectRatio");
            }, cases: 300, seed: 0x52313246555a5a32));

        // R12-FUZZ D2DSvgRasterizer.Rasterize: a singular transform returned a transparent image through checked(w * h * 4), which threw
        // OverflowException for sizes past 2 GB of pixels.
        t.Test("regress/svg-singular: a singular transform gives null or a transparent image of the asked size for any size", () =>
            // Small sizes, sizes past an array (never a valid size of gigabytes: the test would allocate it), and non-positive ones.
            Prop.ForAll(g =>
            {
                var (w, h) = g.Int(0, 2) switch
                {
                    0 => (g.Int(1, 64), g.Int(1, 64)),
                    1 => g.Pick((46341, 46341), (32768, 16384), (65536, 8192), (int.MaxValue, 1), (int.MaxValue, int.MaxValue), (1 << 24, 128),
                        (23171, 23171), (g.Int(23171, 65536), g.Int(23171, 65536)), (1 << 29, 1)),
                    _ => (g.Pick(0, -1, int.MinValue, g.Int(1, 64)), g.Pick(0, -1, int.MinValue)),
                };
                return g.Bool() ? (W: w, H: h, Svg: g.Bool()) : (W: h, H: w, Svg: g.Bool());
            }, c =>
            {
                byte[] svg = c.Svg ? "<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'/>"u8.ToArray() : "<html/>"u8.ToArray();
                var size = new IntSize(c.W, c.H);
                bool fits = ImageLimits.Fits(c.W, c.H);
                var image = Fuzz.NoThrow(Fuzz.Run(() => D2DSvgRasterizer.Rasterize(svg, size, new TransformationMatrix(0, 0, 0, 0, 1, 1)), Hang),
                    (fits ? 4L * c.W * c.H : 0) + (1 << 20), "D2DSvgRasterizer.Rasterize");
                if (image is null) { Assert.False(c.Svg && fits, "an SVG document at a size that fits"); return; }
                Assert.True(c.Svg && fits, "an SVG document at a size that fits");
                Assert.Equal(size, new IntSize(image.Width, image.Height), "size");
                Assert.Equal((long)c.W * c.H * 4, image.Pixels.LongLength, "pixel bytes");
            }, cases: 200, seed: 0x52313246555a5a33));

        t.WindowsOnly("fuzz/wic: Decode returns null or whole frames for damaged PNG, GIF and BMP files", "Windows only (WIC)", () =>
            Prop.ForAll(g => g.Int(0, 2) switch { 0 => PngCase(g), 1 => GifCase(g), _ => Bmp(DibCase(g)) }, c =>
            {
                var image = Fuzz.NoThrow(Fuzz.Run(() => WicImageDecoder.Decode(c.Bytes), Hang), long.MaxValue, "WicImageDecoder.Decode");
                if (image is null) { Assert.False(c.Valid && c.W > 0, "an undamaged PNG or BMP decodes"); return; }
                Assert.True(image.Frames.Count > 0, "frames");
                foreach (var frame in image.Frames)
                {
                    var img = frame.Image;
                    Assert.True(img.Width > 0 && img.Height > 0 && (long)img.Width * img.Height * 4 == img.Pixels.LongLength, $"frame {img.Width}x{img.Height}");
                    Assert.True(frame.Delay >= TimeSpan.Zero, "delay");
                }
            }, cases: 100, seed: 0x52313246555a5a34));

        // R12-FUZZ WicImageDecoder: checked((int)(w * h * 4)) in Frame and checked(width * height * 4) for the GIF canvas threw
        // OverflowException (past the WindowsApiException catch) for a header that declares 2 GB or more of pixels.
        t.WindowsOnly("regress/wic-size: a header declaring more pixels than an array holds decodes to null", "Windows only (WIC)", () =>
            Prop.ForAll(g =>
            {
                if (g.Bool())
                {
                    var (w, h) = g.Pick((32768, 16384), (32768, 32768), (23171, 23171), (30000, 20000), (32768, g.Int(16384, 32768)));
                    var ihdr = new byte[13];
                    BinaryPrimitives.WriteInt32BigEndian(ihdr, w); BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
                    ihdr[8] = 8; ihdr[9] = 6;
                    return new Case(PngFile(g, [("IHDR", ihdr), ("IDAT", Zlib(new byte[g.Int(1, 64)])), ("IEND", [])], seal: true, edgeLength: false), false, w, h);
                }
                // A two-frame GIF (the composited path) on a logical screen past 2 GB of pixels.
                int sw = g.Int(23171, 65535), sh = g.Int(Math.Max(1, (int)(Array.MaxLength / 4 / sw) + 1), 65535);
                byte[] palette = [0, 0, 0, 255, 255, 255];
                GifFrame Frame() => new(0, 0, 1, 1, null, false, 2, Lzw(2, [1]), -1);
                return new Case(GifFile(sw, sh, palette, [Frame(), Frame()], trailer: true), false, sw, sh);
            }, c => Assert.Null(Fuzz.NoThrow(Fuzz.Run(() => WicImageDecoder.Decode(c.Bytes), Hang), long.MaxValue, $"{c.W}x{c.H}"), $"{c.W}x{c.H}"),
            cases: 30, seed: 0x52313246555a5a35));

        // R12-FUZZ WicImageDecoder had no ImageLimits: a 67-byte PNG header of 32768 x 1025 allocated 128 MB before WIC found no
        // pixel data, a GIF logical screen of 8192 x 8192 a 256 MB canvas, and a GIF of small frames on a large screen one canvas copy
        // per frame with no budget. It now refuses what the Linux decoders refuse (32M pixels a frame, 4,096 frames, 256 MB of
        // frames), before allocating.
        t.WindowsOnly("regress/wic-limits: a header over ImageLimits decodes to null without allocating the image, as on Linux", "Windows only (WIC)", () =>
            Prop.ForAll(LimitCase, c =>
            {
                var image = Fuzz.NoThrow(Fuzz.Run(() => WicImageDecoder.Decode(c.Bytes), Hang), c.Allowed, c.ToString());
                if (c.Frames == 0) { Assert.Null(image, c.ToString()); return; }
                Assert.NotNull(image, c.ToString());
                Assert.Equal(c.Frames, image!.Frames.Count, $"{c} frames");
            }, cases: 24, seed: 0x52313246555a5a36));
    }

    // A file around a limit, the frames it decodes to (0 = null) and the bytes the decode may allocate: 16 MB when a header alone is
    // over a limit, up to the 256 MB budget when frames are refused as they reach it. The GIF frames are 1 x 1 on the logical screen.
    readonly record struct LimitInput(byte[] Bytes, string What, int Frames, long Allowed = 16L << 20)
    {
        public override string ToString() => $"{What} ({Bytes.Length} bytes)";
    }

    static LimitInput LimitCase(Gen g)
    {
        byte[] palette = [0, 0, 0, 255, 255, 255];
        static GifFrame Frame() => new(0, 0, 1, 1, null, false, 2, Lzw(2, [1]), -1);
        LimitInput Gif(int sw, int sh, int frames, int expect, long allowed = 16L << 20) =>
            new(GifFile(sw, sh, palette, [.. Enumerable.Range(0, frames).Select(_ => Frame())], trailer: true), $"GIF {sw}x{sh}, {frames} frames", expect, allowed);
        switch (g.Int(0, 3))
        {
            case 0: // one frame over 32M pixels or 32768 a side, under 2 GB
            {
                var (w, h) = g.Pick((32768, 1025), (8193, 4097), (5793, 5793), (32769, 1), (1, 32769), (16384, 2049), (g.Int(5793, 32768), 32768));
                var ihdr = new byte[13];
                BinaryPrimitives.WriteInt32BigEndian(ihdr, w); BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
                ihdr[8] = 8; ihdr[9] = 6;
                return new(PngFile(g, [("IHDR", ihdr), ("IDAT", Zlib(new byte[g.Int(1, 64)])), ("IEND", [])], seal: true, edgeLength: false), $"PNG {w}x{h}", 0);
            }
            case 1: // a logical screen over 32M pixels
            {
                var (w, h) = g.Pick((8192, 8192), (6000, 6000), (32768, 1025), (g.Int(5793, 65535), g.Int(5793, 65535)));
                return Gif(w, h, 2, 0);
            }
            case 2: // 1024 x 1024 (4 MB a frame): 64 frames are the 256 MB budget
            {
                int n = g.Int(2, 64);
                return g.Bool() ? Gif(1024, 1024, n, n, long.MaxValue) : Gif(1024, 1024, g.Int(65, 80), 0, ImageLimits.MaxAnimationBytes + (64L << 20));
            }
            default: // 1 x 1: 4,096 frames at most
                return g.Bool() ? Gif(1, 1, 4096, 4096, long.MaxValue) : Gif(1, 1, g.Int(4097, 4200), 0, 64L << 20);
        }
    }

    // A BMP file around a DIB case. Only the header sizes WIC is known to read (v3, v4, v5) count as valid: 52 and 56 are rare.
    static Case Bmp(Case dib) => ClipboardCodec.DibToBmp(dib.Bytes) is { } bmp
        ? dib with { Bytes = bmp, Valid = dib.Valid && BinaryPrimitives.ReadInt32LittleEndian(dib.Bytes) is 40 or 108 or 124 }
        : new Case([], false);

    readonly record struct SvgInput(byte[] Svg, float W, float H)
    {
        public override string ToString() => $"{W}x{H} {System.Text.Encoding.UTF8.GetString(Svg)}";
    }

    static SvgInput SvgText(Gen g)
    {
        string root = g.Pick("<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><rect width='5' height='10'/></svg>",
            "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' width='1em'><path d='M0 0h24v24z'/></svg>",
            "<?xml version='1.0'?><!DOCTYPE svg [<!ENTITY a 'aaaaaaaaaa'><!ENTITY b '&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;'>]><svg xmlns='http://www.w3.org/2000/svg' width='&b;'/>",
            "<svg width='1e39' height='NaN'/>", "<svg width='-1' height='Infinity'/>", "<svg width='12px' height='  6 '/>", "<html/>", "");
        var bytes = System.Text.Encoding.UTF8.GetBytes(root);
        if (g.Chance(0.6)) bytes = Fuzz.Mutate(g, bytes, maxSteps: 3);
        return new(bytes, g.Pick(1f, 40f, 0f, -1f, float.NaN, float.PositiveInfinity, 1e30f), g.Pick(1f, 20f, 0f, float.MaxValue));
    }
}
