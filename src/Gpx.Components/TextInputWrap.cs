// Soft wrap for a multi-line TextInput: the text's LF-separated paragraphs wrapped at a width into visual rows. One model for
// painting, hit testing, caret and selection geometry, Up/Down, Home/End and IME bounds, so they all agree on where a row
// starts and ends. An index at a soft break normally belongs to the next row. Upstream puts it at the previous row's end.
namespace Gpx.Components;

internal sealed class TextWrapLayout
{
    /// <summary>A visual row: paragraph p's wrapped segment s, covering [Start, End) of the whole text (End excludes the line
    /// break that ends a paragraph).</summary>
    internal readonly record struct Row(int Paragraph, int Segment, int Start, int End, bool LastOfParagraph);

    public readonly string Text;
    public readonly float WrapWidth, LineHeight, FontSize;
    public readonly TextRun BaseRun;
    public readonly Utf16Range? Marked;
    public readonly WrappedLine[] Paragraphs;
    public readonly ShapedLine[] Unwrapped;
    public readonly int[] ParagraphStarts;
    public readonly int[] FirstRow;      // row index of each paragraph's first segment
    public readonly Row[] Rows;

    TextWrapLayout(string text, float wrapWidth, float lineHeight, float fontSize, TextRun baseRun, Utf16Range? marked,
        WrappedLine[] paragraphs, int[] starts)
    {
        Text = text; WrapWidth = wrapWidth; LineHeight = lineHeight; FontSize = fontSize; BaseRun = baseRun; Marked = marked;
        Paragraphs = paragraphs; ParagraphStarts = starts;
        FirstRow = new int[paragraphs.Length];
        Unwrapped = new ShapedLine[paragraphs.Length];
        int count = 0;
        for (int p = 0; p < paragraphs.Length; p++)
        {
            Unwrapped[p] = paragraphs[p].Unwrapped;
            FirstRow[p] = count;
            count += paragraphs[p].LineCount;
        }
        Rows = new Row[count];
        for (int p = 0; p < paragraphs.Length; p++)
        {
            var para = paragraphs[p];
            for (int s = 0; s < para.LineCount; s++)
            {
                var (start, end, _, _) = para.Segment(s);
                Rows[FirstRow[p] + s] = new Row(p, s, starts[p] + start, starts[p] + end, s == para.LineCount - 1);
            }
        }
    }

    public float Height => Rows.Length * LineHeight;

    bool SameStyle(float fontSize, TextRun baseRun, float wrapWidth, float lineHeight) =>
        FontSize == fontSize && BaseRun == baseRun && WrapWidth == wrapWidth && LineHeight == lineHeight;

    /// <summary>Wraps text at wrapWidth, with the marked range [marked) underlined. Returns previous when nothing changed; else
    /// takes the paragraphs previous wrapped the same way (same text, outside the marked range) from it and shapes only the
    /// others, so an edit costs its paragraph plus a lookup per paragraph.</summary>
    public static TextWrapLayout Build(TextSystem system, string text, float fontSize, TextRun baseRun, Utf16Range? marked,
        float wrapWidth, float lineHeight, TextWrapLayout? previous = null)
    {
        bool reuse = previous is not null && previous.SameStyle(fontSize, baseRun, wrapWidth, lineHeight);
        if (reuse && previous!.Text == text && previous.Marked == marked) return previous;
        Dictionary<string, WrappedLine>.AlternateLookup<ReadOnlySpan<char>>? known = null;
        if (reuse)
        {
            var byText = new Dictionary<string, WrappedLine>(previous!.Paragraphs.Length);
            for (int p = 0; p < previous.Paragraphs.Length; p++)
            {
                int ps = previous.ParagraphStarts[p], pe = ps + previous.Paragraphs[p].Length;
                if (previous.Marked is { } pm && pm.Start < pe && pm.End > ps) continue;
                byText.TryAdd(previous.Paragraphs[p].Text, previous.Paragraphs[p]);
            }
            known = byText.GetAlternateLookup<ReadOnlySpan<char>>();
        }
        int count = 1 + text.AsSpan().Count('\n');
        var paragraphs = new WrappedLine[count];
        var starts = new int[count];
        var runs = new List<TextRun>(3);
        for (int i = 0, start = 0; i < count; i++)
        {
            int end = i == count - 1 ? text.Length : text.IndexOf('\n', start);
            starts[i] = start;
            bool isMarked = marked is { } mr && mr.Start < end && mr.End > start && end > start;
            if (!isMarked && known is { } k && k.TryGetValue(text.AsSpan(start, end - start), out var same))
            {
                paragraphs[i] = same;
                start = end + 1;
                continue;
            }
            string s = text.Substring(start, end - start);
            runs.Clear();
            if (isMarked)
                TextInput.AddMarkedRuns(runs, baseRun, Math.Max(marked!.Value.Start, start) - start, Math.Min(marked.Value.End, end) - start, s.Length);
            else runs.Add(baseRun with { Length = s.Length });
            paragraphs[i] = system.ShapeText(s, fontSize, runs, MathF.Max(1, wrapWidth))[0];
            start = end + 1;
        }
        return new TextWrapLayout(text, wrapWidth, lineHeight, fontSize, baseRun, marked, paragraphs, starts);
    }

    int ParagraphOf(int index) => TextInput.LineOf(ParagraphStarts, Math.Clamp(index, 0, Text.Length));

    /// <summary>The row an index is shown on (a soft break belongs to the next row).</summary>
    public int RowOf(int index)
    {
        int p = ParagraphOf(index);
        int local = Math.Clamp(index - ParagraphStarts[p], 0, Paragraphs[p].Length);
        var pos = Paragraphs[p].PositionForIndex(local, LineHeight);
        int seg = pos is { } q ? Math.Clamp((int)MathF.Round(q.Y / LineHeight), 0, Paragraphs[p].LineCount - 1) : 0;
        return FirstRow[p] + seg;
    }

    /// <summary>x of index within its row, or within row when the index ends that row (the end of a soft-wrapped row).</summary>
    public float XInRow(int row, int index)
    {
        var r = Rows[row];
        var para = Paragraphs[r.Paragraph];
        var (_, _, startX, endX) = para.Segment(r.Segment);
        if (index >= r.End && !r.LastOfParagraph) return endX - startX;
        int local = Math.Clamp(index - ParagraphStarts[r.Paragraph], 0, para.Length);
        return para.Unwrapped.XForIndex(local) - startX;
    }

    /// <summary>Top-left of the caret for index, relative to the text origin; upstream: see <see cref="RowOf(int, bool)"/>.</summary>
    public Point CaretPosition(int index, bool upstream = false)
    {
        int row = RowOf(index, upstream);
        return new Point(XInRow(row, index), row * LineHeight);
    }

    /// <summary>The caret index closest to a point relative to the text origin; past a row's end, the end of that row.</summary>
    public (int Index, bool Upstream) IndexAt(Point p)
    {
        int row = Math.Clamp((int)MathF.Floor(p.Y / LineHeight), 0, Rows.Length - 1);
        return IndexInRowWithEnd(row, p.X);
    }

    /// <summary>The caret index in row closest to x.</summary>
    public int IndexInRow(int row, float x)
    {
        var r = Rows[row];
        var para = Paragraphs[r.Paragraph];
        int local = para.ClosestIndexForPosition(new Point(x, (r.Segment + 0.5f) * LineHeight), LineHeight);
        return ParagraphStarts[r.Paragraph] + local;
    }

    /// <summary>Where Home goes on row.</summary>
    public int RowStart(int row) => Rows[row].Start;

    /// <summary>Where End goes on row: the paragraph's end on its last row. On a soft-wrapped row that ends in a space, before
    /// that hanging space. On a row broken inside a word, the break itself, which <see cref="EndsAtBreak"/> rows show at the
    /// row's end (Upstream: true) rather than at the next row's start.</summary>
    public (int Index, bool Upstream) RowEnd(int row)
    {
        var r = Rows[row];
        if (r.LastOfParagraph) return (r.End, false);
        if (EndsAtBreak(row)) return (r.End, true);
        return (LastClusterStart(row), false);
    }

    /// <summary>True when row is soft-wrapped inside a word: its last character is no space, so the caret can stand after it
    /// at the row's end.</summary>
    bool EndsAtBreak(int row) => !Rows[row].LastOfParagraph && Rows[row].End > Rows[row].Start && !char.IsWhiteSpace(Text[Rows[row].End - 1]);

    /// <summary>The row an index shows on when upstream is true and the index is the break of a row that <see cref="EndsAtBreak"/>:
    /// that row; else <see cref="RowOf(int)"/>.</summary>
    public int RowOf(int index, bool upstream)
    {
        int row = RowOf(index);
        return upstream && row > 0 && Rows[row].Start == index && Rows[row - 1].End == index && EndsAtBreak(row - 1) ? row - 1 : row;
    }

    /// <summary>The caret index in row closest to x, counting the break of a row that <see cref="EndsAtBreak"/> as a position
    /// at the row's end (Upstream: true).</summary>
    public (int Index, bool Upstream) IndexInRowWithEnd(int row, float x)
    {
        int index = IndexInRow(row, x);
        if (!EndsAtBreak(row)) return (index, false);
        // Compare the break with the closest cluster. A second hit test would scan all the paragraph's glyphs again.
        float distance = MathF.Abs(x - XInRow(row, index));
        return MathF.Abs(x - XInRow(row, Rows[row].End)) <= distance ? (Rows[row].End, true) : (index, false);
    }

    // The start of the row's last cluster: IndexInRow past the row's end stops there, since the break shows on the next row.
    int LastClusterStart(int row) => IndexInRow(row, XInRow(row, Rows[row].End) + 1);

    /// <summary>Selection rectangles for [start, end), offset by origin. A selected line break shows as breakWidth
    /// past the end of its row; a soft break shows nothing extra.</summary>
    public List<Bounds> SelectionRects(int start, int end, float breakWidth, Point origin)
    {
        var rects = new List<Bounds>();
        if (end <= start) return rects;
        for (int i = RowOf(start); i < Rows.Length && Rows[i].Start <= end; i++)
        {
            var r = Rows[i];
            if (r.End < start) continue;
            float left = XInRow(i, Math.Max(start, r.Start));
            float right;
            if (end > r.End)
            {
                var (_, _, sx, ex) = Paragraphs[r.Paragraph].Segment(r.Segment);
                right = r.LastOfParagraph ? XInRow(i, r.End) + breakWidth : ex - sx;
            }
            else right = XInRow(i, end);
            float l = MathF.Min(left, right), w = MathF.Abs(right - left);
            if (w > 0) rects.Add(new Bounds(origin.X + l, origin.Y + i * LineHeight, w, LineHeight));
            if (end <= r.End) break;
        }
        return rects;
    }

    /// <summary>Paints the paragraphs at origin, skipping those more than a line height outside mask (the margin covers ink
    /// that overhangs its row).</summary>
    public void Paint(Point origin, Bounds mask, Window window, App cx)
    {
        // The first paragraph whose last row reaches the mask: rows only grow downwards, so search FirstRow.
        int lo = 0, hi = Paragraphs.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            float bottom = origin.Y + (FirstRow[mid] + Paragraphs[mid].LineCount) * LineHeight;
            if (bottom + LineHeight < mask.Top) lo = mid + 1; else hi = mid;
        }
        for (int p = lo; p < Paragraphs.Length; p++)
        {
            float top = origin.Y + FirstRow[p] * LineHeight;
            if (top - LineHeight > mask.Bottom) break;
            Paragraphs[p].Paint(new Point(origin.X, top), LineHeight, TextAlign.Left, null, window, cx);
        }
    }
}
