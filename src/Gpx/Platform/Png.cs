// PNG pieces shared by the Linux decoder, HeadlessPng and the Windows clipboard, written from the PNG specification: the
// signature, CRC-32, the RGBA8 writer and the per-row unfilter. Each caller keeps its own chunk walk and acceptance rules.
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx;

internal static class Png
{
    public static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    public static bool IsPng(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Signature);

    const uint Ihdr = 0x49484452, Idat = 0x49444154, Iend = 0x49454E44;   // chunk types as big-endian ASCII

    /// <summary>8-bit straight RGBA, no interlace, filter 0 on every row, one IDAT. The clipboard copy uses Optimal; headless
    /// captures and fixtures use Fastest.</summary>
    public static byte[] Encode(RgbaImage image, CompressionLevel level)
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
        using (var z = new ZLibStream(ms, level, leaveOpen: true))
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

    /// <summary>Undoes one row's filter in place; bpp is bytes per pixel (at least 1). False for an unknown filter type, which
    /// leaves the row as it is: the Linux decoder rejects the file, HeadlessPng keeps the row.</summary>
    public static bool Unfilter(int filter, Span<byte> cur, ReadOnlySpan<byte> prev, int bpp)
    {
        int head = Math.Min(bpp, cur.Length);
        switch (filter)
        {
            case 0: return true;
            case 1:
                for (int i = bpp; i < cur.Length; i++) cur[i] += cur[i - bpp];
                return true;
            case 2:
                for (int i = 0; i < cur.Length; i++) cur[i] += prev[i];
                return true;
            case 3:
                for (int i = 0; i < head; i++) cur[i] += (byte)(prev[i] >> 1);
                for (int i = bpp; i < cur.Length; i++) cur[i] += (byte)((cur[i - bpp] + prev[i]) >> 1);
                return true;
            case 4:
                for (int i = 0; i < head; i++) cur[i] += prev[i];   // no pixel to the left: Paeth picks the one above
                for (int i = bpp; i < cur.Length; i++) cur[i] += (byte)Paeth(cur[i - bpp], prev[i], prev[i - bpp]);
                return true;
            default: return false;
        }
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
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

    /// <summary>Continues a CRC over data. Start with 0xFFFFFFFF and invert the final value.</summary>
    public static uint Crc(uint crc, ReadOnlySpan<byte> data)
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
