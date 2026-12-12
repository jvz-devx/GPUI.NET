// UAX #14 line breaking (Unicode Line Breaking Algorithm, Unicode 17.0.0): the default rules LB2-LB31 over the generated
// class table (LineBreakData.g.cs). No tailoring; checked against every line of the Unicode LineBreakTest.txt.
using System.Buffers;

namespace Gpx;

/// <summary>Line break opportunities by the default rules of UAX #14.</summary>
internal static partial class LineBreaker
{
    /// <summary>No break before this UTF-16 index (also every index inside a code point or a combining sequence).</summary>
    public const byte None = 0;
    /// <summary>A break opportunity before this index.</summary>
    public const byte Allowed = 1;
    /// <summary>A mandatory break before this index (after BK, CR, LF or NL).</summary>
    public const byte Mandatory = 2;

    // Per-unit flags: unit = a code point with the combining marks and ZWJs attached to it (LB9).
    const byte EastAsian = EastAsianBit, Pictographic = PictographicBit;
    const byte Initial = 2, Final = 4, DottedCircle = 16, EndsInZwj = 32;

    /// <summary>The class of code point <paramref name="cp"/> after LB1, with QU, ID and East Asian detail.</summary>
    static (LineBreakClass Class, byte Flags) Lookup(int cp)
    {
        byte v = (uint)cp < 256 ? Blocks[cp]
            : (uint)cp < DenseEnd ? Blocks[Index[cp >> BlockShift] + (cp & BlockMask)]
            : SparseValue(cp);
        byte flags = (byte)(v & (EastAsian | Pictographic));
        int c = v & 0x3F;
        if (c == QuPi) return (LineBreakClass.QU, (byte)(flags | Initial));
        if (c == QuPf) return (LineBreakClass.QU, (byte)(flags | Final));
        if (cp == 0x25CC) flags |= DottedCircle;
        return ((LineBreakClass)c, flags);
    }

    /// <summary>The Line_Break class of a code point after LB1 (for tests and callers that need one class).</summary>
    public static LineBreakClass ClassOf(int cp) => Lookup(cp).Class;

    /// <summary>Fills <paramref name="breaks"/>[i] for every UTF-16 index i of <paramref name="text"/> with <see cref="None"/>,
    /// <see cref="Allowed"/> or <see cref="Mandatory"/>: whether a line may (or must) start at i. Index 0 is always None, and
    /// the end of the text, always a break, has no entry. Allocation-free after the shared array pool has warmed up.</summary>
    public static void Opportunities(ReadOnlySpan<char> text, Span<byte> breaks)
    {
        breaks = breaks[..text.Length];
        breaks.Clear();
        if (text.Length < 2) return;
        var cls = ArrayPool<byte>.Shared.Rent(text.Length);
        var flags = ArrayPool<byte>.Shared.Rent(text.Length);
        var at = ArrayPool<int>.Shared.Rent(text.Length);
        try
        {
            int n = 0;
            for (int i = 0; i < text.Length;)
            {
                int cp = CodePointAt(text, i);
                var (c, f) = Lookup(cp);
                if (c is LineBreakClass.CM or LineBreakClass.ZWJ && n > 0
                    && (LineBreakClass)cls[n - 1] is not (LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.SP or LineBreakClass.ZW))
                {
                    // LB9: a combining mark or ZWJ takes the class of the code point before it; no break inside.
                    flags[n - 1] = (byte)(c == LineBreakClass.ZWJ ? flags[n - 1] | EndsInZwj : flags[n - 1] & ~EndsInZwj);
                }
                else
                {
                    // LB10: any other combining mark or ZWJ is AL.
                    if (c == LineBreakClass.ZWJ) f |= EndsInZwj;
                    if (c is LineBreakClass.CM or LineBreakClass.ZWJ) c = LineBreakClass.AL;
                    cls[n] = (byte)c;
                    flags[n] = f;
                    at[n] = i;
                    n++;
                }
                i += cp > char.MaxValue ? 2 : 1;
            }
            var units = new Units(cls.AsSpan(0, n), flags.AsSpan(0, n));
            for (int k = 1; k < n; k++) breaks[at[k]] = units.BreakBefore(k);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(cls);
            ArrayPool<byte>.Shared.Return(flags);
            ArrayPool<int>.Shared.Return(at);
        }
    }

    /// <summary>Unicode scalar at UTF-16 index i (lone surrogates are returned as-is).</summary>
    internal static int CodePointAt(ReadOnlySpan<char> s, int i)
        => char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i];

    readonly ref struct Units(ReadOnlySpan<byte> cls, ReadOnlySpan<byte> flags)
    {
        readonly ReadOnlySpan<byte> _cls = cls, _flags = flags;

        LineBreakClass C(int k) => (LineBreakClass)_cls[k];
        bool Has(int k, byte flag) => (_flags[k] & flag) != 0;
        // The class at k, or null before the start or past the end of the text (sot, eot).
        LineBreakClass? At(int k) => k >= 0 && k < _cls.Length ? C(k) : null;
        // The first unit at or before k that is not SP, or -1.
        int SkipSpacesBack(int k) { while (k >= 0 && C(k) == LineBreakClass.SP) k--; return k; }
        // The first unit at or before k that is not SY or IS, or -1.
        int SkipSyIsBack(int k) { while (k >= 0 && C(k) is LineBreakClass.SY or LineBreakClass.IS) k--; return k; }
        bool EastAsianAt(int k) => k >= 0 && k < _cls.Length && Has(k, EastAsian);
        bool Aksara(int k) => k >= 0 && (C(k) is LineBreakClass.AK or LineBreakClass.AS || Has(k, DottedCircle));
        static bool AlOrHl(LineBreakClass? c) => c is LineBreakClass.AL or LineBreakClass.HL;
        static bool Hangul(LineBreakClass c) => c is LineBreakClass.JL or LineBreakClass.JV or LineBreakClass.JT or LineBreakClass.H2 or LineBreakClass.H3;

        /// <summary>The break between unit k - 1 and unit k (k >= 1), by the first rule that applies.</summary>
        public byte BreakBefore(int k)
        {
            var a = C(k - 1);
            var b = C(k);
            // LB4, LB5: mandatory breaks after hard line breaks; CR × LF.
            if (a == LineBreakClass.BK) return Mandatory;
            if (a == LineBreakClass.CR) return b == LineBreakClass.LF ? None : Mandatory;
            if (a is LineBreakClass.LF or LineBreakClass.NL) return Mandatory;
            // LB6, LB7: no break before hard line breaks, spaces or ZW.
            if (b is LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.SP or LineBreakClass.ZW) return None;
            // LB8: ZW SP* ÷.
            int s = SkipSpacesBack(k - 1);
            if (s >= 0 && C(s) == LineBreakClass.ZW) return Allowed;
            // LB8a: ZWJ ×.
            if (Has(k - 1, EndsInZwj)) return None;
            // LB11: × WJ, WJ ×.
            if (a == LineBreakClass.WJ || b == LineBreakClass.WJ) return None;
            // LB12, LB12a: GL ×; [^SP BA HY HH] × GL.
            if (a == LineBreakClass.GL) return None;
            if (b == LineBreakClass.GL && a is not (LineBreakClass.SP or LineBreakClass.BA or LineBreakClass.HY or LineBreakClass.HH)) return None;
            // LB13: × CL, × CP, × EX, × SY.
            if (b is LineBreakClass.CL or LineBreakClass.CP or LineBreakClass.EX or LineBreakClass.SY) return None;
            // LB14: OP SP* ×.
            if (s >= 0 && C(s) == LineBreakClass.OP) return None;
            // LB15a: (sot | BK | CR | LF | NL | OP | QU | GL | SP | ZW) [QU & Pi] SP* ×.
            if (s >= 0 && C(s) == LineBreakClass.QU && Has(s, Initial)
                && At(s - 1) is null or LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.OP
                    or LineBreakClass.QU or LineBreakClass.GL or LineBreakClass.SP or LineBreakClass.ZW)
                return None;
            // LB15b: × [QU & Pf] (SP | GL | WJ | CL | QU | CP | EX | IS | SY | BK | CR | LF | NL | ZW | eot).
            if (b == LineBreakClass.QU && Has(k, Final)
                && At(k + 1) is null or LineBreakClass.SP or LineBreakClass.GL or LineBreakClass.WJ or LineBreakClass.CL or LineBreakClass.QU
                    or LineBreakClass.CP or LineBreakClass.EX or LineBreakClass.IS or LineBreakClass.SY or LineBreakClass.BK or LineBreakClass.CR
                    or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.ZW)
                return None;
            // LB15c: SP ÷ IS NU. LB15d: × IS.
            if (b == LineBreakClass.IS) return a == LineBreakClass.SP && At(k + 1) == LineBreakClass.NU ? Allowed : None;
            // LB16: (CL | CP) SP* × NS.
            if (b == LineBreakClass.NS && s >= 0 && C(s) is LineBreakClass.CL or LineBreakClass.CP) return None;
            // LB17: B2 SP* × B2.
            if (b == LineBreakClass.B2 && s >= 0 && C(s) == LineBreakClass.B2) return None;
            // LB18: SP ÷.
            if (a == LineBreakClass.SP) return Allowed;
            // LB19: × [QU - Pi]; [QU - Pf] ×.
            if (b == LineBreakClass.QU && !Has(k, Initial)) return None;
            if (a == LineBreakClass.QU && !Has(k - 1, Final)) return None;
            // LB19a: quotation marks next to anything but East Asian characters.
            if (b == LineBreakClass.QU && (!Has(k - 1, EastAsian) || k + 1 >= _cls.Length || !EastAsianAt(k + 1))) return None;
            if (a == LineBreakClass.QU && (!Has(k, EastAsian) || k - 2 < 0 || !EastAsianAt(k - 2))) return None;
            // LB20: ÷ CB, CB ÷.
            if (a == LineBreakClass.CB || b == LineBreakClass.CB) return Allowed;
            // LB20a: (sot | BK | CR | LF | NL | SP | ZW | CB | GL) (HY | HH) × (AL | HL).
            if (a is LineBreakClass.HY or LineBreakClass.HH && AlOrHl(b)
                && At(k - 2) is null or LineBreakClass.BK or LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL or LineBreakClass.SP
                    or LineBreakClass.ZW or LineBreakClass.CB or LineBreakClass.GL)
                return None;
            // LB21: × BA, × HH, × HY, × NS, BB ×.
            if (b is LineBreakClass.BA or LineBreakClass.HH or LineBreakClass.HY or LineBreakClass.NS || a == LineBreakClass.BB) return None;
            // LB21a: HL (HY | HH) × [^HL].
            if (a is LineBreakClass.HY or LineBreakClass.HH && At(k - 2) == LineBreakClass.HL && b != LineBreakClass.HL) return None;
            // LB21b: SY × HL.
            if (a == LineBreakClass.SY && b == LineBreakClass.HL) return None;
            // LB22: × IN.
            if (b == LineBreakClass.IN) return None;
            // LB23: (AL | HL) × NU, NU × (AL | HL).
            if (AlOrHl(a) && b == LineBreakClass.NU || a == LineBreakClass.NU && AlOrHl(b)) return None;
            // LB23a: PR × (ID | EB | EM), (ID | EB | EM) × PO.
            if (a == LineBreakClass.PR && b is LineBreakClass.ID or LineBreakClass.EB or LineBreakClass.EM) return None;
            if (a is LineBreakClass.ID or LineBreakClass.EB or LineBreakClass.EM && b == LineBreakClass.PO) return None;
            // LB24: (PR | PO) × (AL | HL), (AL | HL) × (PR | PO).
            if (a is LineBreakClass.PR or LineBreakClass.PO && AlOrHl(b) || AlOrHl(a) && b is LineBreakClass.PR or LineBreakClass.PO) return None;
            // LB25: numbers with their prefixes, suffixes and punctuation.
            if (b is LineBreakClass.PO or LineBreakClass.PR)
            {
                int before = a is LineBreakClass.CL or LineBreakClass.CP ? SkipSyIsBack(k - 2) : SkipSyIsBack(k - 1);
                if (before >= 0 && C(before) == LineBreakClass.NU) return None;
            }
            if (a is LineBreakClass.PO or LineBreakClass.PR)
            {
                if (b == LineBreakClass.NU) return None;
                if (b == LineBreakClass.OP && (At(k + 1) == LineBreakClass.NU || At(k + 1) == LineBreakClass.IS && At(k + 2) == LineBreakClass.NU)) return None;
            }
            if (b == LineBreakClass.NU)
            {
                if (a is LineBreakClass.HY or LineBreakClass.IS) return None;
                int before = SkipSyIsBack(k - 1);
                if (before >= 0 && C(before) == LineBreakClass.NU) return None;
            }
            // LB26: Korean syllable blocks.
            if (a == LineBreakClass.JL && b is LineBreakClass.JL or LineBreakClass.JV or LineBreakClass.H2 or LineBreakClass.H3) return None;
            if (a is LineBreakClass.JV or LineBreakClass.H2 && b is LineBreakClass.JV or LineBreakClass.JT) return None;
            if (a is LineBreakClass.JT or LineBreakClass.H3 && b == LineBreakClass.JT) return None;
            // LB27: Korean syllable blocks with prefixes and postfixes.
            if (Hangul(a) && b == LineBreakClass.PO || a == LineBreakClass.PR && Hangul(b)) return None;
            // LB28: (AL | HL) × (AL | HL).
            if (AlOrHl(a) && AlOrHl(b)) return None;
            // LB28a: orthographic syllables of Brahmic scripts.
            if (a == LineBreakClass.AP && Aksara(k)) return None;
            if (Aksara(k - 1) && b is LineBreakClass.VF or LineBreakClass.VI) return None;
            if (a == LineBreakClass.VI && Aksara(k - 2) && (b == LineBreakClass.AK || Has(k, DottedCircle))) return None;
            if (Aksara(k - 1) && Aksara(k) && At(k + 1) == LineBreakClass.VF) return None;
            // LB29: IS × (AL | HL).
            if (a == LineBreakClass.IS && AlOrHl(b)) return None;
            // LB30: (AL | HL | NU) × [OP - East Asian], [CP - East Asian] × (AL | HL | NU).
            if (a is LineBreakClass.AL or LineBreakClass.HL or LineBreakClass.NU && b == LineBreakClass.OP && !Has(k, EastAsian)) return None;
            if (a == LineBreakClass.CP && !Has(k - 1, EastAsian) && b is LineBreakClass.AL or LineBreakClass.HL or LineBreakClass.NU) return None;
            // LB30a: regional indicators pair up.
            if (a == LineBreakClass.RI && b == LineBreakClass.RI)
            {
                int run = 0;
                for (int j = k - 1; j >= 0 && C(j) == LineBreakClass.RI; j--) run++;
                return run % 2 == 1 ? None : Allowed;
            }
            // LB30b: EB × EM, [Extended_Pictographic & Cn] × EM.
            if (b == LineBreakClass.EM && (a == LineBreakClass.EB || Has(k - 1, Pictographic))) return None;
            // LB31: break everywhere else.
            return Allowed;
        }
    }
}
