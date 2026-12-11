using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Gpx;

/// <summary>JSON text for the hand-built diagnostics and evidence lines the backends write (environment facts, GPX_DIAG,
/// GPX_FRAME). Escaping is System.Text.Json's, so the output always parses (no reflection, Native AOT safe).</summary>
internal static class JsonText
{
    /// <summary>The JSON string literal for <paramref name="s"/>, or <c>null</c>. Quotes, backslashes and control characters are
    /// escaped; other text, non-ASCII included, is kept as is. A lone surrogate becomes U+FFFD, since JSON text is UTF-8.</summary>
    internal static string Quote(string? s) =>
        s is null ? "null" : "\"" + JsonEncodedText.Encode(ValidUtf16(s), JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value + "\"";

    /// <summary>One flat JSON object with these string members in order (a null value is written as <c>null</c>).</summary>
    internal static string Object(IEnumerable<KeyValuePair<string, string?>> members)
    {
        var sb = new StringBuilder("{");
        foreach (var (key, value) in members)
        {
            if (sb.Length > 1) sb.Append(',');
            sb.Append(Quote(key)).Append(':').Append(Quote(value));
        }
        return sb.Append('}').ToString();
    }

    static string ValidUtf16(string s)
    {
        foreach (char c in s)
            if (char.IsSurrogate(c)) return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(s));   // lone surrogates -> U+FFFD
        return s;
    }
}
