using System.Buffers.Binary;

namespace Gpx.Platform.Linux.Imaging;

// TIFF IFD0 orientation, used by JPEG APP1, PNG eXIf and WebP EXIF. Ignore
// incomplete or unknown metadata without losing an otherwise decodable image.
internal static class ImageOrientation
{
    internal static int Read(ReadOnlySpan<byte> tiff)
    {
        if (tiff.StartsWith("Exif\0\0"u8)) tiff = tiff[6..];
        if (tiff.Length < 8) return 1;
        bool little = tiff.StartsWith("II"u8);
        if (!little && !tiff.StartsWith("MM"u8)) return 1;
        if (U16(tiff[2..], little) != 42) return 1;
        uint offset = little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (offset > tiff.Length - 2) return 1;
        var entries = tiff[(int)offset..];
        int count = U16(entries, little);
        entries = entries[2..];
        for (int i = 0; i < count && entries.Length >= 12; i++, entries = entries[12..])
        {
            if (U16(entries, little) != 0x112 || U16(entries[2..], little) != 3) continue;
            uint n = little ? BinaryPrimitives.ReadUInt32LittleEndian(entries[4..]) : BinaryPrimitives.ReadUInt32BigEndian(entries[4..]);
            int value = U16(entries[8..], little);
            if (n == 1 && value is >= 1 and <= 8) return value;
        }
        return 1;
    }

    static int U16(ReadOnlySpan<byte> bytes, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    internal static RgbaImage Apply(RgbaImage image, int orientation)
    {
        if (orientation is < 2 or > 8) return image;
        int w = image.Width, h = image.Height;
        int width = orientation >= 5 ? h : w;
        var output = new byte[image.Pixels.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                (int col, int row) = orientation switch
                {
                    2 => (w - 1 - x, y), 3 => (w - 1 - x, h - 1 - y), 4 => (x, h - 1 - y),
                    5 => (y, x), 6 => (h - 1 - y, x), 7 => (h - 1 - y, w - 1 - x), _ => (y, w - 1 - x),
                };
                image.Pixels.AsSpan((y * w + x) * 4, 4).CopyTo(output.AsSpan((row * width + col) * 4));
            }
        return new RgbaImage(width, orientation >= 5 ? w : h, output);
    }
}
