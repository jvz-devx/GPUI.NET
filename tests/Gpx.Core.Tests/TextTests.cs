using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class TextTests
{
    static TextSystem Ts() => new(new HeadlessTextSystem());
    static TextRun Run(int len) => new(len, new Font(Font.SystemUi), Rgba.Black);
    static string[] Lines(WrappedLine l) => Enumerable.Range(0, l.LineCount).Select(i => { var s = l.Segment(i); return l.Text[s.Start..s.End]; }).ToArray();

    public static void Register(TestRegistry t) => t.Group("text", t =>
    {
        t.Test("shape line metrics and index/x mapping", () =>
        {
            var ts = Ts();
            var line = ts.ShapeLine("hello", 16, [Run(5)]);
            Assert.Near(40, line.Width);
            Assert.Near(16, line.XForIndex(2));
            Assert.Near(40, line.XForIndex(5));
            Assert.Equal(1, line.IndexForX(9));
            Assert.Null(line.IndexForX(41));
            Assert.Equal(1, line.ClosestIndexForX(11));
            Assert.Equal(5, line.ClosestIndexForX(100));
            Assert.Near(12.8f, line.Ascent);
        });
        t.Test("bidi: caret x and hit test are direction-aware for right-to-left runs (L2-bidi-caret-for-B)", () =>
        {
            // "ab" + Hebrew alef bet gimel + "cd", shaped in visual order like a bidi-aware platform (Linux) returns it: a b | gimel bet alef | c d.
            var text = "ab\u05D0\u05D1\u05D2cd";
            ShapedGlyph G(int index, float x) => new(new GlyphId((uint)text[index]), new Point(x, 0), index, false);
            var f = new FontId(0);
            var layout = new LineLayout(10, 70, 8, 2, [
                new ShapedRun(f, [G(0, 0), G(1, 10)]),
                new ShapedRun(f, [G(4, 20), G(3, 30), G(2, 40)]),
                new ShapedRun(f, [G(5, 50), G(6, 60)])], text.Length);
            var line = new ShapedLine(text, layout, [new DecorationRun(text.Length, Rgba.Black, null, null, null)]);
            Assert.Near(0, line.XForIndex(0)); Assert.Near(10, line.XForIndex(1));
            Assert.Near(50, line.XForIndex(2), msg: "before alef = its right edge");
            Assert.Near(40, line.XForIndex(3), msg: "before bet");
            Assert.Near(30, line.XForIndex(4), msg: "before gimel");
            Assert.Near(50, line.XForIndex(5), msg: "back in LTR: left edge of c");
            Assert.Near(70, line.XForIndex(7), msg: "end of line");
            Assert.Equal(4, line.IndexForX(25)); Assert.Equal(3, line.IndexForX(35)); Assert.Equal(2, line.IndexForX(45)); Assert.Equal(5, line.IndexForX(55));
            Assert.Equal(4, line.ClosestIndexForX(31), "between gimel and bet");
            Assert.Equal(3, line.ClosestIndexForX(41), "between bet and alef");
            Assert.Equal(6, line.ClosestIndexForX(59));
            for (int i = 0; i <= text.Length; i++)
                Assert.Equal(i is 2 or 5 ? line.ClosestIndexForX(50) : i, line.ClosestIndexForX(line.XForIndex(i)), $"round trip {i}");
            // A single RTL character in its own run is still RTL (direction from the character).
            var one = new ShapedLine("\u05D0", new LineLayout(10, 10, 8, 2, [new ShapedRun(f, [new ShapedGlyph(new GlyphId(0x5D0), new Point(0, 0), 0, false)])], 1), []);
            Assert.Near(10, one.XForIndex(0)); Assert.Near(0, one.XForIndex(1));
        });
        t.Test("emoji are one cluster and two advances; surrogates", () =>
        {
            var ts = Ts();
            var s = "a😀b";
            var line = ts.ShapeLine(s, 10, [Run(s.Length)]);
            Assert.Equal(3, line.Glyphs.Length);
            Assert.True(line.Glyphs[1].IsEmoji);
            Assert.Near(5 + 10 + 5, line.Width);
            Assert.Near(15, line.XForIndex(3), msg: "index after the surrogate pair");
            Assert.Equal(1, line.IndexForX(7));
        });
        t.Test("combining marks and ZWJ sequences are single clusters", () =>
        {
            var ts = Ts();
            var s = "e\u0301x👩‍👩‍👧";
            var line = ts.ShapeLine(s, 10, [Run(s.Length)]);
            Assert.Equal(3, line.Glyphs.Length);
            Assert.SequenceEqual([0, 2, 3], line.Glyphs.Select(g => g.Index));
        });
        t.Test("wrap at whitespace, trailing space hangs", () =>
        {
            var ts = Ts();
            var w = ts.ShapeText("aaaa bbbb cccc", 16, [Run(14)], 80);
            Assert.Equal(1, w.Count);
            Assert.SequenceEqual(["aaaa bbbb ", "cccc"], Lines(w[0]));
            Assert.Near(72, w[0].Width);
        });
        t.Test("wrap after hyphen", () =>
        {
            var ts = Ts();
            var w = ts.ShapeText("well-known", 10, [Run(10)], 30);
            Assert.SequenceEqual(["well-", "known"], Lines(w[0]));
        });
        t.Test("long word breaks at grapheme boundaries only", () =>
        {
            var ts = Ts();
            var s = "ab😀cd"; // a b [emoji=2] c d at 10px: 5,5,10,5,5
            var w = ts.ShapeText(s, 10, [Run(s.Length)], 12);
            var lines = Lines(w[0]);
            Assert.SequenceEqual(["ab", "😀", "cd"], lines);
        });
        t.Test("CJK breaks between any characters", () =>
        {
            var ts = Ts();
            var s = "日本語のテキスト";
            var w = ts.ShapeText(s, 10, [Run(s.Length)], 20);
            Assert.SequenceEqual(["日本語の", "テキスト"], Lines(w[0]));
        });
        t.Test("newlines split paragraphs; runs sliced", () =>
        {
            var ts = Ts();
            var runs = new[] { new TextRun(3, new Font(Font.SystemUi), Rgba.Black), new TextRun(4, new Font(Font.SystemUi), Rgba.White) };
            var w = ts.ShapeText("ab\ncde", 10, runs, null);
            Assert.Equal(2, w.Count);
            Assert.Equal("ab", w[0].Text); Assert.Equal("cde", w[1].Text);
            Assert.Equal(Rgba.White, w[1].Unwrapped.Decorations[0].Color);
        });
        t.Test("line clamp limits visual lines", () =>
        {
            var ts = Ts();
            var w = ts.ShapeText("aa bb cc dd", 10, [Run(11)], 15, maxLines: 2);
            Assert.Equal(2, w.Sum(l => l.LineCount));
            // Stopping the line breaker early must preserve the same breaks as truncating a full wrap,
            // including when the preceding paragraph consumed part of the budget.
            Prop.ForAll(g => (Value: string.Concat(g.List(1, 60, x => x.Pick("word ", "字", "e\u0301", "\n", "🙂"))),
                Width: g.Int(1, 120), Limit: g.Int(1, 12)), x =>
            {
                TextRun[] runs = [Run(x.Value.Length)];
                var full = ts.ShapeText(x.Value, 10, runs, x.Width);
                var limited = ts.ShapeText(x.Value, 10, runs, x.Width, x.Limit);
                int left = x.Limit, index = 0;
                foreach (var paragraph in full)
                {
                    if (left <= 0) break;
                    var actual = limited[index++];
                    Assert.Equal(paragraph.Text, actual.Text);
                    Assert.SequenceEqual(paragraph.WrapBoundaries.Take(left - 1), actual.WrapBoundaries);
                    left -= paragraph.LineCount;
                }
                Assert.Equal(index, limited.Count);
            });
        });
        t.Test("truncate with ellipsis at grapheme boundary", () =>
        {
            var ts = Ts();
            var (text, runs) = ts.TruncateLine("abcdefghij", 10, [Run(10)], 30, "…");
            Assert.Equal("abcde…", text);
            Assert.Equal(6, runs.Sum(r => r.Length));
            var (same, _) = ts.TruncateLine("abc", 10, [Run(3)], 30, "…");
            Assert.Equal("abc", same);
        });
        t.Test("wrapped position/index mapping", () =>
        {
            var ts = Ts();
            var w = ts.ShapeText("aaaa bbbb", 10, [Run(9)], 25)[0];
            Assert.Equal(2, w.LineCount);
            Assert.Equal(new Point(5, 20), w.PositionForIndex(6, 20));
            Assert.Equal(6, w.IndexForPosition(new Point(6, 25), 20));
            Assert.Equal(9, w.ClosestIndexForPosition(new Point(100, 25), 20));
        });
        t.Test("line layout cache reused across frames, evicted after two idle frames", () =>
        {
            var ts = Ts();
            ts.ShapeLine("cached", 10, [Run(6)]);
            ts.FinishFrame();
            long misses = ts.CacheMisses;
            ts.ShapeLine("cached", 10, [Run(6)]);
            Assert.Equal(misses, ts.CacheMisses, "hit from previous frame");
            ts.FinishFrame(); ts.FinishFrame(); ts.FinishFrame();
            ts.ShapeLine("cached", 10, [Run(6)]);
            Assert.Equal(misses + 1, ts.CacheMisses, "evicted after unused frames");
        });
    });
}
