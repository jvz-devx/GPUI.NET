// PNG, GIF, TIFF and BMP file generators for the image decoder fuzz properties (R12-FUZZ): valid files built from random
// parameters, then damaged in format-aware ways. Linked into the Linux and Windows suites; the decoders under test differ.
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx.Testing;

static class FuzzImages
{
    // ---- PNG

    internal readonly record struct Case(byte[] Bytes, bool Valid, int W = 0, int H = 0)
    {
        public override string ToString() => $"{Bytes.Length} bytes, valid {Valid}: {Convert.ToHexString(Bytes.AsSpan(0, Math.Min(Bytes.Length, 160)))}";
    }

    internal static Case PngCase(Gen g)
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
    internal static byte[] Scanlines(Gen g, int w, int h, int bitsPerPixel, bool interlace)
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

    // A 1-bit grey PNG of w x h black pixels: a few KB however large it decodes (32768 x 4096, 512 MiB of RGBA, is 16 MB of rows,
    // deflated). Without wholeRows the IDAT holds at most 1 MB of rows: for a header a decoder must refuse before reading pixels.
    internal static byte[] GreyPng(int w, int h, bool wholeRows)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, w); BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = 1; // bit depth 1, colour type 0 (grey)
        long rows = (long)h * (1 + (w + 7) / 8);
        if (!wholeRows) rows = Math.Min(rows, 1 << 20);
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            var zeros = new byte[1 << 16]; // filter 0 and black pixels are all zero bytes
            for (long left = rows; left > 0; left -= zeros.Length) z.Write(zeros, 0, (int)Math.Min(left, zeros.Length));
        }
        return PngFile(null!, [("IHDR", ihdr), ("IDAT", output.ToArray()), ("IEND", [])], seal: true, edgeLength: false);
    }

    internal static byte[] Zlib(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw);
        return output.ToArray();
    }

    internal static byte[] PngFile(Gen g, List<(string Type, byte[] Body)> chunks, bool seal, bool edgeLength)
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

    internal static uint Crc32(ReadOnlySpan<byte> data)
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
    internal static byte[] Tiff(Gen g, bool mutate)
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

    internal sealed record GifFrame(int X, int Y, int W, int H, byte[]? Local, bool Interlaced, int MinCode, byte[] Data, int Control);

    internal static Case GifCase(Gen g)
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
                case 1: // huge frames, many of them: each declares a size up to or past ImageLimits (32768 x 4096 is 512 MiB of RGBA)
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

    internal static byte[] GifFile(int sw, int sh, byte[]? global, List<GifFrame> frames, bool trailer)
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
    internal static byte[] Lzw(int minCode, IReadOnlyList<int> indices)
    {
        int clear = 1 << minCode, width = minCode + 1;
        int[] codes = [.. indices.SelectMany(index => new[] { clear, index }), clear + 1];
        var data = new byte[(codes.Length * width + 7) / 8];
        for (int i = 0; i < codes.Length * width; i++)
            if ((codes[i / width] >> (i % width) & 1) != 0) data[i / 8] |= (byte)(1 << (i % 8));
        return data;
    }

    // ---- DIB (CF_DIB: BITMAPINFOHEADER or a V4/V5 header, colour table or masks, pixel rows)

    internal static Case DibCase(Gen g)
    {
        int header = g.Pick(40, 40, 40, 52, 56, 108, 124);
        int w = g.Int(1, 16), h = g.Int(1, 16) * (g.Bool() ? 1 : -1);
        int bits = g.Pick(1, 4, 8, 16, 24, 32);
        uint compression = bits is 16 or 32 && g.Chance(0.3) ? 3u : 0u;
        uint used = bits <= 8 && g.Chance(0.3) ? (uint)g.Int(1, 1 << bits) : 0;
        int table = bits <= 8 ? (int)(used == 0 ? 1u << bits : used) * 4 : header == 40 && compression == 3 ? 12 : 0;
        int stride = (w * bits + 31) / 32 * 4;
        var dib = Fuzz.Bytes(g, header + table + stride * Math.Abs(h));
        dib.AsSpan(0, header).Clear();
        BinaryPrimitives.WriteInt32LittleEndian(dib, header);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), w);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), h);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), (ushort)bits);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), compression);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(20), stride * Math.Abs(h));
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32), used);
        if (compression == 3) // masks: after a 40-byte header, else inside the V4/V5 header
            foreach (var (at, mask) in new[] { (40, bits == 16 ? 0xF800u : 0xFF0000u), (44, bits == 16 ? 0x07E0u : 0xFF00u), (48, bits == 16 ? 0x1Fu : 0xFFu) })
                if (at + 4 <= dib.Length) BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(at), mask);
        if (g.Chance(0.15)) return new(dib, true, w, Math.Abs(h));
        for (int s = g.Int(1, 3); s > 0; s--)
        {
            int at = g.Pick(0, 4, 8, 14, 16, 20, 32, 36), width = at is 14 ? 2 : 4;
            if (g.Chance(0.6) && at + width <= dib.Length)
            {
                int v = at switch { 14 => g.Pick(0, 1, 2, 4, 8, 16, 24, 32, 64, 0xFFFF), 16 => g.Int(0, 7), _ => Fuzz.Edge(g) };
                if (width == 2) BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(at), (ushort)v); else BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(at), v);
            }
            else dib = g.Chance(0.3) ? dib[..g.Int(0, dib.Length)] : Fuzz.Mutate(g, dib);
        }
        return new(dib, false);
    }
}
