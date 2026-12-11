using System.Runtime.Versioning;
using Gpx.Platform.Linux.Text;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// Differential: LinuxTextSystem.ShapeHarfBuzz takes each cluster's x extent from one pass over runs of equal HarfBuzz cluster
// values instead of the general per-cluster map (ClusterExtents). The reference is what the extents must add up to: every glyph
// belongs to exactly one cluster and a cluster's glyphs are adjacent, so in visual order the clusters tile the line, from 0 to its
// width, each starting where the one on its left ends. Random lines mix clusters of several glyphs with advances (a letter with
// an emoji modifier the font lacks, Devanagari reordering, ZWJ sequences) with marks, ligatures, bidi text and emoji.
static class DifferentialClusterTests
{
    static readonly string[] Pieces =
    [
        "a", "b", "W", "f", "i", "AV", "ffi", " ", "1", "2", "é", "é", "x́̀", "a\U0001F3FD", "x\U0001F3FB",
        "\U0001F44D", "\U0001F3FD", "\U0001F44D\U0001F3FD", "‍", "\U0001F468‍\U0001F469‍\U0001F467", "\U0001F1F3", "\U0001F1F1",
        "❤️", "ש", "ל", "م", "ر", "क", "ि", "्", "ष", "कि", "日", "한",
    ];

    sealed record Case(List<int> Text, bool Mono, float Size)
    {
        public string Line => string.Concat(Text.Select(i => Pieces[i]));
        public override string ToString() =>
            $"'{Line}' [{string.Join(" ", Line.Select(c => ((int)c).ToString("x4")))}] {(Mono ? "monospace" : "DejaVu Sans")} {Size}px";
    }

    public static void Register(TestRegistry tests)
    {
        if (!OperatingSystem.IsLinux()) { tests.Skip("differential/harfbuzz clusters*", "Linux only"); return; }
        tests.Group("differential", Linux);
    }

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry tests) =>
        tests.Test("harfbuzz clusters: random lines of multi-glyph clusters, marks, bidi and emoji tile the line in visual order", () =>
        {
            var old = Environment.GetEnvironmentVariable("GPX_SHAPING");
            Environment.SetEnvironmentVariable("GPX_SHAPING", null);
            using var ts = new LinuxTextSystem();
            try
            {
                var sans = ts.ResolveFont(new Font("DejaVu Sans"));
                var mono = ts.ResolveFont(new Font("monospace"));
                Prop.ForAll(g => new Case(g.List(1, 12, g => g.Int(0, Pieces.Length - 1)), g.Bool(), g.Pick(12f, 13.3f, 16f)), c =>
                {
                    string text = c.Line;
                    var layout = ts.LayoutLine(text, c.Size, [new FontRun(text.Length, c.Mono ? mono : sans)]);
                    var line = LinuxTextSystem.GetBidiLine(layout) ?? throw new AssertionException("no BidiLine recorded");
                    var byStart = line.Clusters.ToDictionary(k => k.Start);
                    var visual = line.VisualClusterStarts().Select(s => byStart[s]).ToList();
                    float eps = 1e-3f * MathF.Max(1, line.Width);
                    string Show() => string.Join(" ", visual.Select(k => $"{k.Start}-{k.End}{(k.Rtl ? "r" : "l")}[{k.X0},{k.X1}]"));
                    Assert.True(visual.Count > 0, "no clusters");
                    Assert.True(MathF.Abs(visual[0].X0) <= eps, $"the leftmost cluster starts at {visual[0].X0}, not 0: {Show()}");
                    Assert.True(MathF.Abs(visual[^1].X1 - line.Width) <= eps, $"the rightmost cluster ends at {visual[^1].X1}, not the width {line.Width}: {Show()}");
                    for (int i = 0; i < visual.Count; i++)
                    {
                        Assert.True(visual[i].X1 >= visual[i].X0 - eps, $"cluster {visual[i].Start} ends before it starts: {Show()}");
                        if (i > 0) Assert.True(MathF.Abs(visual[i].X0 - visual[i - 1].X1) <= eps, $"cluster {visual[i].Start} starts at {visual[i].X0}, its left neighbor ends at {visual[i - 1].X1}: {Show()}");
                    }
                }, cases: 400);
            }
            finally { Environment.SetEnvironmentVariable("GPX_SHAPING", old); }
        });
}
