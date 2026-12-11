using Gpx.Testing;

namespace Gpx.Core.Tests;

// Wrapping right-to-left and mixed-direction paragraphs (R14 review, axis 2 finding 1). A bidi-aware platform returns a
// paragraph's glyphs in visual order, so caret x decreases with the index in right-to-left runs; the wrapper measured lines by
// caret x, broke right-to-left text after its first letter and reported a min-content width as wide as the whole paragraph, and
// wrapped lines were drawn from the caret x of their first character, off to the left of the box.
//
// The paragraphs here are words of Latin or Hebrew letters with random advances, separated by spaces. The model resolves bidi
// levels as UAX #9 does for these strong letters and neutral spaces (paragraph direction from the first letter, rule N1 for
// spaces, I1/I2 for the levels) and lays the glyphs out in the paragraph's visual order (rule L2), as LinuxTextSystem does.
static class TextBidiWrapProperties
{
    sealed record Paragraph(string Text, float[] Advances, float Wrap)
    {
        public override string ToString() => $"\"{Text}\" advances [{string.Join(",", Advances)}] wrap {Wrap}";
    }

    static bool IsRtl(char c) => c is >= 'א' and <= 'ת';

    static Paragraph Generate(Gen g)
    {
        // All left-to-right, all right-to-left, or mixed words.
        double rtl = g.Pick(0.0, 1.0, 0.5);
        var text = new System.Text.StringBuilder();
        foreach (var word in g.List(1, 10, g => (Rtl: g.Chance(rtl), Length: g.Int(1, 7))))
        {
            if (text.Length > 0) text.Append(g.Chance(0.15) ? "  " : " ");
            for (int i = 0; i < word.Length; i++) text.Append(word.Rtl ? (char)('א' + g.Int(0, 26)) : (char)('a' + g.Int(0, 25)));
        }
        var advances = Enumerable.Range(0, text.Length).Select(_ => (float)g.Int(2, 12)).ToArray();
        return new(text.ToString(), advances, g.Int(1, (int)advances.Sum()));
    }

    /// <summary>Embedding levels (UAX #9 W/N/I rules for strong letters and spaces).</summary>
    static int[] Levels(string text)
    {
        bool rtlParagraph = IsRtl(text.First(c => c != ' '));
        int para = rtlParagraph ? 1 : 0;
        var levels = new int[text.Length];
        // Strong direction before and after each position (paragraph direction at the edges, rule N1's sos/eos).
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != ' ') { levels[i] = IsRtl(text[i]) ? 1 : rtlParagraph ? 2 : 0; continue; }
            int b = i, a = i;
            while (b >= 0 && text[b] == ' ') b--;
            while (a < text.Length && text[a] == ' ') a++;
            bool before = b < 0 ? rtlParagraph : IsRtl(text[b]), after = a >= text.Length ? rtlParagraph : IsRtl(text[a]);
            levels[i] = before == after ? (before ? 1 : rtlParagraph ? 2 : 0) : para;
        }
        return levels;
    }

    /// <summary>Visual order of the positions [from, to) by rule L2.</summary>
    static int[] Reorder(int[] levels, int from, int to)
    {
        var order = Enumerable.Range(from, to - from).ToArray();
        if (order.Length == 0) return order;
        int max = order.Max(i => levels[i]), min = order.Min(i => levels[i]);
        int lowestOdd = min % 2 == 1 ? min : min + 1;
        for (int k = max; k >= lowestOdd; k--)
            for (int i = 0; i < order.Length;)
            {
                if (levels[order[i]] < k) { i++; continue; }
                int j = i;
                while (j < order.Length && levels[order[j]] >= k) j++;
                Array.Reverse(order, i, j - i);
                i = j;
            }
        return order;
    }

    /// <summary>The paragraph shaped in visual order, one run per level run.</summary>
    static ShapedLine Shape(Paragraph p)
    {
        var levels = Levels(p.Text);
        var visual = Reorder(levels, 0, p.Text.Length);
        var runs = new List<ShapedRun>();
        var glyphs = new List<ShapedGlyph>();
        float x = 0;
        for (int k = 0; k < visual.Length; k++)
        {
            int i = visual[k];
            if (k > 0 && levels[i] != levels[visual[k - 1]]) { runs.Add(new ShapedRun(new FontId(0), glyphs.ToArray())); glyphs.Clear(); }
            glyphs.Add(new ShapedGlyph(new GlyphId(p.Text[i]), new Point(x, 0), i, false));
            x += p.Advances[i];
        }
        runs.Add(new ShapedRun(new FontId(0), glyphs.ToArray()));
        return new ShapedLine(p.Text, new LineLayout(10, x, 8, 2, runs.ToArray(), p.Text.Length),
            [new DecorationRun(p.Text.Length, Rgba.Black, null, null, null)]);
    }

    static float Width(Paragraph p, int from, int to)
    {
        while (to > from && p.Text[to - 1] == ' ') to--;
        float w = 0;
        for (int i = from; i < to; i++) w += p.Advances[i];
        return w;
    }

    static int WordEnd(string text, int i)
    {
        while (i < text.Length && text[i] != ' ') i++;
        return i;
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", tests =>
    {
        // R14-CORRECT (this commit)
        tests.Test("text wrap: lines of right-to-left and mixed paragraphs fit the width unless one letter is wider, take every word that fits, and join back to the text", () =>
            Prop.ForAll(Generate, p =>
            {
                var shaped = Shape(p);
                var wrapped = new WrappedLine(shaped, LineWrapper.WrapBoundaries(p.Text, shaped, p.Wrap));
                var b = wrapped.WrapBoundaries;
                for (int i = 0; i < b.Count; i++) Assert.True(b[i] > (i == 0 ? 0 : b[i - 1]) && b[i] < p.Text.Length, $"boundaries [{string.Join(",", b)}]");
                var lines = Enumerable.Range(0, wrapped.LineCount).Select(wrapped.Segment).ToArray();
                Assert.Equal(p.Text, string.Concat(lines.Select(l => p.Text[l.Start..l.End])), "lines joined");
                for (int i = 0; i < lines.Length; i++)
                {
                    var (s, e, _, _) = lines[i];
                    float width = Width(p, s, e);
                    Assert.True(width <= p.Wrap + 0.01f || p.Text[s..e].TrimEnd().Length == 1, $"line {i} \"{p.Text[s..e]}\" is {width} wide");
                    if (i == lines.Length - 1) continue;
                    // The next word (or, after a break inside a word, its next letter) did not fit.
                    int next = p.Text[e - 1] != ' ' ? e + 1 : WordEnd(p.Text, e);
                    Assert.True(Width(p, s, next) > p.Wrap + 0.01f, $"line {i} \"{p.Text[s..e]}\" broke before \"{p.Text[e..next]}\", which fits");
                }
            }));

        // R14-CORRECT (this commit)
        tests.Test("text wrap: the min-content width of a right-to-left or mixed paragraph is its widest word", () =>
            Prop.ForAll(Generate, p =>
            {
                float widest = 0;
                for (int i = 0; i < p.Text.Length; i = WordEnd(p.Text, i) + 1) widest = MathF.Max(widest, Width(p, i, WordEnd(p.Text, i)));
                Assert.Near(widest, LineWrapper.MinContentWidth(p.Text, Shape(p)));
            }));

        // R14-CORRECT (this commit)
        tests.Test("text wrap: a wrapped line is drawn from x = 0 in its own bidi order, as wide as its words, and hit tests back to its letters", () =>
            Prop.ForAll(Generate, p =>
            {
                var shaped = Shape(p);
                var wrapped = new WrappedLine(shaped, LineWrapper.WrapBoundaries(p.Text, shaped, p.Wrap));
                var levels = Levels(p.Text);
                const float lineHeight = 10;
                for (int line = 0; line < wrapped.LineCount; line++)
                {
                    var (s, e, _, _) = wrapped.Segment(line);
                    int te = e;
                    while (te > s && p.Text[te - 1] == ' ') te--;
                    Assert.Near(Width(p, s, e), wrapped.SegmentWidth(line), msg: $"width of line {line}");
                    // The letters of the line (trailing spaces hang) packed from x = 0 in the line's own visual order.
                    float x = 0;
                    foreach (int i in Reorder(levels, s, te))
                    {
                        bool rtl = levels[i] % 2 == 1;
                        string at = $"line {line} index {i} '{p.Text[i]}'";
                        var caret = wrapped.PositionForIndex(i, lineHeight);
                        Assert.True(caret is not null, at);
                        Assert.Near(rtl ? x + p.Advances[i] : x, caret!.Value.X, msg: "caret x before " + at);
                        Assert.Near(line * lineHeight, caret.Value.Y, msg: "caret line of " + at);
                        Assert.Equal<int?>(i, wrapped.IndexForPosition(new Point(x + p.Advances[i] / 2, line * lineHeight + 1), lineHeight), "hit test of " + at);
                        x += p.Advances[i];
                    }
                }
            }));
    });
}
