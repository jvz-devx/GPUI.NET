using System.Text;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.DBus;
using Gpx.Platform.Linux.Input.Ime;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// Fuzzing of the remaining Linux readers (R12-FUZZ): the D-Bus SASL exchange and address strings (a bus peer writes the SASL lines,
// the environment the address), XIM server messages, and cursor theme settings and index.theme files. Contract: the documented
// exception or a result, never another exception or a hang.
static class FuzzReaderTests
{
    static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);

    public static void Register(TestRegistry t) => t.Group("fuzz", t =>
    {
        t.Test("dbus-sasl: Authenticate returns the server GUID or throws DBusAuthException or IOException for any server lines", () =>
            Prop.ForAll(g =>
            {
                string[] lines = ["OK 1234deadbeef", "OK", "DATA", "DATA 6162", "REJECTED EXTERNAL", "REJECTED", "ERROR", "ERROR \"x\"",
                    "AGREE_UNIX_FD", "", "OK " + new string('a', 16000), "BEGIN"];
                var sb = new StringBuilder();
                for (int i = g.Int(0, 6); i > 0; i--) sb.Append(g.Pick(lines)).Append(g.Pick("\r\n", "\n", "\r", ""));
                var bytes = Encoding.Latin1.GetBytes(sb.ToString());
                if (g.Chance(0.3)) bytes = Fuzz.Mutate(g, bytes);
                if (g.Chance(0.05)) bytes = [.. Enumerable.Repeat((byte)'A', g.Int(16380, 20000))];
                return new BytesInput(bytes);
            }, c =>
            {
                var o = Fuzz.Run(() => DBusConnection.Authenticate(new ScriptedStream(c.Bytes), "1000"), Hang);
                if (o.Error is DBusAuthException or IOException) return;
                var guid = Fuzz.NoThrow(o, 64L * c.Bytes.Length + (1 << 20), "Authenticate")!;
                Assert.False(guid.Contains('\n'), "GUID is one line");
            }, cases: 400, seed: 0x52313246555a5a80));

        t.Test("dbus-address: Parse decodes a %-escape only as two hex digits and throws FormatException for an address it cannot read", () =>
            Prop.ForAll(g => g.Chance(0.2) ? g.String(0, 40, "/ab%0123456789aAfFgG \t=,;:")
                : string.Join(g.Pick(";", ";;", ","), g.List(1, 3, g => g.Pick("unix", "tcp", "", "launchd", "unix:tmpdir") + g.Pick(":", "", "::") +
                    string.Join(",", g.List(0, 3, g => g.Pick("path", "abstract", "guid", "", "=") + g.Pick("=", "", "==") +
                        string.Concat(g.List(0, 4, g => g.Chance(0.5) ? g.Pick(AddressEscapes) : g.String(0, 4, "/ab%09aFG\u00e9\uD800 =,;:"))))))), address =>
            {
                var o = Fuzz.Run(() => DBusAddressEntry.Parse(address), Hang);
                var expected = ExpectedAddress(address);
                if (o.Error is FormatException)
                {
                    Assert.Null(expected, $"'{address}' threw {o.Error.Message}");
                    return;
                }
                var entries = Fuzz.NoThrow(o, 64L * address.Length + 65536, "DBusAddressEntry.Parse")!;
                Assert.NotNull(expected, $"'{address}' parsed, though an escape is not two hex digits or an entry has no transport or value");
                Assert.Equal(expected!.Count, entries.Count, "entries");
                for (int i = 0; i < entries.Count; i++)
                {
                    Assert.Equal(expected[i].Transport, entries[i].Transport, "transport");
                    Assert.SequenceEqual(expected[i].Keys.OrderBy(k => k.Key, StringComparer.Ordinal), entries[i].Keys.OrderBy(k => k.Key, StringComparer.Ordinal), $"'{address}' keys");
                    _ = entries[i].UnixSocket;
                }
            }, cases: 600, seed: 0x52313246555a5a81));

        t.Test("xim: Receive takes any server message in any phase and never throws", () =>
            Prop.ForAll(g => (Ready: g.Bool(), Messages: g.List(1, 8, XimServerMessage)), c =>
            {
                var o = Fuzz.Run(() =>
                {
                    var client = new XimClient(_ => { }, "@server=fuzz");
                    client.Start();
                    IImeContext? context = null;
                    if (c.Ready)
                    {
                        foreach (var m in Handshake().Take(4)) client.Receive(m);
                        context = client.CreateContext(0x1234, new NullSink());
                        context.FocusIn();
                        client.Receive(Handshake().Last());
                        Assert.True(context.IsReady, "handshake reaches a ready context");
                    }
                    else context = client.CreateContext(0x1234, new NullSink());
                    foreach (var m in c.Messages)
                    {
                        client.Receive(m.Bytes);
                        context.ProcessKey(new ImeKey(true, 38, 0, 'a', 0, 0x1234));
                    }
                    return client.State;
                }, Hang);
                Fuzz.NoThrow(o, 1L << 24, "XimClient.Receive");
            }, cases: 500, seed: 0x52313246555a5a82));

        t.Test("cursor-theme: settings, resources and the Inherits= search take any text and terminate", () =>
            Prop.ForAll(g =>
            {
                string Text() => g.String(0, 24, "ab=:;, \n\t[]#Icon Theme\u00e9.-0123456789");
                var themes = new Dictionary<string, string>();
                string[] names = ["default", "a", "b", "c", "d", "Adwaita", "", ".", ".."];
                foreach (var n in names)
                    if (g.Chance(0.7))
                        themes["/icons/" + n + "/index.theme"] = g.Pick("", "[Icon Theme]\n", "[Other]\n") +
                            g.Pick("Inherits=", "Inherits = ", "Inherits", "InheritsX=", "") +
                            string.Join(g.Pick(",", ";", " ", ", "), g.List(0, 5, g => g.Pick(names))) + g.Pick("", "\n", "\r\n") + (g.Chance(0.2) ? Text() : "");
                var files = new HashSet<string>(names.Where(_ => g.Chance(0.2)).Select(n => "/icons/" + n + "/cursors/left_ptr"));
                var env = new Dictionary<string, string?>
                {
                    ["XCURSOR_THEME"] = g.Chance(0.5) ? g.Pick(names) : null,
                    ["XCURSOR_SIZE"] = g.Chance(0.5) ? g.Pick("24", "0", "-1", "99999999999", " 32 ", "1e3", "abc", int.MaxValue.ToString()) : null,
                    ["XCURSOR_PATH"] = g.Chance(0.5) ? g.Pick("/icons", "/icons:", ":::", "~/x:/icons", "") : null,
                    ["HOME"] = g.Chance(0.8) ? "/home/u" : null,
                };
                string resources = string.Join("\n", g.List(0, 4, g => g.Pick("Xcursor.theme", "Xcursor.size", "Xft.dpi", "x", "") +
                    g.Pick(":", ":\t", "", "::") + g.Pick("96", "Infinity", "NaN", "-96", "1e308", "abc", "b", "0", Text())));
                return (Themes: themes, Files: files, Env: env, Resources: g.Chance(0.8) ? resources : null, W: g.Pick(0, -1, 1920, int.MaxValue), H: g.Pick(0, 1080, int.MinValue));
            }, c =>
            {
                var o = Fuzz.Run(() =>
                {
                    var s = XcursorTheme.Resolve(k => c.Env.GetValueOrDefault(k), c.Resources, c.W, c.H);
                    Assert.True(s.Size > 0, $"size {s.Size} from {s.SizeSource}");
                    var dirs = XcursorTheme.SearchPath(k => c.Env.GetValueOrDefault(k));
                    var dirsWithIcons = dirs.Append("/icons").ToArray();
                    var path = XcursorTheme.FindCursorFile(s.Theme, XcursorTheme.DefaultName, dirsWithIcons, c.Files.Contains, p => c.Themes.GetValueOrDefault(p));
                    Assert.True(path is null || c.Files.Contains(path), $"found {path}");
                    return path;
                }, Hang);
                Fuzz.NoThrow(o, 1L << 24, "cursor theme");
            }, cases: 400, seed: 0x52313246555a5a83));
    });

    static readonly string[] AddressEscapes = ["%41", "%e9", "%2F", "%2f", "%00", "%FF", "% a", "%a ", "%\ta", "%4", "%", "%zz", "%+1", "%-1", "%0x", "%%41"];

    // The address split as DBusAddressEntry documents it (';' between entries, "transport:key=value,..."), with a value's '%'
    // decoding only when two ASCII hex digits follow, as libdbus requires. Null when Parse must throw FormatException.
    static List<(string Transport, Dictionary<string, string> Keys)>? ExpectedAddress(string address)
    {
        var list = new List<(string, Dictionary<string, string>)>();
        foreach (var part in address.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) return null;
            var keys = new Dictionary<string, string>();
            foreach (var kv in part[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = kv.IndexOf('=');
                if (eq <= 0 || Unescaped(kv[(eq + 1)..]) is not { } value) return null;
                keys[kv[..eq]] = value;
            }
            list.Add((part[..colon], keys));
        }
        return list;

        static string? Unescaped(string value)
        {
            const string Hex = "0123456789abcdefABCDEF";
            var bytes = new List<byte>();
            var run = new StringBuilder();
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != '%') { run.Append(value[i]); continue; }
                if (i + 2 >= value.Length || !Hex.Contains(value[i + 1]) || !Hex.Contains(value[i + 2])) return null;
                bytes.AddRange(Encoding.UTF8.GetBytes(run.ToString()));
                run.Clear();
                bytes.Add((byte)(Hex.IndexOf(char.ToLowerInvariant(value[i + 1])) * 16 + Hex.IndexOf(char.ToLowerInvariant(value[i + 2]))));
                i += 2;
            }
            bytes.AddRange(Encoding.UTF8.GetBytes(run.ToString()));
            return Encoding.UTF8.GetString([.. bytes]);
        }
    }

    readonly record struct BytesInput(byte[] Bytes)
    {
        public override string ToString() => $"{Bytes.Length} bytes: {Encoding.Latin1.GetString(Bytes.AsSpan(0, Math.Min(Bytes.Length, 160)))}";
    }

    readonly record struct XimInput(byte[] Bytes)
    {
        public override string ToString() => Convert.ToHexString(Bytes.AsSpan(0, Math.Min(Bytes.Length, 80)));
    }

    // Reads come from a fixed script, writes go nowhere: the server side of a SASL exchange.
    sealed class ScriptedStream(byte[] script) : Stream
    {
        int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(count, script.Length - _pos);
            Array.Copy(script, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { }
    }

    sealed class NullSink : IImeContextSink
    {
        public void Preedit(string text, int caretChars, bool commitOnFocusLoss = false) { }
        public void Commit(string text) { }
        public void Passthrough(in ImeKey key) { }
    }

    static void Attr(XimWriter w, ushort id, ushort type, string name) =>
        w.U16(id).U16(type).U16(name.Length).Bytes(Encoding.ASCII.GetBytes(name)).Pad4();

    static byte[] Msg(byte op, Action<XimWriter> body) { var w = new XimWriter(); body(w); return XimWriter.Message(op, w.ToArray()); }

    // A server's replies from CONNECT_REPLY to CREATE_IC_REPLY (IC 7), the same steps a real server takes.
    static IEnumerable<byte[]> Handshake()
    {
        yield return Msg(XimOp.ConnectReply, w => w.U16(1).U16(0));
        yield return Msg(XimOp.OpenReply, w =>
        {
            var im = new XimWriter();
            Attr(im, 5, Xim.TypeStyles, Xim.QueryInputStyle);
            var ic = new XimWriter();
            Attr(ic, 10, Xim.TypeCard32, Xim.InputStyle); Attr(ic, 11, Xim.TypeWindow, Xim.ClientWindow); Attr(ic, 12, Xim.TypeWindow, Xim.FocusWindow);
            Attr(ic, 13, Xim.TypeNested, Xim.PreeditAttributes); Attr(ic, 14, Xim.TypePoint, Xim.SpotLocation);
            w.U16(1).U16(im.Length).Bytes(im.ToArray()).U16(ic.Length).U16(0).Bytes(ic.ToArray());
        });
        yield return Msg(XimOp.EncodingNegotiationReply, w => w.U16(1).U16(0).U16(0).U16(0));
        yield return Msg(XimOp.GetImValuesReply, w =>
        {
            var value = new XimWriter().U16(1).U16(0).U32(0x402).ToArray();
            w.U16(1).U16(4 + value.Length).U16(5).U16(value.Length).Bytes(value);
        });
        yield return Msg(XimOp.CreateIcReply, w => w.U16(1).U16(7));
    }

    // A valid server message for any phase, then damaged: fields set to edge values, cut, or bytes mutated with the length word kept
    // or broken.
    static XimInput XimServerMessage(Gen g)
    {
        byte[] text = CompoundText.Encode(g.Pick("", "abc", "日本", "é"));
        var valid = g.Int(0, 11) switch
        {
            0 => Msg(XimOp.PreeditDraw, w => w.U16(1).U16(7).I32(Fuzz.Edge(g)).I32(Fuzz.Edge(g)).I32(Fuzz.Edge(g)).U32((uint)g.Int(0, 3))
                .U16(text.Length).Bytes(text).Pad4().U16(0).U16(0)),
            1 => Msg(XimOp.PreeditCaret, w => w.U16(1).U16(7).I32(Fuzz.Edge(g)).U32((uint)g.Pick(0, 1, 8, 9, 10, 11, int.MaxValue))),
            2 => Msg(XimOp.Commit, w => w.U16(1).U16(7).U16(g.Int(0, 7)).U16(text.Length).Bytes(text).Pad4()),
            3 => Msg(XimOp.ForwardEvent, w => w.U16(1).U16(7).U16(g.Int(0, 1)).U16(0).Bytes(Fuzz.Bytes(g, 32))),
            4 => Msg(XimOp.Error, w => w.U16(1).U16(7).U16(g.Int(0, 3)).U16(1).U16(text.Length).U16(0).Bytes(text).Pad4()),
            5 => Msg(XimOp.SetEventMask, w => w.U16(1).U16(7).U32((uint)Fuzz.Edge(g)).U32((uint)Fuzz.Edge(g))),
            6 => Msg(g.Pick(XimOp.PreeditStart, XimOp.PreeditDone, XimOp.Sync), w => w.U16(1).U16(7)),
            7 => Msg(XimOp.CreateIcReply, w => w.U16(1).U16((ushort)g.Int(0, 9))),
            8 => Handshake().ElementAt(g.Int(0, 4)),
            9 => Msg((byte)g.Int(0, 255), w => w.Bytes(Fuzz.Bytes(g, g.Int(0, 40)))),
            10 => Msg(XimOp.GetImValuesReply, w => w.U16(1).U16(g.Pick(0, 4, 12, 0xFFFF)).U16(5).U16(g.Pick(0, 4, 8, 0xFFFF)).U16(g.Pick(0, 1, 0xFFFF)).U16(0).U32(0x402)),
            _ => Msg(XimOp.OpenReply, w => w.U16(1).U16(g.Pick(0, 6, 0xFFFF)).U16(1).U16(1).U16(g.Pick(0, 4, 0xFFFF)).Bytes(Fuzz.Bytes(g, g.Int(0, 12)))),
        };
        if (g.Chance(0.4)) return new(valid);
        var bytes = Fuzz.Mutate(g, valid, maxSteps: 3);
        if (bytes.Length >= 4 && g.Chance(0.5)) { bytes[2] = (byte)((bytes.Length - 4) / 4); bytes[3] = (byte)((bytes.Length - 4) / 4 >> 8); }
        return new(bytes);
    }
}
