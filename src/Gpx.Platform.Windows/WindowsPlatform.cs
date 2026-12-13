// Win32 platform (mirrors gpui_windows platform.rs): per-monitor-v2 DPI, one UI thread running the message loop, a message-only window
// for cross-thread wakeups, vsync-paced frame callbacks only while a window asked for one.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using Gpx.Platform.Windows.Text;

namespace Gpx.Platform.Windows;

/// <summary>Win32 implementation of <see cref="IPlatform"/>. Create it on the thread that will run the UI (see
/// <see cref="Gpx.Application"/>); that thread becomes the UI thread and every member except the dispatcher must be called on it.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class WindowsPlatform : IPlatformBackend
{
    internal const string WindowClassName = "GpxWindow";
    // Every constructed platform not yet shut down, newest last. WindowProc routes each message to the live platform that owns the
    // HWND, so a second platform on the thread (or one shut down after it) never cuts off the first one's windows and dispatcher.
    static WindowsPlatform[] s_live = [];
    static readonly Lock s_liveGate = new();
    readonly WindowsDispatcher _dispatcher;
    readonly IWindowsPlatformNative _native;
    // The text system is created on first use, from any thread (background shapers). _textGate makes creation and Shutdown's
    // dispose one step each, so a first use racing Shutdown either creates it before the dispose or throws after it.
    readonly Func<IPlatformTextSystem> _createTextSystem;
    readonly Lock _textGate = new();
    IPlatformTextSystem? _textSystem;
    bool _textClosed;
    readonly List<Action> _onQuit = [];
    internal readonly Dictionary<nint, WindowsWindow> Windows = new();
    internal readonly Dictionary<nint, int> DisabledDialogOwners = new(); // owner HWND -> dialogs open on it (WindowsWindow.Kinds.cs)
    internal readonly VsyncThread Vsync;
    internal nint Instance { get; }
    IReadOnlyList<PlatformMenu> _menus = [];
    readonly Dictionary<uint, PlatformMenuItem> _menuItems = new();
    CursorStyle _cursor = CursorStyle.Arrow;
    bool _running, _quitting, _shutdown, _oleInitialized, _processingMessages;

    /// <summary>Creates the platform on the calling thread, which becomes the UI thread.</summary>
    public WindowsPlatform() : this(GetNative()) { }

    static IWindowsPlatformNative GetNative() => OperatingSystem.IsWindows() ? Win32PlatformNative.Instance
        : throw new PlatformNotSupportedException("Gpx.Platform.Windows runs only on Windows");

    internal WindowsPlatform(IWindowsPlatformNative native, TimeProvider? clock = null, Func<IPlatformTextSystem>? textSystem = null)
    {
        _native = native;
        _createTextSystem = textSystem ?? (() => new DirectWriteTextSystem());
        _dispatcher = new WindowsDispatcher(clock, native.PostDispatcherWake);
        Instance = native.GetModuleHandle();
        DpiAwareness = native.TrySetDpiAwareness() ? "per-monitor-v2" : "unchanged (already set)";
        // OLE drag and drop needs an STA UI thread; an MTA one falls back to WM_DROPFILES with a one-time warning naming the fix.
        try
        {
            int ole = native.InitializeOle();
            _oleInitialized = ole >= 0;
            OleInitializeResult = ole;
            OleDragDrop = _oleInitialized;
            DragDropMode = OleStartup.DragDropMode(ole);
            if (!OleDragDrop) ReportWarning("OLE drag and drop is off, drops use WM_DROPFILES (no hover feedback): " + DragDropMode);
            native.RegisterWindowClass(Instance);
            _dispatcher.MessageWindow = native.CreateHelperWindow(Instance, broadcast: false);
            _broadcastWindow = native.CreateHelperWindow(Instance, broadcast: true);
            Vsync = new VsyncThread();
            _lowPowerMode = native.ReadLowPowerMode();
            lock (s_liveGate) s_live = [.. s_live, this];
        }
        catch
        {
            Shutdown(notifyQuit: false);
            throw;
        }
    }

    internal static WindowsPlatform? Current => Volatile.Read(ref s_live) is { Length: > 0 } live ? live[^1] : null;
    internal string DpiAwareness { get; }
    internal string DragDropMode { get; }
    internal int OleInitializeResult { get; }
    internal bool OleDragDrop { get; }

    /// <summary>Desktop-integration facts for logs and results JSON: DPI awareness, drag and drop mode, the OleInitialize HRESULT, and the
    /// last file-dialog and shell errors. Pass them to <see cref="WindowsEnvironment.Json"/> to write one evidence object.</summary>
    public IEnumerable<KeyValuePair<string, string>> DesktopFacts()
    {
        yield return new("dpi_awareness", DpiAwareness);
        yield return new("drag_drop_mode", DragDropMode);
        yield return new("ole_initialize", "0x" + OleInitializeResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
        yield return new("last_dialog_error", LastDialogError ?? "");
        yield return new("last_shell_error", LastShellError ?? "");
    }
    internal IPlatformDispatcher Dispatcher => _dispatcher;
    internal WindowsDispatcher WinDispatcher => _dispatcher;
    // A first use after shutdown throws: it would create a DirectWrite factory that nothing disposes.
    internal IPlatformTextSystem TextSystem => Volatile.Read(ref _textSystem) ?? CreateTextSystem();

    IPlatformTextSystem CreateTextSystem()
    {
        lock (_textGate)
        {
            if (_textSystem is { } text) return text;
            if (_textClosed) throw new ObjectDisposedException(nameof(WindowsPlatform), "the platform has shut down");
            text = _createTextSystem();
            Volatile.Write(ref _textSystem, text);
            return text;
        }
    }
    /// <summary>Always "windows-win32".</summary>
    public string Name => "windows-win32";
    internal Action<IAction>? OnMenuAction { get; set; }

    // Calls onFinishLaunching, then runs the message loop until Quit. UI thread only; on exit runs OnQuit and disposes the windows.
    internal void Run(Action onFinishLaunching)
    {
        if (!_dispatcher.IsMainThread) throw new InvalidOperationException("Run is only allowed on the UI thread that constructed this WindowsPlatform");
        if (_running || _shutdown) throw new InvalidOperationException("The platform is already running or shut down");
        _running = true;
        try
        {
            try { onFinishLaunching(); } catch (Exception e) { ReportException("onFinishLaunching", e); throw; }
            if (_quitting) return;
            _dispatcher.Drain();
            _processingMessages = true;
            while (!_quitting && _native.DispatchNextMessage()) { }
        }
        finally
        {
            _processingMessages = false;
            Shutdown();
        }
    }

    /// <summary>Processes pending messages without blocking on the platform's UI thread. If used outside the message loop,
    /// consuming WM_QUIT shuts down the platform.</summary>
    public void PumpEvents() => PumpMessages();

    internal int PumpMessages(int max = 1000)
    {
        if (!_dispatcher.IsMainThread) throw new InvalidOperationException("PumpEvents is only allowed on the UI thread that constructed this WindowsPlatform");
        int dispatched = 0;
        while (!_quitting && dispatched < max)
        {
            var result = _native.DispatchPendingMessage();
            if (result == WindowsPumpResult.Empty) break;
            if (result == WindowsPumpResult.Quit)
            {
                _quitting = true;
                if (!_running) Shutdown();
                else if (_processingMessages) _native.PostQuitMessage();
                break;
            }
            dispatched++;
        }
        return dispatched;
    }

    void Shutdown(bool notifyQuit = true)
    {
        if (_shutdown) return;
        _shutdown = true;
        _quitting = true;
        _running = false;
        Release(_dispatcher.Shutdown, "stop dispatcher");
        if (notifyQuit) foreach (var callback in _onQuit.ToArray()) Release(callback, "OnQuit");
        foreach (var window in Windows.Values.ToArray()) Release(window.Dispose, "close window");
        // After the windows: a window's last frame may still shape text. Later calls throw ObjectDisposedException.
        IPlatformTextSystem? created;
        lock (_textGate)
        {
            _textClosed = true;
            created = _textSystem;
        }
        if (created is IDisposable text) Release(text.Dispose, "dispose text system");
        Release(UnregisterPowerNotification, "unregister power notifications");
        Release(StopScrollbarWatcher, "stop scrollbar settings watcher");
        if (Vsync is not null) Release(Vsync.Dispose, "stop vsync");

        nint broadcast = _broadcastWindow, message = _dispatcher.MessageWindow;
        _broadcastWindow = 0;
        _dispatcher.MessageWindow = 0;
        if (broadcast != 0) Release(() => _native.DestroyWindow(broadcast), "destroy broadcast window");
        if (message != 0) Release(() => _native.DestroyWindow(message), "destroy dispatcher window");
        lock (s_liveGate) s_live = Array.FindAll(s_live, p => !ReferenceEquals(p, this));
        if (_oleInitialized)
        {
            _oleInitialized = false;
            Release(_native.UninitializeOle, "uninitialize OLE");
        }
        // Drain every pending WM_QUIT: one left behind would shut down the next platform on this thread.
        if (notifyQuit) Release(DiscardQuitMessages, "remove quit messages");
    }

    void DiscardQuitMessages() { while (_native.TryDiscardQuitMessage()) { } }

    static void Release(Action release, string operation)
    {
        try { release(); } catch (Exception e) { ReportException(operation, e); }
    }

    // Ends the message loop or shuts down a manually pumped platform. From another thread it is dispatched to the UI thread.
    internal void Quit()
    {
        if (!_dispatcher.IsMainThread) { _dispatcher.DispatchOnMainThread(Quit); return; }
        if (_shutdown) return;
        if (!_running) { Shutdown(); return; }
        if (_quitting) return;
        _quitting = true;
        if (_processingMessages) _native.PostQuitMessage();
    }

    // Foregrounds the first window (Windows may flash the taskbar button instead). GPX_NO_ACTIVATE=1 disables it.
    void IPlatformBackend.Activate(bool ignoringOtherApps)
    {
        if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1") return;
        foreach (var w in Windows.Values) { w.Activate(); break; }
    }

    // Windows has no app-wide hide: minimize every window.
    void IPlatformBackend.Hide() { foreach (var w in Windows.Values) User32.ShowWindow(w.Hwnd, User32.SW_MINIMIZE); }

    internal IPlatformWindow OpenWindow(WindowOptions options)
    {
        // As upstream: no native anchored popup; callers fall back to an in-window Ui.Anchored overlay.
        if (options.Kind == WindowKind.AnchoredPopup) throw new PopupNotSupportedException();
        var w = new WindowsWindow(this, options);
        if (_menus.Count > 0) w.InstallMenu(BuildMenu());
        LastOpenedPlatformWindow = w;
        return w;
    }

    internal IPlatformWindow? LastOpenedPlatformWindow { get; private set; }
    internal void OnQuit(Action callback) => _onQuit.Add(callback);
    void IPlatformBackend.OnReopen(Action callback) { } // Windows has no Dock re-open event

    // ---- menus: one Win32 menu bar per window; items failing OnValidateMenuAction are grayed when their menu opens ----
    internal void SetMenus(IReadOnlyList<PlatformMenu> menus)
    {
        _menus = menus;
        _menuItems.Clear();
        foreach (var w in Windows.Values) w.InstallMenu(menus.Count > 0 ? BuildMenu() : 0); // no menus: no (empty) menu bar
    }

    nint BuildMenu()
    {
        nint bar = User32.CreateMenu();
        uint nextId = 1; // ids are the item's position across all menus, identical for every window's copy of the bar
        foreach (var m in _menus)
        {
            nint popup = User32.CreatePopupMenu();
            foreach (var item in m.Items)
            {
                if (item.Action is null && item.OsAction is null && item.Title == "-")
                {
                    User32.AppendMenuW(popup, User32.MF_SEPARATOR, 0, null);
                    continue;
                }
                uint id = nextId++;
                _menuItems[id] = item;
                // Accelerator column: Windows words ("Ctrl+S"), never the binding syntax or macOS glyphs.
                var label = item.KeyEquivalent is { Length: > 0 } k ? item.Title + "\t" + Input.WindowsKeyDisplay.Format(k) : item.Title;
                fixed (char* t = label) User32.AppendMenuW(popup, User32.MF_STRING, id, t);
            }
            fixed (char* t = m.Name) User32.AppendMenuW(bar, User32.MF_POPUP, (nuint)popup, t);
        }
        return bar;
    }

    internal void OnMenuCommand(uint id)
    {
        if (!_menuItems.TryGetValue(id, out var item)) return;
        if (item.Action is { } a) OnMenuAction?.Invoke(a);
        else if (item.OsAction == "quit") Quit();
    }

    // ---- cursor: the window re-applies it on every WM_SETCURSOR over its client area ----
    void IPlatformBackend.SetCursorStyle(CursorStyle style)
    {
        _cursor = style;
        User32.SetCursor(CursorHandle(style));
    }

    internal nint CurrentCursor => CursorHandle(_cursor);
    static nint CursorHandle(CursorStyle s) => User32.LoadCursorW(0, CursorId(s));

    // Upstream's Windows mapping (gpui_windows util.rs) for the newer styles; Open/ClosedHand keep hand/size-all; styles Windows has no
    // cursor for use the nearest system shape, DragCopy/ContextualMenu the arrow.
    internal static int CursorId(CursorStyle s) => s switch
    {
        CursorStyle.IBeam or CursorStyle.IBeamCursorForVerticalLayout => User32.IDC_IBEAM,
        CursorStyle.PointingHand or CursorStyle.OpenHand or CursorStyle.DragLink => User32.IDC_HAND,
        CursorStyle.ClosedHand => User32.IDC_SIZEALL,
        CursorStyle.ResizeLeftRight or CursorStyle.ResizeLeft or CursorStyle.ResizeRight or CursorStyle.ResizeColumn => User32.IDC_SIZEWE,
        CursorStyle.ResizeUpDown or CursorStyle.ResizeUp or CursorStyle.ResizeDown or CursorStyle.ResizeRow => User32.IDC_SIZENS,
        CursorStyle.ResizeUpLeftDownRight => User32.IDC_SIZENWSE,
        CursorStyle.ResizeUpRightDownLeft => User32.IDC_SIZENESW,
        CursorStyle.Crosshair => User32.IDC_CROSS,
        CursorStyle.OperationNotAllowed => User32.IDC_NO,
        _ => User32.IDC_ARROW,
    };

    // ---- window procedure ----
    [ThreadStatic] internal static WindowsWindow? t_creating;

    [UnmanagedCallersOnly]
    static nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            var p = Owner(hwnd);
            if (p is not null)
            {
                if (hwnd == p._dispatcher.MessageWindow)
                {
                    if (msg == WindowsDispatcher.WM_GPX_DISPATCH) { p._dispatcher.Drain(); return 0; }
                    return User32.DefWindowProcW(hwnd, msg, wParam, lParam);
                }
                if (hwnd == p._broadcastWindow)
                {
                    if (msg == User32.WM_DISPLAYCHANGE) { p.OnDisplayChangeMessage(); return 0; }
                    return User32.DefWindowProcW(hwnd, msg, wParam, lParam);
                }
                if (!p.Windows.TryGetValue(hwnd, out var w) && t_creating is { } creating)
                {
                    creating.AttachHandle(hwnd);
                    w = creating;
                }
                if (w is not null && w.HandleMessage(msg, wParam, lParam, out var result)) return result;
            }
        }
        catch (Exception e) { ReportException($"WindowProc msg=0x{msg:X4}", e); }
        return User32.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>The live platform on this thread that owns <paramref name="hwnd"/>, else the platform of the window being created.
    /// Only platforms whose UI thread is this one are searched: Win32 delivers an HWND's messages on its creating thread, and another
    /// thread's window table is not safe to read here.</summary>
    static WindowsPlatform? Owner(nint hwnd)
    {
        var live = Volatile.Read(ref s_live);
        for (int i = live.Length - 1; i >= 0; i--)
        {
            var p = live[i];
            if (!p._dispatcher.IsMainThread) continue;
            if (hwnd == p._dispatcher.MessageWindow || hwnd == p._broadcastWindow || p.Windows.ContainsKey(hwnd)) return p;
        }
        return t_creating?.Platform;
    }

    internal static void ReportException(string where, Exception e) => CallbackDiagnostics.Report("gpx-windows", where, e);

    static int s_warned;
    // One stderr line per process for start-up configuration problems (e.g. an MTA UI thread).
    internal static void ReportWarning(string message)
    {
        if (Interlocked.Exchange(ref s_warned, 1) != 0) return;
        try { Console.Error.WriteLine("[gpx-windows] warning: " + message); } catch { }
    }
}

// Frame pacing: one background thread waits for the compositor (DwmFlush ≈ vblank) only while a window requested a frame, then posts
// WM_GPX_FRAME to it. With no requests it blocks on an event (idle = no wakeups).
[SupportedOSPlatform("windows")]
internal sealed class VsyncThread : IDisposable
{
    internal const uint WM_GPX_FRAME = WM.APP + 2;
    readonly HashSet<nint> _requested = [];
    readonly AutoResetEvent _wake = new(false);
    volatile bool _stop;

    public VsyncThread() => new Thread(Loop) { IsBackground = true, Name = "gpx-vsync" }.Start();

    public void Request(nint hwnd)
    {
        lock (_requested) _requested.Add(hwnd);
        _wake.Set();
    }

    void Loop()
    {
        while (!_stop)
        {
            bool any;
            lock (_requested) any = _requested.Count > 0;
            if (!any) { _wake.WaitOne(); continue; }
            if (Dwmapi.DwmFlush() < 0) Thread.Sleep(16); // no compositor (e.g. some service sessions): ~60 Hz timer
            nint[] targets;
            lock (_requested) { targets = [.. _requested]; _requested.Clear(); }
            foreach (var h in targets) User32.PostMessageW(h, WM_GPX_FRAME, 0, 0);
        }
    }

    public void Dispose() { _stop = true; _wake.Set(); }
}
