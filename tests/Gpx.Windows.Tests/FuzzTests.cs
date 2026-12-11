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
                // Above 8 bpp the optional biClrUsed-entry colour table follows the masks (R13-INV2, ledger V21).
                ulong table = bits <= 8 ? (used == 0 ? 1UL << bits : used) * 4UL
                    : (header == 40 && compression is 3 ? 12UL : header == 40 && compression is 6 ? 16UL : 0) + used * 4UL;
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

        // R12-FUZZ WicImageDecoder had no ImageLimits: a 67-byte PNG header past 2 GB allocated before WIC found no pixel data, and a
        // GIF of small frames on a large screen kept one canvas copy per frame with no budget. It refuses what the Linux decoders
        // refuse, before allocating: since R13-REVIEW5 finding 1, past 512 MiB of RGBA a frame or 32768 a side, 4,096 frames, or
        // 512 MiB of kept GIF frames.
        t.WindowsOnly("regress/wic-limits: a header over ImageLimits decodes to null without allocating the image, as on Linux", "Windows only (WIC)", () =>
            Prop.ForAll(LimitCase, c =>
            {
                var image = Fuzz.NoThrow(Fuzz.Run(() => WicImageDecoder.Decode(c.Bytes), Hang), c.Allowed, c.ToString());
                if (c.Frames == 0) { Assert.Null(image, c.ToString()); return; }
                Assert.NotNull(image, c.ToString());
                Assert.Equal(c.Frames, image!.Frames.Count, $"{c} frames");
            }, cases: 24, seed: 0x52313246555a5a36));

        // R13-REVIEW5 finding 1: d39aee56 charged every page of a multi-page file against one 256 MB budget, so 8 A4 pages scanned at
        // 300 dpi (278 MB of RGBA) decoded to null, though pages other than the largest were dropped at once. Pages now cost nothing
        // until the largest is chosen from the page headers, and only its pixels are decoded.
        t.WindowsOnly("regress/wic-pages: a multi-page TIFF decodes its largest page, allocating that page's pixels only, and more than 4,096 pages decode to null", "Windows only (WIC)", () =>
            Prop.ForAll(PageCases, cases =>
            {
                foreach (var c in cases.Files)
                {
                    var image = Fuzz.NoThrow(Fuzz.Run(() => WicImageDecoder.Decode(c.Input.Bytes), TimeSpan.FromSeconds(60)), c.Input.Allowed, c.ToString());
                    if (c.Input.Frames == 0) { Assert.Null(image, c.ToString()); continue; }
                    Assert.NotNull(image, c.ToString());
                    Assert.Equal(1, image!.Frames.Count, $"{c} frames");
                    var largest = c.Pages.Where(p => ImageLimits.Fits(p.W, p.H)).MaxBy(p => (long)p.W * p.H);
                    Assert.Equal(largest, (image.Frames[0].Image.Width, image.Frames[0].Image.Height), $"{c}: the largest page");
                }
            }, cases: 12, seed: 0x52313246555a5a37));

        // The page choice WIC's multi-page decode makes, checked without WIC: largest area first, ties in file order, pages over
        // ImageLimits or of unknown size (0) left out.
        t.Test("regress/wic-pages: pages are tried largest first, ties in file order, and pages over ImageLimits or of unknown size never", () =>
            Prop.ForAll(g => g.List(0, 12, g => g.Int(0, 4) switch
            {
                0 => (0, 0),
                1 => (g.Int(32769, 40000), g.Int(1, 8)),
                2 => (32768, g.Int(4097, 8000)),
                _ => (g.Pick(1, 2, 300, 2480, g.Int(1, 4000)), g.Pick(1, 2, 200, 3508, g.Int(1, 4000))),
            }).ToArray(), sizes =>
            {
                int[] order = WicImageDecoder.PageOrder(sizes);
                int[] expected = [.. Enumerable.Range(0, sizes.Length).Where(i => ImageLimits.Fits(sizes[i].Item1, sizes[i].Item2))
                    .Select(i => (Index: i, Area: (long)sizes[i].Item1 * sizes[i].Item2)).OrderBy(p => -p.Area).ThenBy(p => p.Index).Select(p => p.Index)];
                Assert.Equal(string.Join(",", expected), string.Join(",", order), $"order for {string.Join(" ", sizes)}");
            }, cases: 300, seed: 0x52313356524c3503));

        // R13-REVIEW5 finding 1, on WIC: the cap is 512 MiB of RGBA, so a frame at the cap decodes and one row more is refused.
        t.WindowsOnly("regress/wic-limits: a PNG of 512 MiB of RGBA decodes, and one row more decodes to null without allocating it", "Windows only (WIC)", () =>
        {
            var file = GreyPng(32768, 4096, wholeRows: true);
            var image = Fuzz.NoThrow(Fuzz.Run(() => WicImageDecoder.Decode(file), TimeSpan.FromSeconds(120)), ImageLimits.MaxFrameBytes + (64L << 20), "32768x4096");
            Assert.NotNull(image, "32768x4096 decodes");
            Assert.Equal((32768, 4096), (image!.Frames[0].Image.Width, image.Frames[0].Image.Height), "size");
            image = null;
            GC.Collect();
            var over = GreyPng(32768, 4097, wholeRows: false);
            Assert.Null(Fuzz.NoThrow(Fuzz.Run(() => WicImageDecoder.Decode(over), Hang), 16L << 20, "32768x4097"), "32768x4097");
        });
    }

    // A file around a limit, the frames it decodes to (0 = null) and the bytes the decode may allocate: 16 MB when a header alone is
    // over a limit, up to the 512 MiB budget when frames are refused as they reach it. The GIF frames are 1 x 1 on the logical screen.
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
            case 0: // one frame past 512 MiB of RGBA or 32768 a side, under 2 GB
            {
                var (w, h) = g.Pick((32768, 4097), (16384, 8193), (11586, 11586), (32769, 1), (1, 32769), (8193, 16384), (g.Int(11586, 16383), 32768));
                var ihdr = new byte[13];
                BinaryPrimitives.WriteInt32BigEndian(ihdr, w); BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
                ihdr[8] = 8; ihdr[9] = 6;
                return new(PngFile(g, [("IHDR", ihdr), ("IDAT", Zlib(new byte[g.Int(1, 64)])), ("IEND", [])], seal: true, edgeLength: false), $"PNG {w}x{h}", 0);
            }
            case 1: // a logical screen past 512 MiB of RGBA
            {
                var (w, h) = g.Pick((16384, 16384), (11586, 11586), (32768, 4097), (g.Int(11586, 65535), g.Int(11586, 65535)));
                return Gif(w, h, 2, 0);
            }
            case 2: // 2048 x 1024 (8 MB a frame): 64 frames are the 512 MiB budget
            {
                int n = g.Int(2, 64);
                return g.Bool() ? Gif(2048, 1024, n, n, long.MaxValue) : Gif(2048, 1024, g.Int(65, 80), 0, ImageLimits.MaxAnimationBytes + (64L << 20));
            }
            default: // 1 x 1: 4,096 frames at most
                return g.Bool() ? Gif(1, 1, 4096, 4096, long.MaxValue) : Gif(1, 1, g.Int(4097, 4200), 0, 64L << 20);
        }
    }

    readonly record struct PageInput(LimitInput Input, (int W, int H)[] Pages)
    {
        public override string ToString() => Input.ToString();
    }

    readonly record struct PageFiles(PageInput[] Files)
    {
        public override string ToString() => string.Join(" | ", Files);
    }

    // Multi-page TIFFs, one of each kind per case (mixed pages, many large pages past what one budget for all pages would allow, a
    // page count around 4,096): a file of at most 4,096 pages decodes to its largest page, and the decode allocates that page's
    // pixels and the file's own size, not every page; more pages decode to null. The A4 kind is 8 pages scanned at 300 dpi.
    static PageFiles PageCases(Gen g)
    {
        const long Slack = 32L << 20;
        PageInput Of((int W, int H)[] pages)
        {
            long total = pages.Sum(p => 4L * p.W * p.H), largest = pages.Max(p => 4L * p.W * p.H);
            bool fits = pages.Length <= ImageLimits.MaxFrames;
            string what = pages.Length > 8 ? $"TIFF {pages.Length} pages, largest {pages.Max(p => (long)p.W * p.H)} px, {total >> 20} MB"
                : $"TIFF pages {string.Join(" ", pages.Select(p => $"{p.W}x{p.H}"))}, {total >> 20} MB";
            var file = Tiff(pages);
            return new(new LimitInput(file, what, fits ? 1 : 0, (fits ? largest : 0) + 8L * file.Length + Slack), pages);
        }
        return new(
        [
            g.Bool() ? Of([.. Enumerable.Repeat((2480, 3508), 8)]) // 8 A4 pages at 300 dpi: 278 MB of RGBA in all
                : Of([.. g.List(1, 12, g => g.Pick((1, 1), (300, 200), (2048, 2048), (4096, 4096), (4096, 2048)))]),
            Of([.. Enumerable.Repeat((2048, 2048), g.Int(17, 40))]), // 272 to 640 MB of pages, 16 MB each
            Of([.. Enumerable.Repeat((1, 1), g.Chance(0.25) ? 4096 : g.Int(4097, 4100))]),
        ]);
    }

    // A little-endian baseline TIFF of black 8-bit grey pages, each one PackBits strip (2 bytes per 128 pixels of a row), so large
    // pages stay small files.
    static byte[] Tiff(IReadOnlyList<(int W, int H)> pages)
    {
        var o = new List<byte>();
        void U16(int v) { o.Add((byte)v); o.Add((byte)(v >> 8)); }
        void U32(long v) { U16((int)(v & 0xFFFF)); U16((int)(v >> 16)); }
        void Put32(int at, long v) { for (int i = 0; i < 4; i++) o[at + i] = (byte)(v >> (8 * i)); }
        o.AddRange("II"u8.ToArray()); U16(42); U32(0);
        var strips = new List<(long At, long Length)>();
        foreach (var (w, h) in pages)
        {
            var row = new List<byte>();
            for (int left = w; left > 0; left -= 128) { int n = Math.Min(128, left); row.Add(n == 1 ? (byte)0 : (byte)(sbyte)(1 - n)); row.Add(0); }
            long at = o.Count;
            for (int y = 0; y < h; y++) o.AddRange(row);
            strips.Add((at, o.Count - at));
            if ((o.Count & 1) != 0) o.Add(0);
        }
        int link = 4;
        for (int i = 0; i < pages.Count; i++)
        {
            Put32(link, o.Count);
            var (w, h) = pages[i];
            (int Tag, int Type, long Value)[] entries =
                [(256, 4, w), (257, 4, h), (258, 3, 8), (259, 3, 32773), (262, 3, 1), (273, 4, strips[i].At), (277, 3, 1), (278, 4, h), (279, 4, strips[i].Length)];
            U16(entries.Length);
            foreach (var (tag, type, value) in entries) { U16(tag); U16(type); U32(1); if (type == 3) { U16((int)value); U16(0); } else U32(value); }
            link = o.Count;
            U32(0);
        }
        return [.. o];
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
