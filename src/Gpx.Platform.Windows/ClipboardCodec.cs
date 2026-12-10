// Byte-level parts of the Windows clipboard (upstream gpui_windows clipboard.rs, behaviour only); pure, so portable tests run them.
// As upstream: CF_UNICODETEXT has CRLF and no NUL (NUL -> space), reads normalise to LF; metadata rides in a hash format plus a
// metadata format and is dropped when the hash no longer matches; images use "PNG", "GIF", "JFIF", "image/svg+xml", all but PNG/SVG
// also get a PNG copy; CF_DIB reads as BMP. Differences: Gpx format names and FNV-1a hash (no mixing with GPUI metadata); strings are
// written combined; BI_BITFIELDS masks count only after a 40-byte header (V4/V5 headers include them).
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx.Platform.Windows;

internal static class ClipboardCodec
{
    public const string HashFormatName = "Gpx internal text hash";
    public const string MetadataFormatName = "Gpx internal metadata";

    // Null: Windows has no common format, so the image is only offered as the PNG copy.
    public static string? NativeFormatName(ImageFormat format) => format switch
    {
        ImageFormat.Png => "PNG", ImageFormat.Gif => "GIF", ImageFormat.Jpeg => "JFIF", ImageFormat.Svg => "image/svg+xml", _ => null,
    };

    public static ImageFormat? FromFormatName(string name) => name switch
    {
        "PNG" => ImageFormat.Png, "GIF" => ImageFormat.Gif, "JFIF" => ImageFormat.Jpeg, "image/svg+xml" => ImageFormat.Svg, _ => null,
    };

    public static bool NeedsPngCopy(ImageFormat format) => format is not (ImageFormat.Png or ImageFormat.Svg); // WIC cannot raster SVG

    public static string NormalizedText(string text) => text.Replace('\0', ' ').Replace("\r\n", "\n");

    // The CF_UNICODETEXT payload: normalized text with CRLF line ends and a terminating NUL.
    public static char[] WireText(string text)
    {
        var s = NormalizedText(text).Replace("\n", "\r\n");
        var chars = new char[s.Length + 1];
        s.CopyTo(chars);
        return chars;
    }

    public static string ReadWireText(ReadOnlySpan<char> data)
    {
        int end = data.IndexOf('\0');
        return new string(end >= 0 ? data[..end] : data).Replace("\r\n", "\n");
    }

    public static byte[] HashBlock(string normalizedText)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, ClipboardString.TextHash(normalizedText));
        return b;
    }

    public static bool HashMatches(ReadOnlySpan<byte> block, string text) =>
        block.Length >= 8 && BinaryPrimitives.ReadUInt64LittleEndian(block) == ClipboardString.TextHash(text);

    // Prepends the 14-byte BMP file header with the pixel offset; null when the block cannot hold a header.
    public static byte[]? DibToBmp(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40) return null;
        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        if (headerSize < 40 || headerSize > dib.Length) return null;
        ushort bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]);
        uint colorsUsed = BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]);
        uint colorTable = bitCount <= 8 ? (colorsUsed == 0 ? 1u << bitCount : colorsUsed) * 4
            : headerSize == 40 && compression == 3 ? 12u   // BI_BITFIELDS: three DWORD masks after a v3 header
            : headerSize == 40 && compression == 6 ? 16u   // BI_ALPHABITFIELDS: four masks
            : 0u;
        uint fileSize = 14 + (uint)dib.Length;
        var bmp = new byte[fileSize];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2), fileSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10), 14 + headerSize + colorTable);
        dib.CopyTo(bmp.AsSpan(14));
        return bmp;
    }

    // 8-bit RGBA PNG, no interlace, filter 0 on every row.
    public static byte[] EncodePng(RgbaImage image)
    {
        if (image.Width <= 0 || image.Height <= 0 || image.Pixels.Length < image.Width * image.Height * 4)
            throw new ArgumentException("EncodePng needs a non-empty image with Width*Height*4 bytes of pixels.", nameof(image));
        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), image.Height);
        ihdr[8] = 8; ihdr[9] = 6; // 8 bits per channel, colour type 6 = RGBA
        Chunk(png, "IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
            {
                int stride = image.Width * 4;
                for (int y = 0; y < image.Height; y++) { z.WriteByte(0); z.Write(image.Pixels, y * stride, stride); }
            }
            Chunk(png, "IDAT", raw.ToArray());
        }
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(head, data.Length);
        for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        s.Write(head);
        s.Write(data);
        uint crc = Crc32(data, Crc32(head[4..], 0xFFFFFFFFu)) ^ 0xFFFFFFFFu;
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
        s.Write(tail);
    }

    static uint[]? s_crcTable;

    // Running CRC-32 (ISO-HDLC, as PNG uses); start with 0xFFFFFFFF and xor the end.
    internal static uint Crc32(ReadOnlySpan<byte> data, uint crc)
    {
        var table = s_crcTable ??= MakeCrcTable();
        foreach (var b in data) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    // What the process-private clipboard keeps: what a real read returns apart from PNG conversion. Strings become one normalized
    // string (metadata kept) at the first string's position; the first image is kept; paths are dropped. Null when nothing is written.
    public static ClipboardItem? PrivateRoundTrip(ClipboardItem item)
    {
        var entries = new List<ClipboardEntry>(2);
        bool text = false, image = false;
        foreach (var e in item.Entries)
        {
            if (e is ClipboardString && !text)
            {
                var s = item.CombinedString()!;
                entries.Add(new ClipboardString(NormalizedText(s.Text), s.Metadata));
                text = true;
            }
            else if (e is ClipboardImage i && !image) { entries.Add(i); image = true; }
        }
        return entries.Count == 0 ? null : new ClipboardItem(entries);
    }
}
