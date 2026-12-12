using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Lane L2: the AT-SPI2 bridge (src/Gpx.Platform.Linux/Accessibility). Portable tests run the bridge against an in-process fake
/// session bus and fake accessibility bus (socketpairs) and act as the assistive technology: they call the exported objects and assert
/// exact D-Bus replies and event signals. The real-bus tests need Linux, a session bus and org.a11y.Bus (at-spi2-core); they skip with
/// the reason otherwise.</summary>
static partial class AtspiTests
{
    const string Me = ":1.42";
    const string F = "/org/a11y/atspi/accessible/w1";
    static string P(int index) => $"{F}/n{index + 1}"; // keys follow node order of the first tree

    // ---- representative tree: form, list (tree-like items), 100k-row virtualized grid ----------------------------------------------------
    static AccessibilityNode N(int i, int parent, string id, AccessibilityRole role, string? label, Bounds b, AccessibilityActions actions = AccessibilityActions.None) =>
        new(i, parent, id, null, role, label, null, null, null, null, null, null, null, false, null, null, null, null, null, null, null, null, null, null, null, b, false, actions);

    const AccessibilityActions ClickFocus = AccessibilityActions.Click | AccessibilityActions.Focus;

    static AccessibilityNode[] Nodes() =>
    [
        N(0, -1, "form", AccessibilityRole.Group, "Form", new(5, 5, 400, 290)),
        N(1, 0, "name", AccessibilityRole.TextInput, "Name", new(15, 15, 200, 24), AccessibilityActions.Focus) with { Value = "Zoë 👍 ok", Placeholder = "Your name", Focused = true },
        N(2, 0, "subscribe", AccessibilityRole.CheckBox, "Subscribe", new(15, 45, 120, 20), ClickFocus) with { Toggled = AccessibilityToggled.True },
        N(3, 0, "save", AccessibilityRole.Button, "Save", new(15, 75, 80, 24), ClickFocus) with { KeyShortcuts = "ctrl-s", AuthorId = "save-button" },
        N(4, 0, "volume", AccessibilityRole.Slider, "Volume", new(15, 110, 200, 20), AccessibilityActions.Increment | AccessibilityActions.Decrement)
            with { NumericValue = 30, MinValue = 0, MaxValue = 100, Step = 5 },
        N(5, -1, "files", AccessibilityRole.List, "Files", new(0, 300, 400, 100)),
        N(6, 5, "files/a", AccessibilityRole.ListItem, "a.txt", new(0, 300, 400, 20), AccessibilityActions.Click | AccessibilityActions.Expand | AccessibilityActions.Collapse)
            with { Selected = true, Expanded = true, Level = 1, PositionInSet = 1, SizeOfSet = 2 },
        N(7, 5, "files/b", AccessibilityRole.ListItem, "b.txt", new(0, 320, 400, 20), AccessibilityActions.Click) with { Selected = false, Level = 2, PositionInSet = 2, SizeOfSet = 2 },
        N(8, -1, "orders", AccessibilityRole.Grid, "Orders", new(0, 400, 400, 200)) with { RowCount = 100_000, ColumnCount = 2 },
        N(9, 8, "orders/head", AccessibilityRole.Row, null, new(0, 400, 400, 20)),
        N(10, 9, "orders/h0", AccessibilityRole.ColumnHeader, "Id", new(0, 400, 100, 20)) with { ColumnIndex = 0 },
        N(11, 9, "orders/h1", AccessibilityRole.ColumnHeader, "Customer", new(100, 400, 300, 20)) with { ColumnIndex = 1 },
        N(12, 8, "orders/r50", AccessibilityRole.Row, null, new(0, 420, 400, 20), AccessibilityActions.Click) with { RowIndex = 50, Selected = true },
        N(13, 12, "orders/r50/c0", AccessibilityRole.Cell, null, new(0, 420, 100, 20)) with { ColumnIndex = 0, Value = "50" },
        N(14, 12, "orders/r50/c1", AccessibilityRole.Cell, null, new(100, 420, 300, 20)) with { ColumnIndex = 1, Value = "Acme" },
        N(15, 8, "orders/r51", AccessibilityRole.Row, null, new(0, 440, 400, 20), AccessibilityActions.Click) with { RowIndex = 51, Selected = false },
        N(16, 15, "orders/r51/c0", AccessibilityRole.Cell, null, new(0, 440, 100, 20)) with { ColumnIndex = 0, Value = "51" },
        N(17, 15, "orders/r51/c1", AccessibilityRole.Cell, null, new(100, 440, 300, 20)) with { ColumnIndex = 1, Value = "Beta" },
    ];

    static AccessibilityTree Tree() => new(Nodes(), 1);

    // ---- fakes ---------------------------------------------------------------------------------------------------------------------
    internal sealed class FakeSource : IPlatformAccessibility
    {
        bool _active;
        public int ActiveSets;
        public readonly List<string> Performed = [];
        public bool Active
        {
            get => _active;
            set { _active = value; ActiveSets++; if (!value && Tree.Nodes.Count > 0) Set(new([], -1)); } // like core: off empties the tree
        }
        public AccessibilityTree Tree { get; private set; } = new([], -1);
        public event Action<AccessibilityTree>? TreeChanged;
        /// <summary>Runs inside Perform (app code reacting to the action, e.g. closing the window).</summary>
        public Action<string, AccessibilityAction>? OnPerform;
        public bool Perform(string nodeId, AccessibilityAction action)
        {
            lock (Performed) Performed.Add($"{nodeId}:{action}");
            bool found = Tree.Find(nodeId) is not null;
            OnPerform?.Invoke(nodeId, action);
            return found;
        }
        public void Set(AccessibilityTree t) { Tree = t; TreeChanged?.Invoke(t); }
    }

    sealed class FakeHost : IAtspiWindowHost
    {
        public string Title { get; set; } = "Orders — Gpx";
        public bool IsActive { get; set; } = true;
        public float ScaleFactor { get; set; } = 2;
        public (int X, int Y) ClientOriginOnScreen() => (100, 50);
        public Size ContentSize => new(400, 600);
        public IPlatformInputHandler? InputHandler { get; set; }
        public bool IsUiThread => true;
        public string? Clipboard;
        public string? ReadClipboardText() => Clipboard;
        public bool TryWriteClipboardText(string text) { Clipboard = text; return true; }
    }

    sealed class FakeInput(string text, Utf16Selection sel) : IPlatformInputHandler
    {
        public string Text = text;
        public Utf16Selection Sel = sel;
        public int TextReads;
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => Sel;
        public Utf16Range? MarkedTextRange() => null;
        public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange)
        { TextReads++; adjustedRange = new(Math.Clamp(range.Start, 0, Text.Length), Math.Clamp(range.End, 0, Text.Length)); return Text[adjustedRange.Start..adjustedRange.End]; }
        public void ReplaceTextInRange(Utf16Range? replacementRange, string text)
        {
            var range = replacementRange ?? Sel.Range;
            Text = Text[..range.Start] + text + Text[range.End..];
        }
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange) { }
        public void UnmarkText() { }
        public Bounds? BoundsForRange(Utf16Range range) => new Bounds(15 + range.Start * 10, 15, (range.End - range.Start) * 10, 24);
        public int? CharacterIndexForPoint(Point point) => (int)((point.X - 15) / 10);
        public bool AcceptsTextInput { get; set; } = true;
        public bool IsSecure { get; set; }
    }

    /// <summary>A message bus for one client over a socketpair: EXTERNAL, Hello, AddMatch, records the client's signals and calls,
    /// answers calls to other names through OnCall, and calls into the client like an assistive technology would.</summary>
    sealed class Bus : IDisposable
    {
        readonly Stream _s;
        readonly object _write = new();
        uint _serial = 1000;
        readonly Dictionary<uint, TaskCompletionSource<DBusMessage>> _replies = new();
        public readonly List<DBusMessage> Signals = [], Calls = [];
        public readonly List<string> Matches = [];
        public Func<DBusMessage, DBusMessage?>? OnCall;

        Bus(Stream s) => _s = s;

        public static Bus Start(out DBusConnection client, string uniqueName = Me)
        {
            var (a, b) = SocketPair.Create();
            var bus = new Bus(b);
            var thread = new Thread(() => bus.Loop(uniqueName)) { IsBackground = true, Name = "fake-a11y-bus" };
            var auth = Task.Run(() =>
            {
                if (b.ReadByte() != 0) throw new IOException("no NUL byte");
                ReadLine(b); Send(b, "OK fakeguid");
                if (ReadLine(b) != "BEGIN") throw new IOException("no BEGIN");
                thread.Start();
            });
            client = DBusConnection.Open(a, "1000", post: null, isBus: true, timeout: TimeSpan.FromSeconds(5));
            auth.Wait();
            return bus;
        }

        static string ReadLine(Stream s) { var sb = new StringBuilder(); int c; while ((c = s.ReadByte()) >= 0 && c != '\n') sb.Append((char)c); return sb.ToString().TrimEnd('\r'); }
        static void Send(Stream s, string line) { s.Write(Encoding.ASCII.GetBytes(line + "\r\n")); s.Flush(); }

        void Write(DBusMessage m)
        {
            lock (_write)
            {
                m.Sender ??= ":1.7";
                try { _s.Write(m.Encode(++_serial)); _s.Flush(); } catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
            }
        }

        public void Emit(DBusMessage signal) => Write(signal);

        /// <summary>Calls the client as ":1.9" and waits for its reply.</summary>
        public DBusMessage CallRaw(string path, string iface, string member, string sig = "", params object[] args)
        {
            var call = DBusMessage.MethodCall(Me, path, iface, member, sig, args);
            var tcs = new TaskCompletionSource<DBusMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_write)
            {
                call.Sender = ":1.9";
                uint serial = ++_serial;
                lock (_replies) _replies[serial] = tcs;
                _s.Write(call.Encode(serial)); _s.Flush();
            }
            if (!tcs.Task.Wait(5000)) throw new AssertionException($"no reply to {iface}.{member} on {path}");
            return tcs.Task.Result;
        }

        public object[] Call(string path, string iface, string member, string sig = "", params object[] args)
        {
            var r = CallRaw(path, iface, member, sig, args);
            if (r.Type == DBusMessageType.Error) throw new AssertionException($"{iface}.{member} on {path} failed: {r.ErrorName}: {r.ToException().ErrorMessage}");
            return r.ReadBody();
        }

        public object Get(string path, string iface, string prop) => ((DBusVariant)Call(path, Atspi.Properties, "Get", "ss", iface, prop)[0]).Value;

        /// <summary>Round trip: every signal the client wrote before this call has been read.</summary>
        public void Sync() => CallRaw("/", "org.freedesktop.DBus.Peer", "Ping");

        public List<string> TakeEvents()
        {
            Sync();
            lock (Signals) { var list = Signals.Where(m => m.Interface != Atspi.ICache).Select(Describe).ToList(); Signals.Clear(); return list; }
        }

        void Loop(string uniqueName)
        {
            try
            {
                while (DBusConnection.ReadMessage(_s) is { } m)
                {
                    if (m.Type is DBusMessageType.MethodReturn or DBusMessageType.Error)
                    {
                        TaskCompletionSource<DBusMessage>? t;
                        lock (_replies) _replies.Remove(m.ReplySerial!.Value, out t);
                        t?.TrySetResult(m);
                        continue;
                    }
                    m.Sender = uniqueName;
                    if (m.Type == DBusMessageType.Signal) { lock (Signals) Signals.Add(m); continue; }
                    if (m.Destination == DBusNames.Bus)
                    {
                        switch (m.Member)
                        {
                            case "Hello": Write(m.CreateReply("s", uniqueName)); break;
                            case "AddMatch": lock (Matches) Matches.Add((string)m.ReadBody()[0]); Write(m.CreateReply()); break;
                            case "RemoveMatch": if ((m.Flags & DBusMessageFlags.NoReplyExpected) == 0) Write(m.CreateReply()); break;
                            default: Write(m.CreateError(DBusNames.ErrorUnknownMethod)); break;
                        }
                        continue;
                    }
                    lock (Calls) Calls.Add(m);
                    if (OnCall?.Invoke(m) is { } reply) Write(reply);
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or DBusProtocolException or SocketException or InvalidOperationException) { }
        }

        public void Dispose() { try { _s.Dispose(); } catch (Exception) { } }
    }

    /// <summary>"path Object:Member detail d1 d2 any" with the body signature checked.</summary>
    static string Describe(DBusMessage m)
    {
        Assert.Equal(Atspi.EventSignature, m.Signature, $"event body signature of {m.Member}");
        var b = m.ReadBody();
        Assert.Equal(0, ((Dictionary<object, object>)b[4]).Count, "properties a{sv} is empty");
        string iface = m.Interface!.Replace("org.a11y.atspi.Event.", "");
        return $"{m.Path} {iface}:{m.Member} {b[0]} {b[1]} {b[2]} {Fmt((DBusVariant)b[3])}";
    }

    static string Fmt(DBusVariant v) => v.Value switch
    {
        string s => "\"" + s + "\"",
        object[] a => "(" + string.Join(",", a.Select(x => Convert.ToString(x, CultureInfo.InvariantCulture))) + ")",
        _ => Convert.ToString(v.Value, CultureInfo.InvariantCulture) ?? "",
    };

    static string R(object o) { var a = (object[])o; return $"({a[0]},{a[1]})"; }
    static string Ref(int index) => $"({Me},{P(index)})";
    static string Rs(object o) => string.Join(" ", ((object[])o).Select(R));
    static uint[] U(object o) => ((object[])o).Select(x => (uint)x).ToArray();

    static void Until(Func<bool> cond, string what, int ms = 5000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond()) { if (sw.ElapsedMilliseconds > ms) throw new AssertionException("timed out waiting for " + what); Thread.Sleep(5); }
    }

    static DBusMessage? EmbedReply(DBusMessage m) =>
        m.Member == "Embed" ? m.CreateReply("(so)", new object[] { new object[] { ":1.0", new ObjectPath(Atspi.RootPath) } }) : null;

    /// <summary>A bridge forced on (GPX_LINUX_A11Y=1) over a fake accessibility bus, with one window serving the representative tree.</summary>
    sealed class Rig : IDisposable
    {
        public readonly Bus A11y;
        public readonly DBusConnection Client;
        public readonly AtspiBridge Bridge;
        public readonly FakeSource Source = new();
        public readonly FakeHost Host = new();
        public readonly AtspiWindow Window;
        public Rig(bool withTree = true)
        {
            A11y = Bus.Start(out Client);
            A11y.OnCall = EmbedReply;
            Bridge = new AtspiBridge(new AtspiBridgeOptions { Mode = "1", BusAddress = "unix:path=/fake/a11y", Connect = _ => Client, AppName = "atspi-test" });
            Window = new AtspiWindow(Bridge, Host, Source);
            Until(() => Bridge.Enabled, "the bridge to embed");
            Until(() => Source.Active, "tree collection to switch on");
            if (withTree) Source.Set(Tree());
            A11y.TakeEvents();
        }
        public void Dispose() { Window.Dispose(); Bridge.Dispose(); A11y.Dispose(); Client.Dispose(); }
    }

    public static void Register(TestRegistry t) => t.Group("atspi", t =>
    {
        RegisterCompleteness(t);
        RegisterMetadata(t);
        RegisterDaemon(t);
        t.Test("map/every Gpx role has the AT-SPI role number and name at-spi2-core defines", () =>
        {
            var b = N(0, -1, "x", AccessibilityRole.Button, null, default);
            var expected = new Dictionary<AccessibilityRole, (uint, string)>
            {
                [AccessibilityRole.Button] = (43, "push button"), [AccessibilityRole.CheckBox] = (7, "check box"), [AccessibilityRole.Switch] = (62, "toggle button"),
                [AccessibilityRole.RadioButton] = (44, "radio button"), [AccessibilityRole.TextInput] = (79, "entry"), [AccessibilityRole.Label] = (29, "label"),
                [AccessibilityRole.StaticText] = (29, "label"), [AccessibilityRole.Heading] = (83, "heading"), [AccessibilityRole.Link] = (88, "link"),
                [AccessibilityRole.Image] = (27, "image"), [AccessibilityRole.Group] = (39, "panel"), [AccessibilityRole.List] = (31, "list"),
                [AccessibilityRole.ListItem] = (32, "list item"), [AccessibilityRole.Grid] = (55, "table"), [AccessibilityRole.Row] = (90, "table row"),
                [AccessibilityRole.Cell] = (56, "table cell"), [AccessibilityRole.ColumnHeader] = (10, "column header"), [AccessibilityRole.Table] = (55, "table"),
                [AccessibilityRole.Menu] = (33, "menu"), [AccessibilityRole.MenuBar] = (34, "menu bar"), [AccessibilityRole.MenuItem] = (35, "menu item"),
                [AccessibilityRole.Dialog] = (16, "dialog"), [AccessibilityRole.AlertDialog] = (2, "alert"), [AccessibilityRole.Tab] = (37, "page tab"),
                [AccessibilityRole.TabList] = (38, "page tab list"), [AccessibilityRole.TabPanel] = (39, "panel"), [AccessibilityRole.Slider] = (51, "slider"),
                [AccessibilityRole.ProgressIndicator] = (42, "progress bar"), [AccessibilityRole.ScrollArea] = (49, "scroll pane"), [AccessibilityRole.Toolbar] = (63, "tool bar"),
                [AccessibilityRole.Tooltip] = (64, "tool tip"), [AccessibilityRole.ComboBox] = (11, "combo box"), [AccessibilityRole.Canvas] = (6, "canvas"),
                [AccessibilityRole.SpinButton] = (52, "spin button"), [AccessibilityRole.Separator] = (50, "separator"),
            };
            foreach (var role in Enum.GetValues<AccessibilityRole>())
            {
                Assert.True(expected.TryGetValue(role, out var e), $"role {role} has an expected AT-SPI mapping in this test");
                var r = AtspiMap.Role(b with { Role = role });
                Assert.Equal(e, ((uint)r, AtspiMap.RoleName(r)), role.ToString());
            }
            Assert.Equal(AtspiRole.ToggleButton, AtspiMap.Role(b with { Toggled = AccessibilityToggled.False }), "toggled button");
            Assert.Equal(AtspiRole.CheckMenuItem, AtspiMap.Role(b with { Role = AccessibilityRole.MenuItem, Toggled = AccessibilityToggled.True }), "toggled menu item");
            Assert.SequenceEqual(new uint[] { 1124075792, 512 }, AtspiMap.States(Nodes()[2]).ToWire(), "checked checkbox: visible showing enabled sensitive focusable | checkable checked");
            Assert.Equal("multi-line", AtspiMap.StateName(AtspiState.MultiLine)); Assert.Equal("defunct", AtspiMap.StateName(AtspiState.Defunct));
        });

        t.Test("map/orientation: a node's own sets horizontal or vertical; a slider, progress bar or separator without one is horizontal, other roles neither; multiselectable is a state; an orientation change alone sends both state events", () =>
        {
            var b = N(0, -1, "x", AccessibilityRole.Slider, "X", new(0, 0, 10, 10));
            bool Has(AccessibilityNode n, AtspiState st) => AtspiMap.States(n).Has(st);
            foreach (var role in new[] { AccessibilityRole.Slider, AccessibilityRole.ProgressIndicator, AccessibilityRole.Separator })
            {
                Assert.True(Has(b with { Role = role }, AtspiState.Horizontal) && !Has(b with { Role = role }, AtspiState.Vertical), $"{role} defaults to horizontal");
                var v = b with { Role = role, Orientation = AccessibilityOrientation.Vertical };
                Assert.True(Has(v, AtspiState.Vertical) && !Has(v, AtspiState.Horizontal), $"vertical {role}");
            }
            foreach (var role in new[] { AccessibilityRole.SpinButton, AccessibilityRole.Group, AccessibilityRole.List })
                Assert.False(Has(b with { Role = role }, AtspiState.Horizontal) || Has(b with { Role = role }, AtspiState.Vertical), $"{role} has no orientation");
            Assert.True(Has(b with { Role = AccessibilityRole.Toolbar, Orientation = AccessibilityOrientation.Vertical }, AtspiState.Vertical), "any role takes an explicit one");
            Assert.True(Has(b with { Role = AccessibilityRole.List, MultiSelectable = true }, AtspiState.Multiselectable));
            Assert.False(Has(b with { Role = AccessibilityRole.List }, AtspiState.Multiselectable));

            using var rig = new Rig();
            var n = Nodes();
            n[4] = n[4] with { Orientation = AccessibilityOrientation.Vertical };
            n[5] = n[5] with { MultiSelectable = true };
            rig.Source.Set(new AccessibilityTree(n, 1));
            Assert.SequenceEqual(new[]
            {
                $"{P(4)} Object:StateChanged horizontal 0 0 0",
                $"{P(4)} Object:StateChanged vertical 1 0 0",
                $"{P(5)} Object:StateChanged multiselectable 1 0 0",
            }, rig.A11y.TakeEvents());
        });

        t.Test("text/offsets count code points; word, line and sentence boundaries; edit diff", () =>
        {
            var x = new AtspiText("Zoë 👍 ok");
            Assert.Equal(8, x.Length); Assert.Equal(9, x.Text.Length);
            Assert.Equal(5, x.FromUtf16(6)); Assert.Equal(4, x.FromUtf16(5), "inside the surrogate pair"); Assert.Equal(6, x.ToUtf16(5));
            Assert.Equal("👍", x.Sub(4, 5)); Assert.Equal("ok", x.Sub(6, -1)); Assert.Equal(0x1F44D, x.CharAt(4));
            Assert.Equal((0, 6), x.At(1, 1), "WORD_START: Zoë up to the next word start");
            Assert.Equal((6, 8), x.After(1, 1)); Assert.Equal((0, 0), x.Before(1, 1));
            Assert.Equal((0, 3), x.Unit(1, 1), "word granularity excludes the spaces");
            Assert.Equal((6, 8), x.Unit(7, 1));
            var lines = new AtspiText("one\ntwo\nthree");
            Assert.Equal((4, 8), lines.At(5, 5), "LINE_START includes the newline");
            Assert.Equal((4, 7), lines.Unit(5, 3), "line granularity without it");
            Assert.Equal((8, 13), lines.After(5, 5));
            var s = new AtspiText("Hi there. Bye now!");
            Assert.Equal((10, 18), s.At(12, 3), "SENTENCE_START");
            Assert.Equal((2, "", " there"), AtspiText.Diff(new AtspiText("Hi."), new AtspiText("Hi there.")));
            Assert.Equal((1, "b", ""), AtspiText.Diff(new AtspiText("abc"), new AtspiText("ac")));
        });

        t.Test("dbus/RegisterObjectTree serves a whole subtree; exact registrations win; disposal unregisters", () =>
        {
            using var bus = Bus.Start(out var c);
            using var _ = c;
            var tree = c.RegisterObjectTree("/a/b", m => m.CreateReply("s", "tree " + m.Path));
            using var exact = c.RegisterObject("/a/b/c", m => m.CreateReply("s", "exact"));
            Assert.Equal("tree /a/b/x/y", (string)bus.Call("/a/b/x/y", "t.I", "M")[0]);
            Assert.Equal("tree /a/b", (string)bus.Call("/a/b", "t.I", "M")[0]);
            Assert.Equal("exact", (string)bus.Call("/a/b/c", "t.I", "M")[0]);
            Assert.Equal(DBusNames.ErrorUnknownObject, bus.CallRaw("/a/bc", "t.I", "M").ErrorName, "a sibling with the same prefix text is not below it");
            tree.Dispose();
            Assert.Equal(DBusNames.ErrorUnknownObject, bus.CallRaw("/a/b/x", "t.I", "M").ErrorName);
        });

        t.Test("activation/off until org.a11y.Status enables it; then GetAddress, connect, Embed, collection on; disabled again: Unembed, collection off", () =>
        {
            bool enabled = false;
            using var session = Bus.Start(out var sessionClient, ":1.30");
            session.OnCall = m => (m.Interface, m.Member) switch
            {
                (Atspi.Properties, "Get") => m.CreateReply("v", DBusVariant.Of((string)m.ReadBody()[1] == "IsEnabled" && enabled)),
                (Atspi.BusInterface, "GetAddress") => m.CreateReply("s", "unix:path=/tmp/gpx-fake-a11y"),
                _ => m.CreateError(DBusNames.ErrorUnknownMethod),
            };
            using var a11y = Bus.Start(out var a11yClient);
            a11y.OnCall = EmbedReply;
            string? connected = null;
            using var bridge = new AtspiBridge(new AtspiBridgeOptions { SessionBus = () => sessionClient, Connect = a => { connected = a; return a11yClient; }, AppName = "atspi-test" });
            var src = new FakeSource();
            using var win = new AtspiWindow(bridge, new FakeHost(), src);
            Until(() => bridge.State.StartsWith("off: no assistive", StringComparison.Ordinal), "status read (" + bridge.State + ")");
            Assert.Equal("off: no assistive technology (IsEnabled=False, ScreenReaderEnabled=False)", bridge.State);
            Assert.SequenceEqual(new[] { "type='signal',interface='org.freedesktop.DBus.Properties',member='PropertiesChanged',path='/org/a11y/bus',arg0='org.a11y.Status'" }, session.Matches);
            Assert.False(src.Active, "no collection without an assistive technology"); Assert.Null(connected);
            lock (session.Calls) Assert.SequenceEqual(new[] { "org.a11y.Bus /org/a11y/bus org.freedesktop.DBus.Properties.Get(ss) org.a11y.Status IsEnabled",
                "org.a11y.Bus /org/a11y/bus org.freedesktop.DBus.Properties.Get(ss) org.a11y.Status ScreenReaderEnabled" },
                session.Calls.Select(m => $"{m.Destination} {m.Path} {m.Interface}.{m.Member}({m.Signature}) {string.Join(" ", m.ReadBody())}"));

            enabled = true;
            session.Emit(DBusMessage.Signal(Atspi.BusPath, Atspi.Properties, "PropertiesChanged", "sa{sv}as", Atspi.StatusInterface,
                new Dictionary<string, DBusVariant> { ["IsEnabled"] = DBusVariant.Of(true) }, Array.Empty<string>()));
            Until(() => bridge.Enabled, "enable after PropertiesChanged (" + bridge.State + ")");
            Until(() => src.Active, "collection on");
            Assert.Equal("unix:path=/tmp/gpx-fake-a11y", connected);
            DBusMessage embed; lock (a11y.Calls) embed = a11y.Calls.Single(m => m.Member == "Embed");
            Assert.Equal("org.a11y.atspi.Registry /org/a11y/atspi/accessible/root org.a11y.atspi.Socket (so)", $"{embed.Destination} {embed.Path} {embed.Interface} {embed.Signature}");
            Assert.Equal($"({Me},/org/a11y/atspi/accessible/root)", R(embed.ReadBody()[0]));
            Assert.Equal($"on (IsEnabled=True, ScreenReaderEnabled=False): embedded as {Me} under :1.0 /org/a11y/atspi/accessible/root", bridge.State);
            Assert.Equal("(:1.0,/org/a11y/atspi/accessible/root)", R(a11y.Get(Atspi.RootPath, Atspi.IAccessible, "Parent")));

            session.Emit(DBusMessage.Signal(Atspi.BusPath, Atspi.Properties, "PropertiesChanged", "sa{sv}as", Atspi.StatusInterface,
                new Dictionary<string, DBusVariant> { ["IsEnabled"] = DBusVariant.Of(false) }, Array.Empty<string>()));
            Until(() => !bridge.Enabled && !src.Active, "disable");
            Until(() => { lock (a11y.Calls) return a11y.Calls.Any(m => m.Member == "Unembed"); }, "Unembed");
            DBusMessage unembed; lock (a11y.Calls) unembed = a11y.Calls.Single(m => m.Member == "Unembed");
            Assert.Equal($"org.a11y.atspi.Registry ({Me},/org/a11y/atspi/accessible/root)", $"{unembed.Destination} {R(unembed.ReadBody()[0])}");
            Until(() => !a11yClient.IsConnected, "accessibility bus connection closed");
            Assert.Equal("off: assistive technology gone (IsEnabled=False, ScreenReaderEnabled=False)", bridge.State);
        });

        t.Test("activation/ScreenReaderEnabled alone enables; GPX_LINUX_A11Y=0, NO_AT_BRIDGE=1, no session bus and no org.a11y.Bus keep it off", () =>
        {
            using (var session = Bus.Start(out var sc, ":1.30"))
            using (var a11y = Bus.Start(out var ac))
            {
                session.OnCall = m => m.Member == "Get" ? m.CreateReply("v", DBusVariant.Of((string)m.ReadBody()[1] == "ScreenReaderEnabled"))
                    : m.Member == "GetAddress" ? m.CreateReply("s", "unix:path=/x") : null;
                a11y.OnCall = EmbedReply;
                using var bridge = new AtspiBridge(new AtspiBridgeOptions { SessionBus = () => sc, Connect = _ => ac });
                var src = new FakeSource();
                using var win = new AtspiWindow(bridge, new FakeHost(), src);
                Until(() => bridge.Enabled && src.Active, "enabled by ScreenReaderEnabled (" + bridge.State + ")");
                Assert.True(bridge.State.StartsWith("on (IsEnabled=False, ScreenReaderEnabled=True)", StringComparison.Ordinal), bridge.State);
            }
            foreach (var (opts, state) in new[]
            {
                (new AtspiBridgeOptions { Mode = "0", SessionBus = () => throw new AssertionException("must not touch the session bus") }, "off: disabled by GPX_LINUX_A11Y=0"),
                (new AtspiBridgeOptions { NoAtBridge = true, SessionBus = () => throw new AssertionException("must not touch the session bus") }, "off: disabled by NO_AT_BRIDGE=1"),
                (new AtspiBridgeOptions { SessionBus = () => null }, "off: no session bus"),
            })
            {
                using var bridge = new AtspiBridge(opts);
                var src = new FakeSource();
                using var win = new AtspiWindow(bridge, new FakeHost(), src);
                bridge.LastTask.Wait(5000);
                Assert.Equal(state, bridge.State); Assert.False(src.Active, state);
            }
            using (var session = Bus.Start(out var sc, ":1.30"))
            {
                session.OnCall = m => m.CreateError(DBusNames.ErrorServiceUnknown, "The name org.a11y.Bus was not provided by any .service files");
                using var bridge = new AtspiBridge(new AtspiBridgeOptions { SessionBus = () => sc });
                using var win = new AtspiWindow(bridge, new FakeHost(), new FakeSource());
                bridge.LastTask.Wait(5000);
                Assert.Equal("off: org.a11y.Bus is not available (org.freedesktop.DBus.Error.ServiceUnknown: The name org.a11y.Bus was not provided by any .service files)", bridge.State);
            }
        });

        t.Test("tree/application root, frame and a button answer the Accessible interface exactly", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            const string root = Atspi.RootPath;
            Assert.Equal($"({Me},{F})", Rs(b.Call(root, Atspi.IAccessible, "GetChildren")[0]));
            Assert.Equal(75u, (uint)b.Call(root, Atspi.IAccessible, "GetRole")[0]);
            Assert.Equal("atspi-test", (string)b.Get(root, Atspi.IAccessible, "Name"));
            Assert.Equal(1, (int)b.Get(root, Atspi.IAccessible, "ChildCount"));
            Assert.Equal("Gpx", (string)b.Get(root, Atspi.IApplication, "ToolkitName"));
            Assert.Equal("2.1", (string)b.Get(root, Atspi.IApplication, "AtspiVersion"));
            b.Call(root, Atspi.Properties, "Set", "ssv", Atspi.IApplication, "Id", DBusVariant.Of(7));
            Assert.Equal(7, (int)b.Get(root, Atspi.IApplication, "Id"));
            Assert.SequenceEqual(new object[] { Atspi.IAccessible, Atspi.IApplication }, (object[])b.Call(root, Atspi.IAccessible, "GetInterfaces")[0]);

            Assert.Equal(23u, (uint)b.Call(F, Atspi.IAccessible, "GetRole")[0]);
            Assert.Equal("frame", (string)b.Call(F, Atspi.IAccessible, "GetRoleName")[0]);
            Assert.Equal("Orders — Gpx", (string)b.Get(F, Atspi.IAccessible, "Name"));
            Assert.Equal($"({Me},{root})", R(b.Get(F, Atspi.IAccessible, "Parent")));
            Assert.Equal($"{Ref(0)} {Ref(5)} {Ref(8)}", Rs(b.Call(F, Atspi.IAccessible, "GetChildren")[0]));
            Assert.Equal(0, (int)b.Call(F, Atspi.IAccessible, "GetIndexInParent")[0]);
            Assert.SequenceEqual(new uint[] { 1126172930, 0 }, U(b.Call(F, Atspi.IAccessible, "GetState")[0]), "frame: active enabled focusable resizable sensitive showing visible");

            string save = P(3);
            Assert.Equal(43u, (uint)b.Call(save, Atspi.IAccessible, "GetRole")[0]);
            Assert.Equal("push button", (string)b.Call(save, Atspi.IAccessible, "GetRoleName")[0]);
            Assert.Equal("Save", (string)b.Get(save, Atspi.IAccessible, "Name"));
            Assert.Equal("", (string)b.Get(save, Atspi.IAccessible, "Description"));
            Assert.Equal("save-button", (string)b.Get(save, Atspi.IAccessible, "AccessibleId"));
            Assert.Equal(Ref(0), R(b.Get(save, Atspi.IAccessible, "Parent")));
            Assert.Equal(2, (int)b.Call(save, Atspi.IAccessible, "GetIndexInParent")[0]);
            Assert.Equal(Ref(3), R(b.Call(P(0), Atspi.IAccessible, "GetChildAtIndex", "i", 2)[0]));
            Assert.Equal("(," + Atspi.NullPath + ")", R(b.Call(P(0), Atspi.IAccessible, "GetChildAtIndex", "i", 9)[0]), "out of range: null reference");
            Assert.SequenceEqual(new uint[] { 1124075776, 0 }, U(b.Call(save, Atspi.IAccessible, "GetState")[0]), "visible showing enabled sensitive focusable");
            Assert.SequenceEqual(new object[] { Atspi.IAccessible, Atspi.IComponent, Atspi.IAction }, (object[])b.Call(save, Atspi.IAccessible, "GetInterfaces")[0]);
            var attrs = (Dictionary<object, object>)b.Call(save, Atspi.IAccessible, "GetAttributes")[0];
            Assert.Equal("keyshortcuts=ctrl-s", string.Join(";", attrs.Select(kv => $"{kv.Key}={kv.Value}")));
            Assert.Equal($"({Me},{root})", R(b.Call(save, Atspi.IAccessible, "GetApplication")[0]));
            var all = (Dictionary<object, object>)b.Call(save, Atspi.Properties, "GetAll", "s", Atspi.IAccessible)[0];
            Assert.Equal("Name,Description,Parent,ChildCount,Locale,AccessibleId,HelpText", string.Join(",", all.Keys));
            Assert.True(((string)b.Call(save, Atspi.Introspectable, "Introspect")[0]).Contains("<interface name=\"org.a11y.atspi.Action\"/>", StringComparison.Ordinal));
        });

        t.Test("component/scale changes notify device bounds once even when the logical tree is reused", () =>
        {
            using var rig = new Rig(withTree: false);
            var button = N(0, -1, "save", AccessibilityRole.Button, "Save", new(20, 20, 120, 40));
            rig.Source.Set(new([button], -1));
            rig.A11y.TakeEvents();
            rig.Host.ScaleFactor = 1.5f;
            rig.Window.AfterFrame();
            rig.Window.AfterFrame();
            Assert.SequenceEqual(new[] { $"{P(0)} Object:BoundsChanged  0 0 (130,80,180,60)" }, rig.A11y.TakeEvents());

            rig.Host.ScaleFactor = 1;
            rig.Source.Set(new([button with { Bounds = new(20, 20, 100, 40) }], -1));
            rig.Window.AfterFrame();
            Assert.SequenceEqual(new[] { $"{P(0)} Object:BoundsChanged  0 0 (120,70,100,40)" }, rig.A11y.TakeEvents());
        });

        t.Test("component/extents in screen, window and parent coordinates (scale 2, origin 100,50); hit testing", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            string Ext(string path, uint coord) { var a = (object[])b.Call(path, Atspi.IComponent, "GetExtents", "u", coord)[0]; return string.Join(",", a); }
            Assert.Equal("130,200,160,48", Ext(P(3), 0), "screen");
            Assert.Equal("30,150,160,48", Ext(P(3), 1), "window");
            Assert.Equal("20,140,160,48", Ext(P(3), 2), "parent (the form at 5,5)");
            Assert.Equal("100,50,800,1200", Ext(F, 0), "frame on screen");
            Assert.Equal("130,200", string.Join(",", b.Call(P(3), Atspi.IComponent, "GetPosition", "u", 0u)));
            Assert.Equal("160,48", string.Join(",", b.Call(P(3), Atspi.IComponent, "GetSize")));
            Assert.Equal(Ref(3), R(b.Call(F, Atspi.IComponent, "GetAccessibleAtPoint", "iiu", 140, 210, 0u)[0]), "deepest node under the point");
            Assert.Equal(Ref(14), R(b.Call(F, Atspi.IComponent, "GetAccessibleAtPoint", "iiu", 100 + 300, 50 + 850, 0u)[0]), "grid cell");
            Assert.Equal(Ref(0), R(b.Call(F, Atspi.IComponent, "GetAccessibleAtPoint", "iiu", 600, 500, 1u)[0]), "inside the form, outside its children (window coords)");
            Assert.True((bool)b.Call(P(3), Atspi.IComponent, "Contains", "iiu", 131, 201, 0u)[0]);
            Assert.False((bool)b.Call(P(3), Atspi.IComponent, "Contains", "iiu", 129, 201, 0u)[0]);
            Assert.Equal(3u, (uint)b.Call(P(3), Atspi.IComponent, "GetLayer")[0], "LAYER_WIDGET");
            Assert.Equal(7u, (uint)b.Call(F, Atspi.IComponent, "GetLayer")[0], "LAYER_WINDOW");
        });

        t.Test("action/names and DoAction route click, focus, increment, decrement, expand, collapse to Window.PerformAccessibilityAction", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            string Names(string path) => string.Join("|", ((object[])b.Call(path, Atspi.IAction, "GetActions")[0]).Select(a => string.Join(",", (object[])a)));
            Assert.Equal("click,Activates the element,|focus,Moves keyboard focus to the element,", Names(P(3)));
            Assert.Equal(2, (int)b.Get(P(3), Atspi.IAction, "NActions"));
            Assert.Equal("ctrl-s", (string)b.Call(P(3), Atspi.IAction, "GetKeyBinding", "i", 0)[0]);
            Assert.Equal("increment|decrement", string.Join("|", Enumerable.Range(0, 2).Select(i => (string)b.Call(P(4), Atspi.IAction, "GetName", "i", i)[0])));
            Assert.Equal("click|expand|collapse", string.Join("|", Enumerable.Range(0, 3).Select(i => (string)b.Call(P(6), Atspi.IAction, "GetName", "i", i)[0])));
            Assert.True((bool)b.Call(P(3), Atspi.IAction, "DoAction", "i", 0)[0]);
            Assert.True((bool)b.Call(P(3), Atspi.IAction, "DoAction", "i", 1)[0]);
            Assert.True((bool)b.Call(P(4), Atspi.IAction, "DoAction", "i", 0)[0]);
            Assert.True((bool)b.Call(P(4), Atspi.IAction, "DoAction", "i", 1)[0]);
            Assert.True((bool)b.Call(P(6), Atspi.IAction, "DoAction", "i", 1)[0]);
            Assert.True((bool)b.Call(P(6), Atspi.IAction, "DoAction", "i", 2)[0]);
            Assert.False((bool)b.Call(P(6), Atspi.IAction, "DoAction", "i", 3)[0], "index out of range");
            Assert.True((bool)b.Call(P(2), Atspi.IComponent, "GrabFocus")[0]);
            b.Call(P(4), Atspi.Properties, "Set", "ssv", Atspi.IValue, "CurrentValue", new DBusVariant("d", 35.0));
            b.Call(P(4), Atspi.Properties, "Set", "ssv", Atspi.IValue, "CurrentValue", new DBusVariant("d", 10.0));
            Assert.SequenceEqual(new[] { "save:Click", "save:Focus", "volume:Increment", "volume:Decrement", "files/a:Expand", "files/a:Collapse",
                "subscribe:Focus", "volume:Increment", "volume:Decrement" }, rig.Source.Performed);
            Assert.Equal("30,0,100,5", string.Join(",", new[] { "CurrentValue", "MinimumValue", "MaximumValue", "MinimumIncrement" }.Select(p => b.Get(P(4), Atspi.IValue, p))));
            Assert.Equal(Atspi.ErrorPropertyReadOnly, b.CallRaw(P(3), Atspi.Properties, "Set", "ssv", Atspi.IAccessible, "Name", DBusVariant.Of("x")).ErrorName);
        });

        t.Test("text/the focused entry exposes its value, caret and selection (code points) from the input handler", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            string e = P(1);
            Assert.Equal(79u, (uint)b.Call(e, Atspi.IAccessible, "GetRole")[0]);
            Assert.SequenceEqual(new uint[] { 1191188864, 64 }, U(b.Call(e, Atspi.IAccessible, "GetState")[0]), "editable enabled focusable focused selectable-text sensitive showing single-line visible");
            Assert.SequenceEqual(new object[] { Atspi.IAccessible, Atspi.IComponent, Atspi.IAction, Atspi.IText, Atspi.IEditableText }, (object[])b.Call(e, Atspi.IAccessible, "GetInterfaces")[0]);
            Assert.Equal("placeholder-text=Your name", string.Join(";", ((Dictionary<object, object>)b.Call(e, Atspi.IAccessible, "GetAttributes")[0]).Select(kv => $"{kv.Key}={kv.Value}")));
            Assert.Equal(0, (int)b.Get(e, Atspi.IText, "CaretOffset"), "no input handler yet");
            rig.Host.InputHandler = new FakeInput("Zoë 👍 ok", new Utf16Selection(new Utf16Range(4, 6), false));
            rig.Window.AfterFrame();
            Assert.SequenceEqual(new[] { $"{e} Object:TextCaretMoved  5 0 0" }, b.TakeEvents());
            Assert.Equal(8, (int)b.Get(e, Atspi.IText, "CharacterCount"));
            Assert.Equal(5, (int)b.Get(e, Atspi.IText, "CaretOffset"));
            Assert.Equal("Zoë 👍 ok", (string)b.Call(e, Atspi.IText, "GetText", "ii", 0, -1)[0]);
            Assert.Equal("ë ", (string)b.Call(e, Atspi.IText, "GetText", "ii", 2, 4)[0]);
            Assert.Equal(0x1F44D, (int)b.Call(e, Atspi.IText, "GetCharacterAtOffset", "i", 4)[0]);
            Assert.Equal("Zoë 👍 ,0,6", string.Join(",", b.Call(e, Atspi.IText, "GetTextAtOffset", "iu", 1, 1u)));
            Assert.Equal("ok,6,8", string.Join(",", b.Call(e, Atspi.IText, "GetStringAtOffset", "iu", 7, 1u)));
            Assert.Equal(1, (int)b.Call(e, Atspi.IText, "GetNSelections")[0]);
            Assert.Equal("4,5", string.Join(",", b.Call(e, Atspi.IText, "GetSelection", "i", 0)));
            Assert.Equal("210,80,40,48", string.Join(",", b.Call(e, Atspi.IText, "GetCharacterExtents", "iu", 4, 0u)), "measured by the input handler (UTF-16 4..6)");
            Assert.False((bool)b.Call(e, Atspi.IText, "SetCaretOffset", "i", 0)[0], "read-only text interface");
            ((FakeInput)rig.Host.InputHandler).Sel = new Utf16Selection(new Utf16Range(1, 1), false);
            rig.Window.AfterFrame();
            Assert.SequenceEqual(new[] { $"{e} Object:TextCaretMoved  1 0 0", $"{e} Object:TextSelectionChanged  0 0 0" }, b.TakeEvents());
            Assert.Equal(0, (int)b.Call(e, Atspi.IText, "GetNSelections")[0]);
            Assert.Equal(-1, (int)b.Get(P(0), Atspi.IAccessible, "ChildCount") - 5, "form has 4 children");
        });

        t.Test("secure/masking a focused entry refreshes cached interfaces and drops its old selection", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            rig.Host.InputHandler = new FakeInput("previous", new(new(1, 8), false));
            rig.Window.AfterFrame();
            Assert.Equal(1, (int)b.Call(P(1), Atspi.IText, "GetNSelections")[0]);
            b.TakeEvents();
            var nodes = Nodes();
            nodes[1] = nodes[1] with { IsSecure = true, Value = null, ValueLength = 3 };
            rig.Source.Set(new(nodes, 1));
            Assert.Equal("•••", (string)b.Call(P(1), Atspi.IText, "GetText", "ii", 0, -1)[0]);
            Assert.Equal(0, (int)b.Call(P(1), Atspi.IText, "GetNSelections")[0]);
            Assert.Equal(0, (int)b.Get(P(1), Atspi.IText, "CaretOffset"));
            CheckCache(false);
            rig.Window.AfterFrame();
            var stale = (AccessibilityNode[])nodes.Clone();
            stale[1] = stale[1] with { Value = "stale", NumericValue = 1, ValueLength = 2 };
            rig.Source.Set(new(stale, 1));
            Assert.Equal("••", (string)b.Call(P(1), Atspi.IText, "GetText", "ii", 0, -1)[0]);
            Assert.Equal("••", (string)b.Get(P(1), Atspi.IValue, "Text"));
            rig.Source.Set(Tree());
            CheckCache(true);

            void CheckCache(bool editable)
            {
                b.Sync();
                DBusMessage signal;
                lock (b.Signals) signal = b.Signals.Single(m => m.Interface == Atspi.ICache);
                Assert.Equal("AddAccessible", signal.Member);
                var item = (object[])signal.ReadBody()[0];
                Assert.Equal(Ref(1), R(item[0]));
                Assert.Equal(editable, ((object[])item[5]).Contains(Atspi.IEditableText));
                Assert.Equal(editable ? 79u : 40u, (uint)item[7]);
                Assert.False(b.TakeEvents().Any(e => e.Contains("TextChanged", StringComparison.Ordinal)));
            }
        });

        t.Test("secure/a secure text input is password text: ValueLength bullets; the input handler's text is never read; events carry bullets", () =>
        {
            using var rig = new Rig(withTree: false);
            var b = rig.A11y;
            string e = P(1);
            var n = Nodes();
            n[1] = n[1] with { Label = "Password", Value = null, Placeholder = null, IsSecure = true, ValueLength = 7 };
            rig.Source.Set(new AccessibilityTree(n, 1));
            var all = new List<string>(b.TakeEvents());
            var input = new FakeInput("hunter2", new Utf16Selection(new Utf16Range(7, 7), false));
            rig.Host.InputHandler = input;
            rig.Window.AfterFrame();
            var ev = b.TakeEvents(); all.AddRange(ev);
            Assert.SequenceEqual(new[] { $"{e} Object:TextCaretMoved  7 0 0" }, ev);
            Assert.Equal(40u, (uint)b.Call(e, Atspi.IAccessible, "GetRole")[0]);
            Assert.Equal("password text", (string)b.Call(e, Atspi.IAccessible, "GetRoleName")[0]);
            Assert.Equal("Password", (string)b.Get(e, Atspi.IAccessible, "Name"));
            Assert.Equal("\u2022\u2022\u2022\u2022\u2022\u2022\u2022", (string)b.Call(e, Atspi.IText, "GetText", "ii", 0, -1)[0]);
            Assert.Equal(7, (int)b.Get(e, Atspi.IText, "CharacterCount"));
            Assert.Equal(7, (int)b.Get(e, Atspi.IText, "CaretOffset"));
            // typing while focused: reported from the snapshot after the frame
            var n2 = (AccessibilityNode[])n.Clone(); n2[1] = n2[1] with { ValueLength = 8 };
            rig.Source.Set(new AccessibilityTree(n2, 1));
            input.Text = "hunter22"; input.Sel = new Utf16Selection(new Utf16Range(8, 8), false);
            rig.Window.AfterFrame();
            ev = b.TakeEvents(); all.AddRange(ev);
            Assert.SequenceEqual(new[] { $"{e} Object:TextChanged insert 7 1 \"\u2022\"", $"{e} Object:TextCaretMoved  8 0 0" }, ev);
            // focus leaves in the same frame the value changes: the tree diff reports it
            var n3 = (AccessibilityNode[])n2.Clone(); n3[1] = n3[1] with { ValueLength = 9, Focused = false }; n3[3] = n3[3] with { Focused = true };
            rig.Source.Set(new AccessibilityTree(n3, 3));
            rig.Window.AfterFrame();
            ev = b.TakeEvents(); all.AddRange(ev);
            Assert.SequenceEqual(new[] { $"{e} Object:TextChanged insert 8 1 \"\u2022\"", $"{e} Object:StateChanged focused 0 0 0",
                $"{P(3)} Object:StateChanged focused 1 0 0", $"{P(3)} Focus:Focus  0 0 0" }, ev);
            Assert.Equal(9, (int)b.Get(e, Atspi.IText, "CharacterCount"));
            Assert.Equal(0, input.TextReads, "the bridge never asked the input handler for a secure field's text");
            Assert.False(all.Any(x => x.Contains("hunter", StringComparison.Ordinal)), "no event carries the secret");
        });

        t.Test("selection/a list reports its selected items and SelectChild activates an item; tree-like items carry level and expanded state", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            Assert.SequenceEqual(new object[] { Atspi.IAccessible, Atspi.IComponent, Atspi.ISelection }, (object[])b.Call(P(5), Atspi.IAccessible, "GetInterfaces")[0]);
            Assert.Equal(1, (int)b.Get(P(5), Atspi.ISelection, "NSelectedChildren"));
            Assert.Equal(Ref(6), R(b.Call(P(5), Atspi.ISelection, "GetSelectedChild", "i", 0)[0]));
            Assert.True((bool)b.Call(P(5), Atspi.ISelection, "IsChildSelected", "i", 0)[0]);
            Assert.False((bool)b.Call(P(5), Atspi.ISelection, "IsChildSelected", "i", 1)[0]);
            Assert.True((bool)b.Call(P(5), Atspi.ISelection, "SelectChild", "i", 1)[0]);
            Assert.False((bool)b.Call(P(5), Atspi.ISelection, "ClearSelection")[0], "not supported");
            Assert.SequenceEqual(new[] { "files/b:Click" }, rig.Source.Performed);
            Assert.Equal("level=1;posinset=1;setsize=2", string.Join(";", ((Dictionary<object, object>)b.Call(P(6), Atspi.IAccessible, "GetAttributes")[0]).Select(kv => $"{kv.Key}={kv.Value}")));
            Assert.SequenceEqual(new uint[] { 1136658176, 0 }, U(b.Call(P(6), Atspi.IAccessible, "GetState")[0]), "enabled expandable expanded selectable selected sensitive showing visible");
            Assert.Equal("level=2;posinset=2;setsize=2", string.Join(";", ((Dictionary<object, object>)b.Call(P(7), Atspi.IAccessible, "GetAttributes")[0]).Select(kv => $"{kv.Key}={kv.Value}")));
        });

        t.Test("table/100,000-row virtualized grid: NRows from the model, only materialized rows are children, cells know their position", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            string g = P(8);
            Assert.Equal(55u, (uint)b.Call(g, Atspi.IAccessible, "GetRole")[0]);
            Assert.SequenceEqual(new object[] { Atspi.IAccessible, Atspi.IComponent, Atspi.ISelection, Atspi.ITable }, (object[])b.Call(g, Atspi.IAccessible, "GetInterfaces")[0]);
            Assert.Equal(100_000, (int)b.Get(g, Atspi.ITable, "NRows"));
            Assert.Equal(2, (int)b.Get(g, Atspi.ITable, "NColumns"));
            Assert.Equal(3, (int)b.Get(g, Atspi.IAccessible, "ChildCount"), "header row + the 2 rendered rows");
            Assert.True(new AtspiStateSet(((uint[])U(b.Call(g, Atspi.IAccessible, "GetState")[0]))[0]).Has(AtspiState.ManagesDescendants));
            Assert.Equal(Ref(14), R(b.Call(g, Atspi.ITable, "GetAccessibleAt", "ii", 50, 1)[0]));
            Assert.Equal("(," + Atspi.NullPath + ")", R(b.Call(g, Atspi.ITable, "GetAccessibleAt", "ii", 70_000, 0)[0]), "virtualized row: not materialized");
            Assert.Equal(Ref(11), R(b.Call(g, Atspi.ITable, "GetColumnHeader", "i", 1)[0]));
            Assert.Equal("Customer", (string)b.Call(g, Atspi.ITable, "GetColumnDescription", "i", 1)[0]);
            Assert.Equal(101, (int)b.Call(g, Atspi.ITable, "GetIndexAt", "ii", 50, 1)[0]);
            Assert.Equal(50, (int)b.Call(g, Atspi.ITable, "GetRowAtIndex", "i", 101)[0]);
            Assert.Equal(1, (int)b.Call(g, Atspi.ITable, "GetColumnAtIndex", "i", 101)[0]);
            Assert.Equal("True,50,1,1,1,True", string.Join(",", b.Call(g, Atspi.ITable, "GetRowColumnExtentsAtIndex", "i", 101)));
            Assert.SequenceEqual(new object[] { 50 }, (object[])b.Call(g, Atspi.ITable, "GetSelectedRows")[0]);
            Assert.Equal(1, (int)b.Get(g, Atspi.ITable, "NSelectedRows"));
            Assert.False((bool)b.Call(g, Atspi.ITable, "IsSelected", "ii", 51, 0)[0]);
            string cell = P(14);
            Assert.Equal(56u, (uint)b.Call(cell, Atspi.IAccessible, "GetRole")[0]);
            Assert.Equal("Acme", (string)b.Get(cell, Atspi.IAccessible, "Name"));
            Assert.SequenceEqual(new object[] { Atspi.IAccessible, Atspi.IComponent, Atspi.ITableCell }, (object[])b.Call(cell, Atspi.IAccessible, "GetInterfaces")[0]);
            Assert.Equal("50,1", string.Join(",", (object[])b.Get(cell, Atspi.ITableCell, "Position")));
            Assert.Equal(Ref(8), R(b.Get(cell, Atspi.ITableCell, "Table")));
            Assert.Equal(Ref(11), Rs(b.Call(cell, Atspi.ITableCell, "GetColumnHeaderCells")[0]));
            Assert.Equal("True,50,1,1,1", string.Join(",", b.Call(cell, Atspi.ITableCell, "GetRowColumnSpan")));
            Assert.Equal("rowindex=51;colindex=2", string.Join(";", ((Dictionary<object, object>)b.Call(cell, Atspi.IAccessible, "GetAttributes")[0]).Select(kv => $"{kv.Key}={kv.Value}")));
            Assert.Equal(90u, (uint)b.Call(P(12), Atspi.IAccessible, "GetRole")[0]);
            Assert.Equal(10u, (uint)b.Call(P(10), Atspi.IAccessible, "GetRole")[0]);
            Assert.Equal("-1,0", string.Join(",", (object[])b.Get(P(10), Atspi.ITableCell, "Position")), "header cell: no data row");

            // Workbench selects a row for deletion but only a range of its cells for copying.
            var nodes = Nodes();
            nodes[13] = nodes[13] with { Selected = false };
            nodes[14] = nodes[14] with { Selected = true };
            rig.Source.Set(new AccessibilityTree(nodes, 1));
            Assert.True((bool)b.Call(g, Atspi.ITable, "IsRowSelected", "i", 50)[0]);
            Assert.False((bool)b.Call(g, Atspi.ITable, "IsSelected", "ii", 50, 0)[0]);
            Assert.True((bool)b.Call(g, Atspi.ITable, "IsSelected", "ii", 50, 1)[0]);
            Assert.False((bool)b.Call(g, Atspi.ITable, "GetRowColumnExtentsAtIndex", "i", 100)[5]);
            Assert.False((bool)b.Call(g, Atspi.ITable, "IsSelected", "ii", 50, 2)[0], "outside the grid");
        });

        t.Test("events/name, state, value, children and focus changes become AT-SPI signals with exact bodies", () =>
        {
            using var rig = new Rig();
            var n = Nodes();
            n[1] = n[1] with { Focused = false };
            n[2] = n[2] with { Toggled = AccessibilityToggled.False };
            n[3] = n[3] with { Label = "Save all", Focused = true };
            n[4] = n[4] with { NumericValue = 35 };
            n[7] = N(7, 5, "files/c", AccessibilityRole.ListItem, "c.txt", new(0, 320, 400, 20), AccessibilityActions.Click) with { Selected = false, Level = 2, PositionInSet = 2, SizeOfSet = 2 };
            rig.Source.Set(new AccessibilityTree(n, 3));
            string n19 = $"{F}/n19";
            Assert.SequenceEqual(new[]
            {
                $"{P(5)} Object:ChildrenChanged remove 1 0 {Ref(7)}",
                $"{P(7)} Object:StateChanged defunct 1 0 0",
                $"{P(5)} Object:ChildrenChanged add 1 0 ({Me},{n19})",
                $"{P(2)} Object:StateChanged checked 0 0 0",
                $"{P(3)} Object:PropertyChange accessible-name 0 0 \"Save all\"",
                $"{P(4)} Object:PropertyChange accessible-value 0 0 35",
                $"{P(1)} Object:StateChanged focused 0 0 0",
                $"{P(3)} Object:StateChanged focused 1 0 0",
                $"{P(3)} Focus:Focus  0 0 0",
            }, rig.A11y.TakeEvents());
            Assert.Equal("c.txt", (string)rig.A11y.Get(n19, Atspi.IAccessible, "Name"));
            Assert.Equal(DBusNames.ErrorUnknownObject, rig.A11y.CallRaw(P(7), Atspi.IAccessible, "GetRole").ErrorName, "removed node");
            // Selection moves inside the list; the entry's value changes while it is not the snapshot node.
            var m = (AccessibilityNode[])n.Clone();
            m[6] = m[6] with { Selected = false }; m[7] = m[7] with { Selected = true };
            m[1] = m[1] with { Value = "Zoë 👍 okay" };
            m[3] = m[3] with { Bounds = new(15, 75, 90, 24) };
            rig.Source.Set(new AccessibilityTree(m, 3));
            Assert.SequenceEqual(new[]
            {
                $"{P(1)} Object:TextChanged insert 8 2 \"ay\"",
                $"{P(3)} Object:BoundsChanged  0 0 (130,200,180,48)",
                $"{P(6)} Object:StateChanged selected 0 0 0",
                $"{n19} Object:StateChanged selected 1 0 0",
                $"{P(5)} Object:SelectionChanged  0 0 0",
            }, rig.A11y.TakeEvents());
        });

        t.Test("removal/switching collection off makes every object defunct; stale references answer GetState with defunct", () =>
        {
            using var rig = new Rig();
            rig.Source.Set(new AccessibilityTree([], -1));
            var ev = rig.A11y.TakeEvents();
            var expected = new List<string>();
            for (int i = 0; i < 18; i++)
            {
                int top = i switch { 0 => 0, 5 => 1, 8 => 2, _ => -1 };
                if (top >= 0) expected.Add($"{F} Object:ChildrenChanged remove {top} 0 {Ref(i)}");
                expected.Add($"{P(i)} Object:StateChanged defunct 1 0 0");
            }
            Assert.SequenceEqual(expected, ev);
            Assert.SequenceEqual(new uint[] { 64, 0 }, U(rig.A11y.Call(P(3), Atspi.IAccessible, "GetState")[0]), "defunct");
            Assert.Equal(DBusNames.ErrorUnknownObject, rig.A11y.CallRaw(P(3), Atspi.IAccessible, "GetRole").ErrorName);
            Assert.Equal(0, (int)rig.A11y.Get(F, Atspi.IAccessible, "ChildCount"));
            rig.Source.Set(Tree());
            Assert.Equal($"{F}/n19", rig.Window.PathOf("form"), "a node that comes back is a new object");
        });

        t.Test("window/activation and title events; closing the last window removes its frame and unembeds", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            rig.Host.IsActive = false;
            rig.Window.OnActiveChanged(false);
            rig.Host.Title = "Orders (2) — Gpx";
            rig.Window.AfterFrame();
            Assert.SequenceEqual(new[]
            {
                $"{F} Object:StateChanged active 0 0 0",
                $"{F} Window:Deactivate  0 0 \"Orders — Gpx\"",
                $"{F} Object:PropertyChange accessible-name 0 0 \"Orders (2) — Gpx\"",
            }, b.TakeEvents());
            Assert.SequenceEqual(new uint[] { 1126172928, 0 }, U(b.Call(F, Atspi.IAccessible, "GetState")[0]), "no longer active");
            rig.Window.Dispose();
            Until(() => { lock (b.Calls) return b.Calls.Any(m => m.Member == "Unembed"); }, "Unembed");
            lock (b.Signals)
            {
                var ev = b.Signals.Where(m => m.Interface != Atspi.ICache).Select(Describe).ToList();
                Assert.Equal($"{Atspi.RootPath} Object:ChildrenChanged remove 0 0 ({Me},{F})", ev[0]);
                Assert.Equal(1 + 3 + 18 + 1, ev.Count, "root remove, 3 frame child removals, 18 defunct, Window:Destroy");
                Assert.Equal($"{F} Window:Destroy  0 0 \"Orders (2) — Gpx\"", ev[^1]);
            }
            Assert.False(rig.Bridge.Enabled);
            Assert.Equal("off: the last window closed", rig.Bridge.State);
        });

        t.Test("robustness/unknown members, wrong argument types, wrong interfaces and unknown windows get D-Bus errors", () =>
        {
            using var rig = new Rig();
            var b = rig.A11y;
            Assert.Equal(Atspi.ErrorInvalidArgs, b.CallRaw(F, Atspi.IAccessible, "GetChildAtIndex", "s", "zero").ErrorName);
            Assert.Equal(DBusNames.ErrorUnknownMethod, b.CallRaw(P(3), Atspi.IAccessible, "Bogus").ErrorName);
            Assert.Equal(Atspi.ErrorUnknownInterface, b.CallRaw(P(3), Atspi.IText, "GetText", "ii", 0, -1).ErrorName, "a button has no Text interface");
            Assert.Equal(Atspi.ErrorUnknownProperty, b.CallRaw(P(3), Atspi.Properties, "Get", "ss", Atspi.IAccessible, "Nope").ErrorName);
            Assert.Equal(DBusNames.ErrorUnknownObject, b.CallRaw("/org/a11y/atspi/accessible/w99", Atspi.IAccessible, "GetRole").ErrorName);
            Assert.SequenceEqual(new uint[] { 64, 0 }, U(b.Call("/org/a11y/atspi/accessible/w99/n1", Atspi.IAccessible, "GetState")[0]));
            Assert.Equal(DBusNames.ErrorUnknownObject, b.CallRaw("/org/a11y/atspi/accessible/zzz", Atspi.IAccessible, "GetRole").ErrorName);
            Assert.Equal(43u, (uint)b.Call(P(3), Atspi.IAccessible, "GetRole")[0], "still serving after the errors");
        });

        RealBus(t);
    });

    // ---- real session bus + at-spi2-core (Linux host run) ----------------------------------------------------------------------------
    static void RealBus(TestRegistry t)
    {
        const string status = "real-bus/org.a11y.Status and GetAddress answer on the session bus";
        const string registry = "real-bus/embedded in the AT-SPI registry: a second client finds the app, its frame and nodes, acts and receives events";
        if (!Env.IsLinux) { t.Skip(status, "Linux only"); t.Skip(registry, "Linux only"); return; }
        static DBusConnection ConnectSession()
        {
            var address = DBusConnection.SessionBusAddress(out var reason) ?? throw new TestSkippedException(reason);
            return BusPrerequisites.Connect(address, "session");
        }
        static string ReadAtspiAddress(DBusConnection session)
        {
            try
            {
                var reply = session.Call(DBusMessage.MethodCall(Atspi.BusName, Atspi.BusPath, Atspi.BusInterface, "GetAddress"), TimeSpan.FromSeconds(5));
                if (reply is not [string { Length: > 0 } address])
                    throw new AssertionException("org.a11y.Bus.GetAddress did not return an address");
                try { BusPrerequisites.ReadUnixSockets(address); }
                catch (FormatException error)
                { throw new AssertionException($"org.a11y.Bus.GetAddress returned an invalid D-Bus address: {error.Message}"); }
                return address;
            }
            catch (DBusErrorException error) when (error.ErrorName == DBusNames.ErrorServiceUnknown)
            { throw new TestSkippedException("no org.a11y.Bus on the session bus: " + error.Message); }
        }
        t.Test(status, () =>
        {
            using var s = ConnectSession();
            ReadAtspiAddress(s);
            bool Get(string p) => (bool)((DBusVariant)s.Call(DBusMessage.MethodCall(Atspi.BusName, Atspi.BusPath, Atspi.Properties, "Get", "ss", Atspi.StatusInterface, p))[0]).Innermost();
            Report.Add("atspi.status.is_enabled", Get("IsEnabled"));
            Report.Add("atspi.status.screen_reader_enabled", Get("ScreenReaderEnabled"));
            Report.Add("atspi.bus_address_scheme", "unix");
        });
        t.Test(registry, () =>
        {
            using var session = ConnectSession();
            var address = ReadAtspiAddress(session);
            using var bridge = new AtspiBridge(new AtspiBridgeOptions { Mode = "1", SessionBus = () => session, Connect = a => DBusConnection.Connect(a), AppName = "gpx-atspi-test" });
            var src = new FakeSource();
            var win = new AtspiWindow(bridge, new FakeHost(), src);
            try
            {
                // Stop early on a final "off: ..." state and report the state at the end of the wait, not at its start.
                try { Until(() => bridge.Enabled || bridge.State.StartsWith("off:", StringComparison.Ordinal), "embedding into the registry", 10000); }
                catch (AssertionException) { }
                Assert.True(bridge.Enabled, "embedding into the registry: " + bridge.State);
                Until(() => src.Active, "collection on");
                src.Set(Tree());
                Report.Add("atspi.real.state", bridge.State);
                using var at = DBusConnection.Connect(address);
                object[] CallApp(string path, string iface, string member, string sig = "", params object[] args) =>
                    at.Call(DBusMessage.MethodCall(bridge.BusName, path, iface, member, sig, args), TimeSpan.FromSeconds(5));
                var apps = (object[])at.Call(DBusMessage.MethodCall(Atspi.Registry, Atspi.RootPath, Atspi.IAccessible, "GetChildren"), TimeSpan.FromSeconds(5))[0];
                Report.Add("atspi.real.registry_children", apps.Length);
                Assert.True(apps.Any(a => (string)((object[])a)[0] == bridge.BusName), $"the registry lists {bridge.BusName}");
                Assert.Equal(23u, (uint)CallApp(win.FramePath, Atspi.IAccessible, "GetRole")[0]);
                Assert.Equal(3, ((object[])CallApp(win.FramePath, Atspi.IAccessible, "GetChildren")[0]).Length);
                string save = win.PathOf("save")!;
                Assert.Equal(43u, (uint)CallApp(save, Atspi.IAccessible, "GetRole")[0]);
                Assert.True((bool)CallApp(save, Atspi.IAction, "DoAction", "i", 0)[0]);
                Assert.SequenceEqual(new[] { "save:Click" }, src.Performed);
                var got = new List<string>();
                using var sub = at.Subscribe(new DBusMatchRule { Interface = Atspi.EventObject, Member = "StateChanged", Sender = bridge.BusName }, m => { lock (got) got.Add(m.Path + " " + m.ReadBody()[0] + " " + m.ReadBody()[1]); });
                var n = Nodes(); n[1] = n[1] with { Focused = false }; n[3] = n[3] with { Focused = true };
                src.Set(new AccessibilityTree(n, 3));
                Until(() => { lock (got) return got.Contains(save + " focused 1"); }, "StateChanged focused through the real bus");
                Report.Add("atspi.real.events_received", got.Count);
            }
            finally { win.Dispose(); }
            Until(() => !bridge.Enabled, "unembed on close");
        });
    }
}
