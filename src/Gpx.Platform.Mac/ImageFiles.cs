using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>Image file helpers (ImageIO) for diagnostics and tests.</summary>
internal static unsafe partial class ImageFiles
{
    /// <summary>Writes an RGBA image as PNG. Returns false if ImageIO failed.</summary>
    public static bool WritePng(string path, RgbaImage image)
    {
        fixed (char* p = path)
        fixed (byte* px = image.Pixels)
            return N.gpx_write_png(p, path.Length, px, image.Width, image.Height) != 0;
    }
}
