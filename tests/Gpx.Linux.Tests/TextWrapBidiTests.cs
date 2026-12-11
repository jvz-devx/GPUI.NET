using System.Runtime.Versioning;
using Gpx.Platform.Linux.Text;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>
/// Right-to-left and mixed paragraphs wrapped through the real Linux text system (HarfBuzz and the simple engine, with the
/// platform's bidi). The wrapper used to measure lines by caret x, which decreases in right-to-left text: Hebrew and Arabic broke
/// after their first letter and the rest overflowed (R14 review, axis 2 finding 1).
/// </summary>
static class TextWrapBidiTests
{
    public static void Register(TestRegistry t)
    {
        if (!OperatingSystem.IsLinux()) { t.Skip("text/wrap/*", "Linux only"); return; }
        t.Group("text", Linux);
    }

    static readonly string[] Paragraphs =
    [
        "שלום עולם זה טקסט ארוך בעברית",
        "مرحبا بالعالم هذا نص طويل جدا",
        "שלום world עולם hello טקסט again",
    ];

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        foreach (var engine in new[] { "harfbuzz", "simple" })
            t.Test($"wrap/{engine}: right-to-left and mixed paragraphs wrap at spaces within the width, and each line's carets stay on it", () =>
            {
                string? saved = Environment.GetEnvironmentVariable("GPX_SHAPING");
                Environment.SetEnvironmentVariable("GPX_SHAPING", engine == "simple" ? "simple" : null);
                try
                {
                    using var platform = new LinuxTextSystem();
                    if (engine == "harfbuzz" && !platform.ShapingEngine.StartsWith("harfbuzz", StringComparison.Ordinal))
                        throw new TestSkippedException("HarfBuzz not loaded: " + platform.HarfBuzzUnavailableReason);
                    Check(new TextSystem(platform), engine);
                }
                finally { Environment.SetEnvironmentVariable("GPX_SHAPING", saved); }
            });
    }

    [SupportedOSPlatform("linux")]
    static void Check(TextSystem ts, string engine)
    {
        var font = new Font("DejaVu Sans");
        foreach (var text in Paragraphs)
        {
            TextRun[] Runs(string s) => [new TextRun(s.Length, font, Rgba.Black)];
            var words = text.Split(' ');
            float widest = words.Max(w => ts.ShapeLine(w, 16, Runs(w)).Width);
            var full = ts.ShapeLine(text, 16, Runs(text));
            string at = $"{engine} \"{text}\"";
            Assert.Near(widest, full.MinContentWidth(), 1, $"{at}: min-content width is the widest word");
            foreach (float wrap in new[] { full.Width * 0.55f, full.Width * 0.3f })
            {
                var wrapped = ts.ShapeText(text, 16, Runs(text), wrap).Single();
                var lines = Enumerable.Range(0, wrapped.LineCount).Select(wrapped.Segment).ToArray();
                string shown = $"{at} at {wrap:0.#} px: [{string.Join(" | ", lines.Select(l => text[l.Start..l.End]))}]";
                Assert.True(lines.Length >= 2, shown);
                Assert.Equal(text, string.Concat(lines.Select(l => text[l.Start..l.End])), shown);
                for (int i = 0; i < lines.Length; i++)
                {
                    var (s, e, _, _) = lines[i];
                    if (i > 0) Assert.True(text[s - 1] == ' ', $"{shown}: line {i} starts inside a word");
                    float width = wrapped.SegmentWidth(i);
                    Assert.True(width <= wrap + 0.5f, $"{shown}: line {i} is {width:0.#} px wide");
                    Assert.Near(ts.ShapeLine(text[s..e].TrimEnd(), 16, Runs(text[s..e].TrimEnd())).Width, width, 1, $"{shown}: line {i} width");
                    // Carets of the line's letters lie on it (its trailing space hangs); a right-to-left line starts at its right edge.
                    for (int index = s; index < s + text[s..e].TrimEnd().Length; index++)
                    {
                        var caret = wrapped.PositionForIndex(index, 20)!.Value;
                        Assert.True(caret.X >= -0.5f && caret.X <= width + 0.5f && caret.Y == i * 20, $"{shown}: caret {index} at {caret}");
                    }
                    if (char.GetUnicodeCategory(text[s]) == System.Globalization.UnicodeCategory.OtherLetter && text[s] >= '֐')
                        Assert.Near(width, wrapped.PositionForIndex(s, 20)!.Value.X, 0.5f, $"{shown}: line {i} starts at its right edge");
                }
            }
        }
    }
}
