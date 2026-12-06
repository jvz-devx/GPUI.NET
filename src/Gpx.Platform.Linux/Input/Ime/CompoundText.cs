// Lane L3 (IME5): COMPOUND_TEXT decoder (X11 Compound Text Encoding, ISO 2022 based). XIM servers send preedit and commit strings in
// COMPOUND_TEXT unless the encoding negotiation picked something else (upstream uses the xim-ctext crate for the same job). Handles the
// designations real servers emit: ASCII/ISO 8859-x halves, JIS X 0201, the 94x94 sets GB 2312, JIS X 0208 and KS C 5601 (decoded through
// their EUC forms with the in-box code-pages provider), UTF-8 segments (ESC % G … ESC % @) and extended segments (iso10646-1, utf-8,
// big5-0, gbk-0, …). Unknown sets decode to U+FFFD instead of guessing.
using System.Text;

namespace Gpx.Platform.Linux.Input.Ime;

internal static class CompoundText
{
    enum Set { Ascii, Latin, Kana, Euc, None }
    readonly record struct Charset(Set Kind, Encoding? Encoding);

    static int s_registered;
    static Encoding? Get(int codePage, int fallback = 0)
    {
        if (Interlocked.Exchange(ref s_registered, 1) == 0) Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(codePage, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return fallback != 0 ? Get(fallback) : null; }
    }

    static Charset Latin(char final) => final switch
    {
        'A' => new(Set.Latin, Encoding.Latin1), 'B' => new(Set.Latin, Get(28592)), 'C' => new(Set.Latin, Get(28593)), 'D' => new(Set.Latin, Get(28594)),
        'L' => new(Set.Latin, Get(28595)), 'G' => new(Set.Latin, Get(28596)), 'F' => new(Set.Latin, Get(28597)), 'H' => new(Set.Latin, Get(28598)),
        'M' => new(Set.Latin, Get(28599)), 'b' => new(Set.Latin, Get(28605)), 'T' => new(Set.Latin, Get(874)), _ => new(Set.None, null),
    };

    static Charset Multi(char final) => final switch
    {
        'A' => new(Set.Euc, Get(936)),          // GB 2312 (EUC-CN ⊂ GBK)
        'B' => new(Set.Euc, Get(51932, 20932)), // JIS X 0208 (EUC-JP)
        'C' => new(Set.Euc, Get(51949, 949)),   // KS C 5601 (EUC-KR)
        _ => new(Set.None, null),
    };

    /// <summary>Decodes COMPOUND_TEXT bytes to a string.</summary>
    public static string Decode(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder(b.Length);
        var gl = new Charset(Set.Ascii, null);
        var gr = new Charset(Set.Latin, Encoding.Latin1);
        int i = 0;
        Span<byte> two = stackalloc byte[2];
        while (i < b.Length)
        {
            byte c = b[i];
            if (c == 0x1B)
            {
                i++;
                // intermediates 0x20-0x2F, then a final 0x30-0x7E
                int interStart = i;
                while (i < b.Length && b[i] is >= 0x20 and <= 0x2F) i++;
                if (i >= b.Length) break;
                var inter = b[interStart..i];
                char final = (char)b[i++];
                if (inter.Length == 1 && inter[0] == (byte)'(') gl = final is 'B' or 'J' ? new(Set.Ascii, null) : final == 'I' ? new(Set.Kana, null) : new(Set.None, null);
                else if (inter.Length == 1 && inter[0] == (byte)')') gr = final == 'I' ? new(Set.Kana, null) : new(Set.None, null);
                else if (inter.Length == 1 && inter[0] == (byte)'-') gr = Latin(final);
                else if (inter.Length == 1 && inter[0] == (byte)'$') gl = Multi(final);                       // ESC $ A (old form)
                else if (inter.Length == 2 && inter[0] == (byte)'$' && inter[1] == (byte)'(') gl = Multi(final);
                else if (inter.Length == 2 && inter[0] == (byte)'$' && inter[1] == (byte)')') gr = Multi(final);
                else if (inter.Length == 1 && inter[0] == (byte)'%' && final == 'G')
                {
                    // UTF-8 until ESC % @ (or the end)
                    int rel = b[i..].IndexOf("\x1B%@"u8);
                    int end = rel < 0 ? b.Length : i + rel;
                    sb.Append(Encoding.UTF8.GetString(b[i..end]));
                    i = rel < 0 ? b.Length : end + 3;
                }
                else if (inter.Length == 2 && inter[0] == (byte)'%' && inter[1] == (byte)'/' && i + 2 <= b.Length)
                {
                    // Extended segment: ESC % / F M L name STX data, M L = length of name+STX+data.
                    int len = ((b[i] & 0x7F) << 7) | (b[i + 1] & 0x7F);
                    i += 2;
                    int segEnd = Math.Min(b.Length, i + len);
                    int stx = b[i..segEnd].IndexOf((byte)0x02);
                    if (stx < 0) { sb.Append('\uFFFD'); i = segEnd; continue; }
                    string name = Encoding.ASCII.GetString(b.Slice(i, stx)).ToLowerInvariant();
                    var data = b[(i + stx + 1)..segEnd];
                    Encoding? enc = name switch
                    {
                        "iso10646-1" => Encoding.BigEndianUnicode, "utf-8" => Encoding.UTF8, "big5-0" => Get(950), "gbk-0" => Get(936),
                        "gb18030-0" => Get(54936), "koi8-r" => Get(20866), "koi8-u" => Get(21866),
                        _ when name.StartsWith("iso8859-", StringComparison.Ordinal) && int.TryParse(name.AsSpan(8), out var n) && n is > 1 and <= 16 => Get(28590 + n),
                        _ => null,
                    };
                    sb.Append(enc is null ? "\uFFFD" : enc.GetString(data));
                    i = segEnd;
                }
                // other escapes: ignored (unsupported control sequences carry no text)
                continue;
            }
            if (c is 0x09 or 0x0A) { sb.Append((char)c); i++; continue; }
            if (c < 0x20 || c is >= 0x80 and < 0xA0) { i++; continue; } // other C0/C1 controls are not text
            bool isGr = c >= 0xA0;
            var set = isGr ? gr : gl;
            if (!isGr && c == 0x20) { sb.Append(' '); i++; continue; }
            switch (set.Kind)
            {
                case Set.Ascii: sb.Append((char)c); i++; break;
                case Set.Latin:
                    two[0] = (byte)(c | 0x80);
                    sb.Append(set.Encoding is { } le ? le.GetString(two[..1]) : "\uFFFD"); i++; break;
                case Set.Kana:
                {
                    int v = c & 0x7F;
                    sb.Append(v is >= 0x21 and <= 0x5F ? (char)(0xFF61 + v - 0x21) : '\uFFFD'); i++; break;
                }
                case Set.Euc:
                    if (i + 1 >= b.Length) { sb.Append('\uFFFD'); i++; break; }
                    two[0] = (byte)(b[i] | 0x80); two[1] = (byte)(b[i + 1] | 0x80);
                    sb.Append(set.Encoding is { } me ? me.GetString(two) : "\uFFFD");
                    i += 2; break;
                default: sb.Append('\uFFFD'); i++; break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Encodes text as COMPOUND_TEXT the simple way (Latin-1 where possible, else one UTF-8 segment). Tests and fake servers.</summary>
    public static byte[] Encode(string text)
    {
        bool latin = true;
        foreach (char ch in text) if (ch > 0xFF || ch is < (char)0x20 and not '\t' and not '\n' || ch is >= (char)0x7F and < (char)0xA0) { latin = false; break; }
        if (latin) return Encoding.Latin1.GetBytes(text);
        var utf8 = Encoding.UTF8.GetBytes(text);
        var r = new byte[utf8.Length + 6];
        r[0] = 0x1B; r[1] = (byte)'%'; r[2] = (byte)'G';
        utf8.CopyTo(r, 3);
        r[^3] = 0x1B; r[^2] = (byte)'%'; r[^1] = (byte)'@';
        return r;
    }
}
