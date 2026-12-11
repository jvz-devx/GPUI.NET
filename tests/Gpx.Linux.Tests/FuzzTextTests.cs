using System.Text;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.DBus;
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

        // Decode runs on the connection's reader thread for every message a bus peer sends, ReadBody in the handlers. Both run here on
        // a 1 MB stack, the smallest a platform gives a thread.
        t.Test("dbus: Decode and ReadBody return a message or throw DBusProtocolException for any damage to a valid message", () =>
            Prop.ForAll(DBusCase, c =>
            {
                var o = Fuzz.Run(() => { var m = DBusMessage.Decode(c.Bytes); m.ReadBody(); return m; }, Hang, stackSize: 1 << 20);
                if (o.Error is DBusProtocolException) return;
                if (c.Bytes.Length < 16 && o.Error is ArgumentException) return; // FrameLength's precondition; ReadMessage reads 16 first
                Fuzz.NoThrow(o, 64L * c.Bytes.Length + (1 << 20), "Decode/ReadBody");
            }, cases: 500, seed: 0x52313246555a5a53));
    });

    // R12-FUZZ DBusReader.ReadVariant: a variant may hold a variant, and nothing limited the nesting, so a header field or body of
    // nested variants (3 bytes a level) recursed until the stack overflowed and took the process down.
    public static void Regressions(TestRegistry t) => t.Group("regress", t =>
        t.Test("dbus-variant-depth: variants nested past 64 levels throw DBusProtocolException, 64 levels decode", () =>
        {
            static void Check((int Depth, bool Header) c)
            {
                var bytes = NestedVariantMessage(c.Depth, c.Header);
                var o = Fuzz.Run(() => { var m = DBusMessage.Decode(bytes); m.ReadBody(); return m; }, Hang, stackSize: 1 << 20);
                if (c.Depth <= 64) Fuzz.NoThrow(o, 64L * bytes.Length + (1 << 20), $"{c.Depth} levels");
                else Assert.True(o.Error is DBusProtocolException, $"{c.Depth} levels: {o.Error?.GetType().Name ?? "decoded"}");
            }
            // Depths a 1 MB stack survives without the limit, so the property fails rather than crashes when the limit is gone.
            Prop.ForAll(g => (Depth: g.Chance(0.3) ? g.Int(1, 64) : g.Int(65, 1000), Header: g.Bool()), Check, cases: 40, seed: 0x52313246555a5a54);
            Check((200_000, false)); Check((200_000, true)); // 600 KB of message overflowed the stack
        }));

    // A method call whose body (signature "v") or an unknown header field (code 200, which Decode must skip) is `depth` nested
    // variants, the innermost holding a byte.
    static byte[] NestedVariantMessage(int depth, bool header)
    {
        var nested = new List<byte>();
        for (int i = 1; i < depth; i++) nested.AddRange([1, (byte)'v', 0]);
        nested.AddRange([1, (byte)'y', 0, 42]);
        var m = DBusMessage.MethodCall("org.example.D", "/p", "org.example.I", "M");
        if (!header) { m.Signature = "v"; m.Body = [.. nested]; return m.Encode(1); }
        var plain = m.Encode(1);
        int fieldsLen = BitConverter.ToInt32(plain, 12), fieldsEnd = 16 + fieldsLen;
        var b = new List<byte>(plain[..fieldsEnd]);
        b.AddRange(new byte[(8 - fieldsEnd % 8) % 8]);
        b.Add(200);
        b.AddRange(nested);
        var result = new byte[(b.Count + 7) / 8 * 8];
        b.CopyTo(result);
        BitConverter.GetBytes(b.Count - 16).CopyTo(result, 12);
        return result;
    }

    readonly record struct BytesCase(byte[] Bytes)
    {
        public override string ToString() => $"{Bytes.Length} bytes: {Convert.ToHexString(Bytes.AsSpan(0, Math.Min(Bytes.Length, 160)))}";
    }

    static BytesCase DBusCase(Gen g)
    {
        var (sig, value) = g.Int(0, 5) switch
        {
            0 => ("s", (object)"hi"),
            1 => ("a{sv}", new Dictionary<string, DBusVariant> { ["k"] = DBusVariant.Of(1u), ["n"] = new("v", DBusVariant.Of("x")) }),
            2 => ("(iu)", new object[] { -1, 7u }),
            3 => ("av", new object[] { DBusVariant.Of(true), DBusVariant.Of(new byte[] { 1, 2, 3 }), new DBusVariant("ao", new object[] { new ObjectPath("/a") }) }),
            4 => ("aay", new object[] { new byte[] { 1 }, new byte[] { 2, 3 } }),
            _ => ("a(sa{sv})", new object[] { new object[] { "x", new Dictionary<string, DBusVariant>() } }),
        };
        var m = g.Bool() ? DBusMessage.MethodCall("org.example.D", "/org/example/O", "org.example.I", "M", sig, value)
            : DBusMessage.Signal("/a", "b.c", "D", sig, value);
        if (g.Chance(0.3)) m.Sender = ":1.42";
        var bytes = m.Encode((uint)g.Int(1, int.MaxValue));
        if (g.Chance(0.1)) return new(bytes);
        return new(g.Chance(0.15) ? [.. bytes.AsSpan(0, 16), .. Fuzz.Bytes(g, g.Int(0, 200))] : Fuzz.Mutate(g, bytes, maxSteps: 3));
    }
}
