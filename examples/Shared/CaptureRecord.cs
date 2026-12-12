namespace Gpx.Examples;

public sealed record PixelProbe(string Name, int X, int Y, uint ExpectRgb, int Tolerance)
{
    public Rgba Actual { get; set; }
    public bool Ok { get; set; }
}

public sealed record CaptureRecord(string Name, string File, int Width, int Height, int DistinctColors, IReadOnlyList<PixelProbe> Probes)
{
    public bool Passed => DistinctColors > 1 && Probes.All(p => p.Ok);
    public string Detail => $"{Width}x{Height}, {DistinctColors} distinct colours (sampled); probes: " +
        string.Join(", ", Probes.Select(p => $"{p.Name}@{p.X},{p.Y} want {Hex(p.ExpectRgb)} got {Hex(p.Actual)} {(p.Ok ? "ok" : "FAIL")}"));

    public static CaptureRecord Write(string outDir, string name, RgbaImage img, PixelProbe[] probes)
    {
        var file = $"{name}.png";
        PngWriter.Write(Path.Combine(outDir, file), img);
        foreach (var p in probes)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= img.Width || p.Y >= img.Height) { p.Ok = false; continue; }
            p.Actual = img.GetPixel(p.X, p.Y);
            p.Ok = Near(p.Actual, p.ExpectRgb, p.Tolerance);
        }
        return new CaptureRecord(name, file, img.Width, img.Height, CountColors(img), probes);
    }

    public static bool Near(Rgba c, uint rgb, int tol)
    {
        int r = (int)MathF.Round(c.R * 255), g = (int)MathF.Round(c.G * 255), b = (int)MathF.Round(c.B * 255);
        return Math.Abs(r - (int)((rgb >> 16) & 0xFF)) <= tol && Math.Abs(g - (int)((rgb >> 8) & 0xFF)) <= tol && Math.Abs(b - (int)(rgb & 0xFF)) <= tol;
    }
    public static string Hex(uint rgb) => $"#{rgb:x6}";
    public static string Hex(Rgba c) => $"#{(int)MathF.Round(c.R * 255):x2}{(int)MathF.Round(c.G * 255):x2}{(int)MathF.Round(c.B * 255):x2}";

    static int CountColors(RgbaImage img)
    {
        var set = new HashSet<uint>();
        int step = Math.Max(1, img.Width * img.Height / 20000);
        for (int i = 0; i < img.Width * img.Height && set.Count < 4096; i += step)
        {
            int o = i * 4;
            set.Add((uint)(img.Pixels[o] << 16 | img.Pixels[o + 1] << 8 | img.Pixels[o + 2]));
        }
        return set.Count;
    }
}
