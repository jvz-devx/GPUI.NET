// Minimal PNG decoder for headless tests (8-bit, non-interlaced, color types 0/2/4/6). Written from the PNG specification
// (chunks, zlib IDAT, per-row filters 0–4). Not a general-purpose decoder: palette, 16-bit and interlaced images return null.
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx.Headless;

/// <summary>Tiny PNG decoder used by HeadlessPlatform.DecodeImage.</summary>
public static class HeadlessPng
{
    static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Decodes data, or returns null when it is not a supported PNG (also for a damaged file, corrupt image data or a
    /// side over 32768 or more than 32M pixels). Never throws for malformed input.</summary>
    public static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || !data[..8].SequenceEqual(Signature)) return null;
        int pos = 8, width = 0, height = 0, colorType = -1;
        using var idat = new MemoryStream(data.Length);
        while (pos + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data[pos..]);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 4)..]);
            if (len < 0 || pos + 12L + len > data.Length) return null;   // long: a length near int.MaxValue must not wrap
            var body = data.Slice(pos + 8, len);
            if (type == Ihdr)
            {
                if (len != 13) return null;
                width = BinaryPrimitives.ReadInt32BigEndian(body); height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                int depth = body[8]; colorType = body[9]; int interlace = body[12];
                if (depth != 8 || interlace != 0 || colorType is not (0 or 2 or 4 or 6)) return null;
            }
            else if (type == Idat) idat.Write(body);
            else if (type == Iend) break;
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
            Unfilter(raw[y * (stride + 1)], cur, prev, channels);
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

    const uint Ihdr = 0x49484452, Idat = 0x49444154, Iend = 0x49454E44;   // chunk types as big-endian ASCII

    // Undoes one row's filter in place (PNG filters 1-4; 0 and unknown types leave the row as it is). bpp: bytes per pixel.
    static void Unfilter(int filter, Span<byte> cur, ReadOnlySpan<byte> prev, int bpp)
    {
        switch (filter)
        {
            case 1:
                for (int i = bpp; i < cur.Length; i++) cur[i] += cur[i - bpp];
                break;
            case 2:
                for (int i = 0; i < cur.Length; i++) cur[i] += prev[i];
                break;
            case 3:
                for (int i = 0; i < bpp; i++) cur[i] += (byte)(prev[i] >> 1);
                for (int i = bpp; i < cur.Length; i++) cur[i] += (byte)((cur[i - bpp] + prev[i]) >> 1);
                break;
            case 4:
                for (int i = 0; i < bpp; i++) cur[i] += prev[i];   // no pixel to the left: Paeth picks the one above
                for (int i = bpp; i < cur.Length; i++) cur[i] += (byte)Paeth(cur[i - bpp], prev[i], prev[i - bpp]);
                break;
        }
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>Encodes straight RGBA as an uncompressed-filter PNG (tests use it to make fixtures).</summary>
    public static byte[] Encode(RgbaImage image)
    {
        using var ms = new MemoryStream(4096);
        ms.Write(Signature);
        Span<byte> hdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(hdr, image.Width); BinaryPrimitives.WriteInt32BigEndian(hdr[4..], image.Height);
        hdr[8] = 8; hdr[9] = 6; hdr[10] = 0; hdr[11] = 0; hdr[12] = 0;
        Chunk(ms, Ihdr, hdr);
        // IDAT is deflated straight into the output behind a placeholder header; its length is known only afterwards.
        int idat = (int)ms.Position;
        Span<byte> word = stackalloc byte[4];
        ms.Write(word); ms.Write(word);
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            for (int y = 0; y < image.Height; y++) { z.WriteByte(0); z.Write(image.Pixels, y * image.Width * 4, image.Width * 4); }
        int end = (int)ms.Position;
        var written = ms.GetBuffer().AsSpan(idat, end - idat);
        BinaryPrimitives.WriteInt32BigEndian(written, end - idat - 8);
        BinaryPrimitives.WriteUInt32BigEndian(written[4..], Idat);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~Crc(0xFFFFFFFF, written[4..]));
        ms.Write(word);
        Chunk(ms, Iend, []);
        return ms.ToArray();
    }

    static void Chunk(Stream s, uint type, ReadOnlySpan<byte> body)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, body.Length);
        s.Write(word);
        BinaryPrimitives.WriteUInt32BigEndian(word, type);
        s.Write(word); s.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~Crc(Crc(0xFFFFFFFF, word), body));
        s.Write(word);
    }

    // CRC-32 (PNG, zlib polynomial) eight bytes per step: table k holds the CRC of a byte followed by k zero bytes.
    static readonly uint[] CrcTables = BuildCrcTables();

    static uint[] BuildCrcTables()
    {
        var t = new uint[8 * 256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        for (int k = 1; k < 8; k++)
            for (int n = 0; n < 256; n++) t[k * 256 + n] = (t[(k - 1) * 256 + n] >> 8) ^ t[t[(k - 1) * 256 + n] & 0xFF];
        return t;
    }

    // Continues a CRC over data. Start with 0xFFFFFFFF and invert the final value.
    static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        var t = CrcTables;
        while (data.Length >= 8)
        {
            uint lo = BinaryPrimitives.ReadUInt32LittleEndian(data) ^ crc, hi = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            crc = t[7 * 256 + (byte)lo] ^ t[6 * 256 + (byte)(lo >> 8)] ^ t[5 * 256 + (byte)(lo >> 16)] ^ t[4 * 256 + (byte)(lo >> 24)]
                ^ t[3 * 256 + (byte)hi] ^ t[2 * 256 + (byte)(hi >> 8)] ^ t[256 + (byte)(hi >> 16)] ^ t[(byte)(hi >> 24)];
            data = data[8..];
        }
        foreach (byte b in data) crc = t[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
