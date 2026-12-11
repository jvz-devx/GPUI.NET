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

    // Prepends the 14-byte BMP file header with the pixel offset; null when the block cannot hold a header or the colour table it
    // declares puts the pixels past what the header's 32-bit offset field can hold. The pixels follow the header, the masks and the
    // colour table (BITMAPINFOHEADER, biClrUsed: at 16 bpp and up biClrUsed is the size of an optional table that "starts
    // immediately following the three DWORD masks"; a packed DIB's biClrUsed "must be either zero or the actual size of the color
    // table").
    public static byte[]? DibToBmp(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40) return null;
        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        if (headerSize < 40 || headerSize > dib.Length) return null;
        ushort bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]);
        uint colorsUsed = BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]);
        ulong colorTable = bitCount <= 8 ? (colorsUsed == 0 ? 1u << bitCount : colorsUsed) * 4UL
            : (headerSize == 40 && compression == 3 ? 12UL   // BI_BITFIELDS: three DWORD masks after a v3 header
                : headerSize == 40 && compression == 6 ? 16UL   // BI_ALPHABITFIELDS: four masks
                : 0UL) + colorsUsed * 4UL;                   // then the optional biClrUsed-entry table
        ulong pixelOffset = 14 + headerSize + colorTable; // a biClrUsed of 2^30 or more wrapped a uint here
        if (pixelOffset > uint.MaxValue) return null;
        uint fileSize = 14 + (uint)dib.Length;
        var bmp = new byte[fileSize];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2), fileSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10), (uint)pixelOffset);
        dib.CopyTo(bmp.AsSpan(14));
        return bmp;
    }

    // 8-bit RGBA PNG, no interlace, filter 0 on every row, compressed for size since it is written once per copy.
    public static byte[] EncodePng(RgbaImage image)
    {
        if (image.Width <= 0 || image.Height <= 0 || image.Pixels.Length < image.Width * image.Height * 4)
            throw new ArgumentException("EncodePng needs a non-empty image with Width*Height*4 bytes of pixels.", nameof(image));
        return Png.Encode(image, CompressionLevel.Optimal);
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
