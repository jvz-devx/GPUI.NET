using System.Text.Json;
using Gpx;

namespace GpxConsumer;

/// <summary>Collects checks and facts, prints one line per check and writes JSON evidence (AOT-safe Utf8JsonWriter).</summary>
public sealed class SelfTestResult
{
    readonly List<(string Name, bool Ok, string Detail)> _checks = [];
    readonly List<(string Key, string Value)> _facts = [];
    readonly string? _out;

    public SelfTestResult(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--out") _out = args[i + 1];
    }

    public void Fact(string key, string value) => _facts.Add((key, value));
    public void Fact(string key, bool value) => _facts.Add((key, value ? "true" : "false"));

    public bool Check(string name, bool ok, string detail)
    {
        _checks.Add((name, ok, detail));
        Console.WriteLine($"[consumer] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
        return ok;
    }

    public bool AllOk => _checks.Count > 0 && _checks.TrueForAll(c => c.Ok);

    /// <summary>Probe pixel (device px) against an expected colour, tolerance in 0..255 units per channel.</summary>
    public bool Probe(string name, RgbaImage img, int x, int y, Rgba want, int tol = 8)
    {
        if (x < 0 || y < 0 || x >= img.Width || y >= img.Height) return Check(name, false, $"({x},{y}) outside {img.Width}x{img.Height}");
        var got = img.GetPixel(x, y);
        int d(float a, float b) => Math.Abs((int)MathF.Round(a * 255) - (int)MathF.Round(b * 255));
        bool ok = d(got.R, want.R) <= tol && d(got.G, want.G) <= tol && d(got.B, want.B) <= tol;
        return Check(name, ok, $"@{x},{y} want {Hex(want)} got {Hex(got)} (tol {tol})");
    }

    public static int DistinctColors(RgbaImage img)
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

    static string Hex(Rgba c) => $"#{(int)MathF.Round(c.R * 255):x2}{(int)MathF.Round(c.G * 255):x2}{(int)MathF.Round(c.B * 255):x2}";

    /// <summary>Prints the summary, writes the JSON (when --out was given) and returns the process exit code.</summary>
    public int Finish()
    {
        int passed = _checks.Count(c => c.Ok);
        Console.WriteLine($"[consumer] {(AllOk ? "OK" : "FAILED")}: {passed}/{_checks.Count} checks passed");
        if (_out is not null)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteBoolean("ok", AllOk);
                w.WriteNumber("passed", passed);
                w.WriteNumber("total", _checks.Count);
                foreach (var (k, v) in _facts) w.WriteString(k, v);
                w.WriteStartArray("checks");
                foreach (var (n, ok, d) in _checks) { w.WriteStartObject(); w.WriteString("name", n); w.WriteBoolean("ok", ok); w.WriteString("detail", d); w.WriteEndObject(); }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            File.WriteAllBytes(_out, ms.ToArray());
        }
        return AllOk ? 0 : 1;
    }
}
