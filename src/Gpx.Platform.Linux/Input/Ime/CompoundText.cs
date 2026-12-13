// COMPOUND_TEXT decoder (X11 Compound Text Encoding, ISO 2022 based). XIM servers send preedit and commit strings in
// COMPOUND_TEXT unless the encoding negotiation picked something else (upstream uses the xim-ctext crate for the same job). Handles the
// designations real servers emit: ASCII/ISO 8859-x halves, JIS X 0201, the 94x94 sets GB 2312, JIS X 0208 and KS C 5601 (decoded through
// their EUC forms with glibc), UTF-8 segments (ESC % G … ESC % @) and extended segments (iso10646-1, utf-8,
// big5-0, gbk-0, …). Unknown sets decode to U+FFFD instead of guessing.
using System.Text;

namespace Gpx.Platform.Linux.Input.Ime;

internal static class CompoundText
{
    enum Set { Ascii, Latin, Kana, Euc, None }
    readonly record struct Charset(Set Kind, int Page = 0);

    static Charset Latin(char final) => final switch
    {
        'A' => new(Set.Latin), 'B' => new(Set.Latin, 28592), 'C' => new(Set.Latin, 28593), 'D' => new(Set.Latin, 28594),
        'L' => new(Set.Latin, 28595), 'G' => new(Set.Latin, 28596), 'F' => new(Set.Latin, 28597), 'H' => new(Set.Latin, 28598),
        'M' => new(Set.Latin, 28599), 'b' => new(Set.Latin, 28605), 'T' => new(Set.Latin, 874), _ => new(Set.None),
    };

    static Charset Multi(char final) => final switch
    {
        'A' => new(Set.Euc, 936),   // GB 2312 (EUC-CN ⊂ GBK)
        'B' => new(Set.Euc, 51932), // JIS X 0208 (EUC-JP)
        'C' => new(Set.Euc, 51949), // KS C 5601 (EUC-KR)
        _ => new(Set.None),
    };

    /// <summary>Decodes COMPOUND_TEXT bytes to a string.</summary>
    public static string Decode(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder(b.Length);
        var gl = new Charset(Set.Ascii);
        var gr = new Charset(Set.Latin);
        using var decoder = new CompoundTextDecoder();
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
                if (inter.Length == 1 && inter[0] == (byte)'(') gl = final is 'B' or 'J' ? new(Set.Ascii) : final == 'I' ? new(Set.Kana) : new(Set.None);
                else if (inter.Length == 1 && inter[0] == (byte)')') gr = final == 'I' ? new(Set.Kana) : new(Set.None);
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
                    int page = name switch
                    {
                        "big5-0" => 950, "gbk-0" => 936,
                        "gb18030-0" => 54936, "koi8-r" => 20866, "koi8-u" => 21866,
                        _ when name.StartsWith("iso8859-", StringComparison.Ordinal) && int.TryParse(name.AsSpan(8), out var n) && n is > 1 and <= 16 => 28590 + n,
                        _ => 0,
                    };
                    if (page != 0) decoder.Append(sb, page, data);
                    else if (name == "iso10646-1") sb.Append(Encoding.BigEndianUnicode.GetString(data));
                    else if (name == "utf-8") sb.Append(Encoding.UTF8.GetString(data));
                    else sb.Append('\uFFFD');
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
                    if (set.Page == 0) sb.Append((char)two[0]);
                    else decoder.Append(sb, set.Page, two[..1]);
                    i++; break;
                case Set.Kana:
                {
                    int v = c & 0x7F;
                    sb.Append(v is >= 0x21 and <= 0x5F ? (char)(0xFF61 + v - 0x21) : '\uFFFD'); i++; break;
                }
                case Set.Euc:
                    if (i + 1 >= b.Length) { sb.Append('\uFFFD'); i++; break; }
                    two[0] = (byte)(b[i] | 0x80); two[1] = (byte)(b[i + 1] | 0x80);
                    decoder.Append(sb, set.Page, two);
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
