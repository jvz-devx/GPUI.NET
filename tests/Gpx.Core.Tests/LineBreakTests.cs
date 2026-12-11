using System.Globalization;
using System.Text;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// R14 finding 10: line breaking by UAX #14 (LineBreaker) instead of the space / hyphen / CJK-range heuristic.
static class LineBreakTests
{
    static ShapedLine Shape(string text) =>
        new TextSystem(new HeadlessTextSystem()).ShapeLine(text, 16, [new TextRun(text.Length, new Font(Font.SystemUi), Rgba.Black)]);

    public static void Register(TestRegistry tests) => tests.Group("line break", group =>
    {
        group.Test($"UAX #14: every line of LineBreakTest-{LineBreaker.UnicodeVersion}.txt", () =>
        {
            // Each line lists code points with ÷ (break opportunity) or × (none) between them, and at both ends.
            var lines = File.ReadAllLines(TestFiles.Find("tests/Gpx.Core.Tests/Unicode/LineBreakTest.txt"));
            Assert.True(lines[0].Contains(LineBreaker.UnicodeVersion, StringComparison.Ordinal), "test data and table versions differ: " + lines[0]);
            int cases = 0;
            var failures = new List<string>();
            var text = new StringBuilder();
            var expected = new List<(int Index, bool Break)>();
            foreach (var line in lines)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                text.Clear();
                expected.Clear();
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (int f = 1; f + 1 < fields.Length; f += 2)
                {
                    text.Append(char.ConvertFromUtf32(int.Parse(fields[f], NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                    if (f + 2 < fields.Length - 1) expected.Add((text.Length, fields[f + 1] == "÷"));
                }
                var s = text.ToString();
                var breaks = new byte[s.Length];
                LineBreaker.Opportunities(s, breaks);
                cases++;
                foreach (var (index, brk) in expected)
                    if ((breaks[index] != LineBreaker.None) != brk)
                    {
                        failures.Add($"{line}: at UTF-16 index {index} expected {(brk ? "÷" : "×")}");
                        break;
                    }
            }
            Assert.True(cases > 19000, $"only {cases} test lines read");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} lines differ, first: {string.Join("\n", failures.Take(10))}");
        });

        group.Test("mandatory breaks follow BK, CR, LF and NL; CR LF is one break", () =>
        {
            var breaks = new byte[6];
            LineBreaker.Opportunities("a\r\nb\u2028c", breaks);
            Assert.SequenceEqual(new byte[] { 0, 0, 0, LineBreaker.Mandatory, 0, LineBreaker.Mandatory }, breaks);
        });

        // Old heuristic vs UAX #14, at the wrapper level (headless shaper: 8 px per character at 16 px).
        group.Test("regress/line breaking: no break at a no-break space, before a digit after a hyphen, or before closing punctuation", () =>
        {
            float Min(string text) => LineWrapper.MinContentWidth(text, Shape(text));
            // U+00A0 joins "aa bb" into one 5-character word (the old wrapper broke after any white space).
            Assert.Equal(40f, Min("aa\u00A0bb cc"), "no-break space");
            // LB25: a hyphen before a number is a minus sign or a range ("pre-1990" stays whole).
            Assert.Equal(64f, Min("pre-1990"), "hyphen before digits");
            // LB13 and LB16: the ideographic full stop stays with the character before it (it was a break opportunity of its own).
            Assert.Equal(16f, Min("\u4E2D\u6587\u3002\u4E2D\u6587"), "CJK full stop");
            // LB30a: a flag is a pair of regional indicators, and two flags may break between them.
            string flags = "\U0001F1F3\U0001F1F1\U0001F1E7\U0001F1EA";
            Assert.Equal(Shape(flags).Width / 2, Min(flags), "flags");
        });

        group.Test("regress/line breaking: a line never starts with closing CJK punctuation; a no-break space does not hang", () =>
        {
            string cjk = "\u4E2D\u6587\u3002\u4E2D\u6587";
            // Two characters per line: the full stop moves down with the character before it.
            Assert.SequenceEqual(new[] { 1, 3 }, LineWrapper.WrapBoundaries(cjk, Shape(cjk), 16));
            // A run of no-break spaces is content, not hanging space: "ab" and two of them fill the line, the word is too long so
            // it breaks at a cluster, and "cd" starts the third line (the old wrapper hung them: one break, at 7).
            string nbsp = "ab\u00A0\u00A0\u00A0\u00A0 cd";
            Assert.SequenceEqual(new[] { 4, 7 }, LineWrapper.WrapBoundaries(nbsp, Shape(nbsp), 32));
            string plain = "ab     cd";
            Assert.SequenceEqual(new[] { 7 }, LineWrapper.WrapBoundaries(plain, Shape(plain), 32));
        });
    });
}
