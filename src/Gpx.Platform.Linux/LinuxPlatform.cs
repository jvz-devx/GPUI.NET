using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Text;
using Gpx.Platform.Linux.Wayland;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux;

/// <summary>Native Wayland and X11 implementation of <see cref="IPlatform"/>. Create it on the thread that will run the UI.</summary>
[SupportedOSPlatform("linux")]
public sealed unsafe partial class LinuxPlatform : IPlatform, IDisposable
{
    static int s_lastErrorCode, s_lastErrorRequest, s_errorCount;
    readonly LinuxDispatcher _dispatcher;
    readonly Lazy<LinuxTextSystem> _textSystem = new(() => new LinuxTextSystem());
    readonly List<Action> _onQuit = [], _onReopen = [];
    internal readonly Dictionary<nint, X11Window> Windows = new();
    internal X11Window? KeyboardFocusedWindow { get; set; }
    internal uint LastX11PressTime { get; private set; }
    readonly X11CursorCache? _cursorCache;
    internal WaylandBackend? Wayland { get; }
    readonly List<Action> _onLayoutChanged = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _nextFrameAtMs;
    volatile bool _quitting;
    bool _quitCallbacksRun;
    bool _disposed;
    CursorStyle _cursor = CursorStyle.Arrow;

    /// <summary>Frame interval while a window requests frames. Xvfb has no vblank; GPUI's X11 client paces with a timer at the
    /// RandR refresh rate, we use a fixed 60 Hz timer (GPX_FRAME_HZ overrides).</summary>
    public double FrameIntervalMs { get; }

    /// <summary>Connects using GPX_LINUX_BACKEND (auto, wayland or x11). An explicit X display selects X11 in auto mode.</summary>
    public LinuxPlatform(string? displayName = null) : this(displayName, null) { }

    internal static LinuxPlatform CreateWaylandForTesting(WaylandConnection connection) => new(null, connection);

    LinuxPlatform(string? displayName, WaylandConnection? connection)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Gpx.Platform.Linux runs only on Linux");
        var backend = connection != null ? LinuxBackend.Wayland : LinuxBackendSelection.Select(
            Environment.GetEnvironmentVariable, () => WaylandNative.IsAvailable, displayName);
        if (backend == LinuxBackend.Wayland)
        {
            _dispatcher = new LinuxDispatcher();
            try
            {
                Wayland = new(this, connection ?? WaylandBackend.Connect(), () => { _displaysDirty = true; ReportDisplayChanges(); },
                    () => { foreach (var callback in _onLayoutChanged.ToArray()) callback(); });
            }
            catch { _dispatcher.Dispose(); throw; }
            DisplayName = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? "";
            ScaleFactor = Wayland.Connection.Displays.Displays.FirstOrDefault()?.ScaleFactor ?? 1;
            ScaleSource = "wl_output";
            FrameIntervalMs = 1000d / 60;
            LinuxEnvironment.Connected(Name, recordLast: connection == null);
            return;
        }
        displayName ??= Environment.GetEnvironmentVariable("DISPLAY")!;
        (Display, Screen, Root, DetectableAutoRepeat) = OpenXDisplay(displayName);
        DisplayName = displayName;
        _cursorCache = new X11CursorCache(Display, Screen);
        Atoms = new X11Atoms(Display);
        Keyboard = new X11Keyboard(Display);
        Dnd = new XdndAtoms(Display);
        XInput2 = X11XInput2.TryCreate(Display, Root, out var xiWhy);
        XInput2UnavailableReason = xiWhy;
        ScaleFactor = DetectScale(out var src);
        ScaleSource = src;
        _dispatcher = new LinuxDispatcher();
        Clipboard = new X11Clipboard(this);
        double hz = double.TryParse(Environment.GetEnvironmentVariable("GPX_FRAME_HZ"), System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0 ? h : 60;
        FrameIntervalMs = 1000.0 / hz;
        LinuxEnvironment.Connected(Name);
        InitInputMethod(); // lane L3 IME hook (Input/Ime/LinuxPlatform.Ime.cs)
    }

    // Keep Xlib imports out of methods compiled on the Wayland path.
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

    /// <summary>GPUI-style entry point: <c>LinuxPlatform.Application().Run(cx =&gt; ...)</c>.</summary>
    public static Gpx.Application Application() => Gpx.Application.New(new LinuxPlatform());

    /// <summary>The Xlib Display* (also the wgpu XlibWindow surface's Handle0).</summary>
    public nint Display { get; }
    /// <summary>X display name the platform connected to (the <c>DISPLAY</c> value or the constructor argument, e.g. ":0").</summary>
    public string DisplayName { get; }
    /// <summary>Default X screen number of the display (XDefaultScreen).</summary>
    public int Screen { get; }
    /// <summary>Root window of <see cref="Screen"/> (XID); parent of every top-level window this platform opens.</summary>
    public nint Root { get; }
    internal X11Atoms Atoms { get; } = null!; // X11 only
    internal XdndAtoms Dnd { get; } = null!; // X11 only
    /// <summary>Active XDND drag sources by owner window (agent L2).</summary>
    internal Dictionary<nint, X11DragSource> DragSources { get; } = new();
    /// <summary>XInput 2 state (agent L2); null = core-protocol pointer events (no XI2 on the server, or GPX_X11_XINPUT2=0).</summary>
    internal X11XInput2? XInput2 { get; }
    /// <summary>Why XInput 2 is not used (null when it is).</summary>
    public string? XInput2UnavailableReason { get; }
    /// <summary>Pointer event path: "xinput2 &lt;major&gt;.&lt;minor&gt;" or "core".</summary>
    public string PointerBackend => Wayland != null ? "wl_pointer" : XInput2 is { } xi ? $"xinput2 {xi.Major}.{xi.Minor}" : "core";
    /// <summary>Input devices as XIQueryDevice reports them (empty without XInput 2).</summary>
    public IReadOnlyList<XInputDevice> InputDevices => XInput2?.Devices ?? [];
    /// <summary>Re-reads the XInput device list (also done on hierarchy/device-change events).</summary>
    public void RefreshInputDevices() => XInput2?.RefreshDevices();
    /// <summary>Displays with their X11/RandR details (screen, monitor name, mm size, RandR scale), primary first.</summary>
    public IReadOnlyList<X11DisplayInfo> DisplayInfos => Wayland != null ? [] : X11Displays.Query(Display, Screen, ScaleFactor);
    /// <summary>Connected displays (RandR 1.5 monitors of every X screen; core screens without RandR), primary first.</summary>
    public IReadOnlyList<PlatformDisplay> Displays => Wayland?.Connection.Displays.Displays ?? DisplayInfos.Select(d => d.Display).ToArray();
    internal X11Keyboard Keyboard { get; } = null!; // X11 only
    internal X11Clipboard Clipboard { get; } = null!; // X11 only
    /// <summary>Whether the server honors detectable auto-repeat (held keys arrive as repeated KeyPress, IsHeld = true).</summary>
    public bool DetectableAutoRepeat { get; }
    /// <summary>Device pixels per logical pixel for every window on this display.</summary>
    public float ScaleFactor { get; }
    /// <summary>Where <see cref="ScaleFactor"/> came from: "GPX_X11_SCALE_FACTOR", "Xft.dpi", "randr" or "default".</summary>
    public string ScaleSource { get; }
    /// <summary>Keyboard translation in use (xkbcommon-x11 or the Xlib fallback).</summary>
    public string KeyboardBackend => Wayland != null ? "xkbcommon" : Keyboard.Backend;
    /// <summary>Identifier of the active backend, linux-wayland or linux-x11.</summary>
    public string Name => Wayland != null ? "linux-wayland" : "linux-x11";
    /// <summary>Dispatcher of the UI thread that created this platform; background work wakes the run loop through an eventfd.</summary>
    public IPlatformDispatcher Dispatcher => _dispatcher;
    /// <summary>fontconfig + FreeType + HarfBuzz text system (<see cref="LinuxTextSystem"/>), created on first use.</summary>
    public IPlatformTextSystem TextSystem => _textSystem.Value;
    /// <summary>Set by the core to receive menu actions. X11 shows no menu bar (see <see cref="SetMenus"/>), so this platform never calls it.</summary>
    public Action<IAction>? OnMenuAction { get; set; }
    /// <summary>X protocol errors seen so far (the error handler records instead of exiting the process).</summary>
    public static (int Count, int LastCode, int LastRequest) XErrors => (s_errorCount, s_lastErrorCode, s_lastErrorRequest);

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
        // RandR primary monitor's physical DPI (agent L2); then 1.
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

    // ---- run loop --------------------------------------------------------------------------------------------------------------
    /// <summary>Runs the UI loop on the calling thread (must be the thread that created the platform): calls onFinishLaunching, then polls the X
    /// connection and the wakeup fd, translating X events and delivering frames until <see cref="Quit"/>; then runs the OnQuit callbacks.</summary>
    public void Run(Action onFinishLaunching)
    {
        if (!_dispatcher.IsMainThread) throw new InvalidOperationException("Run must be called on the thread that created the LinuxPlatform.");
        try
        {
            try { onFinishLaunching(); }
            catch (Exception error) { ReportRunException("onFinishLaunching", error); throw; }
            while (!_quitting) RunOnce(-1);
        }
        finally { FinishRun(); }
    }

    void FinishRun()
    {
        _quitting = true;
        if (_quitCallbacksRun) return;
        _quitCallbacksRun = true;
        foreach (var callback in _onQuit.ToArray())
        {
            try { callback(); }
            catch (Exception error) { ReportRunException("OnQuit", error); }
        }
    }

    static void ReportRunException(string where, Exception error)
    {
        try { ReportException(where, error); } catch { }
    }

    /// <summary>Test/driver helper: runs the loop until done() is true or the timeout passes. Returns done().</summary>
    public bool RunUntil(Func<bool> done, TimeSpan timeout)
    {
        var end = _clock.Elapsed + timeout;
        while (!done() && _clock.Elapsed < end && !_quitting) RunOnce(10);
        return done();
    }

    /// <summary>Processes everything that is ready now (X events, queued work, due frames) without blocking.</summary>
    public void PumpEvents() => RunOnce(0);

    internal void RunOnce(int maxWaitMs)
    {
        if (Wayland is {} wayland)
        {
            _dispatcher.Drain();
            if (_quitting) return;
            var events = wayland.Connection.PollOnce(maxWaitMs, _dispatcher.WakeFd, wayland.Seat.RepeatTimerFd);
            if ((events & (WaylandPollEvents.Disconnected | WaylandPollEvents.Error)) != 0)
                throw new InvalidOperationException($"Wayland display disconnected: errno {wayland.Connection.GetError()}, protocol {wayland.Connection.GetProtocolError()}.");
            if ((events & WaylandPollEvents.RepeatTimer) != 0) wayland.Seat.OnRepeatTimerReady();
            _dispatcher.Drain();
            return;
        }
        RunX11Once(maxWaitMs);
    }

    void RunX11Once(int maxWaitMs)
    {
        ProcessXEvents();
        _dispatcher.Drain();
        ProcessXEvents();
        ReportDisplayChanges(); // lane L4: one OnDisplaysChanged report per batch of RandR events
        DeliverFrames();
        if (_quitting) return;
        int timeout = maxWaitMs;
        double now = _clock.Elapsed.TotalMilliseconds;
        foreach (var w in Windows.Values)
            if (w.FrameRequested) { int t = Math.Max(0, (int)Math.Ceiling(_nextFrameAtMs - now)); timeout = timeout < 0 ? t : Math.Min(timeout, t); }
        if (X.XPending(Display) > 0 || _dispatcher.Pending > 0) timeout = 0;
        var fds = stackalloc LibC.PollFd[2];
        fds[0] = new LibC.PollFd { fd = X.XConnectionNumber(Display), events = LibC.POLLIN };
        fds[1] = new LibC.PollFd { fd = _dispatcher.WakeFd, events = LibC.POLLIN };
        X.XFlush(Display);
        LibC.poll(fds, 2, timeout);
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
            catch (Exception e) { ReportException("X event " + ev.Type, e); }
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
        if (HandleRandR(ref ev)) return; // lane L4: RandR change notifications (LinuxPlatform.System.cs)
        if (Ime is { } ime && ime.HandleXEvent(ref ev)) return; // lane L3 IME hook: XIM transport windows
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

    void DeliverFrames()
    {
        double now = _clock.Elapsed.TotalMilliseconds;
        bool tick = now >= _nextFrameAtMs;
        bool any = false;
        foreach (var w in Windows.Values.ToArray())
        {
            if (w.ForceFrame) { w.DeliverFrame(force: true); continue; }
            if (w.FrameRequested && tick) { w.DeliverFrame(force: false); any = true; }
        }
        if (any) _nextFrameAtMs = now + FrameIntervalMs;
    }

    /// <summary>Stops the run loop after the current iteration (thread-safe: wakes the loop through the dispatcher). OnQuit callbacks run before <see cref="Run"/> returns.</summary>
    public void Quit()
    {
        _quitting = true;
        _dispatcher.DispatchOnMainThread(static () => { });
    }

    internal bool IsQuitting => _quitting;
    /// <summary>Requests activation of an open window. The window manager or compositor decides whether to focus it.</summary>
    public void Activate(bool ignoringOtherApps) { if (Wayland is {} wl) { wl.LastOpened?.Activate(); return; } foreach (var w in Windows.Values) { w.Activate(); break; } }
    /// <summary>Minimizes (iconifies) every open window; X11 has no application-wide hide.</summary>
    public void Hide() { if (Wayland is {} wl) { wl.Hide(); return; } foreach (var w in Windows.Values) w.Minimize(); }
    /// <summary>Creates and maps a top-level X11 window (<see cref="X11Window"/>) with the given options; it starts rendering when the core requests a frame.</summary>
    public IPlatformWindow OpenWindow(WindowOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Wayland != null) return Wayland.Open(options);
        // X11 has no anchored-popup placement (upstream gpui's X11 backend rejects it; only Wayland places it via xdg_positioner).
        if (options.Kind == WindowKind.AnchoredPopup) throw new PopupNotSupportedException();
        var w = new X11Window(this, options); LastOpenedWindow = w; return w;
    }
    /// <summary>The window most recently opened through <see cref="OpenWindow"/> (self-tests reach the native window this way).</summary>
    public X11Window? LastOpenedWindow { get; private set; }
    /// <summary>The most recently opened native window on this backend, for renderer readback and diagnostics.</summary>
    public IPlatformWindow? LastOpenedPlatformWindow => Wayland != null ? Wayland.LastOpened : LastOpenedWindow;
    /// <summary>Open X11 windows of this platform.</summary>
    public IReadOnlyList<X11Window> OpenX11Windows => [.. Windows.Values];
    /// <summary>Opens an X11 window and returns the concrete type (tests, diagnostics).</summary>
    public X11Window OpenX11Window(WindowOptions options) => Wayland == null ? new(this, options)
        : throw new InvalidOperationException("OpenX11Window requires GPX_LINUX_BACKEND=x11. Use OpenWindow on Wayland.");
    /// <summary>Adds a callback that runs on the UI thread when the run loop ends after <see cref="Quit"/>.</summary>
    public void OnQuit(Action callback) => _onQuit.Add(callback);
    /// <summary>Never fires on X11 (there is no dock/launcher reopen event); kept for API parity.</summary>
    public void OnReopen(Action callback) => _onReopen.Add(callback);

    /// <summary>X11 has no global menu bar (GPUI on Linux keeps menus for key equivalents only); menus are stored, not shown.
    /// Their actions stay reachable through keybindings.</summary>
    public void SetMenus(IReadOnlyList<PlatformMenu> menus) => Menus = menus;
    /// <summary>The menus last passed to <see cref="SetMenus"/> (stored only; X11 shows no menu bar).</summary>
    public IReadOnlyList<PlatformMenu> Menus { get; private set; } = [];

    /// <summary>CLIPBOARD selection (UTF8_STRING) of this process's X display — on the test host that is our own Xvfb, never a user session.</summary>
    public string? ReadClipboardText() => Wayland != null ? Wayland.Seat.Clipboard?.Read()?.CombinedString()?.Text : Clipboard.Read(null);
    /// <summary>Takes ownership of the CLIPBOARD selection of this process's X display with text (UTF8_STRING); other clients read it
    /// from us while the process runs.</summary>
    public void WriteClipboardText(string text) { if (Wayland != null) Wayland.Seat.Clipboard?.Write(ClipboardItem.FromString(text)); else Clipboard.Write(text); }

    /// <summary>PRIMARY selection as text (GPUI: read_from_primary; the text other X clients have selected, pasted with the middle
    /// button). Null when nobody owns it or the owner offers no UTF8_STRING within 1 s.</summary>
    public string? ReadPrimaryText() => Wayland != null ? Wayland.Seat.Primary?.Read()?.CombinedString()?.Text : Clipboard.Read(X.XA_PRIMARY, null);
    /// <summary>Takes ownership of the PRIMARY selection with text (GPUI: write_to_primary); served to other clients while the process runs.</summary>
    public void WritePrimaryText(string text) { if (Wayland != null) Wayland.Seat.Primary?.Write(ClipboardItem.FromString(text)); else Clipboard.Write(X.XA_PRIMARY, text); }

    /// <summary>Sets the mouse cursor of every open window: the user's Xcursor theme cursor for style (names as upstream), else the X
    /// core-font shape (cached per style; see <see cref="CursorSource"/>).</summary>
    public void SetCursorStyle(CursorStyle style)
    {
        _cursor = style;
        if (Wayland != null) { Wayland.Seat.SetCursorStyle(style); return; }
        SetX11CursorStyle(style);
    }

    void SetX11CursorStyle(CursorStyle style)
    {
        nint c = CursorFor(style);
        foreach (var w in Windows.Values) X.XDefineCursor(Display, w.XWindow, w.IsBlocked ? CursorFor(CursorStyle.Arrow) : c); // lane L6 (WC3): blocked windows keep the arrow
        X.XFlush(Display);
    }
    /// <summary>The cursor style last set with <see cref="SetCursorStyle"/> (Arrow initially).</summary>
    public CursorStyle CursorStyle => _cursor;

    internal nint CursorFor(CursorStyle style) => _cursorCache!.Get(style);

    /// <summary>Xcursor theme and size in use, and where they came from (XCURSOR_THEME/SIZE, Xcursor.* resources, Xft.dpi, screen).</summary>
    public XcursorSettings CursorSettings => _cursorCache?.Settings ?? XcursorTheme.Resolve(Environment.GetEnvironmentVariable, null, 0, 0);
    /// <summary>Where the cursor for style comes from: "theme &lt;file&gt;", "libXcursor &lt;name&gt;" or "core &lt;shape&gt; (reason)". Loads it.</summary>
    public string CursorSource(CursorStyle style) => _cursorCache?.SourceOf(style) ?? (Wayland!.Connection.Globals.HasCursorShape ? "wp_cursor_shape" : "wl_shm cursor theme");

    internal static void ReportException(string where, Exception e) => Console.Error.WriteLine($"[gpx-linux] {where}: {e}");

    /// <summary>Destroys the open windows, frees cursors, the clipboard owner window, keyboard state and the dispatcher, then closes the X
    /// display. Call on the UI thread after <see cref="Run"/> returned.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var w in Windows.Values.ToArray()) w.Dispose();
        _cursorCache?.Dispose();
        Wayland?.Dispose();
        _atspi?.Dispose();
        if (_textSystem.IsValueCreated) _textSystem.Value.Dispose();
        Ime?.Dispose(); // lane L3 IME hook
        DisposeSystemServices(); // lane L4: power-profiles monitor + system bus
        DisposeDesktopServices();
        Clipboard?.Dispose();
        Keyboard?.Dispose();
        _dispatcher.Dispose();
        if (Display != 0) CloseXDisplay(Display);
        LinuxEnvironment.Disconnected(Name);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void CloseXDisplay(nint display) => X.XCloseDisplay(display);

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
