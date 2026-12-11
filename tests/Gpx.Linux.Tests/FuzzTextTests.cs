using System.Text;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Input.Ime;
using Gpx.Platform.Linux.Wayland.Input;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// Fuzzing of the Linux clipboard and IME text parsers (R12-FUZZ): text/uri-list from drag sources, COMPOUND_TEXT from XIM servers,
// clipboard offers from other Wayland clients. Contract: a result for any input, never an exception or a hang.
static class FuzzTextTests
{
    static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);

    public static void Register(TestRegistry t) => t.Group("fuzz", t =>
    {
        t.Test("uri-list: ParsePaths takes any text, and reads back every absolute path Build writes", () =>
            Prop.ForAll(g =>
            {
                var paths = g.List(0, 4, g => "/" + string.Join('/', g.List(1, 3, g => g.Pick("", "😀", "\uFFFD") + g.String(1, 8, "ab %#?:\r\n\t/é€\\\u2028"))));
                string list = UriList.Build(paths);
                return (Paths: paths, List: g.Chance(0.5) ? list
                    : Encoding.UTF8.GetString(Fuzz.Mutate(g, Encoding.UTF8.GetBytes(list + g.Pick("file:%", "file://", "file:%E9%", "FILE:///%ZZ", "#x\r\n", "file:/%F0%9F")))));
            }, c =>
            {
                var back = Fuzz.NoThrow(Fuzz.Run(() => UriList.ParsePaths(c.List), Hang), 64L * c.List.Length + 65536, "ParsePaths")!;
                if (c.List == UriList.Build(c.Paths)) Assert.SequenceEqual(c.Paths, back, "Build then ParsePaths");
            }, cases: 400, seed: 0x52313246555a5a50));

        t.Test("compound-text: Decode takes any bytes, and reads back what Encode writes", () =>
            Prop.ForAll(g =>
            {
                string text = g.String(0, 12, "aé\t\n日本€Ω\u0080") + g.Pick("", "😀");
                byte[] seed = g.Pick(CompoundText.Encode(text), [0x1B, 0x24, 0x28, 0x41, 0x56, 0x50], [0x1B, 0x29, 0x49, 0xB1],
                    [0x1B, 0x25, 0x2F, 0x31, 0x80, 0x8F, .. "iso10646-1\x02"u8, 0x65, 0xE5, 0x67, 0x2C], [0x61, 0x1B, 0x2D, 0x46, 0xD9]);
                return (Text: text, Bytes: g.Chance(0.2) ? seed : g.Chance(0.2) ? Fuzz.Bytes(g, g.Int(0, 64)) : Fuzz.Mutate(g, seed));
            }, c =>
            {
                Fuzz.NoThrow(Fuzz.Run(() => CompoundText.Decode(c.Bytes), Hang), 1024L * c.Bytes.Length + 65536, "CompoundText.Decode");
                Assert.Equal(c.Text, CompoundText.Decode(CompoundText.Encode(c.Text)), "Encode then Decode");
            }, cases: 600, seed: 0x52313246555a5a51));

        t.Test("wayland-mime: Decode takes any MIME type and bytes and gives an image or text item", () =>
            Prop.ForAll(g => (Mime: g.Pick("text/plain;charset=utf-8", "UTF8_STRING", "image/png", " IMAGE/GIF ", "image/svg+xml", g.String(0, 16)),
                Bytes: Fuzz.Bytes(g, g.Int(0, 64))), c =>
            {
                var item = Fuzz.NoThrow(Fuzz.Run(() => WaylandMime.Decode(c.Mime, c.Bytes), Hang), 64L * c.Bytes.Length + 65536, "WaylandMime.Decode")!;
                Assert.Equal(1, item.Entries.Count, "one entry");
            }, cases: 200, seed: 0x52313246555a5a52));
    });
}
