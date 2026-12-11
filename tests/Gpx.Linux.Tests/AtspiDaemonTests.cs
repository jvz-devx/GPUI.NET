using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.DBus;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>The AT-SPI bridge on a real message bus: a private dbus-daemon (from PATH, in a temp dir) carries the bridge's traffic, a
/// stand-in registry owns org.a11y.atspi.Registry, and the assistive technology is libdbus itself: dbus-send makes the calls and
/// dbus-monitor records the signals. The daemon validates every message and libdbus decodes them independently of Gpx's wire code.
/// Handlers and tree changes run on one "UI" thread, as the Linux dispatcher does in production. Skips when dbus-daemon, dbus-send or
/// dbus-monitor is not on PATH (the Linux dev shell has them).</summary>
static partial class AtspiTests
{
    static string? OnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    static string Tool(string name) => OnPath(name) ?? throw new TestSkippedException($"no {name} on PATH (the Linux dev shell provides it)");

    /// <summary>A private session-type dbus-daemon listening on a socket in its own temp dir; no service activation.</summary>
    sealed class DaemonBus : IDisposable
    {
        readonly Process _daemon;
        readonly DirectoryInfo _dir;
        public string Address { get; }

        DaemonBus(Process daemon, DirectoryInfo dir, string address) { _daemon = daemon; _dir = dir; Address = address; }

        public static DaemonBus Start()
        {
            string exe = Tool("dbus-daemon");
            Tool("dbus-send"); Tool("dbus-monitor");
            // A unix socket path has room for 107 bytes; a long temp directory falls back to /tmp.
            var dir = Directory.CreateTempSubdirectory("gpx-atspi-bus-");
            if (Encoding.UTF8.GetByteCount(dir.FullName) > 96 && Directory.Exists("/tmp"))
            {
                dir.Delete(true);
                dir = Directory.CreateDirectory(Path.Combine("/tmp", "gpx-atspi-bus-" + Guid.NewGuid().ToString("N")[..12]));
            }
            var config = Path.Combine(dir.FullName, "bus.conf");
            File.WriteAllText(config, $"""
                <busconfig>
                  <type>session</type>
                  <listen>unix:path={Path.Combine(dir.FullName, "bus")}</listen>
                  <auth>EXTERNAL</auth>
                  <policy context="default"><allow send_destination="*"/><allow receive_sender="*"/><allow own="*"/></policy>
                </busconfig>
                """);
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "--config-file=" + config, "--nofork", "--print-address=1" }) psi.ArgumentList.Add(a);
            var p = Process.Start(psi) ?? throw new AssertionException("dbus-daemon did not start");
            var stderr = new StringBuilder();
            p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (stderr) stderr.AppendLine(e.Data); };
            p.BeginErrorReadLine();
            var line = p.StandardOutput.ReadLineAsync();
            if (!line.Wait(5000) || line.Result is not { Length: > 0 } address)
            {
                try { p.Kill(); } catch (InvalidOperationException) { }
                dir.Delete(true);
                string err; lock (stderr) err = stderr.ToString().Trim();
                throw new AssertionException($"dbus-daemon printed no address within 5 s (stderr: {(err.Length > 0 ? err : "none")})");
            }
            return new DaemonBus(p, dir, address.Trim());
        }

        public void Dispose()
        {
            try { _daemon.Kill(); _daemon.WaitForExit(5000); } catch (InvalidOperationException) { }
            _daemon.Dispose();
            try { _dir.Delete(true); } catch (IOException) { }
        }
    }

    /// <summary>One dbus-send call. Body: the reply lines after the header, trimmed and joined with single spaces
    /// ("array [ string \"a\" ]"). Error: "org.freedesktop.DBus.Error.X: message" from an error reply.</summary>
    readonly record struct SendResult(string? Body, string? Error);

    static SendResult DbusSend(string address, string dest, string path, string ifaceMember, params string[] args)
    {
        var psi = new ProcessStartInfo(Tool("dbus-send")) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "--bus=" + address, "--print-reply", "--reply-timeout=5000", "--dest=" + dest, path, ifaceMember }) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(10000)) { p.Kill(); throw new AssertionException($"dbus-send {ifaceMember} on {path} hung"); }
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            var err = stderr.Result.Trim();
            if (err.StartsWith("Error ", StringComparison.Ordinal)) return new(null, err[6..]);
            throw new AssertionException($"dbus-send {ifaceMember} on {path} failed (exit {p.ExitCode}): {err}");
        }
        var lines = stdout.Result.Split('\n').Skip(1).Select(l => l.Trim()).Where(l => l.Length > 0);
        return new(Normalize(string.Join(" ", lines)), null);
    }

    static string Normalize(string s) => System.Text.RegularExpressions.Regex.Replace(s, " {2,}", " ");

    /// <summary>dbus-monitor on the bus, filtered to one sender's signals; each message is "path interface.member | body".</summary>
    sealed class SignalMonitor : IDisposable
    {
        readonly Process _p;
        readonly List<string> _messages = [];
        readonly StringBuilder _current = new();
        string? _head;
        readonly ManualResetEventSlim _ready = new();

        public SignalMonitor(string address, string sender)
        {
            var psi = new ProcessStartInfo(Tool("dbus-monitor")) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add("--address"); psi.ArgumentList.Add(address);
            psi.ArgumentList.Add($"type='signal',sender='{sender}'");
            _p = Process.Start(psi)!;
            _p.ErrorDataReceived += (_, _) => { };
            _p.BeginErrorReadLine();
            _p.OutputDataReceived += (_, e) => OnLine(e.Data);
            _p.BeginOutputReadLine();
            if (!_ready.Wait(5000)) throw new AssertionException("dbus-monitor did not become a monitor within 5 s");
        }

        void OnLine(string? line)
        {
            lock (_messages)
            {
                if (line is null || (line.Length > 0 && !char.IsWhiteSpace(line[0]))) Flush();
                if (line is null) return;
                if (line.Length > 0 && !char.IsWhiteSpace(line[0]))
                {
                    if (line.Contains("member=NameLost", StringComparison.Ordinal)) { _ready.Set(); _head = null; return; }
                    var path = Field(line, "path=", ';'); var iface = Field(line, "interface=", ';'); var member = Field(line, "member=", '\0');
                    _head = $"{path} {iface}.{member}";
                }
                else if (_head is not null) { if (_current.Length > 0) _current.Append(' '); _current.Append(line.Trim()); }
            }
        }

        void Flush()
        {
            if (_head is not null) _messages.Add(Normalize($"{_head} | {_current}"));
            _head = null; _current.Clear();
        }

        static string Field(string line, string key, char end)
        {
            int i = line.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return "";
            i += key.Length;
            int j = end == '\0' ? line.Length : line.IndexOf(end, i);
            return line[i..(j < 0 ? line.Length : j)];
        }

        /// <summary>Signals seen so far (complete messages only; the last one completes when the next starts).</summary>
        public List<string> Messages { get { lock (_messages) return [.. _messages]; } }

        /// <summary>Waits until a message contains every given fragment; returns it.</summary>
        public string WaitFor(string what, params string[] fragments)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5000)
            {
                lock (_messages)
                {
                    // The current (unflushed) message counts once its body is complete enough to match.
                    var all = _head is null ? _messages : [.. _messages, Normalize($"{_head} | {_current}")];
                    foreach (var m in all) if (fragments.All(f => m.Contains(f, StringComparison.Ordinal))) return m;
                }
                Thread.Sleep(5);
            }
            throw new AssertionException($"no signal for {what} ({string.Join(" + ", fragments)}); saw:\n  " + string.Join("\n  ", Messages));
        }

        public void Dispose()
        {
            try { _p.Kill(); _p.WaitForExit(5000); } catch (InvalidOperationException) { }
            _p.Dispose();
        }
    }

    /// <summary>A single "UI" thread: the bridge posts handlers and tree work here, like LinuxDispatcher.DispatchOnMainThread.
    /// Exceptions that escape a posted action are recorded (the real dispatcher would report them as unhandled callback errors).</summary>
    sealed class UiLoop : IDisposable
    {
        readonly BlockingCollection<Action> _queue = new();
        readonly Thread _thread;
        public readonly ConcurrentQueue<Exception> Escaped = new();
        public int ThreadId { get; private set; }

        public UiLoop()
        {
            var started = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                ThreadId = Environment.CurrentManagedThreadId;
                started.Set();
                foreach (var a in _queue.GetConsumingEnumerable())
                {
                    try { a(); } catch (Exception e) { Escaped.Enqueue(e); }
                }
            }) { IsBackground = true, Name = "atspi-test-ui" };
            _thread.Start();
            started.Wait();
        }

        public bool IsUiThread => Environment.CurrentManagedThreadId == ThreadId;
        public void Post(Action a) { try { _queue.Add(a); } catch (InvalidOperationException) { } }

        public T Run<T>(Func<T> f)
        {
            if (IsUiThread) return f();
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(() => { try { tcs.SetResult(f()); } catch (Exception e) { tcs.SetException(e); } });
            if (!tcs.Task.Wait(10000)) throw new AssertionException("the UI thread did not run the action within 10 s");
            return tcs.Task.Result;
        }

        public void Run(Action a) => Run(() => { a(); return 0; });

        /// <summary>Runs everything posted so far (and what that posts, once).</summary>
        public void Drain() { Run(() => { }); Run(() => { }); }

        public void Dispose() { _queue.CompleteAdding(); _thread.Join(5000); }
    }

    sealed class LoopHost(UiLoop ui) : IAtspiWindowHost
    {
        public string Title { get; set; } = "Orders — Gpx";
        public bool IsActive { get; set; } = true;
        public float ScaleFactor => 2;
        public (int X, int Y) ClientOriginOnScreen() => (100, 50);
        public Size ContentSize => new(400, 600);
        public IPlatformInputHandler? InputHandler { get; set; }
        public bool IsUiThread => ui.IsUiThread;
        public string? ReadClipboardText() => null;
        public bool TryWriteClipboardText(string text) => false;
    }

    /// <summary>Owns org.a11y.atspi.Registry and answers Embed/Unembed at the registry root, recording them.</summary>
    sealed class StandInRegistry : IDisposable
    {
        public readonly DBusConnection Connection;
        readonly IDisposable _root;
        public readonly List<string> Calls = [];
        readonly List<DBusMessage> _held = [];

        /// <summary>holdEmbed: Embed calls get no reply until <see cref="ReleaseEmbed"/>, pinning the bridge between connecting and
        /// being embedded.</summary>
        public StandInRegistry(string address, bool holdEmbed = false)
        {
            Connection = DBusConnection.Connect(address);
            _root = Connection.RegisterObject(Atspi.RootPath, m =>
            {
                lock (Calls) Calls.Add($"{m.Member}({m.Signature})");
                if (holdEmbed && m.Member == "Embed") { lock (_held) _held.Add(m); return null; }
                return m.Member switch
                {
                    "Embed" => EmbedReply(m),
                    "Unembed" => m.CreateReply(),
                    _ => m.CreateError(DBusNames.ErrorUnknownMethod, m.Member ?? ""),
                };
            });
            var reply = Connection.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "RequestName", "su", Atspi.Registry, 0u));
            if (reply is not [1u]) throw new AssertionException("could not own " + Atspi.Registry);
        }

        DBusMessage EmbedReply(DBusMessage m) => m.CreateReply("(so)", new object[] { new object[] { Connection.UniqueName!, new ObjectPath(Atspi.RootPath) } });

        /// <summary>Answers the held Embed calls (the caller may be gone by then).</summary>
        public void ReleaseEmbed()
        {
            DBusMessage[] held;
            lock (_held) { held = [.. _held]; _held.Clear(); }
            foreach (var m in held)
                try { Connection.Send(EmbedReply(m)); } catch (DBusErrorException) { }
        }

        public List<string> Taken { get { lock (Calls) return [.. Calls]; } }
        public void Dispose() { _root.Dispose(); Connection.Dispose(); }
    }

    /// <summary>The bridge forced on (GPX_LINUX_A11Y=1) over a private dbus-daemon, one window serving the representative tree, handlers
    /// on a UI loop. Q/Prop call the app through dbus-send.</summary>
    sealed class DaemonRig : IDisposable
    {
        public readonly DaemonBus Bus;
        public readonly StandInRegistry Registry;
        public readonly UiLoop Ui = new();
        public readonly AtspiBridge Bridge;
        public readonly FakeSource Source = new();
        public readonly AtspiWindow Window;
        public readonly LoopHost Host;
        bool _disposed;

        public DaemonRig(bool withTree = true)
        {
            Bus = DaemonBus.Start();
            try
            {
                Registry = new StandInRegistry(Bus.Address);
                Host = new LoopHost(Ui);
                Bridge = new AtspiBridge(new AtspiBridgeOptions
                {
                    Mode = "1", BusAddress = Bus.Address, AppName = "gpx-daemon-test", Post = Ui.Post,
                    Connect = a => DBusConnection.Connect(a, Ui.Post, TimeSpan.FromSeconds(3)),
                });
                Window = Ui.Run(() => new AtspiWindow(Bridge, Host, Source));
                Until(() => Bridge.Enabled, "the bridge to embed over the daemon (" + Bridge.State + ")");
                Until(() => Source.Active, "tree collection to switch on");
                App = Bridge.BusName;
                if (withTree) Ui.Run(() => Source.Set(Tree()));
                Ui.Drain();
            }
            catch { Bus.Dispose(); throw; }
        }

        /// <summary>The bridge's unique name on the bus, kept after it leaves (calls then go to a name that is gone).</summary>
        public string App { get; } = "";

        public SendResult Call(string path, string ifaceMember, params string[] args) => DbusSend(Bus.Address, App, path, ifaceMember, args);

        /// <summary>The reply body; fails on an error reply.</summary>
        public string Q(string path, string ifaceMember, params string[] args)
        {
            var r = Call(path, ifaceMember, args);
            if (r.Error is not null) throw new AssertionException($"{ifaceMember} on {path}: {r.Error}");
            return r.Body!;
        }

        public string Prop(string path, string iface, string name) => Q(path, Atspi.Properties + ".Get", "string:" + iface, "string:" + name);

        public SignalMonitor Monitor() => new(Bus.Address, App);

        public void AssertNoEscapes()
        {
            if (!Ui.Escaped.IsEmpty) throw new AssertionException("exceptions escaped UI-thread handlers: " + string.Join(" | ", Ui.Escaped.Select(e => e.GetType().Name + ": " + e.Message)));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { Ui.Run(() => { Window.Dispose(); Bridge.Dispose(); }); } catch (Exception) { }
            Ui.Dispose();
            Registry?.Dispose();
            Bus.Dispose();
        }
    }

    static string RefText(string bus, string path) => $"struct {{ string \"{bus}\" object path \"{path}\" }}";

    static void RegisterDaemon(TestRegistry t)
    {
        const string group = "daemon/";
        if (!Env.IsLinux)
        {
            foreach (var n in DaemonTestNames) t.Skip(group + n, "Linux only");
            return;
        }

        t.Test(group + DaemonTestNames[0], () =>
        {
            using var rig = new DaemonRig();
            string app = rig.App;
            Assert.Equal($"array [ {RefText(app, F)} ]", rig.Q(Atspi.RootPath, Atspi.IAccessible + ".GetChildren"), "the application root lists the frame");
            Assert.Equal("uint32 75", rig.Q(Atspi.RootPath, Atspi.IAccessible + ".GetRole"), "application role");
            Assert.Equal("variant string \"gpx-daemon-test\"", rig.Prop(Atspi.RootPath, Atspi.IAccessible, "Name"));
            Assert.Equal($"variant {RefText(rig.Registry.Connection.UniqueName!, Atspi.RootPath)}", rig.Prop(Atspi.RootPath, Atspi.IAccessible, "Parent"), "embedded under the registry");
            Assert.Equal("uint32 23", rig.Q(F, Atspi.IAccessible + ".GetRole"), "frame role");
            Assert.Equal("variant string \"Orders — Gpx\"", rig.Prop(F, Atspi.IAccessible, "Name"), "frame name is the title (UTF-8 em dash)");
            Assert.Equal($"array [ {RefText(app, P(0))} {RefText(app, P(5))} {RefText(app, P(8))} ]", rig.Q(F, Atspi.IAccessible + ".GetChildren"));
            Assert.Equal($"array [ {RefText(app, P(1))} {RefText(app, P(2))} {RefText(app, P(3))} {RefText(app, P(4))} ]", rig.Q(P(0), Atspi.IAccessible + ".GetChildren"));
            Assert.Equal("uint32 43", rig.Q(P(3), Atspi.IAccessible + ".GetRole"), "Save is a push button");
            Assert.Equal("string \"push button\"", rig.Q(P(3), Atspi.IAccessible + ".GetRoleName"));
            Assert.Equal("variant string \"Save\"", rig.Prop(P(3), Atspi.IAccessible, "Name"));
            Assert.Equal("variant int32 0", rig.Prop(P(3), Atspi.IAccessible, "ChildCount"));
            Assert.Equal($"variant {RefText(app, P(0))}", rig.Prop(P(3), Atspi.IAccessible, "Parent"));
            Assert.Equal("int32 2", rig.Q(P(3), Atspi.IAccessible + ".GetIndexInParent"));
            Assert.Equal("array [ uint32 1124075776 uint32 0 ]", rig.Q(P(3), Atspi.IAccessible + ".GetState"), "button: enabled sensitive focusable showing visible");
            Assert.Equal("int16 -1", rig.Q(P(3), Atspi.IComponent + ".GetMDIZOrder"));
            Assert.Equal("struct { int32 130 int32 200 int32 160 int32 48 }", rig.Q(P(3), Atspi.IComponent + ".GetExtents", "uint32:0"), "screen extents at scale 2, origin 100,50");
            Assert.Equal("variant double 30", rig.Prop(P(4), Atspi.IValue, "CurrentValue"), "slider value");
            Assert.Equal("variant int32 100000", rig.Prop(P(8), Atspi.ITable, "NRows"), "virtualized grid rows");
            var items = rig.Q(Atspi.CachePath, Atspi.ICache + ".GetItems");
            Assert.True(items.StartsWith("array [ struct {", StringComparison.Ordinal) && items.Contains("string \"Save\"", StringComparison.Ordinal)
                && items.Contains($"object path \"{P(17)}\"", StringComparison.Ordinal), "the cache lists every node: " + items[..Math.Min(400, items.Length)]);
            rig.AssertNoEscapes();
        });

        t.Test(group + DaemonTestNames[1], () =>
        {
            using var rig = new DaemonRig();
            using var mon = rig.Monitor();
            var n = Nodes(); n[1] = n[1] with { Focused = false }; n[3] = n[3] with { Focused = true, Label = "Save all" };
            rig.Ui.Run(() => rig.Source.Set(new AccessibilityTree(n, 3)));
            mon.WaitFor("focus leaves Name", $"{P(1)} {Atspi.EventObject}.StateChanged", "string \"focused\" int32 0 int32 0 variant int32 0 array [ ]");
            mon.WaitFor("focus on Save", $"{P(3)} {Atspi.EventObject}.StateChanged", "string \"focused\" int32 1 int32 0 variant int32 0 array [ ]");
            mon.WaitFor("Focus:Focus", $"{P(3)} {Atspi.EventFocus}.Focus");
            mon.WaitFor("rename", $"{P(3)} {Atspi.EventObject}.PropertyChange", "string \"accessible-name\" int32 0 int32 0 variant string \"Save all\"");
            // A child added under the form and the slider removed.
            var m = n.Take(4).Append(N(4, 0, "note", AccessibilityRole.StaticText, "Saved ✓", new(15, 140, 200, 20))).Concat(n.Skip(5)).ToArray();
            rig.Ui.Run(() => rig.Source.Set(new AccessibilityTree(m, 3)));
            mon.WaitFor("slider removed", $"{P(0)} {Atspi.EventObject}.ChildrenChanged", "string \"remove\" int32 3", P(4));
            mon.WaitFor("slider defunct", $"{P(4)} {Atspi.EventObject}.StateChanged", "string \"defunct\" int32 1");
            mon.WaitFor("note added", $"{P(0)} {Atspi.EventObject}.ChildrenChanged", "string \"add\" int32 3", $"{F}/n19");
            mon.WaitFor("cache add", $"{Atspi.CachePath} {Atspi.ICache}.AddAccessible", $"{F}/n19", "string \"Saved ✓\"");
            mon.WaitFor("cache remove", $"{Atspi.CachePath} {Atspi.ICache}.RemoveAccessible", P(4));
            Assert.Equal("array [ uint32 64 uint32 0 ]", rig.Q(P(4), Atspi.IAccessible + ".GetState"), "a stale reference answers defunct");
            Assert.True(rig.Call(P(4), Atspi.IAccessible + ".GetRole").Error?.StartsWith(DBusNames.ErrorUnknownObject, StringComparison.Ordinal) == true, "other calls on it fail");
            var items = rig.Q(Atspi.CachePath, Atspi.ICache + ".GetItems");
            Assert.False(items.Contains($"object path \"{P(4)}\"", StringComparison.Ordinal), "the cache no longer lists the removed slider");
            Assert.True(items.Contains($"object path \"{F}/n19\"", StringComparison.Ordinal), "the cache lists the new note");
            rig.AssertNoEscapes();
        });

        t.Test(group + DaemonTestNames[2], () =>
        {
            using var rig = new DaemonRig();
            // Hebrew (right-to-left) between Latin words, an emoji with a skin-tone modifier (two code points, one grapheme) and a flag.
            const string value = "abc שלום 👍🏽 ok 🇳🇱";
            var input = new FakeInput(value, new Utf16Selection(new Utf16Range(4, 8), false)); // "שלום" selected
            var n = Nodes(); n[1] = n[1] with { Value = value };
            rig.Ui.Run(() => { rig.Host.InputHandler = input; rig.Source.Set(new AccessibilityTree(n, 1)); rig.Window.AfterFrame(); });
            string field = P(1);
            Assert.Equal($"string \"{value}\"", rig.Q(field, Atspi.IText + ".GetText", "int32:0", "int32:-1"), "whole text through the daemon");
            Assert.Equal("variant int32 17", rig.Prop(field, Atspi.IText, "CharacterCount"), "code points, not UTF-16 units");
            Assert.Equal("variant int32 8", rig.Prop(field, Atspi.IText, "CaretOffset"), "caret at the selection end");
            Assert.Equal("int32 4 int32 8", rig.Q(field, Atspi.IText + ".GetSelection", "int32:0"));
            Assert.Equal("int32 1", rig.Q(field, Atspi.IText + ".GetNSelections"));
            Assert.Equal("string \"שלום\"", rig.Q(field, Atspi.IText + ".GetText", "int32:4", "int32:8"));
            Assert.Equal("int32 128077", rig.Q(field, Atspi.IText + ".GetCharacterAtOffset", "int32:9"), "U+1F44D");
            Assert.Equal("int32 127997", rig.Q(field, Atspi.IText + ".GetCharacterAtOffset", "int32:10"), "the skin-tone modifier is its own code point");
            Assert.Equal("string \"👍🏽\" int32 9 int32 11", rig.Q(field, Atspi.IText + ".GetStringAtOffset", "int32:10", "uint32:0"), "CHAR granularity is the grapheme");
            Assert.Equal("string \"🇳🇱\" int32 15 int32 17", rig.Q(field, Atspi.IText + ".GetTextAtOffset", "int32:15", "uint32:0"), "a flag is one grapheme of two code points");
            Assert.Equal("string \"שלום\" int32 4 int32 8", rig.Q(field, Atspi.IText + ".GetStringAtOffset", "int32:5", "uint32:1"), "word granularity inside right-to-left text");
            Assert.Equal("string \"\" int32 17 int32 17", rig.Q(field, Atspi.IText + ".GetTextAtOffset", "int32:17", "uint32:0"), "empty at the end");
            // The caret moves and the selection collapses: events through the daemon.
            using var mon = rig.Monitor();
            rig.Ui.Run(() => { input.Sel = new Utf16Selection(new Utf16Range(13, 13), false); rig.Window.AfterFrame(); }); // after "👍🏽" (UTF-16 13)
            mon.WaitFor("caret", $"{field} {Atspi.EventObject}.TextCaretMoved", "string \"\" int32 11");
            mon.WaitFor("selection", $"{field} {Atspi.EventObject}.TextSelectionChanged");
            Assert.Equal("int32 0", rig.Q(field, Atspi.IText + ".GetNSelections"));
            rig.AssertNoEscapes();
        });

        t.Test(group + DaemonTestNames[3], () =>
        {
            using var rig = new DaemonRig();
            using var mon = rig.Monitor();
            rig.Ui.Run(rig.Window.Dispose);
            mon.WaitFor("frame removed from the application", $"{Atspi.RootPath} {Atspi.EventObject}.ChildrenChanged", "string \"remove\" int32 0", F);
            mon.WaitFor("Window:Destroy", $"{F} {Atspi.EventWindow}.Destroy");
            mon.WaitFor("nodes defunct", $"{P(3)} {Atspi.EventObject}.StateChanged", "string \"defunct\" int32 1");
            Until(() => !rig.Bridge.Enabled, "the bridge to leave after the last window (" + rig.Bridge.State + ")");
            Until(() => rig.Registry.Taken.Contains("Unembed((so))"), "Unembed at the registry");
            int seen = mon.Messages.Count;
            // Late window hooks after close send nothing and throw nothing.
            rig.Ui.Run(() => { rig.Window.AfterFrame(); rig.Window.OnActiveChanged(false); rig.Source.Set(new AccessibilityTree(Nodes(), 3)); });
            Assert.Equal("org.freedesktop.DBus.Error.ServiceUnknown", rig.Call(F, Atspi.IAccessible + ".GetRole").Error?.Split(':')[0], "the app left the bus");
            Thread.Sleep(50);
            Assert.Equal(seen, mon.Messages.Count, "no signals after the window closed: " + string.Join(" / ", mon.Messages.Skip(seen)));
            rig.AssertNoEscapes();
        });

        t.Test(group + DaemonTestNames[4], () =>
        {
            using var rig = new DaemonRig();
            using var mon = rig.Monitor();
            var src2 = new FakeSource();
            var host2 = new LoopHost(rig.Ui) { Title = "Second" };
            var second = rig.Ui.Run(() => new AtspiWindow(rig.Bridge, host2, src2));
            string f2 = second.FramePath;
            mon.WaitFor("second frame added", $"{Atspi.RootPath} {Atspi.EventObject}.ChildrenChanged", "string \"add\" int32 1", f2);
            mon.WaitFor("Window:Create", $"{f2} {Atspi.EventWindow}.Create", "string \"Second\"");
            Until(() => src2.Active, "collection on in the second window");
            rig.Ui.Run(() => src2.Set(new AccessibilityTree([N(0, -1, "ok", AccessibilityRole.Button, "OK", new(0, 0, 50, 20), ClickFocus)], -1)));
            Assert.Equal($"array [ {RefText(rig.App, F)} {RefText(rig.App, f2)} ]", rig.Q(Atspi.RootPath, Atspi.IAccessible + ".GetChildren"));
            Assert.Equal("int32 1", rig.Q(f2, Atspi.IAccessible + ".GetIndexInParent"));
            Assert.Equal("variant string \"OK\"", rig.Prop(f2 + "/n1", Atspi.IAccessible, "Name"));
            rig.Ui.Run(rig.Window.Dispose); // the first window closes; the second stays
            mon.WaitFor("first frame removed at index 0", $"{Atspi.RootPath} {Atspi.EventObject}.ChildrenChanged", "string \"remove\" int32 0", F);
            Assert.Equal($"array [ {RefText(rig.App, f2)} ]", rig.Q(Atspi.RootPath, Atspi.IAccessible + ".GetChildren"));
            Assert.Equal("int32 0", rig.Q(f2, Atspi.IAccessible + ".GetIndexInParent"), "the second frame moved to index 0");
            Assert.True(rig.Bridge.Enabled, "the bridge stays while a window is open");
            Assert.Equal("array [ uint32 64 uint32 0 ]", rig.Q(P(3), Atspi.IAccessible + ".GetState"), "the closed window's nodes answer defunct");
            rig.Ui.Run(second.Dispose);
            Until(() => !rig.Bridge.Enabled, "leave after the last window");
            rig.AssertNoEscapes();
        });

        t.Test(group + DaemonTestNames[5], () =>
        {
            using var rig = new DaemonRig();
            rig.Bus.Dispose(); // the accessibility bus goes away (at-spi-bus-launcher killed, session ending)
            Until(() => !rig.Bridge.Enabled && rig.Bridge.State.Contains("closed", StringComparison.Ordinal), "the bridge to notice (" + rig.Bridge.State + ")");
            Until(() => !rig.Source.Active, "collection off");
            rig.Ui.Run(() => { rig.Source.Set(Tree()); rig.Window.AfterFrame(); rig.Window.OnActiveChanged(true); rig.Window.Dispose(); });
            rig.Ui.Drain();
            rig.AssertNoEscapes();
        });

        t.Test(group + DaemonTestNames[6], () =>
        {
            using var bus = DaemonBus.Start(); // no registry on this bus: Embed fails with ServiceUnknown
            using var ui = new UiLoop();
            var src = new FakeSource();
            using var bridge = new AtspiBridge(new AtspiBridgeOptions
            {
                Mode = "1", BusAddress = bus.Address, Post = ui.Post, Connect = a => DBusConnection.Connect(a, ui.Post, TimeSpan.FromSeconds(3)),
            });
            var win = ui.Run(() => new AtspiWindow(bridge, new LoopHost(ui), src));
            Until(() => bridge.State.StartsWith("off: cannot join", StringComparison.Ordinal), "the failed Embed to be reported (" + bridge.State + ")");
            Assert.True(bridge.State.Contains(DBusNames.ErrorServiceUnknown, StringComparison.Ordinal), bridge.State);
            ui.Drain();
            Assert.False(bridge.Enabled || src.Active, "no collection when the registry is missing");
            Assert.Equal("", bridge.BusName, "the connection was dropped");
            ui.Run(win.Dispose);
            Assert.True(ui.Escaped.IsEmpty, "nothing escaped");
        });

        t.Test(group + DaemonTestNames[8], () =>
        {
            // Each case pins the bridge between connecting and the registry's Embed reply, changes its windows or disposes it there,
            // and only then lets the registry answer.
            foreach (string c in new[] { "close", "replace", "second", "dispose" })
            {
                using var bus = DaemonBus.Start();
                using var registry = new StandInRegistry(bus.Address, holdEmbed: true);
                using var ui = new UiLoop();
                var src = new FakeSource();
                var src2 = new FakeSource();
                var bridge = new AtspiBridge(new AtspiBridgeOptions
                {
                    Mode = "1", BusAddress = bus.Address, AppName = "gpx-daemon-test", Post = ui.Post,
                    Connect = a => DBusConnection.Connect(a, ui.Post, TimeSpan.FromSeconds(3)),
                });
                var win = ui.Run(() => new AtspiWindow(bridge, new LoopHost(ui), src));
                AtspiWindow? win2 = null;
                Until(() => registry.Taken.Contains("Embed((so))"), $"{c}: the bridge to call Embed ({bridge.State})");
                string app = bridge.BusName;
                Assert.True(app.Length > 0 && !bridge.Enabled && !src.Active, $"{c}: connected, not on before the registry answers ({bridge.State})");
                switch (c)
                {
                    case "close": ui.Run(win.Dispose); break;
                    case "replace": ui.Run(() => { win.Dispose(); win2 = new AtspiWindow(bridge, new LoopHost(ui) { Title = "Next" }, src2); }); break;
                    case "second": win2 = ui.Run(() => new AtspiWindow(bridge, new LoopHost(ui) { Title = "Second" }, src2)); break;
                    default: ui.Run(bridge.Dispose); break;
                }
                ui.Drain();
                registry.ReleaseEmbed();
                if (c is "close" or "dispose")
                {
                    Until(() => !BusNames(bus.Address).Contains($"string \"{app}\"", StringComparison.Ordinal), $"{c}: the bridge's connection to close ({bridge.State})");
                    ui.Drain();
                    Assert.False(bridge.Enabled || src.Active, $"{c}: collection stays off ({bridge.State})");
                    Assert.False(registry.Taken.Contains("Unembed((so))"), $"{c}: nothing to unembed");
                }
                else
                {
                    Until(() => bridge.Enabled && src2.Active, $"{c}: embedded with the open windows collecting ({bridge.State})");
                    Assert.Equal(app, bridge.BusName, $"{c}: the same connection");
                    string frames = c == "replace" ? RefText(app, win2!.FramePath) : $"{RefText(app, win.FramePath)} {RefText(app, win2!.FramePath)}";
                    Assert.Equal($"array [ {frames} ]", DbusSend(bus.Address, app, Atspi.RootPath, Atspi.IAccessible + ".GetChildren").Body, c);
                    ui.Drain();
                    Assert.Equal(c == "second", src.Active, $"{c}: the first window collects only while open");
                }
                ui.Run(() => { win.Dispose(); win2?.Dispose(); bridge.Dispose(); });
                ui.Drain();
                Assert.True(ui.Escaped.IsEmpty, $"{c}: nothing escaped: " + string.Join(" | ", ui.Escaped.Select(e => e.Message)));
            }
        });

        t.Test(group + DaemonTestNames[7], () =>
        {
            using var rig = new DaemonRig();
            string root = Atspi.RootPath;
            Assert.Equal("variant string \"Gpx\"", rig.Prop(root, Atspi.IApplication, "ToolkitName"));
            Assert.Equal("variant string \"2.1\"", rig.Prop(root, Atspi.IApplication, "AtspiVersion"));
            Assert.Equal("", rig.Q(root, Atspi.Properties + ".Set", "string:" + Atspi.IApplication, "string:Id", "variant:int32:7"), "the registry sets Application.Id");
            Assert.Equal("variant int32 7", rig.Prop(root, Atspi.IApplication, "Id"));
            Assert.True(rig.Call(root, Atspi.Properties + ".Set", "string:" + Atspi.IAccessible, "string:Name", "variant:string:x").Error?
                .StartsWith(Atspi.ErrorPropertyReadOnly, StringComparison.Ordinal) == true, "Name is read-only");
            Assert.Equal("variant int32 1", rig.Prop(root, Atspi.IAccessible, "ChildCount"));
            Assert.Equal($"{RefText(rig.App, F)}", rig.Q(root, Atspi.IAccessible + ".GetChildAtIndex", "int32:0"));
            Assert.Equal($"{RefText("", Atspi.NullPath)}", rig.Q(root, Atspi.IAccessible + ".GetChildAtIndex", "int32:5"), "out of range: the null reference");
            Assert.Equal("int32 -1", rig.Q(root, Atspi.IAccessible + ".GetIndexInParent"));
            Assert.Equal("array [ dict entry( string \"toolkit\" string \"Gpx\" ) ]", rig.Q(root, Atspi.IAccessible + ".GetAttributes"));
            Assert.Equal("string \"\"", rig.Q(root, Atspi.IApplication + ".GetLocale", "uint32:0"));
            foreach (var path in new[] { root, F, P(3), Atspi.CachePath })
            {
                var xml = rig.Q(path, Atspi.Introspectable + ".Introspect");
                Assert.True(xml.StartsWith("string \"", StringComparison.Ordinal) && xml.Contains("<interface name=", StringComparison.Ordinal), $"Introspect on {path}: {xml[..Math.Min(120, xml.Length)]}");
            }
            Assert.True(rig.Call(root, Atspi.IAccessible + ".GetNothing").Error?.StartsWith(DBusNames.ErrorUnknownMethod, StringComparison.Ordinal) == true, "unknown member");
            rig.AssertNoEscapes();
        });
    }

    static readonly string[] DaemonTestNames =
    [
        "an independent client enumerates the tree: application, frame, nodes, names, roles, states, extents and the cache",
        "focus, rename, children added and removed reach a monitor with exact bodies; a removed node answers defunct and leaves the cache",
        "text over the wire: bidi and emoji text, code-point offsets, graphemes, words, caret, selection and their events",
        "closing the last window while a client listens: ChildrenChanged, Destroy and defunct, then Unembed; late hooks send nothing",
        "a second window opened and closed while a client listens: frames added and removed at their index, the other window keeps serving",
        "the accessibility bus going away switches collection off; later tree changes, frames, focus changes and closes send and throw nothing",
        "no registry on the accessibility bus: Embed fails, the state says why, the connection is dropped and collection stays off",
        "the application root over the wire: Application properties, the registry setting Id, read-only Name, children, attributes, Introspect",
        "while Embed is pending: closing the only window, replacing it, opening a second or disposing the bridge ends in the right state",
    ];

    /// <summary>ListNames on the bus, as dbus-send prints it.</summary>
    static string BusNames(string address) =>
        DbusSend(address, DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus + ".ListNames").Body ?? "";
}
