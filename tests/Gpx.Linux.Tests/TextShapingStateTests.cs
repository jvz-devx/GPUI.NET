using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Text;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>
/// LinuxTextSystem.LayoutLine reuses scratch buffers and caches across calls (under its lock). A line must shape to the same glyphs,
/// float bits and caret map whatever was shaped before it, after a call that threw halfway, and while other threads shape other lines.
/// Its grapheme walk skips StringInfo between ASCII characters; the simple engine's clusters (one per grapheme) must still match
/// StringInfo's graphemes.
/// </summary>
static class TextShapingStateTests
{
    public static void Register(TestRegistry t)
    {
        if (!OperatingSystem.IsLinux()) { t.Skip("text shaping/*", "Linux only"); return; }
        t.Group("text shaping", Linux);
    }

    static readonly string[] Lines =
    [
        "Hello, world! AV To Wa fi ffl", "tab\tseparated\tline", "cr\r\nlf", "café ab̀́c", "#️⃣ a‍b ​​",
        "x😀y \uD800 a\uDC00b", "👍🏽 🇳🇱 👨‍👩‍👧 ❤️ ⭐", "日本語のテキスト 한국어", "abc שלום 123 def (x [y])", "مرحبا بالعالم 2026", "",
    ];

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        foreach (var (engine, simple) in new[] { ("harfbuzz", false), ("simple engine", true) })
        {
            t.Test($"a line shapes the same after other lines, failed calls and on other threads ({engine})", () =>
            {
                var old = Environment.GetEnvironmentVariable("GPX_SHAPING");
                Environment.SetEnvironmentVariable("GPX_SHAPING", simple ? "simple" : null);
                using var ts = new LinuxTextSystem();
                try
                {
                    var sans = ts.ResolveFont(new Font("DejaVu Sans"));
                    var mono = ts.ResolveFont(new Font("monospace"));
                    var cases = Cases(sans, mono);
                    var expected = cases.Select(c => Snapshot(ts, c.Text, c.Size, c.Runs)).ToArray();

                    // Again in reverse, each after a different line and after a call that fails in its second run.
                    var bad = new FontId(1_000_000);
                    for (int i = cases.Count - 1; i >= 0; i--)
                    {
                        var (text, size, runs) = cases[i];
                        if (text.Length >= 2)
                            Assert.Throws<ArgumentException>(() => ts.LayoutLine(text, size, [new FontRun(text.Length / 2, mono), new FontRun(text.Length, bad)]));
                        Assert.Equal(expected[i], Snapshot(ts, text, size, runs), $"{engine}: case {i} '{text}' after other lines");
                    }

                    // Four threads, each shaping every case in its own order.
                    var failures = new List<string>();
                    Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
                    {
                        var order = Enumerable.Range(0, cases.Count).ToArray();
                        new Random(k + 1).Shuffle(order);
                        foreach (int i in order)
                        {
                            var (text, size, runs) = cases[i];
                            if (Snapshot(ts, text, size, runs) != expected[i]) lock (failures) failures.Add($"thread {k}: case {i} '{text}'");
                        }
                    });
                    Assert.Equal(0, failures.Count, $"{engine}: {string.Join("; ", failures.Take(5))}");
                }
                finally { Environment.SetEnvironmentVariable("GPX_SHAPING", old); }
            });
        }

        // The simple engine makes one cluster per grapheme, so its clusters show where LayoutLine found grapheme boundaries,
        // including the ASCII shortcut (CR LF, controls, an ASCII letter followed by a mark or a selector).
        t.Test("simple engine clusters are the graphemes StringInfo finds (CR LF, controls, marks, emoji)", () =>
        {
            var old = Environment.GetEnvironmentVariable("GPX_SHAPING");
            Environment.SetEnvironmentVariable("GPX_SHAPING", "simple");
            using var ts = new LinuxTextSystem();
            try
            {
                var sans = ts.ResolveFont(new Font("DejaVu Sans"));
                foreach (string text in new[]
                {
                    "a\r\nb", "\r\n\r\n", "\r\r\n\n\r", "x\r", "\n\r", "a\u0001\u0002\u007Fb", "tab\tline\n", "é à́b", "#️⃣ 1️",
                    "a‍b​​c", "x😀y\uD800z\uDC00", "👍🏽 🇳🇱🇧🇪 👨‍👩‍👧 ❤️ ⭐", "Hello, world!", "日本語 abc",
                })
                {
                    var l = ts.LayoutLine(text, 16, [new FontRun(text.Length, sans)]);
                    var line = LinuxTextSystem.GetBidiLine(l) ?? throw new AssertionException("no BidiLine recorded");
                    var expected = new List<string>();
                    for (int i = 0; i < text.Length;)
                    {
                        int len = Math.Max(1, System.Globalization.StringInfo.GetNextTextElementLength(text.AsSpan(i)));
                        expected.Add($"{i}-{i + len}");
                        i += len;
                    }
                    Assert.SequenceEqual(expected, line.Clusters.Select(c => $"{c.Start}-{c.End}"), $"'{text}'");
                }
            }
            finally { Environment.SetEnvironmentVariable("GPX_SHAPING", old); }
        });
    }

    static List<(string Text, float Size, FontRun[] Runs)> Cases(FontId sans, FontId mono)
    {
        var long1 = new StringBuilder();
        while (long1.Length < 3_000) long1.Append("The quick brown fox jumps over the lazy dog, AV To Wa fi. ");
        var long2 = new StringBuilder();
        while (long2.Length < 1_500) long2.Append("abc שלום 12 日本 😀 é\t");
        var cases = new List<(string, float, FontRun[])>();
        foreach (string text in Lines.Append(long1.ToString()).Append(long2.ToString()))
            foreach (float size in new[] { 14f, 16f, 13.3f })
            {
                cases.Add((text, size, [new FontRun(text.Length, sans)]));
                if (text.Length >= 2) cases.Add((text, size, [new FontRun(text.Length / 2, sans), new FontRun(text.Length - text.Length / 2, mono)]));
            }
        return cases;
    }

    /// <summary>Everything a layout and its caret map expose, with floats as bits.</summary>
    [SupportedOSPlatform("linux")]
    static string Snapshot(LinuxTextSystem ts, string text, float size, FontRun[] runs)
    {
        var l = ts.LayoutLine(text, size, runs);
        var sb = new StringBuilder();
        void F(float f) => sb.Append(BitConverter.SingleToInt32Bits(f)).Append(' ');
        F(l.FontSize); F(l.Width); F(l.Ascent); F(l.Descent); sb.Append(l.Length).Append('|');
        foreach (var r in l.Runs)
        {
            sb.Append('R').Append(r.FontId.Value).Append(':');
            foreach (var g in r.Glyphs) { sb.Append(g.Id.Value).Append('@'); F(g.Position.X); F(g.Position.Y); sb.Append(g.Index).Append(g.IsEmoji ? 'e' : '.'); }
        }
        var b = LinuxTextSystem.GetBidiLine(l) ?? throw new AssertionException("no BidiLine recorded");
        sb.Append("|B").Append(b.ParagraphLevel).Append(' '); F(b.Width);
        foreach (var v in b.Levels) sb.Append(v);
        foreach (var c in b.Clusters) { sb.Append('C').Append(c.Start).Append('-').Append(c.End).Append(c.Rtl ? 'r' : 'l'); F(c.X0); F(c.X1); }
        sb.Append("|V").AppendJoin(',', b.VisualClusterStarts()).Append("|X");
        for (int i = 0; i <= text.Length; i++) F(b.XForIndex(i));
        sb.Append("|H");
        for (float x = -2; x <= b.Width + 2; x += MathF.Max(0.5f, b.Width / 300)) sb.Append(b.IndexForX(x) ?? -1).Append(',').Append(b.ClosestIndexForX(x)).Append(' ');
        return sb.ToString();
    }
}
