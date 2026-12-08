// Lane L3 (IME5): X11 side of the IME bridge. X11XimTransport: XIM server discovery (root property XIM_SERVERS, selection owner of
// "@server=<name>" chosen by XMODIFIERS=@im=<name>), the X transport (_XIM_XCONNECT handshake, _XIM_PROTOCOL / _XIM_MOREDATA
// ClientMessages, property transfer for messages over 20 bytes) and server-death detection (DestroyNotify on the server window).
// X11ImeManager: picks the engine from GPX_LINUX_IME (auto: XIM as upstream, else IBus over D-Bus), keeps one ImeController per window and
// turns X key events into ImeKey and back (passthrough → X11Window.HandleKeyCore). Linux-only; NOT verified on a Linux desktop yet.
using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.DBus;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux.Input.Ime;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11XimTransport : IDisposable
{
    readonly nint _d;
    readonly nint _aXConnect, _aProtocol, _aMoreData;
    readonly nint[] _propAtoms = new nint[8];
    readonly XimFraming _framing = new();
    int _propIndex, _dividing = XimFraming.CmDataSize;
    bool _disposed;

    X11XimTransport(nint display, nint serverWindow, string serverName)
    {
        _d = display;
        ServerWindow = serverWindow;
        ServerName = serverName;
        _aXConnect = X.Atom(display, "_XIM_XCONNECT");
        _aProtocol = X.Atom(display, "_XIM_PROTOCOL");
        _aMoreData = X.Atom(display, "_XIM_MOREDATA");
        for (int i = 0; i < _propAtoms.Length; i++) _propAtoms[i] = X.Atom(display, "_GPX_XIM_DATA_" + i);
        Client = new XimClient(Send, serverName);
    }

    public nint CommWindow { get; private set; }
    public nint ServerWindow { get; }
    public nint ServerCommWindow { get; private set; }
    public string ServerName { get; }
    public XimClient Client { get; }
    public string TransportVersion { get; private set; } = "";

    /// <summary>Finds the XIM server and sends _XIM_XCONNECT. Null with the reason when there is no usable server.</summary>
    public static X11XimTransport? TryOpen(nint display, nint root, string? xmodifiers, out string why)
    {
        string? want = LinuxImeModes.XimNameFromModifiers(xmodifiers);
        if (want is "none" or "") { why = "XMODIFIERS selects no input method (@im=" + want + ")"; return null; }
        nint serversAtom = X.Atom(display, "XIM_SERVERS");
        nint actual; int fmt; nuint n, after; byte* data = null;
        var servers = new List<(nint Atom, string Name)>();
        if (X.XGetWindowProperty(display, root, serversAtom, 0, 1024, 0, X.XA_ATOM, &actual, &fmt, &n, &after, &data) == 0 && data != null)
        {
            for (nuint i = 0; i < n; i++)
            {
                nint a = ((nint*)data)[i];
                byte* name = X.XGetAtomName(display, a);
                if (name == null) continue;
                servers.Add((a, Utf8Z.Read(name) ?? ""));
                X.XFree(name);
            }
        }
        if (data != null) X.XFree(data);
        if (servers.Count == 0) { why = "no XIM server registered (root property XIM_SERVERS is empty or missing)"; return null; }
        var pick = want is null ? servers[0] : servers.FirstOrDefault(s => s.Name == "@server=" + want);
        if (pick.Atom == 0) { why = $"XMODIFIERS asks for @im={want}, but XIM_SERVERS lists only {string.Join(", ", servers.Select(s => s.Name))}"; return null; }
        nint owner = X.XGetSelectionOwner(display, pick.Atom);
        if (owner == 0) { why = $"XIM server {pick.Name} is registered but not running (no selection owner)"; return null; }
        var t = new X11XimTransport(display, owner, pick.Name);
        t.Connect();
        why = "";
        return t;
    }

    void Connect()
    {
        nint root = X.XRootWindow(_d, X.XDefaultScreen(_d));
        CommWindow = X.XCreateWindow(_d, root, 0, 0, 1, 1, 0, 0, 2 /* InputOnly */, 0, 0, null);
        X.XSelectInput(_d, ServerWindow, (nint)X.StructureNotifyMask); // DestroyNotify when the IM server exits
        var ev = ClientMessage(ServerWindow, _aXConnect, 32);
        ev.SetPtr(XOff.Client_data, CommWindow);
        ev.SetPtr(XOff.Client_data + 8, 0);   // transport major version
        ev.SetPtr(XOff.Client_data + 16, 2);  // transport minor version: ClientMessage + property
        X.XSendEvent(_d, ServerWindow, 0, 0, &ev);
        X.XFlush(_d);
    }

    XEvent ClientMessage(nint window, nint type, int format)
    {
        XEvent ev = default;
        ev.SetI32(XOff.Any_type, X.ClientMessage);
        ev.SetPtr(XOff.Any_display, _d);
        ev.SetPtr(XOff.Client_window, window);
        ev.SetPtr(XOff.Client_message_type, type);
        ev.SetI32(XOff.Client_format, format);
        return ev;
    }

    void Send(byte[] m)
    {
        if (_disposed || ServerCommWindow == 0) return;
        XEvent ev;
        if (!XimFraming.NeedsProperty(m.Length, _dividing))
        {
            ev = ClientMessage(ServerCommWindow, _aProtocol, 8);
            byte* p = (byte*)&ev + XOff.Client_data;
            for (int i = 0; i < XimFraming.CmDataSize; i++) p[i] = i < m.Length ? m[i] : (byte)0;
        }
        else
        {
            nint atom = _propAtoms[_propIndex++ % _propAtoms.Length];
            fixed (byte* p = m) X.XChangeProperty(_d, ServerCommWindow, atom, X.XA_STRING, 8, 2 /* PropModeAppend */, p, m.Length);
            ev = ClientMessage(ServerCommWindow, _aProtocol, 32);
            ev.SetPtr(XOff.Client_data, m.Length);
            ev.SetPtr(XOff.Client_data + 8, atom);
        }
        X.XSendEvent(_d, ServerCommWindow, 0, 0, &ev);
        X.XFlush(_d);
    }

    /// <summary>Handles events for the comm window and the server window. True when the event was ours.</summary>
    public bool Handle(ref XEvent ev)
    {
        nint w = ev.Window;
        if (w == ServerWindow && ev.Type == X.DestroyNotify) { Client.Fail("the XIM server window was destroyed (server exited)"); return true; }
        if (w != CommWindow || CommWindow == 0) return false;
        if (ev.Type != X.ClientMessage) return true;
        nint type = ev.Ptr(XOff.Client_message_type);
        int format = ev.I32(XOff.Client_format);
        if (type == _aXConnect)
        {
            ServerCommWindow = ev.Ptr(XOff.Client_data);
            int major = (int)ev.Ptr(XOff.Client_data + 8), minor = (int)ev.Ptr(XOff.Client_data + 16), div = (int)ev.Ptr(XOff.Client_data + 24);
            if (div > 0) _dividing = div;
            TransportVersion = $"{major}.{minor}, dividing size {_dividing}";
            Client.Start();
            return true;
        }
        if (type != _aProtocol && type != _aMoreData) return true;
        if (format == 8)
        {
            var chunk = new byte[XimFraming.CmDataSize];
            fixed (byte* dst = chunk) { var src = (byte*)Unsafe.AsPointer(ref ev) + XOff.Client_data; for (int i = 0; i < chunk.Length; i++) dst[i] = src[i]; }
            if (type == _aMoreData) _framing.MoreData(chunk);
            else foreach (var m in _framing.Complete(chunk)) Client.Receive(m);
        }
        else if (format == 32)
        {
            long length = ev.Ptr(XOff.Client_data);
            nint atom = ev.Ptr(XOff.Client_data + 8);
            nint actual; int fmt; nuint n, after; byte* data = null;
            if (X.XGetWindowProperty(_d, CommWindow, atom, 0, (nint)((length + 3) / 4), 1 /* delete */, X.AnyPropertyType, &actual, &fmt, &n, &after, &data) == 0 && data != null)
            {
                var bytes = new ReadOnlySpan<byte>(data, (int)Math.Min((long)n, length)).ToArray();
                X.XFree(data);
                foreach (var m in _framing.Complete(bytes)) Client.Receive(m);
            }
            else if (data != null) X.XFree(data);
        }
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Client.Dispose();
        _disposed = true;
        if (CommWindow != 0) { X.XDestroyWindow(_d, CommWindow); CommWindow = 0; }
        X.XFlush(_d);
    }
}

file static class Unsafe
{
    public static unsafe void* AsPointer(ref XEvent ev) => System.Runtime.CompilerServices.Unsafe.AsPointer(ref ev);
}

/// <summary>Owns the input-method engine of one X display connection and the per-window controllers.</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11ImeManager : IDisposable
{
    readonly X11Backend _p;
    readonly Dictionary<nint, ImeController> _windows = new();
    X11XimTransport? _xim;

    X11ImeManager(X11Backend p, LinuxImeMode mode) { _p = p; Mode = mode; }

    public LinuxImeMode Mode { get; }
    public IImeEngine? Engine { get; private set; }
    public X11XimTransport? Xim => _xim;
    /// <summary>Why no engine (or a fallback) was chosen; empty when the first choice worked.</summary>
    public string Reason { get; private set; } = "";
    public string? Warning { get; private set; }
    public string Description => Engine is { } e ? $"{e.Name}: {e.Status}" : Mode == LinuxImeMode.Off ? "off (GPX_LINUX_IME=off)" : "none: " + Reason;

    public static X11ImeManager Create(X11Backend p)
    {
        var mode = LinuxImeModes.Parse(Environment.GetEnvironmentVariable(LinuxImeModes.EnvironmentVariable), out var warning);
        var m = new X11ImeManager(p, mode) { Warning = warning };
        if (mode == LinuxImeMode.Off) return m;
        var reasons = new List<string>();
        if (mode is LinuxImeMode.Auto or LinuxImeMode.Xim)
        {
            var t = X11XimTransport.TryOpen(p.Display, p.Root, Environment.GetEnvironmentVariable("XMODIFIERS"), out var why);
            if (t is not null) { m._xim = t; m.Engine = t.Client; m.Reason = string.Join("; ", reasons); return m; }
            reasons.Add("xim: " + why);
        }
        if (mode is LinuxImeMode.Auto or LinuxImeMode.IBus)
        {
            if (TryIBus(p, out var why) is { } engine) { m.Engine = engine; reasons.Add(why); m.Reason = string.Join("; ", reasons); return m; }
            reasons.Add("ibus: " + why);
        }
        m.Reason = string.Join("; ", reasons);
        return m;
    }

    static IBusEngine? TryIBus(X11Backend p, out string why)
    {
        var addr = IBusDiscovery.PrivateAddress(Environment.GetEnvironmentVariable, ReadFile, pid => Directory.Exists("/proc/" + pid), out var source);
        string privateWhy = source;
        if (addr is not null)
        {
            try
            {
                var bus = DBusConnection.Connect(addr, p.Platform.PostToUi, TimeSpan.FromSeconds(2));
                why = "private IBus bus from " + source;
                return IBusEngine.Private(bus, "(private bus, " + source + ")");
            }
            catch (Exception e) when (e is DBusErrorException or DBusAuthException or IOException) { privateWhy = $"private bus ({source}) failed: {e.Message}"; }
        }
        var session = p.Platform.SessionBus();
        if (session is null) { why = privateWhy + "; no session bus for the IBus portal (" + p.Platform.SessionBusError + ")"; return null; }
        try
        {
            const string portal = "org.freedesktop.portal.IBus";
            bool owned = session.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "NameHasOwner", "s", portal), TimeSpan.FromSeconds(2)) is [bool b] && b;
            bool activatable = !owned && session.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "ListActivatableNames"), TimeSpan.FromSeconds(2)) is [object[] names] && names.Contains(portal);
            if (!owned && !activatable) { why = privateWhy + "; " + portal + " is not on the session bus"; return null; }
            why = privateWhy + "; using " + portal;
            return IBusEngine.Portal(session, ownsBus: false);
        }
        catch (DBusErrorException e) { why = privateWhy + "; portal check failed: " + e.Message; return null; }
    }

    static string? ReadFile(string path) { try { return File.Exists(path) ? File.ReadAllText(path) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }

    ImeController? For(X11Window w, bool create)
    {
        if (_windows.TryGetValue(w.XWindow, out var c)) return c;
        if (!create || Engine is not { IsAlive: true } engine) return null;
        c = new ImeController(new Target(w), () =>
        {
            if (_p.KeyboardFocusedWindow == w) _p.Keyboard.Compose.Reset();
        });
        c.Attach(engine.CreateContext(w.XWindow, c));
        _windows[w.XWindow] = c;
        return c;
    }

    /// <summary>The controller of a window, if the IME has seen it (tests/diagnostics).</summary>
    public ImeController? ControllerOf(X11Window w) => _windows.GetValueOrDefault(w.XWindow);

    public bool OfferKey(X11Window w, ref XEvent ev, bool press)
    {
        if (Engine is not { IsAlive: true }) return false;
        var c = For(w, create: true);
        if (c is null) return false;
        var (sym, _, _) = _p.Keyboard.Translate(ref ev);
        var key = new ImeKey(press, ev.U32(XOff.Key_keycode), ev.U32(XOff.Key_state), sym, (uint)ev.Ptr(XOff.Key_time), w.XWindow,
            ev.Ptr(XOff.Key_root), ev.Ptr(XOff.Key_subwindow), (short)ev.I32(XOff.Key_x), (short)ev.I32(XOff.Key_y),
            (short)ev.I32(XOff.Key_x_root), (short)ev.I32(XOff.Key_x_root + 4), ev.I32(XOff.Key_same_screen) != 0, (ulong)ev.Ptr(XOff.Any_serial));
        return c.OfferKey(key);
    }

    public void FocusChanged(X11Window w, bool active) => For(w, create: active)?.FocusChanged(active);
    public void MouseDown(X11Window w) => For(w, create: false)?.MouseDown();
    public void InputHandlerChanged(X11Window w) => For(w, create: false)?.InputHandlerChanged();
    public void WindowClosed(X11Window w) { if (_windows.Remove(w.XWindow, out var c)) c.Dispose(); }
    public bool HandleXEvent(ref XEvent ev) => _xim is { } x && x.Handle(ref ev);

    public void Dispose()
    {
        foreach (var c in _windows.Values) c.Dispose();
        _windows.Clear();
        if (_xim is not null) _xim.Dispose();
        else Engine?.Dispose();
        Engine = null;
    }

    /// <summary>The window side of the bridge.</summary>
    sealed class Target(X11Window w) : IImeTarget
    {
        public IPlatformInputHandler? InputHandler => w.IsBlocked ? null : w.InputHandler; // lane L6 (WC3): no IME text into a blocked window
        public float ScaleFactor => w.ScaleFactor;
        public (int X, int Y) RootOrigin()
        {
            int x, y; nint child;
            X.XTranslateCoordinates(w.Backend.Display, w.XWindow, w.Backend.Root, 0, 0, &x, &y, &child);
            return (x, y);
        }
        public void DispatchKey(in ImeKey k)
        {
            XEvent ev = default;
            ev.SetI32(XOff.Any_type, k.Press ? X.KeyPress : X.KeyRelease);
            ev.SetPtr(XOff.Any_serial, (nint)k.Serial);
            ev.SetPtr(XOff.Any_display, w.Backend.Display);
            ev.SetPtr(XOff.Any_window, w.XWindow);
            ev.SetPtr(XOff.Key_root, k.Root != 0 ? k.Root : w.Backend.Root);
            ev.SetPtr(XOff.Key_subwindow, k.Child);
            ev.SetPtr(XOff.Key_time, (nint)k.Time);
            ev.SetI32(XOff.Key_x, k.X); ev.SetI32(XOff.Key_y, k.Y);
            ev.SetI32(XOff.Key_x_root, k.RootX); ev.SetI32(XOff.Key_x_root + 4, k.RootY);
            ev.SetI32(XOff.Key_state, (int)k.State);
            ev.SetI32(XOff.Key_keycode, (int)k.Keycode);
            ev.SetI32(XOff.Key_same_screen, k.SameScreen ? 1 : 0);
            w.HandleKeyCore(ref ev, k.Press);
        }
        public void RequestFrame() => w.RequestFrame();
        public void Count(string what) => w.CountEvent(what);
    }
}
