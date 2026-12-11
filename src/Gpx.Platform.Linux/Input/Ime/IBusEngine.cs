// IBus input contexts over the project's D-Bus client. Same interface GTK's and Qt's IBus modules use:
// org.freedesktop.IBus.CreateInputContext (private IBus bus) or org.freedesktop.IBus.Portal.CreateInputContext (session bus, the
// flatpak path; Fcitx5's ibus frontend serves it too), then org.freedesktop.IBus.InputContext: SetCapabilities(PREEDIT_TEXT|FOCUS),
// FocusIn/FocusOut/Reset, ProcessKeyEvent(keyval, keycode-8, state|RELEASE) → handled?, SetCursorLocation(x, y, w, h) in root
// coordinates; signals CommitText, UpdatePreeditText(+WithMode), Show/HidePreeditText, ForwardKeyEvent. Key events are pipelined; each
// reply arrives through the UI post function in wire order with the signals (DBusConnection.CallWithCallback), so a CommitText sent
// before a "not handled" reply is applied before the passed-through key. A reply that does not come within KeyTimeout passes the key on.
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux.Input.Ime;

internal sealed class IBusEngine : IImeEngine
{
    public const string InputContextInterface = "org.freedesktop.IBus.InputContext";
    public const uint CapPreeditText = 1, CapFocus = 8, ReleaseMask = 1u << 30;

    readonly bool _ownsBus;
    bool _disposed;
    readonly List<IBusContext> _contexts = [];

    IBusEngine(DBusConnection bus, string service, string iface, string description, bool ownsBus)
    {
        Bus = bus; Service = service; CreateInterface = iface; _ownsBus = ownsBus;
        Name = "ibus " + description;
    }

    /// <summary>The private IBus bus (address from IBUS_ADDRESS or the ibus address file).</summary>
    public static IBusEngine Private(DBusConnection bus, string description, bool ownsBus = true) =>
        new(bus, "org.freedesktop.IBus", "org.freedesktop.IBus", description, ownsBus);
    /// <summary>org.freedesktop.portal.IBus on the session bus.</summary>
    public static IBusEngine Portal(DBusConnection bus, bool ownsBus = true) =>
        new(bus, "org.freedesktop.portal.IBus", "org.freedesktop.IBus.Portal", "portal (org.freedesktop.portal.IBus on the session bus)", ownsBus);

    public DBusConnection Bus { get; }
    public string Service { get; }
    public string CreateInterface { get; }
    public string Name { get; }
    public string Status => !Bus.IsConnected ? "failed: bus closed" + (Bus.CloseReason is { } r ? " (" + r.Message + ")" : "") : _disposed ? "closed" : LastError is { } e ? "ready (last error: " + e + ")" : "ready";
    public bool IsAlive => !_disposed && Bus.IsConnected;
    /// <summary>How long a ProcessKeyEvent may take before the key is passed through anyway.</summary>
    public TimeSpan KeyTimeout { get; set; } = TimeSpan.FromSeconds(3);
    public string? LastError { get; internal set; }
    internal IReadOnlyList<IBusContext> Contexts => _contexts;

    public IImeContext CreateContext(nint window, IImeContextSink sink)
    {
        var c = new IBusContext(this, window, sink);
        _contexts.Add(c);
        c.Create();
        return c;
    }

    internal void Forget(IBusContext c) => _contexts.Remove(c);

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var c in _contexts.ToArray()) c.Dispose();
        _disposed = true;
        if (_ownsBus) Bus.Dispose();
    }

    /// <summary>The string inside an IBusText variant ((sa{sv}sv): name, attachments, text, attributes); plain strings pass through.</summary>
    public static string TextOf(object? v)
    {
        while (v is DBusVariant dv) v = dv.Value;
        if (v is object[] arr && arr.Length >= 3 && arr[2] is string s) return s;
        return v as string ?? "";
    }
}

internal sealed class IBusContext : IImeContext
{
    readonly IBusEngine _e;
    readonly nint _window;
    readonly IImeContextSink _sink;
    IDisposable? _signals;
    bool _disposed, _visible = true;
    string _preedit = "";
    uint _cursor;
    bool _commitMode;

    internal IBusContext(IBusEngine engine, nint window, IImeContextSink sink) { _e = engine; _window = window; _sink = sink; }

    public ObjectPath? Path { get; private set; }
    public bool IsReady => !_disposed && Path is not null && _e.IsAlive;
    public event Action? ReadyChanged;
    /// <summary>ProcessKeyEvent calls without a reply yet (tests/diagnostics).</summary>
    public int KeysInFlight { get; private set; }
    public int KeyTimeouts { get; private set; }

    internal void Create()
    {
        _e.Bus.Closed += _ => ReadyChanged?.Invoke();
        _e.Bus.CallWithCallback(DBusMessage.MethodCall(_e.Service, "/org/freedesktop/IBus", _e.CreateInterface, "CreateInputContext", "s", "gpx"), reply =>
        {
            if (reply.Type == DBusMessageType.Error) { _e.LastError = "CreateInputContext: " + reply.ErrorName; return; }
            if (reply.ReadBody() is not [ObjectPath path] || _disposed) return;
            try
            {
                _signals = _e.Bus.Subscribe(new DBusMatchRule { Interface = IBusEngine.InputContextInterface, Path = path.Value }, OnSignal);
            }
            catch (DBusErrorException ex) { _e.LastError = "AddMatch: " + ex.Message; return; }
            Path = path;
            Fire("SetCapabilities", "u", IBusEngine.CapPreeditText | IBusEngine.CapFocus);
            ReadyChanged?.Invoke();
        }, TimeSpan.FromSeconds(5));
    }

    void Fire(string member, string signature = "", params object[] args)
    {
        if (Path is not { } p || !_e.Bus.IsConnected) return;
        var m = DBusMessage.MethodCall(_e.Service, p.Value, IBusEngine.InputContextInterface, member, signature, args);
        m.Flags |= DBusMessageFlags.NoReplyExpected;
        try { _e.Bus.Send(m); } catch (DBusErrorException ex) { _e.LastError = member + ": " + ex.Message; }
    }

    public void FocusIn() => Fire("FocusIn");
    public void FocusOut() => Fire("FocusOut");
    public void Reset() { _preedit = ""; _cursor = 0; Fire("Reset"); }
    public void SetCursorLocation(ImeRect window, ImeRect root) => Fire("SetCursorLocation", "iiii", root.X, root.Y, root.Width, root.Height);

    public bool ProcessKey(in ImeKey key)
    {
        if (!IsReady || Path is not { } p) return false;
        var k = key;
        uint state = (key.State & 0xFFFF) | (key.Press ? 0 : IBusEngine.ReleaseMask);
        uint code = key.Keycode >= 8 ? key.Keycode - 8 : 0; // IBus keycodes are evdev codes (X keycode - 8)
        KeysInFlight++;
        try
        {
            _e.Bus.CallWithCallback(DBusMessage.MethodCall(_e.Service, p.Value, IBusEngine.InputContextInterface, "ProcessKeyEvent", "uuu", key.Keysym, code, state), reply =>
            {
                KeysInFlight--;
                bool handled = reply.Type == DBusMessageType.MethodReturn && reply.ReadBody() is [bool b] && b;
                if (reply.Type == DBusMessageType.Error)
                {
                    if (reply.ErrorName == DBusNames.ErrorTimeout) KeyTimeouts++;
                    _e.LastError = "ProcessKeyEvent: " + reply.ErrorName;
                }
                if (!handled && !_disposed) _sink.Passthrough(k);
            }, _e.KeyTimeout);
        }
        catch (DBusErrorException) { KeysInFlight--; return false; }
        return true;
    }

    void OnSignal(DBusMessage m)
    {
        if (_disposed || m.Path is not { } p || Path is not { } mine || p != mine) return;
        var body = m.ReadBody();
        switch (m.Member)
        {
            case "CommitText":
                _preedit = ""; _cursor = 0;
                _sink.Commit(IBusEngine.TextOf(body.Length > 0 ? body[0] : null));
                break;
            case "UpdatePreeditText" or "UpdatePreeditTextWithMode":
                _preedit = IBusEngine.TextOf(body.Length > 0 ? body[0] : null);
                _cursor = body.Length > 1 && body[1] is uint c ? c : 0;
                _visible = body.Length <= 2 || body[2] is not bool v || v;
                _commitMode = m.Member == "UpdatePreeditTextWithMode" && body.Length > 3 && body[3] is uint mode && mode == 1;
                _sink.Preedit(_visible ? _preedit : "", (int)_cursor, _commitMode);
                break;
            case "ShowPreeditText":
                _visible = true;
                if (_preedit.Length > 0) _sink.Preedit(_preedit, (int)_cursor, _commitMode);
                break;
            case "HidePreeditText":
                _visible = false;
                _sink.Preedit("", 0);
                break;
            case "ForwardKeyEvent" when body is [uint keyval, uint keycode, uint state]:
                _sink.Passthrough(new ImeKey((state & IBusEngine.ReleaseMask) == 0, keycode + 8, state & 0xFFFF, keyval, 0, _window));
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _signals?.Dispose();
        if (Path is { } p && _e.Bus.IsConnected)
        {
            var m = DBusMessage.MethodCall(_e.Service, p.Value, "org.freedesktop.IBus.Service", "Destroy");
            m.Flags |= DBusMessageFlags.NoReplyExpected;
            try { _e.Bus.Send(m); } catch (DBusErrorException) { }
        }
        _e.Forget(this);
    }
}

/// <summary>Finds the private IBus bus: IBUS_ADDRESS, else the address file ibus-daemon writes
/// ($XDG_CONFIG_HOME/ibus/bus/&lt;machine-id&gt;-&lt;host&gt;-&lt;display&gt;, IBUS_ADDRESS= and IBUS_DAEMON_PID= lines). The display part
/// follows ibus_get_socket_path (ibusshare.c): WAYLAND_DISPLAY first (host "unix", the whole name, e.g. "wayland-0"), else the X
/// display number from DISPLAY. On a Wayland session ibus-daemon writes only the WAYLAND_DISPLAY file, and X11 clients of that
/// session (XWayland) find it because they inherit WAYLAND_DISPLAY.</summary>
internal static class IBusDiscovery
{
    public static string? AddressFilePath(Func<string, string?> env, Func<string, string?> readFile)
    {
        if (env("IBUS_ADDRESS_FILE") is { Length: > 0 } explicitPath) return explicitPath;
        string? machine = (readFile("/etc/machine-id") ?? readFile("/var/lib/dbus/machine-id"))?.Trim();
        if (string.IsNullOrEmpty(machine)) return null;
        string host, number;
        if (env("WAYLAND_DISPLAY") is { Length: > 0 } wayland) (host, number) = ("unix", wayland);
        else
        {
            var display = env("DISPLAY");
            if (string.IsNullOrEmpty(display)) return null;
            int colon = display.LastIndexOf(':');
            if (colon < 0) return null;
            host = colon == 0 ? "unix" : display[..colon];
            number = display[(colon + 1)..];
            int dot = number.IndexOf('.');
            if (dot >= 0) number = number[..dot];
        }
        string config = env("XDG_CONFIG_HOME") is { Length: > 0 } x ? x : System.IO.Path.Combine(env("HOME") ?? "/", ".config");
        return System.IO.Path.Combine(config, "ibus", "bus", $"{machine}-{host}-{number}");
    }

    /// <summary>The private bus address and where it came from; null with the reason when there is none (or the daemon is gone).</summary>
    public static string? PrivateAddress(Func<string, string?> env, Func<string, string?> readFile, Func<int, bool> pidAlive, out string source)
    {
        if (env("IBUS_ADDRESS") is { Length: > 0 } a) { source = "IBUS_ADDRESS"; return a; }
        var path = AddressFilePath(env, readFile);
        if (path is null) { source = "no IBUS_ADDRESS and no address file (machine-id, or both WAYLAND_DISPLAY and DISPLAY, missing)"; return null; }
        var text = readFile(path);
        if (text is null) { source = "no IBus address file " + path; return null; }
        string? address = null; int pid = -1;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#')) continue;
            if (line.StartsWith("IBUS_ADDRESS=", StringComparison.Ordinal)) address = line["IBUS_ADDRESS=".Length..];
            else if (line.StartsWith("IBUS_DAEMON_PID=", StringComparison.Ordinal) && int.TryParse(line["IBUS_DAEMON_PID=".Length..], out var p)) pid = p;
        }
        if (string.IsNullOrEmpty(address)) { source = "IBus address file without IBUS_ADDRESS: " + path; return null; }
        if (pid > 0 && !pidAlive(pid)) { source = $"stale IBus address file {path} (daemon pid {pid} is gone)"; return null; }
        source = "address file " + path;
        return address;
    }
}
