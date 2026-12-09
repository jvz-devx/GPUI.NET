using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Lane L1: D-Bus wire format against hand-computed byte vectors (D-Bus specification, "Marshaling"), the client connection
/// against an in-process fake bus over a socketpair, and the portal clients (FileChooser, Settings) end to end over that fake bus.
/// Everything here is OS-independent (runs on macOS).</summary>
static partial class DBusTests
{
    static byte[] Hex(string s) => Convert.FromHexString(s.Replace(" ", "").Replace("\n", ""));
    static string Hex(ReadOnlySpan<byte> b) => Convert.ToHexString(b).ToLowerInvariant();
    static string Enc(string sig, object value) { var w = new DBusWriter(); w.Write(sig, value); return Hex(w.Written); }
    static void Bytes(string expectedHex, string actualHex, string? msg = null) => Assert.Equal(expectedHex.Replace(" ", ""), actualHex, msg);
    static object Dec(string sig, string hex, bool be = false) { var r = new DBusReader(Hex(hex), be); var v = r.Read(sig); Assert.True(r.AtEnd, "all bytes consumed"); return v; }

    // Signal /a b.c.D("hi"), serial 1, little-endian; computed by hand from the spec (offsets in the comments).
    const string SignalVector =
        "6c040001 07000000 01000000 37000000" +  // 0: 'l' signal flags=0 v1, body 7, serial 1, fields array 0x37 bytes
        "01016f00 02000000 2f610000 00000000" +  // 16: (PATH, v"o" "/a") + pad to 32
        "02017300 03000000 622e6300 00000000" +  // 32: (INTERFACE, v"s" "b.c") + pad to 48
        "03017300 01000000 44000000 00000000" +  // 48: (MEMBER, v"s" "D") + pad to 64
        "08016700 01730000" +                    // 64: (SIGNATURE, v"g" "s"), pad to 72
        "02000000 686900";                       // 72: body "hi"

    public static void Register(TestRegistry t) => t.Group("dbus", t =>
    {
        t.Test("wire/basic types match the spec byte layout", () =>
        {
            Assert.Equal("2a", Enc("y", (byte)42));
            Assert.Equal("01000000", Enc("b", true));
            Assert.Equal("feff", Enc("n", (short)-2));
            Assert.Equal("3412", Enc("q", (ushort)0x1234));
            Assert.Equal("ffffffff", Enc("i", -1));
            Assert.Equal("78563412", Enc("u", 0x12345678u));
            Assert.Equal("feffffffffffffff", Enc("x", -2L));
            Assert.Equal("0100000000000000", Enc("t", 1UL));
            Assert.Equal("000000000000f03f", Enc("d", 1.0));
            Assert.Equal("0300000061626300", Enc("s", "abc"));
            Assert.Equal("020000002f6100", Enc("o", new ObjectPath("/a")));
            Assert.Equal("05617b73767d00", Enc("g", new Signature("a{sv}")));
            Assert.Equal("0175000007000000", Enc("v", new DBusVariant("u", 7u)), "variant: signature, pad to 4, value");
        });
        t.Test("wire/containers: array length excludes element padding, struct and dict entries align to 8", () =>
        {
            Assert.Equal("08000000000000000100000000000000", Enc("at", new ulong[] { 1 }), "at [1]: length 8, 4 pad bytes not counted");
            Assert.Equal("0000000000000000", Enc("at", Array.Empty<ulong>()), "empty at still pads to 8");
            Assert.Equal("0500000002000000616200", Enc("(ys)", new object[] { (byte)5, "ab" }));
            Assert.Equal("03000000010203", Enc("ay", new byte[] { 1, 2, 3 }));
            Bytes("10000000" + "00000000" + "01000000 6b00" + "016200" + "000000" + "01000000",
                Enc("a{sv}", new Dictionary<string, DBusVariant> { ["k"] = DBusVariant.Of(true) }), "a{sv} {k: <true>}: length 16, pad, (s, pad, v)");
            Bytes("0e000000" + "01000000 6100" + "0000" + "01000000 6200", Enc("as", new[] { "a", "b" }), "as [a, b]: 14 bytes of elements");
        });
        t.Test("wire/decode basic types little- and big-endian", () =>
        {
            Assert.Equal(0x12345678u, (uint)Dec("u", "78563412"));
            Assert.Equal(0x12345678u, (uint)Dec("u", "12345678", be: true));
            Assert.Equal((short)-2, (short)Dec("n", "fffe", be: true));
            Assert.Equal(1.0, (double)Dec("d", "3ff0000000000000", be: true));
            Assert.Equal("abc", (string)Dec("s", "00000003 61626300".Replace(" ", ""), be: true));
            Assert.Equal(true, (bool)Dec("b", "01000000"));
            var v = (DBusVariant)Dec("v", "0175000007000000");
            Assert.Equal("u", v.Signature); Assert.Equal(7u, (uint)v.Value);
            var d = (Dictionary<object, object>)Dec("a{sv}", "10000000 00000000 01000000 6b00 016200 000000 01000000");
            Assert.Equal(true, (bool)((DBusVariant)d["k"]).Value);
            Assert.SequenceEqual(new byte[] { 1, 2, 3 }, (byte[])Dec("ay", "03000000010203"));
            var arr = (object[])Dec("at", "08000000000000000100000000000000");
            Assert.Equal(1UL, (ulong)arr[0]);
        });
        t.Test("wire/nested values round-trip", () =>
        {
            const string sig = "a(sa{sv}as)xdav";
            var value = new object[]
            {
                new object[] { new object[] { "one", new Dictionary<string, DBusVariant> { ["n"] = DBusVariant.Of(3), ["p"] = DBusVariant.Of(new ObjectPath("/x/y")) }, new[] { "p", "q" } } },
                -5L, 2.5, new object[] { DBusVariant.Of("s"), new DBusVariant("ai", new[] { 1, 2 }) },
            };
            var w = new DBusWriter(); w.WriteValues(sig, value);
            var back = new DBusReader(w.ToArray(), false).ReadValues(sig);
            var s0 = (object[])((object[])back[0])[0];
            Assert.Equal("one", (string)s0[0]);
            var dict = (Dictionary<object, object>)s0[1];
            Assert.Equal(3, (int)((DBusVariant)dict["n"]).Value);
            Assert.Equal(new ObjectPath("/x/y"), (ObjectPath)((DBusVariant)dict["p"]).Value);
            Assert.SequenceEqual(new object[] { "p", "q" }, (object[])s0[2]);
            Assert.Equal(-5L, (long)back[1]); Assert.Equal(2.5, (double)back[2]);
            var vs = (object[])back[3];
            Assert.Equal("s", ((DBusVariant)vs[0]).Value as string);
            Assert.SequenceEqual(new object[] { 1, 2 }, (object[])((DBusVariant)vs[1]).Value);
            var w2 = new DBusWriter(); w2.WriteValues(sig, back);
            Assert.Equal(Hex(w.Written), Hex(w2.Written), "re-encoding the decoded values gives the same bytes");
        });
        t.Test("wire/signature parsing and validation", () =>
        {
            Assert.SequenceEqual(new[] { "s", "a{sv}", "u", "(ii)", "av", "aa{s(ii)}" }, DBusSignature.Split("sa{sv}u(ii)avaa{s(ii)}"));
            foreach (var bad in new[] { "a", "(", "()", "a{vs}", "{sv}", "a{s}", "a{sss}", "(i", "z", "a{sv" })
                Assert.False(DBusSignature.IsValid(bad), "invalid: " + bad);
            Assert.True(DBusSignature.IsValid("")); Assert.True(DBusSignature.IsSingleCompleteType("a{sv}")); Assert.False(DBusSignature.IsSingleCompleteType("ss"));
            Assert.False(DBusSignature.IsValid(new string('a', 33) + "i"), "array depth > 32");
            Assert.True(ObjectPath.IsValid("/")); Assert.True(ObjectPath.IsValid("/org/free_desktop/a1"));
            foreach (var bad in new[] { "", "a", "/a/", "//", "/a//b", "/a-b", "/ä" }) Assert.False(ObjectPath.IsValid(bad), "invalid path: " + bad);
        });
        t.Test("wire/malformed input is rejected", () =>
        {
            Assert.Throws<DBusProtocolException>(() => Dec("s", "0300000061626301"));        // not NUL terminated
            Assert.Throws<DBusProtocolException>(() => Dec("s", "0300000061006300"));        // embedded NUL
            Assert.Throws<DBusProtocolException>(() => Dec("s", "02000000c328 00".Replace(" ", ""))); // invalid UTF-8
            Assert.Throws<DBusProtocolException>(() => Dec("b", "02000000"));                // boolean 2
            Assert.Throws<DBusProtocolException>(() => Dec("(ys)", "05010000020000006162 00".Replace(" ", ""))); // non-zero padding
            Assert.Throws<DBusProtocolException>(() => Dec("u", "785634"));                  // truncated
            Assert.Throws<DBusProtocolException>(() => Dec("ai", "08000000 01000000".Replace(" ", ""))); // array runs past the end
            Assert.Throws<DBusProtocolException>(() => Enc("s", "a\0b"));
            Assert.Throws<DBusProtocolException>(() => Enc("o", new ObjectPath("no-slash")));
            Assert.Throws<DBusProtocolException>(() => new DBusWriter().WriteValues("si", ["only one"]));
        });
        t.Test("message/encode a signal byte-for-byte as computed from the spec", () =>
        {
            var m = DBusMessage.Signal("/a", "b.c", "D", "s", "hi");
            Assert.Equal(Hex(Hex(SignalVector)), Hex(m.Encode(1)));
            Assert.Equal(79, DBusMessage.FrameLength(Hex(SignalVector)));
        });
        t.Test("message/decode the vector little- and big-endian", () =>
        {
            var le = Hex(SignalVector);
            var be = (byte[])le.Clone();
            be[0] = (byte)'B';
            foreach (int off in new[] { 4, 8, 12, 20, 36, 52, 72 }) Array.Reverse(be, off, 4); // every uint32 in the vector
            foreach (var (bytes, name) in new[] { (le, "LE"), (be, "BE") })
            {
                var m = DBusMessage.Decode(bytes);
                Assert.Equal(DBusMessageType.Signal, m.Type, name);
                Assert.Equal(1u, m.Serial, name);
                Assert.Equal("/a", m.Path!.Value.Value, name);
                Assert.Equal("b.c", m.Interface, name); Assert.Equal("D", m.Member, name); Assert.Equal("s", m.Signature, name);
                Assert.Equal("hi", (string)m.ReadBody()[0], name);
            }
        });
        t.Test("message/method call, reply and error round-trip with every header field", () =>
        {
            var call = DBusMessage.MethodCall("org.example.Dest", "/org/example/Obj", "org.example.Iface", "Do", "sa{sv}", "x",
                new Dictionary<string, DBusVariant> { ["k"] = DBusVariant.Of(1u) });
            call.Sender = ":1.9";
            var back = DBusMessage.Decode(call.Encode(77));
            Assert.Equal(DBusMessageType.MethodCall, back.Type); Assert.Equal(77u, back.Serial);
            Assert.Equal("org.example.Dest", back.Destination); Assert.Equal(":1.9", back.Sender); Assert.Equal("sa{sv}", back.Signature);
            var reply = DBusMessage.Decode(back.CreateReply("o", new ObjectPath("/r")).Encode(5));
            Assert.Equal(DBusMessageType.MethodReturn, reply.Type); Assert.Equal(77u, reply.ReplySerial!.Value); Assert.Equal(":1.9", reply.Destination);
            var err = DBusMessage.Decode(back.CreateError("org.example.Error.Nope", "no way").Encode(6));
            var ex = err.ToException();
            Assert.Equal("org.example.Error.Nope", ex.ErrorName); Assert.Equal("no way", ex.ErrorMessage);
            Assert.Throws<DBusProtocolException>(() => new DBusMessage { Type = DBusMessageType.Signal, Member = "x" }.Encode(1));
            var tooBig = Hex(SignalVector); tooBig[3] = 2;
            Assert.Throws<DBusProtocolException>(() => DBusMessage.Decode(tooBig));
        });
        t.Test("address/parse entries, escapes, abstract sockets and the session fallback", () =>
        {
            var a = DBusAddressEntry.Parse("unix:abstract=/tmp/dbus-ABC,guid=0123;unix:path=/run/x%2cy%20z;tcp:host=localhost,port=1");
            Assert.Equal(3, a.Count);
            Assert.Equal("\0/tmp/dbus-ABC", a[0].UnixSocket); Assert.Equal("0123", a[0].Keys["guid"]);
            Assert.Equal("/run/x,y z", a[1].UnixSocket);
            Assert.Null(a[2].UnixSocket, "tcp is not used");
            Assert.Null(DBusAddressEntry.Parse("unix:tmpdir=/tmp")[0].UnixSocket, "tmpdir is listen-only");
            Assert.Throws<FormatException>(() => DBusAddressEntry.Parse("nocolon"));
            var env = new Dictionary<string, string> { ["XDG_RUNTIME_DIR"] = "/run/user/1000" };
            Assert.Equal("unix:path=/run/user/1000/bus", DBusConnection.SessionBusAddress(out var why, k => env.GetValueOrDefault(k), p => p == "/run/user/1000/bus"));
            Assert.Equal("XDG_RUNTIME_DIR/bus", why);
            env["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=/a";
            Assert.Equal("unix:path=/a", DBusConnection.SessionBusAddress(out _, k => env.GetValueOrDefault(k), _ => false));
            Assert.Null(DBusConnection.SessionBusAddress(out var none, _ => null, _ => false));
            Assert.True(none.Contains("DBUS_SESSION_BUS_ADDRESS"), none);
        });
        t.Test("match/rule strings quote values and local matching follows the rule", () =>
        {
            var r = new DBusMatchRule { Interface = "a.B", Member = "Sig", Path = "/p", Args = new Dictionary<int, string> { [1] = "it's", [0] = "x" } };
            Assert.Equal(@"type='signal',interface='a.B',member='Sig',path='/p',arg0='x',arg1='it'\''s'", r.ToString());
            var yes = DBusMessage.Signal("/p", "a.B", "Sig", "ss", "x", "it's");
            Assert.True(r.Matches(yes));
            Assert.False(r.Matches(DBusMessage.Signal("/p", "a.B", "Sig", "ss", "x", "other")), "arg1 differs");
            Assert.False(r.Matches(DBusMessage.Signal("/q", "a.B", "Sig", "ss", "x", "it's")), "path differs");
            var ns = new DBusMatchRule { PathNamespace = "/org/a" };
            Assert.True(ns.Matches(DBusMessage.Signal("/org/a", "i.I", "M")));
            Assert.True(ns.Matches(DBusMessage.Signal("/org/a/b", "i.I", "M")));
            Assert.False(ns.Matches(DBusMessage.Signal("/org/ab", "i.I", "M")));
            var unique = new DBusMatchRule { Sender = ":1.5" };
            var s = DBusMessage.Signal("/x", "i.I", "M"); s.Sender = ":1.6";
            Assert.False(unique.Matches(s));
            Assert.True(new DBusMatchRule { Sender = "org.well.Known" }.Matches(s), "well-known senders are left to the bus");
        });
        t.Test("auth/EXTERNAL sends the hex uid and BEGIN; REJECTED fails", () =>
        {
            var (client, server) = SocketPair.Create();
            using (client) using (server)
            {
                var srv = Task.Run(() =>
                {
                    Assert.Equal(0, server.ReadByte());
                    var auth = DBusConnection_ReadLine(server);
                    WriteLine(server, "OK 1234deadbeef");
                    return (auth, DBusConnection_ReadLine(server));
                });
                Assert.Equal("1234deadbeef", DBusConnection.Authenticate(client, "1000"));
                var (authLine, begin) = srv.Result;
                Assert.Equal("AUTH EXTERNAL 31303030", authLine, "uid \"1000\" as hex ASCII");
                Assert.Equal("BEGIN", begin);
            }
            var (c2, s2) = SocketPair.Create();
            using (c2) using (s2)
            {
                var srv = Task.Run(() => { s2.ReadByte(); DBusConnection_ReadLine(s2); WriteLine(s2, "REJECTED DBUS_COOKIE_SHA1"); });
                var e = Assert.Throws<DBusAuthException>(() => DBusConnection.Authenticate(c2, "1000"));
                Assert.True(e.Message.Contains("DBUS_COOKIE_SHA1"), e.Message);
                srv.Wait();
            }
        });
        t.Test("connection/Hello, calls, error replies and timeouts against a fake bus", () =>
        {
            using var bus = FakeBus.Start(out var c);
            Assert.Equal(":1.42", c.UniqueName);
            Assert.Equal("fakeguid", c.ServerGuid);
            bus.OnCall = m => m.Member switch
            {
                "Echo" => m.CreateReply("s", "echo:" + (string)m.ReadBody()[0]),
                "Fail" => m.CreateError("org.example.Error.Broken", "it broke"),
                _ => null, // "Slow": never answered
            };
            Assert.Equal("echo:hi", (string)c.Call(DBusMessage.MethodCall("org.ex", "/o", "org.ex.I", "Echo", "s", "hi"))[0]);
            var err = Assert.Throws<DBusErrorException>(() => c.Call(DBusMessage.MethodCall("org.ex", "/o", "org.ex.I", "Fail")));
            Assert.Equal("org.example.Error.Broken", err.ErrorName); Assert.Equal("it broke", err.ErrorMessage);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var to = Assert.Throws<DBusErrorException>(() => c.Call(DBusMessage.MethodCall("org.ex", "/o", "org.ex.I", "Slow"), TimeSpan.FromMilliseconds(200)));
            Assert.Equal(DBusNames.ErrorTimeout, to.ErrorName);
            Assert.True(sw.ElapsedMilliseconds < 3000, "timeout honoured: " + sw.ElapsedMilliseconds);
            // concurrent calls are matched to their own replies
            var tasks = Enumerable.Range(0, 20).Select(i => c.CallAsync(DBusMessage.MethodCall("org.ex", "/o", "org.ex.I", "Echo", "s", i.ToString()))).ToArray();
            Task.WaitAll(tasks, TimeSpan.FromSeconds(5));
            for (int i = 0; i < 20; i++) Assert.Equal("echo:" + i, (string)tasks[i].Result[0]);
        });
        t.Test("connection/signals reach matching subscriptions only; AddMatch/RemoveMatch reach the bus", () =>
        {
            using var bus = FakeBus.Start(out var c);
            var got = new List<string>();
            var gotEvent = new ManualResetEventSlim();
            using (var a = c.Subscribe(new DBusMatchRule { Interface = "org.ex.I", Member = "A" }, m => { lock (got) got.Add("A:" + m.ReadBody()[0]); gotEvent.Set(); }))
            using (c.Subscribe(new DBusMatchRule { Interface = "org.ex.I", Member = "B" }, m => { lock (got) got.Add("B"); }))
            {
                Assert.True(bus.Matches.Contains("type='signal',interface='org.ex.I',member='A'"), string.Join(" | ", bus.Matches));
                bus.Emit(DBusMessage.Signal("/s", "org.ex.I", "A", "s", "one"));
                Assert.True(gotEvent.Wait(3000), "signal A delivered");
                lock (got) Assert.SequenceEqual(new[] { "A:one" }, got);
                a.Dispose();
                Assert.True(SpinWait.SpinUntil(() => bus.Removed.Contains("type='signal',interface='org.ex.I',member='A'"), 3000), "RemoveMatch sent");
                bus.Emit(DBusMessage.Signal("/s", "org.ex.I", "A", "s", "two"));
                bus.Emit(DBusMessage.Signal("/s", "org.ex.I", "B"));
                Assert.True(SpinWait.SpinUntil(() => { lock (got) return got.Count == 2; }, 3000));
                lock (got) Assert.SequenceEqual(new[] { "A:one", "B" }, got, "A no longer delivered after Dispose");
            }
            Assert.Equal(0, c.SubscriptionCount);
        });
        t.Test("connection/exported object answers calls; unknown paths get UnknownObject; Ping works", () =>
        {
            using var bus = FakeBus.Start(out var c);
            using var reg = c.RegisterObject("/org/gpx/Test", m => m.Member == "Add"
                ? m.CreateReply("i", (int)m.ReadBody()[0] + (int)m.ReadBody()[1]) : m.CreateError(DBusNames.ErrorUnknownMethod, m.Member));
            var r = bus.CallClient(DBusMessage.MethodCall(":1.42", "/org/gpx/Test", "org.gpx.T", "Add", "ii", 2, 3));
            Assert.Equal(DBusMessageType.MethodReturn, r.Type); Assert.Equal(5, (int)r.ReadBody()[0]);
            var u = bus.CallClient(DBusMessage.MethodCall(":1.42", "/nowhere", "org.gpx.T", "Add", "ii", 2, 3));
            Assert.Equal(DBusNames.ErrorUnknownObject, u.ErrorName);
            var p = bus.CallClient(DBusMessage.MethodCall(":1.42", "/nowhere", "org.freedesktop.DBus.Peer", "Ping"));
            Assert.Equal(DBusMessageType.MethodReturn, p.Type);
        });
        t.Test("connection/peer closing fails pending calls instead of hanging", () =>
        {
            var bus = FakeBus.Start(out var c);
            Exception? closedWith = null;
            var closed = new ManualResetEventSlim();
            c.Closed += e => { closedWith = e; closed.Set(); };
            var pending = c.CallAsync(DBusMessage.MethodCall("org.ex", "/o", "org.ex.I", "Slow"), Timeout.InfiniteTimeSpan);
            Thread.Sleep(50);
            bus.Dispose();
            var ex = Assert.Throws<DBusErrorException>(() => pending.GetAwaiter().GetResult());
            Assert.Equal(DBusNames.ErrorDisconnected, ex.ErrorName);
            Assert.True(closed.Wait(3000), "Closed raised"); Assert.NotNull(closedWith);
            Assert.False(c.IsConnected);
            Assert.Throws<DBusErrorException>(() => c.Call(DBusMessage.MethodCall("org.ex", "/o", "org.ex.I", "Echo")));
            c.Dispose();
        });

        // ---- portals over the fake bus --------------------------------------------------------------------------------------
        t.Test("portal/helpers: request path, x11 parent, NUL-terminated paths, uris, color scheme", () =>
        {
            Assert.Equal("/org/freedesktop/portal/desktop/request/1_42/gpx7", Portal.RequestPath(":1.42", "gpx7"));
            Assert.Equal("x11:4a0000b", Portal.X11Parent(0x4a0000b));
            Assert.Equal("", Portal.X11Parent(0));
            Assert.SequenceEqual(new byte[] { (byte)'/', (byte)'t', 0 }, Portal.PathBytes("/t"));
            Assert.SequenceEqual(new[] { "/home/u/a b.txt", "/h/ü" }, Portal.PathsFromUris(new object[] { "file:///home/u/a%20b.txt", "https://x/y", "file:///h/%C3%BC" }));
            Assert.SequenceEqual(new[] { "/v" }, Portal.PathsFromUris(new DBusVariant("as", new object[] { "file:///v" })), "a{sv} value arrives as a variant");
            Assert.Equal(WindowAppearance.Dark, Portal.AppearanceFromColorScheme(1));
            foreach (uint v in new uint[] { 0, 2, 9 }) Assert.Equal(WindowAppearance.Light, Portal.AppearanceFromColorScheme(v));
        });
        t.Test("portal/OpenFile: options on the wire, Response before the reply (fast backend) gives the paths", () =>
        {
            using var bus = FakeBus.Start(out var c);
            Dictionary<object, object>? opts = null; object[]? args = null;
            bus.OnCall = m =>
            {
                if (m.Interface != Portal.FileChooser || m.Member != "OpenFile" || m.Destination != Portal.BusName || m.Path!.Value.Value != Portal.ObjectPath) return m.CreateError(DBusNames.ErrorUnknownMethod);
                args = m.ReadBody(); opts = (Dictionary<object, object>)args[2];
                var path = Portal.RequestPath(":1.42", (string)((DBusVariant)opts["handle_token"]).Value);
                bus.Emit(DBusMessage.Signal(path, Portal.Request, "Response", "ua{sv}", 0u,
                    new Dictionary<string, DBusVariant> { ["uris"] = new DBusVariant("as", new[] { "file:///home/u/a%20b.txt", "file:///home/u/c" }) }));
                return m.CreateReply("o", new ObjectPath(path));
            };
            var chooser = new XdgFileChooser(c);
            var result = chooser.OpenFileAsync("x11:2a", new PathPromptOptions(Files: true, Multiple: true, Directory: "/home/u", Prompt: "Pick")).Wait5();
            Assert.SequenceEqual(new[] { "/home/u/a b.txt", "/home/u/c" }, result!);
            Assert.Equal("x11:2a", (string)args![0]); Assert.Equal("Open File", (string)args[1]);
            Assert.Equal(true, (bool)((DBusVariant)opts!["modal"]).Value);
            Assert.Equal(true, (bool)((DBusVariant)opts["multiple"]).Value);
            Assert.Equal(false, (bool)((DBusVariant)opts["directory"]).Value);
            Assert.Equal("Pick", (string)((DBusVariant)opts["accept_label"]).Value);
            Assert.SequenceEqual(Encoding.UTF8.GetBytes("/home/u\0"), (byte[])((DBusVariant)opts["current_folder"]).Value);
            Assert.Equal(0, chooser.LastResponse);
            Assert.Equal(0, chooser.ActiveRequests);
            Assert.True(SpinWait.SpinUntil(() => c.SubscriptionCount == 0, 2000), "request subscriptions removed");
        });
        t.Test("portal/OpenFile for folders uses directory mode and 'Open Folder'; cancel gives null", () =>
        {
            using var bus = FakeBus.Start(out var c);
            object[]? args = null;
            bus.OnCall = m =>
            {
                args = m.ReadBody();
                var path = Portal.RequestPath(":1.42", (string)((DBusVariant)((Dictionary<object, object>)args[2])["handle_token"]).Value);
                return m.CreateReply("o", new ObjectPath(path));
            };
            var chooser = new XdgFileChooser(c);
            bus.OnReplyWritten = reply => bus.Emit(DBusMessage.Signal(((ObjectPath)reply.ReadBody()[0]).Value,
                Portal.Request, "Response", "ua{sv}", 1u, new Dictionary<string, DBusVariant>()));
            var result = chooser.OpenFileAsync("", new PathPromptOptions(Files: false, Directories: true)).Wait5();
            Assert.Null(result, "cancelled");
            Assert.Equal("Open Folder", (string)args![1]);
            Assert.Equal(true, (bool)((DBusVariant)((Dictionary<object, object>)args[2])["directory"]).Value);
            Assert.Equal(1, chooser.LastResponse);
        });
        t.Test("portal/SaveFile sends current_folder and current_name, returns the first uri", () =>
        {
            using var bus = FakeBus.Start(out var c);
            Dictionary<object, object>? opts = null; object[]? args = null;
            bus.OnCall = m =>
            {
                args = m.ReadBody(); opts = (Dictionary<object, object>)args[2];
                var path = Portal.RequestPath(":1.42", (string)((DBusVariant)opts["handle_token"]).Value);
                return m.CreateReply("o", new ObjectPath(path));
            };
            bus.OnReplyWritten = reply => bus.Emit(DBusMessage.Signal(((ObjectPath)reply.ReadBody()[0]).Value,
                Portal.Request, "Response", "ua{sv}", 0u,
                new Dictionary<string, DBusVariant> { ["uris"] = new DBusVariant("as", new[] { "file:///tmp/out%23.txt" }) }));
            var path = new XdgFileChooser(c).SaveFileAsync("x11:1", "/tmp/dir", "report.txt").Wait5();
            Assert.Equal("/tmp/out#.txt", path);
            Assert.Equal("SaveFile", bus.LastCall!.Member); Assert.Equal("Save File", (string)args![1]);
            Assert.SequenceEqual(Encoding.UTF8.GetBytes("/tmp/dir\0"), (byte[])((DBusVariant)opts!["current_folder"]).Value);
            Assert.Equal("report.txt", (string)((DBusVariant)opts["current_name"]).Value);
        });
        t.Test("portal/old portal picks its own request path: the client follows it", () =>
        {
            using var bus = FakeBus.Start(out var c);
            const string own = "/org/freedesktop/portal/desktop/request/legacy/77";
            bus.OnAddMatch = rule =>
            {
                if (rule.Contains(own)) bus.Emit(DBusMessage.Signal(own, Portal.Request, "Response", "ua{sv}", 0u,
                    new Dictionary<string, DBusVariant> { ["uris"] = new DBusVariant("as", new[] { "file:///x" }) }));
            };
            bus.OnCall = m => m.CreateReply("o", new ObjectPath(own));
            var r = new XdgFileChooser(c).OpenFileAsync("", new PathPromptOptions()).Wait5();
            Assert.SequenceEqual(new[] { "/x" }, r!);
        });
        t.Test("portal/no portal on the bus: fails fast with the missing-portal message (no hang)", () =>
        {
            using var bus = FakeBus.Start(out var c);
            bus.OnCall = m => m.CreateError(DBusNames.ErrorServiceUnknown, "The name org.freedesktop.portal.Desktop was not provided by any .service files");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var task = new XdgFileChooser(c).OpenFileAsync("", new PathPromptOptions());
            var e = Assert.Throws<PortalNotFoundException>(() => task.Wait5());
            Assert.True(e.Message.StartsWith(Portal.FilePickerMissing, StringComparison.Ordinal), e.Message);
            Assert.True(e.Message.Contains("ServiceUnknown"), e.Message);
            Assert.True(sw.ElapsedMilliseconds < 3000, sw.ElapsedMilliseconds + " ms");
            bus.OnCall = m => m.CreateError(DBusNames.ErrorUnknownMethod, "No such interface 'org.freedesktop.portal.FileChooser'");
            Assert.Throws<PortalNotFoundException>(() => new XdgFileChooser(c).SaveFileAsync("", "/", null).Wait5());
        });
        t.Test("portal/portal leaving the bus or the connection closing fails an open dialog", () =>
        {
            using (var bus = FakeBus.Start(out var c))
            {
                bus.OnCall = m => m.CreateReply("o", new ObjectPath(Portal.RequestPath(":1.42", (string)((DBusVariant)((Dictionary<object, object>)m.ReadBody()[2])["handle_token"]).Value)));
                var chooser = new XdgFileChooser(c);
                var task = chooser.OpenFileAsync("", new PathPromptOptions());
                Assert.True(SpinWait.SpinUntil(() => chooser.ActiveRequests == 1 && bus.LastCall?.Member == "OpenFile", 3000));
                Thread.Sleep(50);
                Assert.False(task.IsCompleted, "waiting for the user");
                bus.Emit(DBusMessage.Signal(DBusNames.BusPath, DBusNames.Bus, "NameOwnerChanged", "sss", Portal.BusName, ":1.7", ""));
                var e = Assert.Throws<PortalNotFoundException>(() => task.Wait5());
                Assert.True(e.Message.Contains("left the session bus"), e.Message);
            }
            var bus2 = FakeBus.Start(out var c2);
            bus2.OnCall = m => m.CreateReply("o", new ObjectPath(Portal.RequestPath(":1.42", (string)((DBusVariant)((Dictionary<object, object>)m.ReadBody()[2])["handle_token"]).Value)));
            var chooser2 = new XdgFileChooser(c2);
            var t2 = chooser2.OpenFileAsync("", new PathPromptOptions());
            Assert.True(SpinWait.SpinUntil(() => bus2.LastCall?.Member == "OpenFile", 3000));
            Thread.Sleep(50);
            bus2.Dispose();
            Assert.Throws<PortalNotFoundException>(() => t2.Wait5());
            c2.Dispose();
        });
        t.Test("portal/CloseAll sends Request.Close and completes the prompt with null", () =>
        {
            using var bus = FakeBus.Start(out var c);
            string? handle = null;
            bus.OnCall = m =>
            {
                if (m.Member == "Close") return null;
                handle = Portal.RequestPath(":1.42", (string)((DBusVariant)((Dictionary<object, object>)m.ReadBody()[2])["handle_token"]).Value);
                return m.CreateReply("o", new ObjectPath(handle));
            };
            var chooser = new XdgFileChooser(c);
            var task = chooser.OpenFileAsync("", new PathPromptOptions());
            Assert.True(SpinWait.SpinUntil(() => chooser.ActiveRequests == 1 && handle is not null, 3000));
            Thread.Sleep(50);
            chooser.CloseAll();
            Assert.Null(task.Wait5());
            Assert.True(SpinWait.SpinUntil(() => bus.LastCall?.Member == "Close", 3000));
            Assert.Equal(handle, bus.LastCall!.Path!.Value.Value);
            Assert.Equal(Portal.Request, bus.LastCall.Interface);
        });
        t.Test("settings/ReadOne color-scheme, Read fallback, SettingChanged watch", () =>
        {
            using var bus = FakeBus.Start(out var c);
            uint scheme = 1; bool readOneMissing = false;
            bus.OnCall = m => (m.Interface, m.Member) switch
            {
                (Portal.Settings, "ReadOne") when readOneMissing => m.CreateError(DBusNames.ErrorUnknownMethod, "No such method ReadOne"),
                (Portal.Settings, "ReadOne") => m.ReadBody() is ["org.freedesktop.appearance", "color-scheme"] ? m.CreateReply("v", DBusVariant.Of(scheme)) : m.CreateError("org.freedesktop.portal.Error.NotFound"),
                (Portal.Settings, "Read") => m.CreateReply("v", new DBusVariant("v", DBusVariant.Of(scheme))),
                _ => m.CreateError(DBusNames.ErrorUnknownMethod),
            };
            Assert.Equal(1u, XdgSettings.ReadColorScheme(c, TimeSpan.FromSeconds(2)));
            readOneMissing = true; scheme = 2;
            Assert.Equal(2u, XdgSettings.ReadColorScheme(c, TimeSpan.FromSeconds(2)), "deprecated Read (value wrapped twice)");
            var seen = new List<uint>();
            using (XdgSettings.WatchColorScheme(c, v => { lock (seen) seen.Add(v); }))
            {
                Assert.True(bus.Matches.Contains("type='signal',interface='org.freedesktop.portal.Settings',member='SettingChanged',path='/org/freedesktop/portal/desktop',arg0='org.freedesktop.appearance',arg1='color-scheme'"),
                    string.Join(" | ", bus.Matches));
                bus.Emit(DBusMessage.Signal(Portal.ObjectPath, Portal.Settings, "SettingChanged", "ssv", "org.gnome.desktop.interface", "cursor-size", DBusVariant.Of(24)));
                bus.Emit(DBusMessage.Signal(Portal.ObjectPath, Portal.Settings, "SettingChanged", "ssv", "org.freedesktop.appearance", "color-scheme", DBusVariant.Of(1u)));
                bus.Emit(DBusMessage.Signal(Portal.ObjectPath, Portal.Settings, "SettingChanged", "ssv", "org.freedesktop.appearance", "color-scheme", DBusVariant.Of(0u)));
                bus.WaitForDispatch();
                lock (seen) Assert.SequenceEqual(new uint[] { 1, 0 }, seen, "only color-scheme changes, in order");
            }
        });
    });

    // ---- test plumbing ----------------------------------------------------------------------------------------------------------
    static string DBusConnection_ReadLine(Stream s)
    {
        var sb = new StringBuilder();
        while (true) { int b = s.ReadByte(); if (b < 0) throw new IOException("eof"); if (b == '\n') return sb.ToString().TrimEnd('\r'); sb.Append((char)b); }
    }
    static void WriteLine(Stream s, string line) { s.Write(Encoding.ASCII.GetBytes(line + "\r\n")); s.Flush(); }

    /// <summary>Waits at most 5 s (a hang fails the test) and rethrows the task's own exception.</summary>
    static T Wait5<T>(this Task<T> t)
    {
        if (!((IAsyncResult)t).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(5))) throw new AssertionException("task did not finish within 5 s (hang)");
        return t.GetAwaiter().GetResult();
    }
}

/// <summary>An AF_UNIX socketpair (libc) wrapped as two streams.</summary>
static partial class SocketPair
{
    [LibraryImport("libc.so.6", EntryPoint = "socketpair")] private static partial int LinuxSocketPair(int domain, int type, int protocol, ref int sv0);
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "socketpair")] private static partial int MacSocketPair(int domain, int type, int protocol, ref int sv0);

    public static (Stream A, Stream B) Create()
    {
        var sv = new int[2];
        int r = OperatingSystem.IsLinux() ? LinuxSocketPair(1, 1, 0, ref sv[0]) : MacSocketPair(1, 1, 0, ref sv[0]); // AF_UNIX, SOCK_STREAM
        if (r != 0) throw new IOException("socketpair failed: " + Marshal.GetLastPInvokeError());
        return (Wrap(sv[0]), Wrap(sv[1]));
    }

    static Stream Wrap(int fd) => new NetworkStream(new Socket(new SafeSocketHandle(fd, ownsHandle: true)), ownsSocket: true);
}

/// <summary>Minimal message bus for one client over a socketpair: server side of EXTERNAL, Hello (":1.42"), AddMatch/RemoveMatch
/// recording, scripted method replies, signal emission and calls into the client.</summary>
sealed class FakeBus : IDisposable
{
    readonly Stream _s;
    readonly object _write = new();
    readonly Thread _thread;
    uint _serial = 100;
    readonly Dictionary<uint, TaskCompletionSource<DBusMessage>> _clientReplies = new();
    public readonly List<string> Matches = [], Removed = [];
    public Func<DBusMessage, DBusMessage?>? OnCall;
    public Action<string>? OnAddMatch;
    public Action<DBusMessage>? OnReplyWritten;
    public DBusMessage? LastCall;
    public string? AuthLine;

    FakeBus(Stream s) { _s = s; _thread = new Thread(Loop) { IsBackground = true, Name = "fake-bus" }; }

    public static FakeBus Start(out DBusConnection client)
    {
        var (a, b) = SocketPair.Create();
        var bus = new FakeBus(b);
        var auth = Task.Run(() =>
        {
            if (b.ReadByte() != 0) throw new IOException("no NUL byte");
            bus.AuthLine = ReadLine(b);
            Send(b, "OK fakeguid");
            if (ReadLine(b) != "BEGIN") throw new IOException("no BEGIN");
            bus._thread.Start();
        });
        client = DBusConnection.Open(a, "1000", post: null, isBus: true, timeout: TimeSpan.FromSeconds(5));
        auth.Wait();
        return bus;
    }

    static string ReadLine(Stream s) { var sb = new StringBuilder(); int c; while ((c = s.ReadByte()) >= 0 && c != '\n') sb.Append((char)c); return sb.ToString().TrimEnd('\r'); }
    static void Send(Stream s, string line) { s.Write(Encoding.ASCII.GetBytes(line + "\r\n")); s.Flush(); }

    bool Write(DBusMessage m)
    {
        lock (_write)
        {
            if (m.Sender is null) m.Sender = m.Type == DBusMessageType.Signal && m.Interface == DBusNames.Bus ? DBusNames.Bus : ":1.7";
            try { _s.Write(m.Encode(++_serial)); _s.Flush(); return true; }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { return false; }
        }
    }

    public void Emit(DBusMessage signal) => Write(signal);

    /// <summary>Sends a method call to the client and waits for its reply.</summary>
    public DBusMessage CallClient(DBusMessage call)
    {
        var tcs = new TaskCompletionSource<DBusMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_write)
        {
            call.Sender = ":1.7";
            uint serial = ++_serial;
            lock (_clientReplies) _clientReplies[serial] = tcs;
            _s.Write(call.Encode(serial)); _s.Flush();
        }
        if (!tcs.Task.Wait(5000)) throw new AssertionException("client did not answer");
        return tcs.Task.Result;
    }

    /// <summary>A Ping reply confirms earlier signals were dispatched on the reader thread (the fake client uses no post queue).</summary>
    public void WaitForDispatch() => Assert.Equal(DBusMessageType.MethodReturn,
        CallClient(DBusMessage.MethodCall(":1.42", "/", "org.freedesktop.DBus.Peer", "Ping")).Type);

    void Loop()
    {
        try
        {
            while (DBusConnection.ReadMessage(_s) is { } m)
            {
                if (m.Type is DBusMessageType.MethodReturn or DBusMessageType.Error)
                {
                    TaskCompletionSource<DBusMessage>? t;
                    lock (_clientReplies) _clientReplies.Remove(m.ReplySerial!.Value, out t);
                    t?.TrySetResult(m);
                    continue;
                }
                if (m.Type != DBusMessageType.MethodCall) continue;
                m.Sender = ":1.42";
                if (m.Destination == DBusNames.Bus)
                {
                    switch (m.Member)
                    {
                        case "Hello": Write(m.CreateReply("s", ":1.42")); break;
                        case "AddMatch": { var rule = (string)m.ReadBody()[0]; lock (Matches) Matches.Add(rule); Write(m.CreateReply()); OnAddMatch?.Invoke(rule); break; }
                        case "RemoveMatch": lock (Removed) Removed.Add((string)m.ReadBody()[0]); if ((m.Flags & DBusMessageFlags.NoReplyExpected) == 0) Write(m.CreateReply()); break;
                        default: Write(m.CreateError(DBusNames.ErrorUnknownMethod)); break;
                    }
                    continue;
                }
                LastCall = m;
                var reply = OnCall?.Invoke(m);
                if (reply is not null && Write(reply)) OnReplyWritten?.Invoke(reply);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or DBusProtocolException or InvalidOperationException) { }
    }

    public void Dispose() { try { _s.Dispose(); } catch (Exception) { } }
}
