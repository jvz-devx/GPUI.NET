using System.Buffers.Binary;
using System.IO.Compression;
using Gpx.Platform.Linux.Imaging;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// Structured fuzzing of the Linux image decoders (R12-FUZZ). Each property builds valid files, damages them in format-aware ways (CRCs
// re-sealed, length fields set to edge values, chunks and frames duplicated or reordered, huge declared sizes) and holds each decoder
// to its documented contract: null or a whole image, never an exception, no hang, and no allocation in proportion to a declared size
// beyond the limits the decoders document (ImageLimits: 32M pixels per image, 256 MB of animation frames, 256 MB of JPEG coefficients).
static class FuzzImagingTests
{
    const long MiB = 1 << 20;
    const long Canvas = 32 * MiB * 4; // the largest RGBA image ImageLimits.Fits lets through
    static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);

    public static void Register(TestRegistry t)
    {
        Fuzzing(t);
        // R12-FUZZ GifDecoder.Lzw: every frame allocated its declared fw*fh indices before reading data; 2 KB of empty 32768x1024
        // frames allocated 2 GB (fuzz/gif seed 0x15976898edf256c3).
        t.Test("regress/gif-lzw-alloc: frames with little or no data allocate in proportion to the data, not to their declared size", () =>
            Prop.ForAll(g =>
            {
                int min = g.Int(2, 8);
                var frames = g.List(1, 40, g =>
                {
                    var (w, h) = g.Chance(0.05) ? (65535, 65535) : g.Pick((32768, 1024), (8192, 4096), (5792, 5792), (g.Int(1, 32768), g.Int(1, 1024)));
                    return new GifFrame(0, 0, w, h, null, g.Bool(), min, Fuzz.Bytes(g, g.Int(0, 12)), -1);
                });
                return new Case(GifFile(4, 4, Fuzz.Bytes(g, 3 << min), frames, trailer: g.Bool()), false);
            }, c =>
            {
                var bytes = c.Bytes;
                // A 4x4 canvas; each data byte holds at most one 9-bit code here, and a code expands to at most 4,096 indices.
                Fuzz.NoThrow(Fuzz.Run(() => GifDecoder.Decode(bytes), Hang), 1 * MiB + 8192L * bytes.Length, "GifDecoder.Decode");
            }, cases: 100, seed: 0x52313246555a5a10));

        // R12-FUZZ JpegDecoder.Restart: each restart interval searched the rest of the scan for its RST marker; a 349 KB progressive
        // file with DRI 1 and no markers took over 10 s (seed 0x0a841f0331efb108).
        t.Test("regress/jpeg-restart: a long scan whose restart markers are missing decodes in linear time", () =>
            Prop.ForAll(g =>
            {
                var segments = Segments(g.Bool() ? LinuxImagingTests.Baseline : LinuxImagingTests.Progressive);
                int sof = segments.FindIndex(x => x.Marker is 0xC0 or 0xC2), sos = segments.FindIndex(x => x.Marker == 0xDA);
                var frame = (byte[])segments[sof].Body.Clone();
                frame[1] = 1024 >> 8; frame[2] = 0; frame[3] = 32768 >> 8; frame[4] = 0; // 32768x1024, the most MCUs ImageLimits allows
                segments[sof] = segments[sof] with { Body = frame };
                byte fill = g.Pick((byte)0, (byte)g.Int(1, 0xFE));
                segments[sos] = segments[sos] with { Entropy = Enumerable.Repeat(fill, g.Int(256 << 10, 1 << 20)).ToArray() };
                int interval = g.Int(1, 4);
                segments.Insert(sos, new(0xDD, [0, (byte)interval], []));
                return new Case(JpegFile(g, segments, edgeLength: false), false);
            }, c =>
            {
                var bytes = c.Bytes;
                // A linear decoder reads 1 MB of scan in well under a second; scanning the rest of the scan for every missing marker
                // takes minutes.
                var outcome = Fuzz.Run(() => JpegDecoder.Decode(bytes), TimeSpan.FromSeconds(10));
                Fuzz.NoThrow(outcome, 5 * Canvas + 512L * bytes.Length + 8 * MiB, "JpegDecoder.Decode");
            }, cases: 12, seed: 0x52313246555a5a11));
    }

    static void Fuzzing(TestRegistry t) => t.Group("fuzz", t =>
    {
        t.Test("png: Decode returns null or a whole image for any damage to a valid file, within its size limits", () =>
            Prop.ForAll(PngCase, c =>
            {
                // One canvas and its oriented copy, plus the input held as IDAT and row scratch.
                var image = Fuzz.NoThrow(Fuzz.Run(() => PngDecoder.Decode(c.Bytes), Hang), 2 * Canvas + 16 * c.Bytes.Length + 8 * MiB, "PngDecoder.Decode");
                if (image is not null) CheckImage(image);
                if (c.Valid) Assert.Equal((long)c.W * c.H, image is null ? -1 : (long)image.Width * image.Height, "an undamaged file decodes");
            }, cases: 300, seed: 0x52313246555a5a01));

        t.Test("gif: Decode returns null or whole frames for any damage to a valid file, within its size limits", () =>
            Prop.ForAll(GifCase, c =>
            {
                // Canvas, its disposal copy and 256 MB of frames (ImageLimits.FitsAnimation); per input byte, LZW output scratch
                // (a 12-bit code expands to at most 4,096 indices).
                var image = Fuzz.NoThrow(Fuzz.Run(() => GifDecoder.Decode(c.Bytes), Hang), 4 * Canvas + 8192L * c.Bytes.Length + 8 * MiB, "GifDecoder.Decode");
                if (image is not null) CheckFrames(image);
                if (c.Valid) Assert.NotNull(image, "an undamaged file decodes");
            }, cases: 300, seed: 0x52313246555a5a02));

        t.Test("jpeg: Decode returns null or a whole image for any damage to a valid file, within its size limits", () =>
            Prop.ForAll(JpegCase, c =>
            {
                // 256 MB of coefficients, planes of half that, the image and its oriented copy; per input byte, Huffman lookup tables
                // (4.5 KB for a 17-byte table) and the input copy.
                var image = Fuzz.NoThrow(Fuzz.Run(() => JpegDecoder.Decode(c.Bytes), Hang), 2 * Canvas + 3 * Canvas + 512L * c.Bytes.Length + 8 * MiB, "JpegDecoder.Decode");
                if (image is not null) CheckImage(image);
                if (c.Valid) Assert.NotNull(image, "an undamaged file decodes");
            }, cases: 300, seed: 0x52313246555a5a03));

        t.Test("exif: Read gives an orientation of 1 to 8 for any TIFF block", () =>
            Prop.ForAll(g => g.Chance(0.2) ? Fuzz.Bytes(g, g.Int(0, 40)) : Tiff(g, mutate: g.Chance(0.7)), tiff =>
            {
                int orientation = Fuzz.NoThrow(Fuzz.Run(() => ImageOrientation.Read(tiff), Hang), 64 * 1024, "ImageOrientation.Read");
                Assert.True(orientation is >= 1 and <= 8, $"orientation {orientation}");
            }, cases: 500, seed: 0x52313246555a5a04));

        t.Test("webp: Decode returns null or whole frames for any damage to a valid file", () =>
            Prop.ForAll(g => new Case(WebPCase(g), false), c =>
            {
                var bytes = c.Bytes;
                var image = Fuzz.NoThrow(Fuzz.Run(() => LinuxImages.Decode(bytes), Hang), 4 * Canvas + 16 * bytes.Length + 8 * MiB, "WebPDecoder.Decode");
                if (image is not null) CheckFrames(image);
            }, cases: 150, seed: 0x52313246555a5a05));

        t.Test("svg: Render returns null or an image of the asked size for damaged SVG text, sizes and transforms", () =>
            Prop.ForAll(SvgCase, c =>
            {
                var image = Fuzz.NoThrow(Fuzz.Run(() => LinuxSvg.Render(c.Svg, c.Size, c.Transform), Hang),
                    (ImageLimits.Fits(c.Size.Width, c.Size.Height) ? 4L * c.Size.Width * c.Size.Height : 0) + 16 * c.Svg.Length + 1 * MiB, "LinuxSvg.Render");
                if (image is null) return;
                Assert.Equal(c.Size, new IntSize(image.Width, image.Height), "rendered size");
                Assert.Equal(image.Width * image.Height * 4, image.Pixels.Length, "pixel bytes");
            }, cases: 100, seed: 0x52313246555a5a06));
    });

    static void CheckImage(RgbaImage image)
    {
        Assert.True(image.Width is > 0 and <= 32768 && image.Height is > 0 and <= 32768, $"size {image.Width}x{image.Height}");
        Assert.Equal((long)image.Width * image.Height * 4, image.Pixels.LongLength, "pixel bytes match the size");
    }

    static void CheckFrames(DecodedImage image)
    {
        Assert.True(image.Frames.Count > 0, "at least one frame");
        foreach (var frame in image.Frames)
        {
            CheckImage(frame.Image);
            Assert.True(frame.Delay >= TimeSpan.Zero, $"delay {frame.Delay}");
        }
    }

    // ---- PNG

    readonly record struct Case(byte[] Bytes, bool Valid, int W = 0, int H = 0)
    {
        public override string ToString() => $"{Bytes.Length} bytes, valid {Valid}: {Convert.ToHexString(Bytes.AsSpan(0, Math.Min(Bytes.Length, 160)))}";
    }

    static Case PngCase(Gen g)
    {
        int colorType = g.Pick(0, 2, 3, 4, 6);
        int depth = colorType switch { 0 => g.Pick(1, 2, 4, 8, 16), 3 => g.Pick(1, 2, 4, 8), _ => g.Pick(8, 16) };
        int w = g.Int(1, 20), h = g.Int(1, 20);
        bool interlace = g.Chance(0.3);
        int channels = colorType switch { 0 or 3 => 1, 2 => 3, 4 => 2, _ => 4 };
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, w); BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = (byte)depth; ihdr[9] = (byte)colorType; ihdr[12] = (byte)(interlace ? 1 : 0);
        var chunks = new List<(string Type, byte[] Body)> { ("IHDR", ihdr) };
        if (colorType == 3 || (colorType is 2 or 6 && g.Chance(0.2))) chunks.Add(("PLTE", Fuzz.Bytes(g, 3 * g.Int(1, 256))));
        if (g.Chance(0.3)) chunks.Add(("tRNS", Fuzz.Bytes(g, colorType switch { 0 => 2, 2 => 6, _ => g.Int(1, 256) })));
        bool exif = g.Chance(0.2);
        if (exif) chunks.Add(("eXIf", Tiff(g, mutate: false)));
        var idat = Zlib(Scanlines(g, w, h, channels * depth, interlace));
        int split = g.Int(1, 3);
        for (int i = 0; i < split; i++)
            chunks.Add(("IDAT", idat[(idat.Length * i / split)..(idat.Length * (i + 1) / split)]));
        chunks.Add(("IEND", []));

        if (g.Chance(0.12)) return new(PngFile(g, chunks, seal: true, edgeLength: false), true, w, h);
        int steps = g.Int(1, 3);
        for (int s = 0; s < steps; s++)
        {
            if (chunks.Count == 0) chunks.Add(("IEND", []));
            int i = g.Int(0, chunks.Count - 1);
            switch (g.Int(0, 9))
            {
                case 0: // declared size: edge values, or huge but within ImageLimits so the canvas is allocated
                {
                    var body = (byte[])ihdr.Clone();
                    var (nw, nh) = g.Int(0, 3) switch
                    {
                        0 => (Fuzz.Edge(g), h), 1 => (w, Fuzz.Edge(g)), 2 => (g.Pick(32768, 8192, 1024), g.Pick(1024, 4096, 32768)), _ => (Fuzz.Edge(g), Fuzz.Edge(g)),
                    };
                    BinaryPrimitives.WriteInt32BigEndian(body, nw); BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(4), nh);
                    chunks[0] = ("IHDR", body);
                    break;
                }
                case 1: { var body = (byte[])chunks[0].Body.Clone(); if (body.Length > 8) body[g.Int(8, body.Length - 1)] = (byte)g.Pick(0, 1, 2, 3, 4, 6, 8, 16, 255, g.Int(0, 255)); chunks[0] = ("IHDR", body); break; }
                case 2: chunks.RemoveAt(i); if (chunks.Count == 0) chunks.Add(("IEND", [])); break;
                case 3: for (int k = g.Pick(1, 2, g.Int(1, 40)); k > 0; k--) chunks.Insert(g.Int(0, chunks.Count), chunks[i]); break;
                case 4: { int j = g.Int(0, chunks.Count - 1); (chunks[i], chunks[j]) = (chunks[j], chunks[i]); break; }
                case 5: chunks.Insert(g.Int(0, chunks.Count), (g.Pick("IDAT", "PLTE", "tRNS", "eXIf", "IEND", "IHDR", "abcd", "ABCD", "acTL"), Fuzz.Bytes(g, g.Int(0, 300)))); break;
                case 6: // IDAT whose zlib stream holds too few, too many or random rows, or is cut short
                {
                    byte[] raw = g.Int(0, 3) switch
                    {
                        0 => Fuzz.Bytes(g, g.Int(0, 2000)),
                        1 => Scanlines(g, w, Math.Max(1, h + g.Int(-3, 3)), channels * depth, interlace),
                        2 => new byte[g.Int(1, 4 << 20)], // a bomb of zero rows
                        _ => Fuzz.Mutate(g, Scanlines(g, w, h, channels * depth, interlace)),
                    };
                    var z = g.Chance(0.2) ? Fuzz.Bytes(g, g.Int(0, 200)) : Zlib(raw);
                    if (g.Chance(0.2) && z.Length > 2) z = z[..g.Int(2, z.Length - 1)];
                    chunks.RemoveAll(c => c.Type == "IDAT");
                    chunks.Insert(g.Int(Math.Min(1, chunks.Count), chunks.Count), ("IDAT", z));
                    break;
                }
                case 7: chunks.Insert(g.Int(0, chunks.Count), ("eXIf", Tiff(g, mutate: true))); break;
                case 8: chunks[i] = (chunks[i].Type, Fuzz.Mutate(g, chunks[i].Body)); break;
                default: chunks.RemoveRange(i, chunks.Count - i); break;
            }
        }
        var bytes = PngFile(g, chunks, seal: g.Chance(0.9), edgeLength: g.Chance(0.15));
        if (g.Chance(0.2)) bytes = [.. bytes.AsSpan(0, 8), .. Fuzz.Mutate(g, bytes[8..])];
        return new(bytes, false);
    }

    // Filtered rows (random filter types 0-4 over random bytes) for the whole image or the seven Adam7 passes.
    static byte[] Scanlines(Gen g, int w, int h, int bitsPerPixel, bool interlace)
    {
        var raw = new List<byte>();
        void Pass(int pw, int ph)
        {
            if (pw <= 0 || ph <= 0) return;
            int stride = (pw * bitsPerPixel + 7) / 8;
            for (int y = 0; y < ph; y++) { raw.Add((byte)g.Int(0, 4)); raw.AddRange(Fuzz.Bytes(g, stride)); }
        }
        if (!interlace) Pass(w, h);
        else
        {
            int[] p = [0, 0, 8, 8, 4, 0, 8, 8, 0, 4, 4, 8, 2, 0, 4, 4, 0, 2, 2, 4, 1, 0, 2, 2, 0, 1, 1, 2];
            for (int i = 0; i < 7; i++) Pass((w - p[i * 4] + p[i * 4 + 2] - 1) / p[i * 4 + 2], (h - p[i * 4 + 1] + p[i * 4 + 3] - 1) / p[i * 4 + 3]);
        }
        return [.. raw];
    }

    static byte[] Zlib(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw);
        return output.ToArray();
    }

    static byte[] PngFile(Gen g, List<(string Type, byte[] Body)> chunks, bool seal, bool edgeLength)
    {
        var file = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
        int edgeAt = edgeLength ? g.Int(0, Math.Max(0, chunks.Count - 1)) : -1;
        for (int i = 0; i < chunks.Count; i++)
        {
            var (type, body) = chunks[i];
            var head = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(head, i == edgeAt ? Fuzz.Edge(g) : body.Length);
            for (int k = 0; k < 4; k++) head[4 + k] = (byte)type[k];
            file.AddRange(head); file.AddRange(body);
            uint crc = Crc32([.. head.AsSpan(4), .. body]);
            if (!seal) crc ^= 1u << g.Int(0, 31);
            var tail = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
            file.AddRange(tail);
        }
        return [.. file];
    }

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
        }
        return ~crc;
    }

    // A TIFF IFD0 with an orientation entry among others, optionally preceded by "Exif\0\0" and damaged.
    static byte[] Tiff(Gen g, bool mutate)
    {
        bool little = g.Bool();
        var b = new List<byte>();
        if (g.Bool()) b.AddRange("Exif\0\0"u8.ToArray());
        int start = b.Count;
        void U16(int v) { var x = new byte[2]; if (little) BinaryPrimitives.WriteUInt16LittleEndian(x, (ushort)v); else BinaryPrimitives.WriteUInt16BigEndian(x, (ushort)v); b.AddRange(x); }
        void U32(uint v) { var x = new byte[4]; if (little) BinaryPrimitives.WriteUInt32LittleEndian(x, v); else BinaryPrimitives.WriteUInt32BigEndian(x, v); b.AddRange(x); }
        b.AddRange(little ? "II"u8.ToArray() : "MM"u8.ToArray());
        U16(42); U32(8);
        int entries = g.Int(1, 4), at = g.Int(0, entries - 1);
        U16(entries);
        for (int i = 0; i < entries; i++)
        {
            U16(i == at ? 0x112 : g.Int(0x100, 0x200)); U16(3); U32(1); U16(i == at ? g.Int(1, 8) : g.Int(0, 9)); U16(0);
        }
        U32(0);
        var tiff = b.ToArray();
        return mutate ? [.. tiff.AsSpan(0, start), .. Fuzz.Mutate(g, tiff[start..])] : tiff;
    }

    // ---- GIF

    sealed record GifFrame(int X, int Y, int W, int H, byte[]? Local, bool Interlaced, int MinCode, byte[] Data, int Control);

    static Case GifCase(Gen g)
    {
        int sw = g.Int(1, 12), sh = g.Int(1, 12);
        byte[]? global = g.Chance(0.8) ? Fuzz.Bytes(g, 3 << g.Int(1, 8)) : null;
        var frames = new List<GifFrame>();
        for (int n = g.Int(1, 4); n > 0; n--)
        {
            int fw = g.Int(1, sw), fh = g.Int(1, sh), min = g.Int(2, 8);
            byte[]? local = global is null || g.Chance(0.3) ? Fuzz.Bytes(g, 3 << g.Int(1, 8)) : null;
            int colors = (local ?? global!).Length / 3;
            var indices = Enumerable.Range(0, fw * fh).Select(_ => g.Int(0, Math.Min(colors, 1 << min) - 1)).ToList();
            frames.Add(new(g.Int(0, sw - fw), g.Int(0, sh - fh), fw, fh, local, g.Chance(0.3), min, Lzw(min, indices),
                g.Chance(0.7) ? g.Int(0, 0xFFFF) | (g.Int(0, 7) << 16) : -1));
        }
        if (g.Chance(0.12)) return new(GifFile(sw, sh, global, frames, trailer: true), true);
        int steps = g.Int(1, 3);
        bool trailer = true;
        for (int s = 0; s < steps; s++)
        {
            int i = g.Int(0, frames.Count - 1);
            var f = frames[i];
            switch (g.Int(0, 8))
            {
                case 0: (sw, sh) = g.Int(0, 2) switch { 0 => (0, sh), 1 => (sw, 0), _ => (Fuzz.Edge(g) & 0xFFFF, Fuzz.Edge(g) & 0xFFFF) }; break;
                case 1: // huge frames, many of them: each declares up to ImageLimits' 32M pixels
                {
                    var (w, h) = g.Pick((32768, 1024), (8192, 4096), (65535, 65535), (Fuzz.Edge(g) & 0xFFFF, Fuzz.Edge(g) & 0xFFFF));
                    frames[i] = f with { W = w, H = h };
                    break;
                }
                case 2: for (int k = g.Pick(1, 3, g.Int(1, 64)); k > 0; k--) frames.Insert(g.Int(0, frames.Count), frames[i]); break;
                case 3: frames[i] = f with { MinCode = g.Int(0, 12) }; break;
                case 4: frames[i] = f with { Data = g.Chance(0.5) ? Fuzz.Bytes(g, g.Int(0, 600)) : Fuzz.Mutate(g, f.Data) }; break;
                case 5: frames[i] = f with { Data = f.Data[..g.Int(0, f.Data.Length)] }; break;
                case 6: frames[i] = f with { Control = g.Int(0, 0xFFFF) | (g.Int(0, 255) << 16), Local = g.Chance(0.5) ? null : Fuzz.Bytes(g, g.Int(0, 800)) }; break;
                case 7: frames[i] = f with { X = Fuzz.Edge(g) & 0xFFFF, Y = Fuzz.Edge(g) & 0xFFFF }; break;
                default: trailer = false; break;
            }
        }
        var bytes = GifFile(sw, sh, global, frames, trailer);
        if (g.Chance(0.25)) bytes = [.. bytes.AsSpan(0, 6), .. Fuzz.Mutate(g, bytes[6..])];
        return new(bytes, false);
    }

    static byte[] GifFile(int sw, int sh, byte[]? global, List<GifFrame> frames, bool trailer)
    {
        static int SizeBits(int length) { int bits = 0; while (bits < 7 && 3 << (bits + 1) < length) bits++; return bits; }
        var b = new List<byte>("GIF89a"u8.ToArray()) { (byte)sw, (byte)(sw >> 8), (byte)sh, (byte)(sh >> 8) };
        b.AddRange([(byte)(global is null ? 0 : 0x80 | SizeBits(global.Length)), 0, 0]);
        if (global is not null) b.AddRange(global);
        foreach (var f in frames)
        {
            if (f.Control >= 0)
            {
                int disposal = (f.Control >> 16) & 7;
                b.AddRange([0x21, 0xF9, 4, (byte)(disposal << 2 | (f.Control >> 19 & 1)), (byte)f.Control, (byte)(f.Control >> 8), (byte)(f.Control >> 20), 0]);
            }
            b.AddRange([0x2C, (byte)f.X, (byte)(f.X >> 8), (byte)f.Y, (byte)(f.Y >> 8), (byte)f.W, (byte)(f.W >> 8), (byte)f.H, (byte)(f.H >> 8)]);
            b.Add((byte)((f.Local is null ? 0 : 0x80 | SizeBits(f.Local.Length)) | (f.Interlaced ? 0x40 : 0)));
            if (f.Local is not null) b.AddRange(f.Local);
            b.Add((byte)f.MinCode);
            foreach (var block in f.Data.Chunk(255)) { b.Add((byte)block.Length); b.AddRange(block); }
            b.Add(0);
        }
        if (trailer) b.Add(0x3B);
        return [.. b];
    }

    // GIF LZW with a clear code before every index, so every code is minCode + 1 bits wide; ends with the end code.
    static byte[] Lzw(int minCode, IReadOnlyList<int> indices)
    {
        int clear = 1 << minCode, width = minCode + 1;
        int[] codes = [.. indices.SelectMany(index => new[] { clear, index }), clear + 1];
        var data = new byte[(codes.Length * width + 7) / 8];
        for (int i = 0; i < codes.Length * width; i++)
            if ((codes[i / width] >> (i % width) & 1) != 0) data[i / 8] |= (byte)(1 << (i % 8));
        return data;
    }

    // ---- JPEG

    // A marker segment: marker byte, body (without the length field) and, after SOS, the entropy-coded data up to the next marker.
    sealed record Segment(byte Marker, byte[] Body, byte[] Entropy);

    static List<Segment> Segments(byte[] jpeg)
    {
        var list = new List<Segment>();
        int p = 2;
        while (p + 4 <= jpeg.Length && jpeg[p] == 0xFF)
        {
            byte marker = jpeg[p + 1];
            if (marker == 0xD9) break;
            int len = jpeg[p + 2] << 8 | jpeg[p + 3];
            var body = jpeg[(p + 4)..(p + 2 + len)];
            p += 2 + len;
            int start = p;
            if (marker == 0xDA)
                while (p + 1 < jpeg.Length && !(jpeg[p] == 0xFF && jpeg[p + 1] != 0 && jpeg[p + 1] is not (>= 0xD0 and <= 0xD7))) p++;
            list.Add(new(marker, body, jpeg[start..p]));
        }
        return list;
    }

    static byte[] JpegFile(Gen g, List<Segment> segments, bool edgeLength)
    {
        var b = new List<byte> { 0xFF, 0xD8 };
        int edgeAt = edgeLength ? g.Int(0, Math.Max(0, segments.Count - 1)) : -1;
        for (int i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            int len = i == edgeAt ? Fuzz.Edge(g) & 0xFFFF : s.Body.Length + 2;
            b.AddRange([0xFF, s.Marker, (byte)(len >> 8), (byte)len]);
            b.AddRange(s.Body); b.AddRange(s.Entropy);
        }
        b.AddRange([0xFF, 0xD9]);
        return [.. b];
    }

    static Case JpegCase(Gen g)
    {
        var segments = Segments(g.Bool() ? LinuxImagingTests.Baseline : LinuxImagingTests.Progressive);
        if (g.Chance(0.1)) return new(JpegFile(g, segments, false), true);
        int steps = g.Int(1, 3);
        for (int s = 0; s < steps; s++)
        {
            if (segments.Count == 0) break;
            int i = g.Int(0, segments.Count - 1);
            var seg = segments[i];
            int sof = segments.FindIndex(x => x.Marker is 0xC0 or 0xC1 or 0xC2);
            switch (g.Int(0, 10))
            {
                case 0 when sof >= 0: // declared size: edge values, or huge but within ImageLimits
                {
                    var body = (byte[])segments[sof].Body.Clone();
                    var (w, h) = g.Int(0, 2) switch { 0 => (Fuzz.Edge(g) & 0xFFFF, Fuzz.Edge(g) & 0xFFFF), 1 => (g.Pick(32768, 8192), g.Pick(1024, 4096)), _ => (body[3] << 8 | body[4], Fuzz.Edge(g) & 0xFFFF) };
                    body[1] = (byte)(h >> 8); body[2] = (byte)h; body[3] = (byte)(w >> 8); body[4] = (byte)w;
                    segments[sof] = seg = segments[sof] with { Body = body };
                    break;
                }
                case 1 when sof >= 0: // sampling factors, component ids, quantization table ids, precision, component count
                {
                    var body = (byte[])segments[sof].Body.Clone();
                    body[g.Int(0, body.Length - 1)] = (byte)g.Pick(0, 1, 3, 4, 0x11, 0x22, 0x41, 0x14, 0x44, 0xFF, g.Int(0, 255));
                    segments[sof] = segments[sof] with { Body = body };
                    break;
                }
                case 2: // restart interval
                {
                    int interval = g.Pick(0, 1, 2, 3, 0xFFFF, g.Int(1, 64));
                    segments.Insert(g.Int(0, segments.Count), new(0xDD, [(byte)(interval >> 8), (byte)interval], []));
                    break;
                }
                case 3: for (int k = g.Pick(1, 2, g.Int(1, 40)); k > 0; k--) segments.Insert(g.Int(0, segments.Count), seg); break;
                case 4: segments.RemoveAt(i); break;
                case 5: { int j = g.Int(0, segments.Count - 1); (segments[i], segments[j]) = (segments[j], segments[i]); break; }
                case 6: segments[i] = seg with { Body = Fuzz.Mutate(g, seg.Body) }; break;
                case 7 when seg.Marker == 0xDA || segments.Exists(x => x.Marker == 0xDA): // entropy-coded data
                {
                    int k = seg.Marker == 0xDA ? i : segments.FindIndex(x => x.Marker == 0xDA);
                    var e = segments[k].Entropy;
                    e = g.Int(0, 4) switch
                    {
                        0 => Fuzz.Bytes(g, g.Int(0, 4000)),
                        1 => e[..g.Int(0, e.Length)],
                        2 => Enumerable.Repeat((byte)g.Pick(0, 0x55, 0xAA, g.Int(0, 0xFE)), g.Int(1, 20000)).ToArray(),
                        3 => [.. e, .. Enumerable.Range(0, g.Int(1, 8)).SelectMany(n => new byte[] { 0xFF, (byte)(0xD0 + n % 8) }.Concat(Fuzz.Bytes(g, g.Int(0, 30)))).ToArray()],
                        _ => Fuzz.Mutate(g, e).Select(x => x == 0xFF ? (byte)0xFE : x).ToArray(),
                    };
                    segments[k] = segments[k] with { Entropy = e };
                    break;
                }
                case 8: segments.Insert(g.Int(0, segments.Count), new(0xE1, [.. "Exif\0\0"u8, .. Tiff(g, mutate: g.Chance(0.6))], [])); break;
                case 9: segments.Insert(g.Int(0, segments.Count), new((byte)g.Pick(0xC3, 0xC5, 0xC9, 0xCF, 0xDB, 0xC4, 0xDA, 0xEE, 0xFE, 0x01, 0xD0), Fuzz.Bytes(g, g.Int(0, 80)), [])); break;
                default: segments.RemoveRange(i, segments.Count - i); break;
            }
        }
        var bytes = JpegFile(g, segments, edgeLength: g.Chance(0.1));
        if (g.Chance(0.2)) bytes = [.. bytes.AsSpan(0, 3), .. Fuzz.Mutate(g, bytes[3..])];
        return new(bytes, false);
    }

    // ---- WebP and SVG (native libwebp and librsvg; the properties aim at the managed wrapper around them)

    static byte[] WebPCase(Gen g)
    {
        var seed = g.Bool() ? LinuxImagingTests.StaticWebP : LinuxImagingTests.AnimatedWebP;
        var bytes = (byte[])seed.Clone();
        switch (g.Int(0, 4))
        {
            case 0: break;
            case 1 when bytes.Length > 20: bytes[20] = (byte)g.Pick(0, 2, 8, 10, 0xFF, g.Int(0, 255)); break; // VP8X flags (animation, EXIF)
            case 2: // an EXIF chunk with a damaged or edge-sized TIFF block, and the VP8X EXIF flag
            {
                var tiff = Tiff(g, mutate: g.Chance(0.6));
                var chunk = new byte[8 + tiff.Length + (tiff.Length & 1)];
                "EXIF"u8.CopyTo(chunk);
                BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), g.Chance(0.3) ? (uint)Fuzz.Edge(g) : (uint)tiff.Length);
                tiff.CopyTo(chunk, 8);
                bytes = [.. bytes, .. chunk];
                if (bytes.Length > 20 && bytes.AsSpan(12, 4).SequenceEqual("VP8X"u8)) bytes[20] |= 8;
                break;
            }
            default: bytes = [.. bytes.AsSpan(0, 16), .. Fuzz.Mutate(g, bytes[16..])]; break;
        }
        if (g.Chance(0.2)) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), Fuzz.Edge(g)); // RIFF size
        return bytes;
    }

    readonly record struct SvgInput(byte[] Svg, IntSize Size, TransformationMatrix Transform)
    {
        public override string ToString() => $"{Size} {Transform} {System.Text.Encoding.UTF8.GetString(Svg)}";
    }

    static SvgInput SvgCase(Gen g)
    {
        var svg = LinuxImagingTests.Svg;
        if (g.Chance(0.6)) svg = Fuzz.Mutate(g, svg, maxSteps: 3);
        var size = g.Chance(0.15) ? new IntSize(Fuzz.Edge(g), Fuzz.Edge(g)) : new IntSize(g.Int(1, 48), g.Int(1, 48));
        float Scale() => g.Pick(0f, 1f, -1f, 16f, 1e-6f, 1e6f, float.NaN, float.PositiveInfinity, g.Float(-64, 64));
        var transform = g.Int(0, 2) switch
        {
            0 => TransformationMatrix.Scaling(size.Width, size.Height),
            1 => new TransformationMatrix(Scale(), Scale(), Scale(), Scale(), g.Float(-100, 100), g.Float(-100, 100)),
            _ => TransformationMatrix.Rotation(g.Float(-7, 7)),
        };
        return new(svg, size, transform);
    }
}
