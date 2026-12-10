using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

internal static unsafe partial class ImageFiles
{
    public static bool WritePng(string path, RgbaImage image)
    {
        fixed (char* p = path)
        fixed (byte* px = image.Pixels)
            return N.gpx_write_png(p, path.Length, px, image.Width, image.Height) != 0;
    }
}
