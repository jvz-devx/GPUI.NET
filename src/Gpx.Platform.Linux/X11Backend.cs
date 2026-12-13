using System.Globalization;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.DBus;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Input.Ime;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11Backend : ILinuxBackend
{
    static int s_lastErrorCode, s_lastErrorRequest, s_errorCount;
    readonly LinuxPlatform _platform;
    readonly X11CursorCache _cursorCache;
    double _nextFrameAtMs;
    int _randrEventBase = -1;
    bool _displaysDirty;

    internal X11Backend(LinuxPlatform platform, string displayName)
    {
        _platform = platform;
        DisplayName = displayName;
        (Display, Screen, Root, DetectableAutoRepeat) = OpenXDisplay(displayName);
        _cursorCache = new X11CursorCache(Display, Screen);
        Atoms = new X11Atoms(Display);
        Keyboard = new X11Keyboard(Display);
        Dnd = new XdndAtoms(Display);
        XInput2 = X11XInput2.TryCreate(Display, Root, out var reason);
        XInput2UnavailableReason = reason;
        ScaleFactor = DetectScale(out var source);
        ScaleSource = source;
        // Upstream reads the refresh rate from RandR (client.rs update_refresh_loop) and falls back to 60 Hz; GPX_FRAME_HZ overrides.
        if (double.TryParse(Environment.GetEnvironmentVariable("GPX_FRAME_HZ"), CultureInfo.InvariantCulture, out var configuredHz) && configuredHz > 0)
            (FrameIntervalMs, FrameIntervalSource) = (1000d / configuredHz, "GPX_FRAME_HZ");
        else if (X11Displays.FirstCrtcFrameIntervalMs(Display, Root) is { } randr)
            (FrameIntervalMs, FrameIntervalSource) = (randr, "randr");
        else
            (FrameIntervalMs, FrameIntervalSource) = (1000d / 60, "default 60 Hz");
        if (Environment.GetEnvironmentVariable("GPX_DIAG") == "1")
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"GPX_X11_FRAME_CLOCK {{\"interval_ms\":{FrameIntervalMs:F4},\"source\":\"{FrameIntervalSource}\"}}"));
        Clipboard = new X11Clipboard(this);
        Ime = CreateInputMethod();
    }

    internal LinuxPlatform Platform => _platform;
    internal Dictionary<nint, X11Window> Windows { get; } = [];
    internal Dictionary<nint, X11DragSource> DragSources { get; } = [];
    internal X11Window? KeyboardFocusedWindow { get; set; }
    internal uint LastX11PressTime { get; private set; }
    internal nint Display { get; }
    internal int Screen { get; }
    internal nint Root { get; }
    internal bool DetectableAutoRepeat { get; }
    internal X11Atoms Atoms { get; }
    internal XdndAtoms Dnd { get; }
    internal X11Keyboard Keyboard { get; }
    internal X11Clipboard Clipboard { get; }
    internal X11ImeManager? Ime { get; }
    internal X11XInput2? XInput2 { get; }
    internal string? XInput2UnavailableReason { get; }
    internal int RandREventBase => _randrEventBase;
    internal int RandREventsSeen { get; private set; }
    internal IReadOnlyList<X11DisplayInfo> DisplayInfos => X11Displays.Query(Display, Screen, ScaleFactor);
    internal static (int Count, int LastCode, int LastRequest) XErrors => (s_errorCount, s_lastErrorCode, s_lastErrorRequest);

    public string Name => "linux-x11";
    public string DisplayName { get; }
    public float ScaleFactor { get; }
    public string ScaleSource { get; }
    public double FrameIntervalMs { get; }
    /// <summary>Where <see cref="FrameIntervalMs"/> came from: GPX_FRAME_HZ, randr, or the 60 Hz default.</summary>
    public string FrameIntervalSource { get; }
    public string PointerBackend => XInput2 is { } input ? $"xinput2 {input.Major}.{input.Minor}" : "core";
    public string KeyboardBackend => Keyboard.Backend;
    public string InputMethod => Ime?.Description ?? "none: input method setup failed";
    public KeyboardLayout KeyboardLayout => new("", "");
    public IReadOnlyList<PlatformDisplay> Displays => DisplayInfos.Select(info => info.Display).ToArray();
    public IPlatformWindow? LastOpenedPlatformWindow { get; private set; }
    public XcursorSettings CursorSettings => _cursorCache.Settings;
    public string PortalParentWindow
    {
        get
        {
            foreach (var window in Windows.Values)
                if (window.IsActive) return Portal.X11Parent(window.XWindow);
            return "";
        }
    }

    X11ImeManager? CreateInputMethod()
    {
        try
        {
            var ime = X11ImeManager.Create(this);
            if (ime.Warning is { } warning) Console.Error.WriteLine("[gpx-linux] " + warning);
            return ime;
        }
        catch (Exception error) { LinuxPlatform.ReportException("input method setup", error); }
        return null;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (nint Display, int Screen, nint Root, bool Repeat) OpenXDisplay(string name)
    {
        var z = new Utf8Z(name);
        nint display;
        fixed (byte* p = z.Bytes) display = X.XOpenDisplay(p);
        if (display == 0) throw new InvalidOperationException($"XOpenDisplay({name}) failed. Check DISPLAY or use xvfb-run.");
        X.XSetErrorHandler(&OnXError);
        int screen = X.XDefaultScreen(display);
        int supported;
        X.XkbSetDetectableAutoRepeat(display, 1, &supported);
        return (display, screen, X.XRootWindow(display, screen), supported != 0);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static int OnXError(nint display, void* ev)
    {
        // XErrorEvent { int type; Display*; XID resourceid; unsigned long serial; unsigned char error_code, request_code, minor_code; }
        s_lastErrorCode = ((byte*)ev)[32];
        s_lastErrorRequest = ((byte*)ev)[33];
        Interlocked.Increment(ref s_errorCount);
        return 0;
    }

    float DetectScale(out string source)
    {
        // Upstream order (gpui_linux x11/client.rs get_scale_factor): env number, or env "randr" → RandR only; then Xft.dpi; then the
        // RandR primary monitor's physical DPI; then 1.
        var env = Environment.GetEnvironmentVariable("GPX_X11_SCALE_FACTOR");
        if (string.Equals(env, "randr", StringComparison.OrdinalIgnoreCase)) { source = "randr"; return RandRScale() ?? 1f; }
        if (X11InputMapping.ScaleFromEnvironment(env) is { } s) { source = "GPX_X11_SCALE_FACTOR"; return s; }
        if (X11InputMapping.ScaleFromResources(Utf8Z.Read(X.XResourceManagerString(Display))) is { } d) { source = "Xft.dpi"; return d; }
        if (RandRScale() is { } r) { source = "randr"; return r; }
        source = "default";
        return 1f;
    }

    float? RandRScale()
    {
        try
        {
            var all = X11Displays.Query(Display, Screen, 1f).Where(d => d.Screen == Screen && d.WidthMm > 0 && d.HeightMm > 0).ToList();
            var pick = all.FirstOrDefault(d => d.Display.IsPrimary) ?? all.FirstOrDefault();
            return pick is null ? null : X11Displays.DpiFactor(pick.DeviceBounds.Width, pick.DeviceBounds.Height, pick.WidthMm, pick.HeightMm);
        }
        catch (DllNotFoundException) { return null; }
    }

    public void RunOnce(int maxWaitMs)
    {
        var dispatcher = _platform.EventDispatcher;
        ProcessXEvents();
        dispatcher.Drain();
        ProcessXEvents();
        if (_displaysDirty)
        {
            _displaysDirty = false;
            _platform.ReportDisplayChanges();
        }
        DeliverFrames();
        if (_platform.IsQuitting) return;
        int timeout = maxWaitMs;
        double now = _platform.Elapsed.TotalMilliseconds;
        foreach (var w in Windows.Values)
            if (w.FrameRequested) { int t = Math.Max(0, (int)Math.Ceiling(_nextFrameAtMs - now)); timeout = timeout < 0 ? t : Math.Min(timeout, t); }
        if (X.XPending(Display) > 0 || dispatcher.Pending > 0) timeout = 0;
        var fds = stackalloc LibC.PollFd[3];
        fds[0] = new LibC.PollFd { fd = X.XConnectionNumber(Display), events = LibC.POLLIN };
        fds[1] = new LibC.PollFd { fd = dispatcher.WakeFd, events = LibC.POLLIN };
        fds[2] = new LibC.PollFd { fd = dispatcher.TimerFd, events = LibC.POLLIN };
        X.XFlush(Display);
        LibC.poll(fds, 3, timeout);
    }

    void ProcessXEvents()
    {
        XEvent ev;
        while (X.XPending(Display) > 0)
        {
            X.XNextEvent(Display, &ev);
            try
            {
                if (ev.Type == X.GenericEvent) DispatchGeneric(&ev);
                else Dispatch(ref ev);
            }
            catch (Exception e) { LinuxPlatform.ReportException("X event " + ev.Type, e); }
        }
    }

    /// <summary>XGE events: XInput 2 pointer events go to their window, hierarchy/device changes refresh the scroll axes.</summary>
    void DispatchGeneric(XEvent* ev)
    {
        byte* cookie = (byte*)ev;
        if (XInput2 is not { } xi || *(int*)(cookie + XOff.Cookie_extension) != xi.Opcode) return;
        if (X.XGetEventData(Display, cookie) == 0) return;
        try
        {
            int evtype = *(int*)(cookie + XOff.Cookie_evtype);
            byte* data = *(byte**)(cookie + XOff.Cookie_data);
            switch (evtype)
            {
                case XI.XI_HierarchyChanged: xi.RefreshDevices(); xi.Scroll.ResetAll(); break;
                case XI.XI_DeviceChanged: xi.RefreshDevices(); xi.Scroll.Reset(*(int*)(data + XOff.XIDev_sourceid)); break;
                case XI.XI_ButtonPress or XI.XI_ButtonRelease or XI.XI_Motion:
                    if (Windows.TryGetValue(*(nint*)(data + XOff.XIDev_event), out var w))
                    {
                        if (!ev->SendEvent) RecordX11Press(w, X11Activation.DevicePressTime(evtype, data));
                        w.HandleXI2(evtype, data);
                    }
                    break;
                case XI.XI_Enter or XI.XI_Leave:
                    if (Windows.TryGetValue(*(nint*)(data + XOff.XIEnter_event), out var w2)) w2.HandleXI2(evtype, data);
                    break;
            }
        }
        finally { X.XFreeEventData(Display, cookie); }
    }

    void Dispatch(ref XEvent ev)
    {
        nint win = ev.Window;
        if (HandleRandR(ref ev)) return;
        if (Ime is { } ime && ime.HandleXEvent(ref ev)) return; // XIM transport windows.
        if (win == Clipboard.Window) { Clipboard.Handle(ref ev); return; }
        if (Windows.TryGetValue(win, out var w))
        {
            RecordX11Press(w, X11Activation.CorePressTime(ref ev));
            w.Handle(ref ev);
        }
        else if (ev.Type == X.MappingNotify) { /* keymap changes: xkbcommon state is per event; nothing cached here */ }
    }

    void RecordX11Press(X11Window window, uint time)
    {
        if (time == 0 || window.IsBlocked) return;
        LastX11PressTime = time;
        nuint value = time;
        X.XChangeProperty(Display, window.XWindow, Atoms.NET_WM_USER_TIME, X.XA_CARDINAL, 32,
            X.PropModeReplace, (byte*)&value, 1);
    }

    double _frameRequestAtMs = double.NaN;

    /// <summary>Called when a window goes from no frame requested to one requested: keeps the earliest such time since the last tick.</summary>
    internal void NoteFrameRequest()
    {
        if (double.IsNaN(_frameRequestAtMs)) _frameRequestAtMs = _platform.Elapsed.TotalMilliseconds;
    }

    void DeliverFrames()
    {
        double now = _platform.Elapsed.TotalMilliseconds;
        if (!double.IsNaN(_frameRequestAtMs)) _nextFrameAtMs = TickFor(_nextFrameAtMs, _frameRequestAtMs);
        bool tick = now >= _nextFrameAtMs;
        if (tick) _frameRequestAtMs = double.NaN;
        bool any = false;
        foreach (var w in Windows.Values.ToArray())
        {
            if (w.ForceFrame) { w.DeliverFrame(force: true); continue; }
            if (w.FrameRequested && tick) { w.DeliverFrame(force: false); any = true; }
        }
        if (any) _nextFrameAtMs = AfterTick(_nextFrameAtMs, _platform.Elapsed.TotalMilliseconds, FrameIntervalMs);
    }

    /// <summary>When a frame requested at <paramref name="requestAt"/> runs. A request pending at the due tick waits for it, so
    /// consecutive frames stay on the timer's grid. A request made after the due tick passed (the windows were idle through it)
    /// runs at once and the grid restarts there. Upstream's timer keeps ticking while idle and serves such a request on its next
    /// tick, up to one interval later; measured here that added 8-10 ms to the median idle input-to-frame time.</summary>
    internal static double TickFor(double due, double requestAt) => Math.Max(due, requestAt);

    /// <summary>The tick after the one due at <paramref name="due"/>, computed when its frames are done at <paramref name="after"/>:
    /// the first later grid point not before <paramref name="after"/>, skipping ticks a long frame overran, as upstream's
    /// refresh timer does (x11/client.rs start_refresh_loop: <c>while instant &lt; now { instant += refresh_rate }</c>).
    /// Catching up on missed ticks sent frames back to back and kept the FIFO swapchain full.</summary>
    internal static double AfterTick(double due, double after, double intervalMs)
    {
        double next = due + intervalMs;
        return next < after ? next + Math.Ceiling((after - next) / intervalMs) * intervalMs : next;
    }

    public IPlatformWindow OpenWindow(WindowOptions options) => LastOpenedPlatformWindow = OpenX11Window(options);

    internal X11Window OpenX11Window(WindowOptions options) => new(this, options);

    public void Activate()
    {
        foreach (var window in Windows.Values) { window.Activate(); break; }
    }

    public void Hide()
    {
        foreach (var window in Windows.Values) window.Minimize();
    }

    public void WatchDisplays()
    {
        if (_randrEventBase < 0) _randrEventBase = X11Displays.SelectChangeNotify(Display);
    }

    /// <summary>Consumes RandR change events: marks the displays dirty (reported once after the current batch of X events).</summary>
    bool HandleRandR(ref XEvent ev)
    {
        if (!X11RandREvents.IsChangeEvent(ev.Type, _randrEventBase)) return false;
        // A real screen change also updates Xlib's cached screen size; an event another client sent (send_event) is not trusted for that.
        if (ev.Type == _randrEventBase + X11RandREvents.RRScreenChangeNotify && !ev.SendEvent)
            fixed (XEvent* p = &ev) XRandR.XRRUpdateConfiguration(p);
        RandREventsSeen++;
        _displaysDirty = true;
        return true;
    }

    public void SetCursorStyle(CursorStyle style)
    {
        nint cursor = CursorFor(style);
        foreach (var window in Windows.Values)
            X.XDefineCursor(Display, window.XWindow, window.IsBlocked ? CursorFor(CursorStyle.Arrow) : cursor);
        X.XFlush(Display);
    }

    internal nint CursorFor(CursorStyle style) => _cursorCache.Get(style);
    public string CursorSource(CursorStyle style) => _cursorCache.SourceOf(style);
    public string? ReadClipboardText() => Clipboard.Read(null);
    public void WriteClipboardText(string text) => Clipboard.Write(text);
    public string? ReadPrimaryText() => Clipboard.Read(X.XA_PRIMARY, null);
    public void WritePrimaryText(string text) => Clipboard.Write(X.XA_PRIMARY, text);
    public ClipboardItem? ReadFromClipboard() => ReadClipboardText() is { } text ? ClipboardItem.FromString(text) : null;
    public Task<ClipboardItem?> ReadFromClipboardAsync() => Task.FromResult(ReadFromClipboard());

    public void WriteToClipboard(ClipboardItem item)
    {
        if (item.Entries.Count == 0) WriteClipboardText("");
        else if (item.CombinedString() is { } text) WriteClipboardText(text.Text);
    }

    public ClipboardItem? ReadFromPrimary() => ReadPrimaryText() is { } text ? ClipboardItem.FromString(text) : null;
    public void WriteToPrimary(ClipboardItem item)
    {
        if (item.CombinedString() is { } text) WritePrimaryText(text.Text);
    }

    public void OpenWithSystem(string path) => _platform.LastOpenWithSystem = XdgOpen.Launch(path, DisplayName, _platform.OpenLauncher);
    public void OpenUrl(string url) { }
    public void RevealPath(string path) { }

    public void Shutdown(Action<IDisposable?> disposeSharedServices)
    {
        foreach (var window in Windows.Values.ToArray()) window.Dispose();
        _cursorCache.Dispose();
        disposeSharedServices(Ime);
        Clipboard.Dispose();
        Keyboard.Dispose();
        _platform.EventDispatcher.Dispose();
        X.XCloseDisplay(Display);
    }
}

[SupportedOSPlatform("linux")]
internal sealed class X11Atoms
{
    public readonly nint NET_WM_ICON, NET_ACTIVE_WINDOW, NET_WM_USER_TIME;
    public readonly nint WM_PROTOCOLS, WM_DELETE_WINDOW, NET_WM_NAME, UTF8_STRING, CLIPBOARD, TARGETS, TEXT, GPX_SELECTION, NET_WM_STATE,
        NET_WM_STATE_FULLSCREEN, NET_WM_STATE_MAXIMIZED_VERT, NET_WM_STATE_MAXIMIZED_HORZ, NET_WM_PID, INCR, WM_STATE, WM_CHANGE_STATE, NET_WM_STATE_HIDDEN;
    public X11Atoms(nint d)
    {
        NET_ACTIVE_WINDOW = X.Atom(d, "_NET_ACTIVE_WINDOW");
        NET_WM_USER_TIME = X.Atom(d, "_NET_WM_USER_TIME");
        NET_WM_ICON = X.Atom(d, "_NET_WM_ICON");
        WM_PROTOCOLS = X.Atom(d, "WM_PROTOCOLS"); WM_DELETE_WINDOW = X.Atom(d, "WM_DELETE_WINDOW"); NET_WM_NAME = X.Atom(d, "_NET_WM_NAME");
        UTF8_STRING = X.Atom(d, "UTF8_STRING"); CLIPBOARD = X.Atom(d, "CLIPBOARD"); TARGETS = X.Atom(d, "TARGETS"); TEXT = X.Atom(d, "TEXT");
        GPX_SELECTION = X.Atom(d, "GPX_SELECTION"); NET_WM_STATE = X.Atom(d, "_NET_WM_STATE"); NET_WM_STATE_FULLSCREEN = X.Atom(d, "_NET_WM_STATE_FULLSCREEN");
        NET_WM_STATE_MAXIMIZED_VERT = X.Atom(d, "_NET_WM_STATE_MAXIMIZED_VERT"); NET_WM_STATE_MAXIMIZED_HORZ = X.Atom(d, "_NET_WM_STATE_MAXIMIZED_HORZ");
        NET_WM_PID = X.Atom(d, "_NET_WM_PID"); INCR = X.Atom(d, "INCR");
        WM_STATE = X.Atom(d, "WM_STATE"); WM_CHANGE_STATE = X.Atom(d, "WM_CHANGE_STATE"); NET_WM_STATE_HIDDEN = X.Atom(d, "_NET_WM_STATE_HIDDEN");
    }
}
