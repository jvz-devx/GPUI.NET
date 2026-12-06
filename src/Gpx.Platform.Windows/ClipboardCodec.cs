// Byte-level parts of the Windows clipboard (lane W4, G11; GPUI gpui_windows/src/clipboard.rs at the pinned zed revision, read for
// behaviour only). Pure functions, no Win32 calls, so the portable tests run them on every OS. What mirrors upstream: CF_UNICODETEXT
// carries CRLF line ends and no embedded NUL (NUL -> space), reads normalise CRLF to LF; metadata travels in two registered formats,
// a 64-bit text hash and the UTF-16 metadata, and is dropped when the hash no longer matches the text; PNG, GIF, JPEG and SVG images
// use the registered formats "PNG", "GIF", "JFIF" and "image/svg+xml"; every image except PNG and SVG also gets a PNG copy; CF_DIB is
// read as a BMP file (a 14-byte file header is prepended). Differences: Gpx's format names are "Gpx internal text hash" and "Gpx
// internal metadata" and the hash is Gpx's FNV-1a (ClipboardString.TextHash), so Gpx metadata and GPUI metadata never mix; several
// string entries are written as one combined string (ClipboardItem.CombinedString, the Gpx contract on every platform); the BMP
// header counts BI_BITFIELDS masks only for a 40-byte BITMAPINFOHEADER (in V4/V5 headers they are part of the header).
using System.Buffers.Binary;
using System.IO.Compression;

namespace Gpx.Platform.Windows;

internal static class ClipboardCodec
{
    public const string HashFormatName = "Gpx internal text hash";
    public const string MetadataFormatName = "Gpx internal metadata";

    /// <summary>The registered clipboard format name an image format is written under, or null when Windows has no common one
    /// (those images are only offered as the PNG copy).</summary>
    public static string? NativeFormatName(ImageFormat format) => format switch
    {
        ImageFormat.Png => "PNG",
        ImageFormat.Gif => "GIF",
        ImageFormat.Jpeg => "JFIF",
        ImageFormat.Svg => "image/svg+xml",
        _ => null,
    };

    /// <summary>The image format of a registered clipboard format name, or null.</summary>
    public static ImageFormat? FromFormatName(string name) => name switch
    {
        "PNG" => ImageFormat.Png,
        "GIF" => ImageFormat.Gif,
        "JFIF" => ImageFormat.Jpeg,
        "image/svg+xml" => ImageFormat.Svg,
        _ => null,
    };

    /// <summary>True when a PNG copy is written next to the image (every format except PNG itself and SVG, which WIC cannot raster).</summary>
    public static bool NeedsPngCopy(ImageFormat format) => format is not (ImageFormat.Png or ImageFormat.Svg);

    /// <summary>The text as hashed and as read back: NUL replaced by a space, CRLF by LF.</summary>
    public static string NormalizedText(string text) => text.Replace('\0', ' ').Replace("\r\n", "\n");

    /// <summary>The CF_UNICODETEXT payload: the normalized text with CRLF line ends and a terminating NUL.</summary>
    public static char[] WireText(string text)
    {
        var s = NormalizedText(text).Replace("\n", "\r\n");
        var chars = new char[s.Length + 1];
        s.CopyTo(chars);
        return chars;
    }

    /// <summary>Text read from a CF_UNICODETEXT block: up to the first NUL (or the block end), CRLF normalised to LF.</summary>
    public static string ReadWireText(ReadOnlySpan<char> data)
    {
        int end = data.IndexOf('\0');
        return new string(end >= 0 ? data[..end] : data).Replace("\r\n", "\n");
    }

    /// <summary>The 8-byte hash block stored next to metadata (little-endian FNV-1a of the normalized text).</summary>
    public static byte[] HashBlock(string normalizedText)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, ClipboardString.TextHash(normalizedText));
        return b;
    }

    /// <summary>True when a stored hash block belongs to <paramref name="text"/> (the text as read back).</summary>
    public static bool HashMatches(ReadOnlySpan<byte> block, string text) =>
        block.Length >= 8 && BinaryPrimitives.ReadUInt64LittleEndian(block) == ClipboardString.TextHash(text);

    /// <summary>A BMP file for a CF_DIB block (BITMAPINFOHEADER or later, colour table, pixels): prepends the 14-byte file header with
    /// the pixel offset. Null when the block is too short to hold a header.</summary>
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

    /// <summary>A PNG file (8-bit RGBA, no interlace, filter 0 on every row, zlib-compressed) for straight-alpha RGBA pixels.</summary>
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
                for (int y = 0; y < image.Height; y++)
                {
                    z.WriteByte(0);
                    z.Write(image.Pixels, y * stride, stride);
                }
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
        uint crc = Crc32(head[4..], 0xFFFFFFFFu);
        crc = Crc32(data, crc) ^ 0xFFFFFFFFu;
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
        s.Write(tail);
    }

    static uint[]? s_crcTable;

    /// <summary>Running CRC-32 (ISO-HDLC polynomial, as PNG uses) over <paramref name="data"/>; pass 0xFFFFFFFF to start and xor the end.</summary>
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

    /// <summary>What the process-private clipboard (GPX_PASTEBOARD_NAME) keeps for an item: what a read of the real clipboard returns
    /// apart from PNG conversion. Strings become one normalized string (metadata kept), at the position of the first string entry; the
    /// first image is kept as written; paths are dropped (Windows writes none, as upstream). Null when nothing would be written.</summary>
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
