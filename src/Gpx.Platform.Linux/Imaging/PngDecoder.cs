// PNG decoder for IPlatform.DecodeImage on Linux (lane L5, IM1). Written from the PNG specification (ISO/IEC 15948 / W3C PNG):
// chunk walk, zlib IDAT (System.IO.Compression), the five per-row filters, Adam7 interlacing, every colour type and bit depth
// (gray 1/2/4/8/16, RGB 8/16, palette 1/2/4/8, gray+alpha 8/16, RGBA 8/16) and tRNS transparency. Output is straight-alpha RGBA8;
// 16-bit samples are scaled to 8 bits with rounding. Like upstream's decode_static_image (image crate) an APNG returns its default
// image only. Ancillary chunks (gAMA, iCCP, ...) are ignored, as the image crate does by default. Original code.
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx.Platform.Linux.Imaging;

/// <summary>Managed PNG decoder (all colour types, bit depths, tRNS and Adam7). Thread-safe (no state).</summary>
internal static class PngDecoder
{
    static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    static readonly uint[] ChecksumTable = MakeChecksumTable();

    static uint[] MakeChecksumTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
                value = (value >> 1) ^ ((value & 1) != 0 ? 0xedb88320u : 0u);
            table[i] = value;
        }
        return table;
    }

    static uint Checksum(ReadOnlySpan<byte> chunk)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in chunk) crc = ChecksumTable[(byte)(crc ^ value)] ^ (crc >> 8);
        return ~crc;
    }

    /// <summary>True when data starts with the PNG signature.</summary>
    public static bool IsPng(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Signature);

    /// <summary>Decodes a PNG to one straight-alpha RGBA frame; null when the data is not a PNG this decoder reads or is damaged.</summary>
    public static RgbaImage? Decode(ReadOnlySpan<byte> data)
    {
        if (!IsPng(data)) return null;
        int pos = 8, width = 0, height = 0, depth = 0, colorType = -1, interlace = 0;
        byte[]? palette = null, paletteAlpha = null;
        int[]? transparentKey = null; // raw sample values (gray: 1, RGB: 3)
        int orientation = 1;
        using var idat = new MemoryStream();
        bool sawIhdr = false, sawEnd = false;
        while (data.Length - pos >= 12)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data[pos..]);
            if (len < 0 || pos + 12L + len > data.Length) return null;
            var type = data.Slice(pos + 4, 4);
            var body = data.Slice(pos + 8, len);
            if (Checksum(data.Slice(pos + 4, len + 4)) != BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 8 + len)..])) return null;
            if (type.SequenceEqual("IHDR"u8))
            {
                if (len != 13 || sawIhdr || pos != 8) return null;
                width = BinaryPrimitives.ReadInt32BigEndian(body); height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                depth = body[8]; colorType = body[9]; interlace = body[12];
                if (body[10] != 0 || body[11] != 0 || interlace > 1) return null;
                bool ok = colorType switch
                {
                    0 => depth is 1 or 2 or 4 or 8 or 16,
                    3 => depth is 1 or 2 or 4 or 8,
                    2 or 4 or 6 => depth is 8 or 16,
                    _ => false,
                };
                if (!ok || !ImageLimits.Fits(width, height)) return null;
                sawIhdr = true;
            }
            else if (!sawIhdr) return null;
            else if (type.SequenceEqual("PLTE"u8))
            {
                if (len is 0 or > 768 || len % 3 != 0) return null;
                palette = body.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                if (len > 256) return null;
                if (colorType == 3) paletteAlpha = body.ToArray();
                else if (colorType == 0 && len >= 2) transparentKey = [BinaryPrimitives.ReadUInt16BigEndian(body)];
                else if (colorType == 2 && len >= 6)
                    transparentKey = [BinaryPrimitives.ReadUInt16BigEndian(body), BinaryPrimitives.ReadUInt16BigEndian(body[2..]), BinaryPrimitives.ReadUInt16BigEndian(body[4..])];
            }
            else if (type.SequenceEqual("eXIf"u8)) orientation = ImageOrientation.Read(body);
            else if (type.SequenceEqual("IDAT"u8)) idat.Write(body);
            else if (type.SequenceEqual("IEND"u8)) { sawEnd = len == 0; break; }
            else if ((type[0] & 0x20) == 0) return null; // unknown critical chunk
            pos += 12 + len;
        }
        if (!sawEnd || idat.Length == 0) return null;
        if (colorType == 3 && (palette is null || palette.Length < 3)) return null;

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        int bitsPerPixel = channels * depth;
        int filterBpp = Math.Max(1, bitsPerPixel / 8);

        var px = new byte[checked(width * height * 4)];
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        try
        {
            if (interlace == 0)
            {
                if (!DecodePass(z, width, height, bitsPerPixel, filterBpp, (x, y) => (x, y), px, width, colorType, depth, palette, paletteAlpha, transparentKey))
                    return null;
            }
            else
            {
                // Adam7: (x0, y0, dx, dy) per pass.
                ReadOnlySpan<int> p = [0, 0, 8, 8, 4, 0, 8, 8, 0, 4, 4, 8, 2, 0, 4, 4, 0, 2, 2, 4, 1, 0, 2, 2, 0, 1, 1, 2];
                for (int pass = 0; pass < 7; pass++)
                {
                    int x0 = p[pass * 4], y0 = p[pass * 4 + 1], dx = p[pass * 4 + 2], dy = p[pass * 4 + 3];
                    int pw = (width - x0 + dx - 1) / dx, ph = (height - y0 + dy - 1) / dy;
                    if (pw <= 0 || ph <= 0) continue;
                    if (!DecodePass(z, pw, ph, bitsPerPixel, filterBpp, (x, y) => (x0 + x * dx, y0 + y * dy), px, width, colorType, depth, palette, paletteAlpha, transparentKey))
                        return null;
                }
            }
            if (z.ReadByte() != -1) return null;
        }
        catch (InvalidDataException) { return null; }
        return ImageOrientation.Apply(new RgbaImage(width, height, px), orientation);
    }

    static bool DecodePass(Stream raw, int w, int h, int bitsPerPixel, int bpp, Func<int, int, (int X, int Y)> map, byte[] px, int fullWidth,
        int colorType, int depth, byte[]? palette, byte[]? paletteAlpha, int[]? key)
    {
        int stride = (int)(((long)w * bitsPerPixel + 7) / 8);
        var prev = new byte[stride];
        var cur = new byte[stride];
        for (int y = 0; y < h; y++)
        {
            int filter = raw.ReadByte();
            if (filter < 0 || raw.ReadAtLeast(cur, stride, throwOnEndOfStream: false) != stride) return false;
            if (!Unfilter(filter, cur, prev, bpp)) return false;
            for (int x = 0; x < w; x++)
            {
                var (ox, oy) = map(x, y);
                WritePixel(cur, x, px, (oy * fullWidth + ox) * 4, colorType, depth, palette, paletteAlpha, key);
            }
            (prev, cur) = (cur, prev);
        }
        return true;
    }

    static bool Unfilter(int filter, byte[] cur, byte[] prev, int bpp)
    {
        int n = cur.Length;
        switch (filter)
        {
            case 0: return true;
            case 1: for (int i = bpp; i < n; i++) cur[i] += cur[i - bpp]; return true;
            case 2: for (int i = 0; i < n; i++) cur[i] += prev[i]; return true;
            case 3:
                for (int i = 0; i < n; i++) cur[i] += (byte)(((i >= bpp ? cur[i - bpp] : 0) + prev[i]) >> 1);
                return true;
            case 4:
                for (int i = 0; i < n; i++)
                {
                    int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    int pa = Math.Abs(b - c), pb = Math.Abs(a - c), pc = Math.Abs(a + b - 2 * c);
                    cur[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                return true;
            default: return false;
        }
    }

    static int Sample(byte[] row, int index, int depth)
    {
        switch (depth)
        {
            case 16: return (row[index * 2] << 8) | row[index * 2 + 1];
            case 8: return row[index];
            default:
                int bit = index * depth;
                int shift = 8 - depth - (bit & 7);
                return (row[bit >> 3] >> shift) & ((1 << depth) - 1);
        }
    }

    static byte To8(int v, int depth) => depth switch
    {
        16 => (byte)((v * 255 + 32767) / 65535),
        8 => (byte)v,
        _ => (byte)(v * 255 / ((1 << depth) - 1)),
    };

    static void WritePixel(byte[] row, int x, byte[] px, int o, int colorType, int depth, byte[]? palette, byte[]? paletteAlpha, int[]? key)
    {
        switch (colorType)
        {
            case 0:
            {
                int g = Sample(row, x, depth);
                byte v = To8(g, depth);
                px[o] = px[o + 1] = px[o + 2] = v;
                px[o + 3] = key is not null && key[0] == g ? (byte)0 : (byte)255;
                break;
            }
            case 2:
            {
                int r = Sample(row, x * 3, depth), g = Sample(row, x * 3 + 1, depth), b = Sample(row, x * 3 + 2, depth);
                px[o] = To8(r, depth); px[o + 1] = To8(g, depth); px[o + 2] = To8(b, depth);
                px[o + 3] = key is not null && key.Length == 3 && key[0] == r && key[1] == g && key[2] == b ? (byte)0 : (byte)255;
                break;
            }
            case 3:
            {
                int i = Sample(row, x, depth);
                if (i * 3 + 2 < palette!.Length) { px[o] = palette[i * 3]; px[o + 1] = palette[i * 3 + 1]; px[o + 2] = palette[i * 3 + 2]; }
                px[o + 3] = paletteAlpha is not null && i < paletteAlpha.Length ? paletteAlpha[i] : (byte)255;
                break;
            }
            case 4:
            {
                byte v = To8(Sample(row, x * 2, depth), depth);
                px[o] = px[o + 1] = px[o + 2] = v;
                px[o + 3] = To8(Sample(row, x * 2 + 1, depth), depth);
                break;
            }
            default:
                for (int c = 0; c < 4; c++) px[o + c] = To8(Sample(row, x * 4 + c, depth), depth);
                break;
        }
    }
}

/// <summary>Size limits shared by the managed decoders (a damaged header must not allocate gigabytes).</summary>
internal static class ImageLimits
{
    internal static bool Fits(int width, int height) =>
        width is > 0 and <= 32768 && height is > 0 and <= 32768 && (long)width * height <= 32L * 1024 * 1024;

    internal static bool FitsAnimation(int frameBytes, long frames) =>
        frames <= 4096 && frames * frameBytes <= 256L * 1024 * 1024;
}
