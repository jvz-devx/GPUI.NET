// Unicode bidirectional algorithm, clean-room SUBSET of UAX #9 (agent L2), written from the public UAX #9 text (rules P2-P3, W1-W7,
// N0-N2, I1-I2, L1-L2, L4), not from any implementation. Covered: paragraph level (first strong, or caller-given), weak types
// (numbers, separators, terminators, NSM), paired-bracket resolution (N0) for the common bracket pairs, neutrals, implicit levels,
// trailing-whitespace reset (L1), reordering (L2) and mirroring (L4) for a table of common mirrored characters.
// NOT covered (documented in docs/LINUX-BACKEND.md 3.6): explicit embeddings/overrides/isolates (LRE/RLE/LRO/RLO/PDF/LRI/RLI/FSI/PDI
// are treated like BN, i.e. removed by X9), multi-paragraph input (callers lay out one line at a time), and the full UCD: the
// Bidi_Class table below is derived from UnicodeCategory plus explicit lists for the scripts and symbols that matter (Hebrew,
// Arabic, Syriac, Thaana, NKo, digits, separators, currency). Tests compare it against fribidi when that library is available.
using System.Globalization;

namespace Gpx.Platform.Linux.Text;

/// <summary>UAX #9 Bidi_Class values (subset of meaning: explicit formatting classes are recognised but resolved like BN).</summary>
public enum BidiClass : byte
{
    /// <summary>Strong left-to-right (Latin, most scripts).</summary>
    L,
    /// <summary>Strong right-to-left (Hebrew).</summary>
    R,
    /// <summary>Strong right-to-left Arabic letter (Arabic, Syriac, Thaana).</summary>
    AL,
    /// <summary>European number (ASCII and other decimal digits).</summary>
    EN,
    /// <summary>European number separator (plus, minus).</summary>
    ES,
    /// <summary>European number terminator (currency, percent, degree).</summary>
    ET,
    /// <summary>Arabic number (Arabic-Indic digits, Arabic separators).</summary>
    AN,
    /// <summary>Common number separator (comma, period, colon, slash).</summary>
    CS,
    /// <summary>Non-spacing mark; takes the class of the preceding character (rule W1).</summary>
    NSM,
    /// <summary>Boundary neutral (format and control characters); removed by rule X9.</summary>
    BN,
    /// <summary>Paragraph separator.</summary>
    B,
    /// <summary>Segment separator (tab).</summary>
    S,
    /// <summary>Whitespace.</summary>
    WS,
    /// <summary>Other neutral (punctuation and symbols).</summary>
    ON,
    /// <summary>Left-to-right embedding (recognized; resolved like BN in this subset).</summary>
    LRE,
    /// <summary>Left-to-right override (resolved like BN).</summary>
    LRO,
    /// <summary>Right-to-left embedding (resolved like BN).</summary>
    RLE,
    /// <summary>Right-to-left override (resolved like BN).</summary>
    RLO,
    /// <summary>Pop directional formatting (resolved like BN).</summary>
    PDF,
    /// <summary>Left-to-right isolate (resolved like BN).</summary>
    LRI,
    /// <summary>Right-to-left isolate (resolved like BN).</summary>
    RLI,
    /// <summary>First strong isolate (resolved like BN).</summary>
    FSI,
    /// <summary>Pop directional isolate (resolved like BN).</summary>
    PDI,
}

/// <summary>Resolved bidi levels for one line of text (one paragraph). Levels are per UTF-16 code unit.</summary>
public sealed class BidiParagraph
{
    internal BidiParagraph(string text, int paragraphLevel, byte[] levels) { Text = text; ParagraphLevel = paragraphLevel; Levels = levels; }
    /// <summary>The text the levels belong to.</summary>
    public string Text { get; }
    /// <summary>0 = left-to-right paragraph, 1 = right-to-left paragraph.</summary>
    public int ParagraphLevel { get; }
    /// <summary>Resolved embedding level of every UTF-16 code unit (odd = right-to-left).</summary>
    public byte[] Levels { get; }
    /// <summary>True when every level equals 0 (pure left-to-right line).</summary>
    public bool IsPureLtr => ParagraphLevel == 0 && Array.TrueForAll(Levels, l => l == 0);
    /// <summary>Maximal runs of equal level, in logical order.</summary>
    public IReadOnlyList<(int Start, int Length, int Level)> LevelRuns()
    {
        var runs = new List<(int, int, int)>();
        int i = 0;
        while (i < Levels.Length)
        {
            int j = i + 1;
            while (j < Levels.Length && Levels[j] == Levels[i]) j++;
            runs.Add((i, j - i, Levels[i]));
            i = j;
        }
        return runs;
    }
    /// <summary>Logical UTF-16 index of every code point in visual (left-to-right display) order (rule L2). Surrogate pairs keep
    /// their order and appear once, at their first code unit.</summary>
    public int[] VisualOrder()
    {
        var starts = new List<int>(Text.Length);
        for (int i = 0; i < Text.Length; i++) { starts.Add(i); if (char.IsHighSurrogate(Text[i]) && i + 1 < Text.Length && char.IsLowSurrogate(Text[i + 1])) i++; }
        var lv = new int[starts.Count];
        for (int k = 0; k < lv.Length; k++) lv[k] = Levels[starts[k]];
        var order = UnicodeBidi.ReorderByLevels(lv);
        var result = new int[order.Length];
        for (int k = 0; k < order.Length; k++) result[k] = starts[order[k]];
        return result;
    }
    /// <summary>The line as it is displayed: code points in visual order, mirrored where the level is odd (rule L4).</summary>
    public string VisualString()
    {
        var sb = new System.Text.StringBuilder(Text.Length);
        foreach (int i in VisualOrder())
        {
            int cp = UnicodeBidi.CodePointAt(Text, i);
            if ((Levels[i] & 1) == 1) cp = UnicodeBidi.Mirror(cp);
            sb.Append(char.ConvertFromUtf32(cp));
        }
        return sb.ToString();
    }
}

/// <summary>Entry points of the bidi subset (see the file header for what is and is not covered).</summary>
public static class UnicodeBidi
{
    /// <summary>The code point starting at UTF-16 index i (lone surrogates read as U+FFFD).</summary>
    public static int CodePointAt(string s, int i) =>
        char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? char.ConvertToUtf32(s[i], s[i + 1]) : char.IsSurrogate(s[i]) ? 0xFFFD : s[i];

    /// <summary>Bidi_Class of a code point (subset table; see file header).</summary>
    public static BidiClass ClassOf(int cp)
    {
        switch (cp)
        {
            case 0x200E: return BidiClass.L;
            case 0x200F: return BidiClass.R;
            case 0x061C: return BidiClass.AL;
            case 0x202A: return BidiClass.LRE;
            case 0x202B: return BidiClass.RLE;
            case 0x202C: return BidiClass.PDF;
            case 0x202D: return BidiClass.LRO;
            case 0x202E: return BidiClass.RLO;
            case 0x2066: return BidiClass.LRI;
            case 0x2067: return BidiClass.RLI;
            case 0x2068: return BidiClass.FSI;
            case 0x2069: return BidiClass.PDI;
            case 0x0A or 0x0D or 0x1C or 0x1D or 0x1E or 0x85 or 0x2029: return BidiClass.B;
            case 0x09 or 0x0B or 0x1F: return BidiClass.S;
            case 0x0C or 0x20 or 0x1680 or 0x2028 or 0x205F or 0x3000: return BidiClass.WS;
            case '+' or '-' or 0x207A or 0x207B or 0x208A or 0x208B or 0x2212 or 0xFB29 or 0xFE62 or 0xFE63 or 0xFF0B or 0xFF0D: return BidiClass.ES;
            case '#' or '$' or '%' or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0xB0 or 0xB1 or 0x0609 or 0x060A or 0x066A or 0x09F2 or 0x09F3
                or 0x0AF1 or 0x0BF9 or 0x0E3F or 0x17DB or 0x212E or 0x2213 or 0xFE5F or 0xFE69 or 0xFE6A or 0xFF03 or 0xFF04 or 0xFF05
                or 0xFFE0 or 0xFFE1 or 0xFFE5 or 0xFFE6: return BidiClass.ET;
            case ',' or '.' or '/' or ':' or 0xA0 or 0x060C or 0x202F or 0x2044 or 0xFE50 or 0xFE52 or 0xFE55 or 0xFF0C or 0xFF0E or 0xFF0F or 0xFF1A:
                return BidiClass.CS;
            case 0xB2 or 0xB3 or 0xB9: return BidiClass.EN;
            case 0x066B or 0x066C or 0x06DD or 0x08E2: return BidiClass.AN;
        }
        if (cp is >= '0' and <= '9' || cp is >= 0x06F0 and <= 0x06F9 || cp is >= 0x2070 and <= 0x2079 && cp != 0x2071 && cp != 0x2072 && cp != 0x2073
            || cp is >= 0x2080 and <= 0x2089 || cp is >= 0xFF10 and <= 0xFF19 || cp is >= 0x1D7CE and <= 0x1D7FF || cp is >= 0x1F100 and <= 0x1F10A)
            return BidiClass.EN;
        if (cp is >= 0x0660 and <= 0x0669 || cp is >= 0x0600 and <= 0x0605 || cp is >= 0x10D30 and <= 0x10D39 || cp is >= 0x10E60 and <= 0x10E7E)
            return BidiClass.AN;
        if (cp is >= 0x2000 and <= 0x200A) return BidiClass.WS;
        if (cp is >= 0x2030 and <= 0x2034 || cp is >= 0x20A0 and <= 0x20CF) return BidiClass.ET;
        if (cp > 0x10FFFF || cp is >= 0xD800 and <= 0xDFFF) return BidiClass.L;
        var cat = CharUnicodeInfo.GetUnicodeCategory(cp);
        if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark) return BidiClass.NSM;
        if (cat is UnicodeCategory.Format or UnicodeCategory.Control) return BidiClass.BN;
        bool rtlScriptR = cp is >= 0x0590 and <= 0x05FF || cp is >= 0x07C0 and <= 0x085F || cp is >= 0xFB1D and <= 0xFB4F
            || cp is >= 0x10800 and <= 0x10CFF || cp is >= 0x10D40 and <= 0x10EBF || cp is >= 0x10F00 and <= 0x10F2F || cp is >= 0x10F70 and <= 0x10FFF
            || cp is >= 0x1E800 and <= 0x1EC6F;
        bool rtlScriptAL = cp is >= 0x0600 and <= 0x07BF || cp is >= 0x0860 and <= 0x08FF || cp is >= 0xFB50 and <= 0xFDCF || cp is >= 0xFDF0 and <= 0xFDFF
            || cp is >= 0xFE70 and <= 0xFEFE || cp is >= 0x10D00 and <= 0x10D3F || cp is >= 0x10EC0 and <= 0x10EFF || cp is >= 0x10F30 and <= 0x10F6F
            || cp is >= 0x1EC70 and <= 0x1EEFF;
        if (rtlScriptR || rtlScriptAL)
        {
            // Inside RTL blocks, symbols such as ornate parentheses (U+FD3E/FD3F) stay ON; everything else takes the block's class.
            if (cat is UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or UnicodeCategory.MathSymbol) return BidiClass.ON;
            return rtlScriptAL ? BidiClass.AL : BidiClass.R;
        }
        return cat switch
        {
            UnicodeCategory.SpaceSeparator => BidiClass.WS,
            UnicodeCategory.LineSeparator => BidiClass.WS,
            UnicodeCategory.ParagraphSeparator => BidiClass.B,
            UnicodeCategory.CurrencySymbol => BidiClass.ET,
            UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation
                or UnicodeCategory.MathSymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol or UnicodeCategory.OtherNumber => BidiClass.ON,
            _ => BidiClass.L, // letters, spacing marks, other digits (L in the UCD), letter numbers, private use, unassigned
        };
    }

    static readonly Dictionary<int, int> s_mirror = BuildMirror();
    static Dictionary<int, int> BuildMirror()
    {
        int[] pairs =
        [
            '(', ')', '<', '>', '[', ']', '{', '}', 0xAB, 0xBB, 0x2039, 0x203A, 0x2045, 0x2046, 0x207D, 0x207E, 0x208D, 0x208E,
            0x2208, 0x220B, 0x2209, 0x220C, 0x220A, 0x220D, 0x2264, 0x2265, 0x2266, 0x2267, 0x226A, 0x226B, 0x2282, 0x2283, 0x2286, 0x2287,
            0x2308, 0x2309, 0x230A, 0x230B, 0x2329, 0x232A, 0x27E6, 0x27E7, 0x27E8, 0x27E9, 0x27EA, 0x27EB, 0x2983, 0x2984,
            0x3008, 0x3009, 0x300A, 0x300B, 0x300C, 0x300D, 0x300E, 0x300F, 0x3010, 0x3011, 0x3014, 0x3015, 0x3016, 0x3017, 0x3018, 0x3019, 0x301A, 0x301B,
            0xFE59, 0xFE5A, 0xFE5B, 0xFE5C, 0xFE5D, 0xFE5E, 0xFE64, 0xFE65, 0xFF08, 0xFF09, 0xFF1C, 0xFF1E, 0xFF3B, 0xFF3D, 0xFF5B, 0xFF5D,
            0xFF5F, 0xFF60, 0xFF62, 0xFF63,
        ];
        var d = new Dictionary<int, int>();
        for (int i = 0; i < pairs.Length; i += 2) { d[pairs[i]] = pairs[i + 1]; d[pairs[i + 1]] = pairs[i]; }
        return d;
    }

    /// <summary>Bidi_Mirroring_Glyph for the characters in the subset table, else the code point itself (rule L4).</summary>
    public static int Mirror(int cp) => s_mirror.TryGetValue(cp, out var m) ? m : cp;

    // Bidi_Paired_Bracket pairs (BD14/BD15) for N0: opener -> closer.
    static readonly Dictionary<int, int> s_openers = new()
    {
        ['('] = ')', ['['] = ']', ['{'] = '}', [0x2045] = 0x2046, [0x207D] = 0x207E, [0x208D] = 0x208E, [0x2308] = 0x2309, [0x230A] = 0x230B,
        [0x2329] = 0x232A, [0x27E6] = 0x27E7, [0x27E8] = 0x27E9, [0x27EA] = 0x27EB, [0x2983] = 0x2984, [0x3008] = 0x3009, [0x300A] = 0x300B,
        [0x300C] = 0x300D, [0x300E] = 0x300F, [0x3010] = 0x3011, [0x3014] = 0x3015, [0x3016] = 0x3017, [0x3018] = 0x3019, [0x301A] = 0x301B,
        [0xFE59] = 0xFE5A, [0xFE5B] = 0xFE5C, [0xFE5D] = 0xFE5E, [0xFF08] = 0xFF09, [0xFF3B] = 0xFF3D, [0xFF5B] = 0xFF5D, [0xFF5F] = 0xFF60, [0xFF62] = 0xFF63,
    };
    static readonly Dictionary<int, int> s_closers = s_openers.ToDictionary(kv => kv.Value, kv => kv.Key);
    static int CanonicalBracket(int cp) => cp switch { 0x2329 => 0x3008, 0x232A => 0x3009, _ => cp };

    /// <summary>True when the text contains a character that can make the line non-trivially bidirectional (R, AL, AN or an
    /// explicit RTL mark). Lines without one resolve to all level 0 when the paragraph is LTR.</summary>
    public static bool MayNeedBidi(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < 0x0590) continue;
            int cp = char.IsHighSurrogate(c) && i + 1 < text.Length ? UnicodeBidi.CodePointAt(text, i) : c;
            var k = ClassOf(cp);
            if (k is BidiClass.R or BidiClass.AL or BidiClass.AN or BidiClass.RLE or BidiClass.RLO or BidiClass.RLI) return true;
        }
        return false;
    }

    static bool IsRemovedByX9(BidiClass c) => c is BidiClass.BN or BidiClass.LRE or BidiClass.RLE or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF
        or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI;
    static bool IsNeutral(BidiClass c) => c is BidiClass.B or BidiClass.S or BidiClass.WS or BidiClass.ON;
    /// <summary>Strong direction for N0/N1: L stays L; R, AL, EN, AN count as R; others null.</summary>
    static BidiClass? StrongForNeutrals(BidiClass c) => c switch
    {
        BidiClass.L => BidiClass.L,
        BidiClass.R or BidiClass.AL or BidiClass.EN or BidiClass.AN => BidiClass.R,
        _ => null,
    };

    /// <summary>Resolves the levels of one line. paragraphLevel null = rules P2/P3 (first strong character; none → 0).</summary>
    public static BidiParagraph Resolve(string text, int? paragraphLevel = null)
    {
        // Code points and their UTF-16 starts.
        var cps = new List<int>(text.Length); var starts = new List<int>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            starts.Add(i);
            int cp = UnicodeBidi.CodePointAt(text, i);
            cps.Add(cp);
            if (cp > 0xFFFF) i++;
        }
        int n = cps.Count;
        var orig = new BidiClass[n];
        for (int i = 0; i < n; i++) orig[i] = ClassOf(cps[i]);

        // P2/P3 (no isolates in this subset, so the first strong character of the whole line decides).
        int para = paragraphLevel ?? 0;
        if (paragraphLevel is null)
            foreach (var c in orig)
            {
                if (c == BidiClass.L) { para = 0; break; }
                if (c is BidiClass.R or BidiClass.AL) { para = 1; break; }
            }
        para &= 1;

        // X1-X10 subset: one level run at the paragraph level; X9 removes BN and explicit formatting characters.
        var seq = new List<int>(n);
        for (int i = 0; i < n; i++) if (!IsRemovedByX9(orig[i])) seq.Add(i);
        var t = (BidiClass[])orig.Clone();
        var sos = (para & 1) == 1 ? BidiClass.R : BidiClass.L;
        var eos = sos;
        int m = seq.Count;
        BidiClass T(int k) => t[seq[k]];
        void Set(int k, BidiClass c) => t[seq[k]] = c;

        // W1: NSM takes the type of the previous character (sos at the start).
        for (int k = 0; k < m; k++) if (T(k) == BidiClass.NSM) Set(k, k == 0 ? sos : T(k - 1));
        // W2: EN preceded (through weak types) by AL becomes AN.
        {
            var last = sos;
            for (int k = 0; k < m; k++)
            {
                var c = T(k);
                if (c is BidiClass.L or BidiClass.R or BidiClass.AL) last = c;
                else if (c == BidiClass.EN && last == BidiClass.AL) Set(k, BidiClass.AN);
            }
        }
        // W3: AL → R.
        for (int k = 0; k < m; k++) if (T(k) == BidiClass.AL) Set(k, BidiClass.R);
        // W4: a single ES between two EN → EN; a single CS between two numbers of the same type → that type.
        for (int k = 1; k + 1 < m; k++)
        {
            var c = T(k); var a = T(k - 1); var b = T(k + 1);
            if (c == BidiClass.ES && a == BidiClass.EN && b == BidiClass.EN) Set(k, BidiClass.EN);
            else if (c == BidiClass.CS && a == b && a is BidiClass.EN or BidiClass.AN) Set(k, a);
        }
        // W5: a sequence of ET adjacent to EN → EN.
        for (int k = 0; k < m; k++)
        {
            if (T(k) != BidiClass.ET) continue;
            int e = k; while (e < m && T(e) == BidiClass.ET) e++;
            bool adj = (k > 0 && T(k - 1) == BidiClass.EN) || (e < m && T(e) == BidiClass.EN);
            if (adj) for (int j = k; j < e; j++) Set(j, BidiClass.EN);
            k = e - 1;
        }
        // W6: remaining separators and terminators → ON.
        for (int k = 0; k < m; k++) if (T(k) is BidiClass.ES or BidiClass.ET or BidiClass.CS) Set(k, BidiClass.ON);
        // W7: EN preceded by strong L (or sos L) → L.
        {
            var last = sos;
            for (int k = 0; k < m; k++)
            {
                var c = T(k);
                if (c is BidiClass.L or BidiClass.R) last = c;
                else if (c == BidiClass.EN && last == BidiClass.L) Set(k, BidiClass.L);
            }
        }

        var e0 = (para & 1) == 1 ? BidiClass.R : BidiClass.L; // embedding direction of the single run
        // N0: paired brackets (BD16 with a 63-entry stack).
        {
            var pairs = new List<(int Open, int Close)>();
            var stack = new List<(int Closer, int K)>();
            for (int k = 0; k < m; k++)
            {
                if (T(k) != BidiClass.ON) continue;
                int cp = CanonicalBracket(cps[seq[k]]);
                if (s_openers.TryGetValue(cp, out var closer))
                {
                    if (stack.Count == 63) break;
                    stack.Add((CanonicalBracket(closer), k));
                }
                else if (s_closers.ContainsKey(cp))
                {
                    for (int s = stack.Count - 1; s >= 0; s--)
                        if (stack[s].Closer == cp) { pairs.Add((stack[s].K, k)); stack.RemoveRange(s, stack.Count - s); break; }
                }
            }
            pairs.Sort((a, b) => a.Open.CompareTo(b.Open));
            var opposite = e0 == BidiClass.L ? BidiClass.R : BidiClass.L;
            foreach (var (o, c) in pairs)
            {
                bool foundE = false, foundO = false;
                for (int k = o + 1; k < c; k++)
                {
                    var s = StrongForNeutrals(T(k));
                    if (s == e0) { foundE = true; break; }
                    if (s == opposite) foundO = true;
                }
                BidiClass? dir = null;
                if (foundE) dir = e0;
                else if (foundO)
                {
                    var before = sos;
                    for (int k = o - 1; k >= 0; k--) if (StrongForNeutrals(T(k)) is { } s) { before = s; break; }
                    dir = before == opposite ? opposite : e0;
                }
                if (dir is { } d)
                {
                    Set(o, d); Set(c, d);
                    // NSMs after a bracket whose type changed take the bracket's type (they became ON in W1).
                    for (int k = o + 1; k < m && orig[seq[k]] == BidiClass.NSM; k++) Set(k, d);
                    for (int k = c + 1; k < m && orig[seq[k]] == BidiClass.NSM; k++) Set(k, d);
                }
            }
        }
        // N1/N2: runs of neutrals take the surrounding strong direction when both sides agree, else the embedding direction.
        for (int k = 0; k < m; k++)
        {
            if (!IsNeutral(T(k))) continue;
            int e = k; while (e < m && IsNeutral(T(e))) e++;
            var lead = k == 0 ? sos : StrongForNeutrals(T(k - 1)) ?? e0;
            var trail = e >= m ? eos : StrongForNeutrals(T(e)) ?? e0;
            var dir = lead == trail ? lead : e0;
            for (int j = k; j < e; j++) Set(j, dir);
            k = e - 1;
        }

        // I1/I2.
        var lv = new int[n];
        for (int i = 0; i < n; i++) lv[i] = para;
        for (int k = 0; k < m; k++)
        {
            int i = seq[k]; var c = t[i];
            if ((para & 1) == 0) lv[i] = c == BidiClass.R ? para + 1 : c is BidiClass.AN or BidiClass.EN ? para + 2 : para;
            else lv[i] = c is BidiClass.L or BidiClass.EN or BidiClass.AN ? para + 1 : para;
        }
        // Characters removed by X9 take the level of the preceding character (paragraph level at the start).
        for (int i = 0; i < n; i++) if (IsRemovedByX9(orig[i])) lv[i] = i > 0 ? lv[i - 1] : para;
        // L1: segment/paragraph separators, and whitespace (incl. removed characters) before them or at the end of the line.
        bool trailing = true;
        for (int i = n - 1; i >= 0; i--)
        {
            var c = orig[i];
            if (c is BidiClass.S or BidiClass.B) { lv[i] = para; trailing = true; }
            else if (trailing && (c == BidiClass.WS || IsRemovedByX9(c))) lv[i] = para;
            else trailing = false;
        }
        var levels = new byte[text.Length];
        for (int i = 0; i < n; i++)
        {
            levels[starts[i]] = (byte)lv[i];
            if (cps[i] > 0xFFFF && starts[i] + 1 < text.Length) levels[starts[i] + 1] = (byte)lv[i];
        }
        return new BidiParagraph(text, para, levels);
    }

    /// <summary>Rule L2 over any sequence of items with levels: returns item indices in visual order (from the highest level down
    /// to the lowest odd level, every maximal run at or above that level is reversed).</summary>
    public static int[] ReorderByLevels(ReadOnlySpan<int> levels)
    {
        var order = new int[levels.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        if (levels.Length == 0) return order;
        int max = 0, minOdd = int.MaxValue;
        foreach (var l in levels) { max = Math.Max(max, l); if ((l & 1) == 1) minOdd = Math.Min(minOdd, l); }
        if (minOdd == int.MaxValue) return order;
        var lv = levels.ToArray();
        for (int level = max; level >= minOdd; level--)
        {
            int i = 0;
            while (i < lv.Length)
            {
                if (lv[i] < level) { i++; continue; }
                int j = i; while (j < lv.Length && lv[j] >= level) j++;
                Array.Reverse(order, i, j - i); Array.Reverse(lv, i, j - i);
                i = j;
            }
        }
        return order;
    }
}
