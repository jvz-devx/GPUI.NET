using System.Buffers.Binary;
using System.IO.Compression;
using Gpx.Platform.Linux.Imaging;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// Mutation testing (R11) found PngDecoder covered by one indexed Adam7 fixture only: most filter, bit-depth, colour-type and tRNS
// mutants survived. These properties encode random images with an independent test-side encoder (random filter per row, random
// Adam7, random IDAT split) and compare every decoded pixel with the samples that went in.
static class PngDecoderProperties
{
    sealed record Case(int ColorType, int Depth, int Width, int Height, bool Interlaced, int[] Samples, int[] Filters, byte[]? Palette,
        byte[]? PaletteAlpha, int[]? Key, int Split, int ShortKey, int Orientation)
    {
        public override string ToString() =>
            $"type {ColorType} depth {Depth} {Width}x{Height}{(Interlaced ? " adam7" : "")} filters [{string.Join(",", Filters)}] key [{string.Join(",", Key ?? [])}] alpha {PaletteAlpha?.Length}";
    }

    static int Channels(int colorType) => colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };

    static Case Generate(Gen g)
    {
        var (type, depth) = g.Pick((0, 1), (0, 2), (0, 4), (0, 8), (0, 16), (2, 8), (2, 16), (3, 1), (3, 2), (3, 4), (3, 8), (4, 8), (4, 16), (6, 8), (6, 16));
        int w = g.Int(1, 20), h = g.Int(1, 20), channels = Channels(type), max = (1 << depth) - 1;
        byte[]? palette = null, paletteAlpha = null;
        int[]? key = null;
        int entries = type != 3 ? 0 : g.Chance(0.2) ? Math.Min(256, max + 1) : g.Int(1, Math.Min(256, max + 1));
        // Draw samples from a few values so a tRNS key actually matches some pixels.
        int[] pool = [.. Enumerable.Range(0, 3).Select(_ => g.Int(0, max)), 0, max];
        int Draw() => type == 3 ? g.Int(0, Math.Min(max, entries + 1)) : g.Chance(0.5) ? g.Pick(pool) : g.Int(0, max);
        var samples = Enumerable.Range(0, w * h * channels).Select(_ => Draw()).ToArray();
        if (type == 3)
        {
            palette = [.. Enumerable.Range(0, entries * 3).Select(_ => (byte)g.Int(0, 255))];
            if (g.Bool()) paletteAlpha = [.. Enumerable.Range(0, g.Chance(0.3) ? entries : g.Int(1, entries)).Select(_ => (byte)g.Int(0, 255))];
        }
        else if (type is 0 or 2 && g.Bool()) key = [.. Enumerable.Range(0, channels).Select(_ => g.Pick(pool))];
        int rows = Enumerable.Range(0, 7).Sum(pass => PassSize(pass, w, h, true).H) + h;
        // A gray or RGB tRNS too short for its key is ignored.
        int shortKey = key is null && type is 0 or 2 && g.Chance(0.2) ? g.Int(1, type == 0 ? 1 : 5) : 0;
        return new Case(type, depth, w, h, g.Bool(), samples, [.. Enumerable.Range(0, rows).Select(_ => g.Int(0, 4))], palette, paletteAlpha, key,
            g.Int(0, 3), shortKey, g.Pick(0, 0, 1, 3));
    }

    static readonly int[] Adam7 = [0, 0, 8, 8, 4, 0, 8, 8, 0, 4, 4, 8, 2, 0, 4, 4, 0, 2, 2, 4, 1, 0, 2, 2, 0, 1, 1, 2];

    static (int W, int H) PassSize(int pass, int w, int h, bool interlaced)
    {
        if (!interlaced) return pass == 0 ? (w, h) : (0, 0);
        int x0 = Adam7[pass * 4], y0 = Adam7[pass * 4 + 1], dx = Adam7[pass * 4 + 2], dy = Adam7[pass * 4 + 3];
        return (w > x0 ? (w - x0 + dx - 1) / dx : 0, h > y0 ? (h - y0 + dy - 1) / dy : 0);
    }

    static byte[] Encode(Case c) => Serialize(Chunks(c), -1);

    static List<(string Type, byte[] Body)> Chunks(Case c)
    {
        int channels = Channels(c.ColorType), bitsPerPixel = channels * c.Depth, bpp = Math.Max(1, bitsPerPixel / 8);
        var stream = new MemoryStream();
        int filterIndex = 0;
        for (int pass = 0; pass < (c.Interlaced ? 7 : 1); pass++)
        {
            var (pw, ph) = PassSize(pass, c.Width, c.Height, c.Interlaced);
            if (pw == 0 || ph == 0) continue;
            int x0 = c.Interlaced ? Adam7[pass * 4] : 0, y0 = c.Interlaced ? Adam7[pass * 4 + 1] : 0;
            int dx = c.Interlaced ? Adam7[pass * 4 + 2] : 1, dy = c.Interlaced ? Adam7[pass * 4 + 3] : 1;
            int stride = (pw * bitsPerPixel + 7) / 8;
            var prev = new byte[stride];
            for (int y = 0; y < ph; y++)
            {
                var raw = new byte[stride];
                for (int x = 0; x < pw; x++)
                    for (int ch = 0; ch < channels; ch++)
                    {
                        int value = c.Samples[((y0 + y * dy) * c.Width + x0 + x * dx) * channels + ch], index = x * channels + ch;
                        if (c.Depth == 16) { raw[index * 2] = (byte)(value >> 8); raw[index * 2 + 1] = (byte)value; }
                        else if (c.Depth == 8) raw[index] = (byte)value;
                        else raw[index * c.Depth / 8] |= (byte)(value << (8 - c.Depth - index * c.Depth % 8));
                    }
                int filter = c.Filters[filterIndex++];
                stream.WriteByte((byte)filter);
                for (int i = 0; i < stride; i++)
                {
                    int a = i >= bpp ? raw[i - bpp] : 0, b = prev[i], d = i >= bpp ? prev[i - bpp] : 0;
                    int predictor = filter switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2, _ => Paeth(a, b, d) };
                    stream.WriteByte((byte)(raw[i] - predictor));
                }
                prev = raw;
            }
        }
        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(stream.ToArray());
        byte[] idat = compressed.ToArray();

        var chunks = new List<(string, byte[])>();
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, c.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), c.Height);
        header[8] = (byte)c.Depth; header[9] = (byte)c.ColorType; header[12] = (byte)(c.Interlaced ? 1 : 0);
        chunks.Add(("IHDR", header));
        if (c.Palette is not null) chunks.Add(("PLTE", c.Palette));
        if (c.PaletteAlpha is not null) chunks.Add(("tRNS", c.PaletteAlpha));
        if (c.Key is not null) chunks.Add(("tRNS", [.. c.Key.SelectMany(k => new[] { (byte)(k >> 8), (byte)k })]));
        if (c.ShortKey > 0) chunks.Add(("tRNS", new byte[c.ShortKey]));
        // EXIF orientation as big-endian TIFF: one IFD entry, tag 0x112, type SHORT, count 1.
        if (c.Orientation > 0) chunks.Add(("eXIf", [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)c.Orientation, 0, 0]));
        chunks.Add(("tEXt", "Comment\0ancillary chunks are skipped"u8.ToArray()));
        int split = c.Split * idat.Length / 4;
        chunks.Add(("IDAT", idat[..split]));
        chunks.Add(("IDAT", idat[split..]));
        chunks.Add(("IEND", []));
        return chunks;
    }

    // The file, with the CRC of chunk badCrc (if any) off by one bit.
    static byte[] Serialize(List<(string Type, byte[] Body)> chunks, int badCrc)
    {
        var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        for (int i = 0; i < chunks.Count; i++) Chunk(png, chunks[i].Type, chunks[i].Body, i == badCrc);
        return png.ToArray();
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    static void Chunk(Stream png, string type, byte[] body, bool badCrc)
    {
        var bytes = new byte[body.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(bytes, body.Length);
        System.Text.Encoding.ASCII.GetBytes(type, bytes.AsSpan(4));
        body.CopyTo(bytes, 8);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8 + body.Length), Crc32(bytes.AsSpan(4, body.Length + 4)) ^ (badCrc ? 1u : 0u));
        png.Write(bytes);
    }

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    // Straight RGBA8 per the PNG spec: samples scaled to 8 bits with rounding, tRNS keys compared on the raw samples.
    static byte[] Expected(Case c)
    {
        int channels = Channels(c.ColorType), max = (1 << c.Depth) - 1;
        byte Scale(int v) => (byte)((v * 255 + max / 2) / max);
        var px = new byte[c.Width * c.Height * 4];
        for (int p = 0; p < c.Width * c.Height; p++)
        {
            var s = c.Samples.AsSpan(p * channels, channels);
            byte[] rgba = c.ColorType switch
            {
                0 => [Scale(s[0]), Scale(s[0]), Scale(s[0]), (byte)(c.Key is [var k] && k == s[0] ? 0 : 255)],
                2 => [Scale(s[0]), Scale(s[1]), Scale(s[2]), (byte)(c.Key is [var r, var g, var b] && r == s[0] && g == s[1] && b == s[2] ? 0 : 255)],
                3 => [.. s[0] < c.Palette!.Length / 3 ? c.Palette.AsSpan(s[0] * 3, 3).ToArray() : [0, 0, 0],
                    c.PaletteAlpha is { } alpha && s[0] < alpha.Length ? alpha[s[0]] : (byte)255],
                4 => [Scale(s[0]), Scale(s[0]), Scale(s[0]), Scale(s[1])],
                _ => [Scale(s[0]), Scale(s[1]), Scale(s[2]), Scale(s[3])],
            };
            // Orientation 3 turns the image by 180 degrees.
            rgba.CopyTo(px, (c.Orientation == 3 ? c.Width * c.Height - 1 - p : p) * 4);
        }
        return px;
    }

    public static void Register(TestRegistry t)
    {
        t.Test("regress/png: every colour type, bit depth, row filter, tRNS and Adam7 image decodes to its samples", () =>
            Prop.ForAll(Generate, c =>
            {
                var image = Assert.NotNull(PngDecoder.Decode(Encode(c)), "decode");
                Assert.Equal((c.Width, c.Height, c.Width * c.Height * 4), (image.Width, image.Height, image.Pixels.Length));
                var expected = Expected(c);
                for (int i = 0; i < expected.Length; i++)
                    if (expected[i] != image.Pixels[i])
                        throw new AssertionException($"pixel {i / 4 % c.Width},{i / 4 / c.Width} channel {i % 4}: expected {expected[i]}, got {image.Pixels[i]}");
            }, cases: 400));
        RegisterLimits(t);
        // PngDecoder.Decode: null when the data "is damaged" or is not a PNG this decoder reads; never an exception.
        t.Test("regress/png: truncated files and every kind of damaged or unsupported chunk decode to null", () =>
            Prop.ForAll(g => (Case: Generate(g), Damage: g.Int(0, 20), Pick: g.Int(0, 1 << 20)), x =>
            {
                var chunks = Chunks(x.Case);
                int pick = x.Pick;
                byte[] header = (byte[])chunks[0].Body.Clone();
                void Header(int index, int value) { header[index] = (byte)value; chunks[0] = ("IHDR", header); }
                int badCrc = -1;
                switch (x.Damage)
                {
                    case 0:
                        byte[] whole = Serialize(chunks, -1);
                        foreach (int at in Enumerable.Range(0, 48).Append(pick % whole.Length))
                            Assert.Null(PngDecoder.Decode(whole.AsSpan(0, Math.Min(at, whole.Length - 1))), $"cut at {at}");
                        return;
                    case 1: chunks.Insert(1, chunks[0]); break;                                     // a second IHDR
                    case 2: byte[] resized = pick % 2 == 0 ? header[..12] : [.. header, 0]; chunks[0] = ("IHDR", resized); break; // IHDR length
                    case 3: Header(10 + pick % 2, 1 + pick % 255); break;                         // compression or filter method
                    case 4:                                                                       // interlace method past 1, Adam7 rows
                        chunks = Chunks(x.Case with { Interlaced = true });
                        header = (byte[])chunks[0].Body.Clone();
                        Header(12, pick % 2 == 0 ? 2 : 3 + pick % 253); break;
                    case 5:                                                                       // a depth the colour type does not allow
                        (int Type, int Depth)[] bad = [(0, 3), (0, 32), (2, 4), (2, 1), (3, 16), (4, 4), (6, 2), (1, 8), (5, 8), (7, 8)];
                        Header(8, bad[pick % bad.Length].Depth); Header(9, bad[pick % bad.Length].Type); break;
                    case 6: BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(pick % 2 * 4), pick % 3 == 0 ? 0 : pick % 3 == 1 ? 32769 : -1); chunks[0] = ("IHDR", header); break;
                    case 7: chunks.Insert(1, ("PLTE", new byte[pick % 3 == 0 ? 0 : pick % 3 == 1 ? 771 : 3 * (pick % 50) + 1 + pick % 2])); break;
                    case 8: chunks.Insert(1, ("tRNS", new byte[pick % 2 == 0 ? 257 : 258 + pick % 10])); break;
                    case 9: chunks.Insert(1 + pick % (chunks.Count - 1), ($"{(char)('A' + pick % 26)}{(char)('a' + pick / 26 % 26)}zZ", [1, 2])); break; // unknown critical chunk
                    case 10: chunks.RemoveAll(c => c.Type == "IDAT"); break;
                    case 11: if (x.Case.ColorType != 3) return; chunks.RemoveAll(c => c.Type == "PLTE"); break;
                    case 12: badCrc = pick % chunks.Count; break;
                    case 13: ReplaceData(chunks, [.. Raw(x.Case), 0]); break;                     // data after the last row
                    case 14: chunks.Insert(0, ("tEXt", [65, 0, 66])); break;                      // a chunk before IHDR
                    case 15: chunks[^1] = ("IEND", [0]); break;                                   // IEND with a body
                    case 16: byte[] raw = Raw(x.Case); raw[0] = (byte)(5 + pick % 251); ReplaceData(chunks, raw); break; // a row filter past 4
                    case 17: chunks.RemoveAt(chunks.Count - 1); break;                            // no IEND
                    case 18: ReplaceData(chunks, Raw(x.Case)[..^1]); break;                       // one byte short of the last row
                    default:                                                                      // a negative chunk length
                        byte[] file = Serialize(chunks, -1);
                        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(8 + 25 * (pick % 2)), pick % 2 == 0 ? int.MinValue : -1 - pick % 7);
                        Assert.Null(PngDecoder.Decode(file), "negative length");
                        return;
                }
                Assert.Null(PngDecoder.Decode(Serialize(chunks, badCrc)), $"damage {x.Damage}");
            }));
    }

    // ImageLimits: "a damaged header must not allocate gigabytes", at upstream's 512 MiB allocation cap (R13-REVIEW5 finding 1: the
    // old 32M-pixel cap refused 48 MP photos). Pinned at each edge, and over random sizes against the arithmetic.
    internal static void RegisterLimits(TestRegistry t) =>
        t.Test("regress/image-limits: sides up to 32768 and 512 MiB of RGBA a frame, animations up to 4096 frames and 512 MiB", () =>
        {
            foreach (var (w, h, fits) in new[] { (1, 1, true), (32768, 1, true), (1, 32768, true), (32768, 4096, true), (4096, 32768, true),
                (11585, 11585, true), (8064, 6048, true), (20000, 4000, true), (16384, 8192, true),
                (32768, 4097, false), (4097, 32768, false), (11586, 11586, false), (16384, 8193, false), (32769, 1, false), (1, 32769, false),
                (0, 5, false), (5, 0, false), (-1, 5, false), (int.MaxValue, int.MaxValue, false), (int.MinValue, 1, false) })
                Assert.Equal(fits, ImageLimits.Fits(w, h), $"{w}x{h}");
            foreach (var (bytes, frames, fits) in new[] { (1, 4096L, true), (1, 4097L, false), (131072, 4096L, true), (131073, 4096L, false),
                (536870912, 1L, true), (536870913, 1L, false), (268435456, 2L, true), (268435456, 3L, false) })
                Assert.Equal(fits, ImageLimits.FitsAnimation(bytes, frames), $"{frames} frames of {bytes} bytes");
            Prop.ForAll(g => (W: g.Pick(g.Int(-2, 70000), g.Int(1, 32768)), H: g.Pick(g.Int(-2, 70000), g.Int(1, 32768))), c =>
                Assert.Equal(c.W is >= 1 and <= 32768 && c.H is >= 1 and <= 32768 && 4L * c.W * c.H <= 512L << 20, ImageLimits.Fits(c.W, c.H), $"{c.W}x{c.H}"),
                cases: 2000, seed: 0x52313356524c3502);
        });

    static byte[] Compress(byte[] data)
    {
        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(data);
        return compressed.ToArray();
    }

    // The filtered rows of the case, uncompressed.
    static byte[] Raw(Case c)
    {
        var stream = new MemoryStream();
        using (var z = new ZLibStream(new MemoryStream([.. Chunks(c).Where(k => k.Type == "IDAT").SelectMany(k => k.Body)]), CompressionMode.Decompress))
            z.CopyTo(stream);
        return stream.ToArray();
    }

    static void ReplaceData(List<(string Type, byte[] Body)> chunks, byte[] raw)
    {
        int at = chunks.FindIndex(c => c.Type == "IDAT");
        chunks.RemoveAll(c => c.Type == "IDAT");
        chunks.Insert(at, ("IDAT", Compress(raw)));
    }
}
