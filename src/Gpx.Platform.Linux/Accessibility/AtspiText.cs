// Text-interface helpers. AT-SPI offsets count Unicode characters (code points); Gpx's input handler speaks UTF-16, so every
// offset crosses this table. Boundaries follow the AtspiTextBoundaryType / AtspiTextGranularity definitions in at-spi2-core
// (xml/Text.xml, atspi-constants.h): CHAR, WORD_START, WORD_END, SENTENCE_START, SENTENCE_END, LINE_START, LINE_END. CHAR is an
// extended grapheme cluster and words and sentences follow UAX #29 (AtspiSegmentation.cs); lines and paragraphs are hard breaks.
using System.Globalization;
using System.Text;

namespace Gpx.Platform.Linux.Accessibility;

/// <summary>A string seen as code points, with UTF-16 ↔ character offset conversion and AT-SPI text boundaries.</summary>
internal sealed class AtspiText
{
    readonly int[] _cps;
    readonly int[] _u16; // UTF-16 index where code point i starts; _u16[Length] = text.Length

    public AtspiText(string text)
    {
        text = AtspiMap.Clean(text); // input-handler text can hold NUL; D-Bus strings cannot
        Text = text;
        var cps = new List<int>(text.Length);
        var starts = new List<int>(text.Length + 1);
        for (int i = 0; i < text.Length;)
        {
            starts.Add(i);
            if (Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out int n) == System.Buffers.OperationStatus.Done) { cps.Add(r.Value); i += n; }
            else { cps.Add(0xFFFD); i += 1; } // lone surrogate: one replacement character
        }
        starts.Add(text.Length);
        _cps = [.. cps]; _u16 = [.. starts];
    }

    public string Text { get; }
    /// <summary>Number of characters (code points).</summary>
    public int Length => _cps.Length;

    /// <summary>Character offset of a UTF-16 index (an index inside a surrogate pair maps to its character).</summary>
    public int FromUtf16(int u16)
    {
        if (u16 <= 0) return 0;
        if (u16 >= Text.Length) return Length;
        int lo = 0, hi = Length;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; if (_u16[mid] <= u16) lo = mid; else hi = mid - 1; }
        return lo;
    }

    /// <summary>UTF-16 index of a character offset (clamped).</summary>
    public int ToUtf16(int cp) => _u16[Math.Clamp(cp, 0, Length)];

    /// <summary>Characters [start, end); end -1 (or past the end) means to the end, as GetText defines.</summary>
    public string Sub(int start, int end)
    {
        if (end < 0 || end > Length) end = Length;
        start = Math.Clamp(start, 0, Length);
        if (end <= start) return "";
        return Text[_u16[start].._u16[end]];
    }

    /// <summary>The code point at offset, or 0 outside the text.</summary>
    public int CharAt(int offset) => offset >= 0 && offset < Length ? _cps[offset] : 0;

    // Unit boundaries (code point offsets, ascending), computed on first use from AtspiSegmentation: the real starts and ends of each
    // unit (Units) and the AT-SPI boundary lists built from them with 0 and Length added (Boundaries).
    sealed record UnitBounds(int[] Starts, int[] Ends);
    int[]? _graphemes;
    UnitBounds? _words, _sentences, _lines, _paragraphs;
    readonly int[]?[] _boundaries = new int[]?[7];

    int[] Graphemes => _graphemes ??= StringInfo.ParseCombiningCharacters(Text).Select(FromUtf16).Append(Length).ToArray();

    // Without ICU, retain letter/number words and the basic sentence punctuation handled by the original bridge.
    // Always return paired start/end arrays, including zero-length lines.
    UnitBounds LanguageUnits(bool words)
    {
        var ranges = AtspiSegmentation.SystemIcu?.Segments(Text, words);
        if (ranges is null && !words) return BasicSentences();
        var starts = new List<int>();
        var ends = new List<int>();
        if (ranges is not null)
        {
            foreach (var (start, end) in ranges)
            {
                int s = FromUtf16(start), e = FromUtf16(end);
                if (!words)
                    while (e > s && Rune.IsWhiteSpace(new Rune(_cps[e - 1]))) e--;
                starts.Add(s);
                ends.Add(e);
            }
        }
        else
        {
            var clusters = Graphemes;
            for (int i = 0; i + 1 < clusters.Length; i++)
            {
                if (!Rune.IsLetterOrDigit(new Rune(_cps[clusters[i]]))) continue;
                if (ends.Count > 0 && ends[^1] == clusters[i]) ends[^1] = clusters[i + 1];
                else { starts.Add(clusters[i]); ends.Add(clusters[i + 1]); }
            }
        }
        return new([.. starts], [.. ends]);
    }

    UnitBounds BasicSentences()
    {
        var starts = new List<int>();
        var ends = new List<int>();
        int start = 0;
        for (int i = 0; i < Length; i++)
        {
            if (_cps[i] is not ('.' or '!' or '?' or 0x3002 or 0xFF01 or 0xFF1F)) continue;
            if (i + 1 < Length && !Rune.IsWhiteSpace(new Rune(_cps[i + 1]))) continue;
            starts.Add(start);
            ends.Add(i + 1);
            while (i + 1 < Length && Rune.IsWhiteSpace(new Rune(_cps[i + 1]))) i++;
            start = i + 1;
        }
        if (start < Length) { starts.Add(start); ends.Add(Length); }
        return new([.. starts], [.. ends]);
    }

    UnitBounds HardLines(bool paragraphs)
    {
        var starts = new List<int> { 0 };
        var ends = new List<int>();
        for (int i = 0; i < Length; i++)
        {
            int cp = _cps[i];
            if (cp is not ('\r' or '\n' or 0x85 or 0x2029) && (paragraphs || cp is not (0x0B or 0x0C or 0x2028))) continue;
            ends.Add(i);
            if (cp == '\r' && i + 1 < Length && _cps[i + 1] == '\n') i++;
            starts.Add(i + 1);
        }
        ends.Add(Length);
        return new([.. starts], [.. ends]);
    }

    /// <summary>Boundary positions for an AtspiTextBoundaryType (CHAR 0 = grapheme clusters, WORD_START 1, WORD_END 2, SENTENCE_START 3,
    /// SENTENCE_END 4, LINE_START 5, LINE_END 6), always including 0 and Length, ascending.</summary>
    internal int[] Boundaries(uint type)
    {
        if (type > 6) return [0, Length];
        if (type == 0) return Graphemes;
        return _boundaries[type] ??= Build();
        int[] Build()
        {
            var u = type switch { 1 or 2 => _words ??= LanguageUnits(true), 3 or 4 => _sentences ??= LanguageUnits(false), _ => _lines ??= HardLines(false) };
            var list = new List<int>((type % 2 == 1 ? u.Starts : u.Ends).Length + 2) { 0, Length };
            list.AddRange(type % 2 == 1 ? u.Starts : u.Ends);
            return list.Distinct().Order().ToArray();
        }
    }

    /// <summary>Segment index containing offset in the boundary list (the last segment for offset == Length).</summary>
    static int SegmentOf(int[] b, int offset)
    {
        int k = Array.BinarySearch(b, offset);
        if (k < 0) k = ~k - 1;
        return Math.Clamp(k, 0, Math.Max(0, b.Length - 2));
    }

    /// <summary>GetTextAtOffset: the segment of the given boundary type that contains offset (CHAR: the grapheme cluster; empty at the end).</summary>
    public (int Start, int End) At(int offset, uint type)
    {
        if (type > 6) return (0, 0);
        if (Length == 0) return (0, 0);
        offset = Math.Clamp(offset, 0, Length);
        if (type == 0 && offset == Length) return (Length, Length);
        var b = Boundaries(type);
        int k = SegmentOf(b, offset);
        return (b[k], b[k + 1]);
    }

    /// <summary>GetTextBeforeOffset: the segment before the one containing offset ((0,0) at the start).</summary>
    public (int Start, int End) Before(int offset, uint type)
    {
        if (type > 6 || Length == 0) return (0, 0);
        var b = Boundaries(type);
        offset = Math.Clamp(offset, 0, Length);
        int k = type == 0 && offset == Length ? b.Length - 1 : SegmentOf(b, offset);
        return k == 0 ? (0, 0) : (b[k - 1], b[k]);
    }

    /// <summary>GetTextAfterOffset: the segment after the one containing offset ((Length, Length) at the end).</summary>
    public (int Start, int End) After(int offset, uint type)
    {
        if (type > 6 || Length == 0) return (Length, Length);
        var b = Boundaries(type);
        int k = SegmentOf(b, Math.Clamp(offset, 0, Length));
        return k + 2 < b.Length ? (b[k + 1], b[k + 2]) : (Length, Length);
    }

    /// <summary>GetStringAtOffset granularity (CHAR 0, WORD 1, SENTENCE 2, LINE 3, PARAGRAPH 4), as at-spi2-core's Text.xml defines it:
    /// CHAR returns a grapheme cluster. Other ranges exclude trailing separators. Lines and paragraphs use hard breaks.</summary>
    public (int Start, int End) Unit(int offset, uint granularity)
    {
        if (Length == 0 || offset < 0 || offset > Length) return (0, 0);
        if (offset == Length) return (Length, Length);
        switch (granularity)
        {
            case 0: return At(offset, 0);
            case 1: return Span(_words ??= LanguageUnits(true), offset);
            case 2: return Span(_sentences ??= LanguageUnits(false), offset);
            case 3: return Span(_lines ??= HardLines(false), offset);
            case 4: return Span(_paragraphs ??= HardLines(true), offset);
            default: return (0, 0);
        }
    }

    // Use the end belonging to the selected start. In particular a CRLF or inter-word gap
    // must not join the preceding unit to the next one.
    (int, int) Span(UnitBounds u, int offset)
    {
        int i = Array.BinarySearch(u.Starts, offset);
        if (i < 0) i = ~i - 1;
        if (i < 0) return (0, u.Starts.Length > 0 ? u.Starts[0] : Length);
        return (u.Starts[i], u.Ends[i]);
    }

    /// <summary>The edit that turns old into new: common prefix and suffix removed (in characters).</summary>
    public static (int Start, string Removed, string Inserted) Diff(AtspiText oldText, AtspiText newText)
    {
        int p = 0, max = Math.Min(oldText.Length, newText.Length);
        while (p < max && oldText._cps[p] == newText._cps[p]) p++;
        int s = 0;
        while (s < max - p && oldText._cps[oldText.Length - 1 - s] == newText._cps[newText.Length - 1 - s]) s++;
        return (p, oldText.Sub(p, oldText.Length - s), newText.Sub(p, newText.Length - s));
    }
}
