using System.Text.Json.Serialization;
using Gpx.Testing;

namespace Gpx.Core.Tests;

sealed record FuzzMeta(string? Name, int[]? Ids, Dictionary<string, string>? Tags);

[JsonSerializable(typeof(FuzzMeta))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int[]))]
internal sealed partial class FuzzClipboardJson : JsonSerializerContext;

// Fuzzing of the clipboard model's parsers (R12-FUZZ): metadata JSON comes from other processes, MIME types from the platform.
static class FuzzClipboardTests
{
    public static void Register(TestRegistry t) => t.Group("fuzz", t =>
    {
        t.Test("clipboard-metadata: MetadataJson returns a value or default for any metadata text", () =>
            Prop.ForAll(MetadataText, meta =>
            {
                var s = new ClipboardString("t", meta);
                Call(() => s.MetadataJson(FuzzClipboardJson.Default.FuzzMeta), "FuzzMeta");
                Call(() => s.MetadataJson(FuzzClipboardJson.Default.String), "string");
                Call(() => s.MetadataJson(FuzzClipboardJson.Default.Int32Array), "int[]");
            }, cases: 600, seed: 0x52313246555a5a40));

        t.Test("clipboard-mime: FromMimeType reads every format's own type in any case and spacing, and nothing else throws", () =>
            Prop.ForAll(g => g.Chance(0.5)
                ? g.String(0, 3, " \t") + Case(g, g.Pick([.. ImageFormats.All]).MimeType()) + g.String(0, 3, " \t")
                : g.String(0, 24, "image/pngjpegsvg+xml;= \tİıß\uD800"), mime =>
            {
                ImageFormat? format = null;
                try { format = ImageFormats.FromMimeType(mime); }
                catch (Exception e) { throw new AssertionException($"FromMimeType threw {e.GetType().Name}: {e.Message}"); }
                var own = ImageFormats.All.Where(f => string.Equals(f.MimeType(), mime.Trim(), StringComparison.OrdinalIgnoreCase)).Cast<ImageFormat?>().FirstOrDefault();
                if (own is not null) Assert.Equal(own, format, "a format's own MIME type");
            }, cases: 400, seed: 0x52313246555a5a41));
    });

    static void Call<T>(Func<T> parse, string type)
    {
        try { parse(); }
        catch (Exception e) { throw new AssertionException($"MetadataJson<{type}> threw {e.GetType().Name}: {e.Message}"); }
    }

    static string Case(Gen g, string s) => string.Concat(s.Select(c => g.Bool() ? char.ToUpperInvariant(c) : c));

    // Valid documents for the three types, then damaged: raw and escaped lone surrogates, deep nesting, huge numbers, cut text.
    static string MetadataText(Gen g)
    {
        string doc = g.Int(0, 3) switch
        {
            0 => """{"Name":"a","Ids":[1,2,3],"Tags":{"k":"v"}}""",
            1 => "\"text\"",
            2 => "[1,2,3]",
            _ => g.String(0, 30, "{}[]\":,0123456789.eE+-truefalsnul \\u"),
        };
        for (int s = g.Int(0, 3); s > 0 && doc.Length > 0; s--)
        {
            int at = g.Int(0, doc.Length);
            doc = g.Int(0, 6) switch
            {
                0 => doc.Insert(at, g.Pick("\\uD800", "\\uDC00", "\\uD83D\\u0041", "\\u0000", "\\x", "\\")),
                1 => doc.Insert(at, g.Pick("\uD800", "\uDC00", "\0", "\u2028")),
                2 => new string('[', g.Pick(63, 64, 65, 1000)) + doc,
                3 => doc.Insert(at, g.Pick("1e400", "-0", "99999999999999999999", "1.7976931348623157e309", "NaN")),
                4 => doc[..at],
                5 => doc.Insert(at, g.Pick(",", "}", "]", "\"", "{\"Name\":", "{\"Ids\":[")),
                _ => doc.Replace("\"a\"", g.Pick("1", "[]", "{}", "null", "true")),
            };
        }
        return doc;
    }
}
