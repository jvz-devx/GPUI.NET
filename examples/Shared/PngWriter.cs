using System.IO.Compression;

namespace Gpx.Examples;

/// <summary>PNG evidence and colour sampling for the example apps.</summary>
public static class PngWriter
{
    public static void Write(string path, RgbaImage image)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, Png.Encode(image, CompressionLevel.Fastest));
    }

    // Workbench samples every 97th pixel. Self-tests choose a stride for ~20,000 samples.
    internal static int CountColors(ReadOnlySpan<byte> pixels, int stride = 97)
    {
        var colors = new HashSet<uint>();
        for (int pixel = 0; pixel < pixels.Length / 4 && colors.Count < 4096; pixel += stride)
        {
            int i = pixel * 4;
            colors.Add((uint)(pixels[i] << 16 | pixels[i + 1] << 8 | pixels[i + 2]));
        }
        return colors.Count;
    }
}
