using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Input.Ime;
using Gpx.Platform.Linux.Text;
using Gpx.Platform.Linux.Wayland;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux;

/// <summary>Native Wayland and X11 implementation of <see cref="IPlatform"/>. Create it on the thread that will run the UI.</summary>
[SupportedOSPlatform("linux")]
public sealed partial class LinuxPlatform : IPlatform, IDisposable
{
    readonly ILinuxBackend _backend;
    readonly X11Backend? _x11;
    readonly LinuxDispatcher _dispatcher;
    readonly Lazy<LinuxTextSystem> _textSystem = new(() => new LinuxTextSystem());
    readonly List<Action> _onQuit = [], _onReopen = [], _onLayoutChanged = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();
    volatile bool _quitting;
    bool _quitCallbacksRun;
    bool _disposed;
    CursorStyle _cursor = CursorStyle.Arrow;

    internal WaylandBackend? Wayland => _backend as WaylandBackend;
    internal LinuxDispatcher EventDispatcher => _dispatcher;
    internal TimeSpan Elapsed => _clock.Elapsed;

    /// <summary>Frame interval in milliseconds. X11 uses 60 Hz unless overridden by GPX_FRAME_HZ.
    /// Wayland paces frames with compositor callbacks.</summary>
    public double FrameIntervalMs => _backend.FrameIntervalMs;

    /// <summary>Connects using GPX_LINUX_BACKEND (auto, wayland or x11). An explicit X display selects X11 in auto mode.</summary>
    public LinuxPlatform(string? displayName = null) : this(displayName, null) { }

    internal static LinuxPlatform CreateWaylandForTesting(WaylandConnection connection) => new(null, connection);

    LinuxPlatform(string? displayName, WaylandConnection? connection)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Gpx.Platform.Linux runs only on Linux");
        var selected = connection is not null ? LinuxBackend.Wayland : LinuxBackendSelection.Select(
            Environment.GetEnvironmentVariable, () => WaylandNative.IsAvailable, displayName);
        if (selected == LinuxBackend.Wayland)
        {
            _dispatcher = new LinuxDispatcher();
            try { _backend = new WaylandBackend(this, connection); }
            catch { _dispatcher.Dispose(); throw; }
            LinuxEnvironment.Connected(Name, recordLast: connection is null);
        }
        else
        {
            _backend = _x11 = new X11Backend(this, displayName ?? Environment.GetEnvironmentVariable("DISPLAY")!);
            _dispatcher = new LinuxDispatcher();
            _x11.InitClipboard();
            LinuxEnvironment.Connected(Name);
            _x11.InitInputMethod();
        }
    }

    /// <summary>GPUI-style entry point: <c>LinuxPlatform.Application().Run(cx =&gt; ...)</c>.</summary>
    public static Gpx.Application Application() => Gpx.Application.New(new LinuxPlatform());

    /// <summary>The Xlib Display* (also the wgpu XlibWindow surface's Handle0). Zero on Wayland.</summary>
    public nint Display => _x11?.Display ?? 0;
    /// <summary>The connected X display name, or the value of WAYLAND_DISPLAY (empty if unset) on Wayland.</summary>
    public string DisplayName => _backend.DisplayName;
    /// <summary>Default X screen number of the display (XDefaultScreen). Zero on Wayland.</summary>
    public int Screen => _x11?.Screen ?? 0;
    /// <summary>Root window of <see cref="Screen"/> (XID). Zero on Wayland.</summary>
    public nint Root => _x11?.Root ?? 0;
    /// <summary>Why XInput 2 is not used. Null if XInput 2 is active or this is a Wayland session.</summary>
    public string? XInput2UnavailableReason => _x11?.XInput2UnavailableReason;
    /// <summary>Pointer event path: "xinput2 &lt;major&gt;.&lt;minor&gt;", "core" or "wl_pointer".</summary>
    public string PointerBackend => _backend.PointerBackend;
    /// <summary>Input devices reported by XIQueryDevice. Empty without XInput 2 and on Wayland.</summary>
    public IReadOnlyList<XInputDevice> InputDevices => XInput2?.Devices ?? [];
    /// <summary>Re-reads the XInput device list. Does nothing without XInput 2 or on Wayland.</summary>
    public void RefreshInputDevices() => XInput2?.RefreshDevices();
    /// <summary>Displays with X11/RandR details, primary first. Empty on Wayland; use <see cref="Displays"/> for either backend.</summary>
    public IReadOnlyList<X11DisplayInfo> DisplayInfos => _x11?.DisplayInfos ?? [];
    /// <summary>Connected displays reported by X11 or the Wayland compositor, primary first.</summary>
    public IReadOnlyList<PlatformDisplay> Displays => _backend.Displays;
    /// <summary>Whether the X11 server honors detectable auto-repeat. Always false on Wayland.</summary>
    public bool DetectableAutoRepeat => _x11?.DetectableAutoRepeat ?? false;
    /// <summary>Device pixels per logical pixel at connection time.</summary>
    public float ScaleFactor => _backend.ScaleFactor;
    /// <summary>Where <see cref="ScaleFactor"/> came from: "GPX_X11_SCALE_FACTOR", "Xft.dpi", "randr", "default" or "wl_output".</summary>
    public string ScaleSource => _backend.ScaleSource;
    /// <summary>Keyboard translation in use (xkbcommon, xkbcommon-x11 or the Xlib fallback).</summary>
    public string KeyboardBackend => _backend.KeyboardBackend;
    /// <summary>Identifier of the active backend, linux-wayland or linux-x11.</summary>
    public string Name => _backend.Name;
    /// <summary>Dispatcher of the UI thread that created this platform; background work wakes the run loop through an eventfd.</summary>
    public IPlatformDispatcher Dispatcher => _dispatcher;
    /// <summary>fontconfig + FreeType + HarfBuzz text system (<see cref="LinuxTextSystem"/>), created on first use.</summary>
    public IPlatformTextSystem TextSystem => _textSystem.Value;
    /// <summary>Set by the core to receive menu actions. There is no native menu bar, so this platform never calls it.</summary>
    public Action<IAction>? OnMenuAction { get; set; }
    /// <summary>Process-wide X protocol errors seen so far, regardless of which backend this platform uses.</summary>
    public static (int Count, int LastCode, int LastRequest) XErrors => X11Backend.XErrors;

    internal Dictionary<nint, X11Window> Windows => _x11!.Windows;
    internal Dictionary<nint, X11DragSource> DragSources => _x11!.DragSources;
    internal X11Window? KeyboardFocusedWindow { get => _x11!.KeyboardFocusedWindow; set => _x11!.KeyboardFocusedWindow = value; }
    internal uint LastX11PressTime => _x11!.LastX11PressTime;
    internal X11Atoms Atoms => _x11!.Atoms;
    internal XdndAtoms Dnd => _x11!.Dnd;
    internal X11Keyboard Keyboard => _x11!.Keyboard;
    internal X11Clipboard Clipboard => _x11!.Clipboard;
    internal X11XInput2? XInput2 => _x11?.XInput2;
    internal X11ImeManager? Ime => _x11?.Ime;
    internal nint CursorFor(CursorStyle style) => _x11!.CursorFor(style);

    /// <summary>Runs the UI loop on the calling thread (must be the thread that created the platform): calls onFinishLaunching, then polls the display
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

    /// <summary>Processes everything that is ready now (display events, queued work, due frames) without blocking.</summary>
    public void PumpEvents() => RunOnce(0);

    internal void RunOnce(int maxWaitMs) => _backend.RunOnce(maxWaitMs);

    /// <summary>Stops the run loop after the current iteration (thread-safe: wakes the loop through the dispatcher). OnQuit callbacks run before <see cref="Run"/> returns.</summary>
    public void Quit()
    {
        _quitting = true;
        _dispatcher.DispatchOnMainThread(static () => { });
    }

    internal bool IsQuitting => _quitting;
    /// <summary>Requests activation of an open window. The window manager or compositor decides whether to focus it.</summary>
    public void Activate(bool ignoringOtherApps) => _backend.Activate();
    /// <summary>Asks the window manager or compositor to minimize open windows.</summary>
    public void Hide() => _backend.Hide();
    /// <summary>Opens a window on the active backend with the given options.</summary>
    public IPlatformWindow OpenWindow(WindowOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_backend is { } backend) return backend.OpenWindow(options);
        _ = X11WindowKindPlan.For(options.Kind);
        throw new InvalidOperationException("LinuxPlatform was not initialized.");
    }
    /// <summary>The X11 window most recently opened through <see cref="OpenWindow"/>. Null on Wayland.</summary>
    public X11Window? LastOpenedWindow => _x11?.LastOpenedWindow;
    /// <summary>The most recently opened native window on this backend, for renderer readback and diagnostics.</summary>
    public IPlatformWindow? LastOpenedPlatformWindow => _backend.LastOpenedPlatformWindow;
    /// <summary>Open X11 windows of this platform. Empty on Wayland.</summary>
    public IReadOnlyList<X11Window> OpenX11Windows => _x11 is { } backend ? [.. backend.Windows.Values] : [];
    /// <summary>Opens an X11 window and returns the concrete type (tests, diagnostics).</summary>
    /// <exception cref="InvalidOperationException">The active backend is Wayland. Use <see cref="OpenWindow"/> instead.</exception>
    public X11Window OpenX11Window(WindowOptions options) => _x11?.OpenX11Window(options)
        ?? throw new InvalidOperationException("OpenX11Window requires GPX_LINUX_BACKEND=x11. Use OpenWindow on Wayland.");
    /// <summary>Adds a callback that runs on the UI thread when the run loop ends after <see cref="Quit"/>.</summary>
    public void OnQuit(Action callback) => _onQuit.Add(callback);
    /// <summary>Never fires on X11 (there is no dock/launcher reopen event); kept for API parity.</summary>
    public void OnReopen(Action callback) => _onReopen.Add(callback);

    /// <summary>X11 has no global menu bar (GPUI on Linux keeps menus for key equivalents only); menus are stored, not shown.
    /// Their actions stay reachable through keybindings.</summary>
    public void SetMenus(IReadOnlyList<PlatformMenu> menus) => Menus = menus;
    /// <summary>The menus last passed to <see cref="SetMenus"/> (stored only; X11 shows no menu bar).</summary>
    public IReadOnlyList<PlatformMenu> Menus { get; private set; } = [];

    /// <summary>Reads the clipboard selection as text, or returns null when no text is available.</summary>
    public string? ReadClipboardText() => _backend.ReadClipboardText();
    /// <summary>Writes text to the clipboard selection.</summary>
    public void WriteClipboardText(string text) => _backend.WriteClipboardText(text);
    /// <summary>Reads the primary selection as text, or returns null when no text is available.</summary>
    public string? ReadPrimaryText() => _backend.ReadPrimaryText();
    /// <summary>Writes text to the primary selection if the backend supports it.</summary>
    public void WritePrimaryText(string text) => _backend.WritePrimaryText(text);

    /// <summary>Sets the mouse cursor on the active backend.</summary>
    public void SetCursorStyle(CursorStyle style)
    {
        _cursor = style;
        _backend.SetCursorStyle(style);
    }

    /// <summary>The cursor style last set with <see cref="SetCursorStyle"/> (Arrow initially).</summary>
    public CursorStyle CursorStyle => _cursor;
    /// <summary>Xcursor theme and size in use, and where they came from. On Wayland, reports the environment defaults.</summary>
    public XcursorSettings CursorSettings => _backend.CursorSettings;
    /// <summary>Where the cursor style comes from: a theme path, an X11 fallback, or a Wayland cursor protocol.</summary>
    public string CursorSource(CursorStyle style) => _backend.CursorSource(style);

    internal static void ReportException(string where, Exception error) => Console.Error.WriteLine($"[gpx-linux] {where}: {error}");

    /// <summary>Destroys open windows and releases the display connection and shared services.
    /// Call on the UI thread after <see cref="Run"/> returns.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _backend.Shutdown(DisposeSharedServices);
        LinuxEnvironment.Disconnected(Name);
    }

    void DisposeSharedServices(IDisposable? inputMethod)
    {
        _atspi?.Dispose();
        if (_textSystem.IsValueCreated) _textSystem.Value.Dispose();
        inputMethod?.Dispose();
        DisposeSystemServices();
        DisposeDesktopServices();
    }
}
