// Minimal PNG decoder for headless tests (8-bit, non-interlaced, color types 0/2/4/6). Written from the PNG specification
// (chunks, zlib IDAT, per-row filters 0–4). Not a general-purpose decoder: palette, 16-bit and interlaced images return null.
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx.Headless;

/// <summary>Tiny PNG decoder used by HeadlessPlatform.DecodeImage.</summary>
public static class HeadlessPng
{
    /// <summary>Decodes data, or returns null when it is not a supported PNG (also for a damaged file, corrupt image data or a
    /// side over 32768 or more than 32M pixels). Never throws for malformed input.</summary>
    public static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (!Png.IsPng(data)) return null;
        int pos = 8, width = 0, height = 0, colorType = -1;
        using var idat = new MemoryStream(data.Length);
        while (pos + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data[pos..]);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 4)..]);
            if (len < 0 || pos + 12L + len > data.Length) return null;   // long: a length near int.MaxValue must not wrap
            var body = data.Slice(pos + 8, len);
            if (type == 0x49484452)   // IHDR
            {
                if (len != 13) return null;
                width = BinaryPrimitives.ReadInt32BigEndian(body); height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                int depth = body[8]; colorType = body[9]; int interlace = body[12];
                if (depth != 8 || interlace != 0 || colorType is not (0 or 2 or 4 or 6)) return null;
            }
            else if (type == 0x49444154) idat.Write(body);   // IDAT
            else if (type == 0x49454E44) break;   // IEND
            pos += 12 + len;
        }
        // The Linux decoder's limits (ImageLimits.Fits): a header can't make the buffers below overflow or reach gigabytes.
        if (width is <= 0 or > 32768 || height is <= 0 or > 32768 || (long)width * height > 32L * 1024 * 1024 || colorType < 0) return null;
        int channels = colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };
        int stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        idat.Position = 0;
        try
        {
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            int read = 0, n;
            while (read < raw.Length && (n = z.Read(raw, read, raw.Length - read)) > 0) read += n;
            if (read != raw.Length) return null;
        }
        catch (InvalidDataException) { return null; }   // corrupt zlib data
        var rgba = new byte[width * height * 4];
        ReadOnlySpan<byte> prev = new byte[stride];   // the row above the first one is all zero
        for (int y = 0; y < height; y++)
        {
            // Rows are unfiltered where they were inflated; each one is then the row above for the next.
            var cur = raw.AsSpan(y * (stride + 1) + 1, stride);
            Png.Unfilter(raw[y * (stride + 1)], cur, prev, channels);   // an unknown filter type leaves the row as it is
            var row = rgba.AsSpan(y * width * 4, width * 4);
            switch (colorType)
            {
                case 0: for (int x = 0, o = 0; x < width; x++, o += 4) { row[o] = row[o + 1] = row[o + 2] = cur[x]; row[o + 3] = 255; } break;
                case 4: for (int s = 0, o = 0; s < stride; s += 2, o += 4) { row[o] = row[o + 1] = row[o + 2] = cur[s]; row[o + 3] = cur[s + 1]; } break;
                case 2: for (int s = 0, o = 0; s < stride; s += 3, o += 4) { row[o] = cur[s]; row[o + 1] = cur[s + 1]; row[o + 2] = cur[s + 2]; row[o + 3] = 255; } break;
                default: cur.CopyTo(row); break;
            }
            prev = cur;
        }
        return new DecodedImage([new ImageFrame(new RgbaImage(width, height, rgba), TimeSpan.Zero)]);
    }

    /// <summary>Encodes straight RGBA as an uncompressed-filter PNG (tests use it to make fixtures).</summary>
    public static byte[] Encode(RgbaImage image) => Png.Encode(image, CompressionLevel.Fastest);
}
