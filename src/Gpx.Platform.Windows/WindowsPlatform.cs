// Win32 platform (GPUI: Platform; behavior mirrors gpui_windows/src/platform.rs: per-monitor-v2 DPI awareness, one UI thread
// running GetMessage/TranslateMessage/DispatchMessage, a message-only window for cross-thread wakeups, vsync-paced frame callbacks
// only while a window asked for one).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using Gpx.Platform.Windows.Text;

namespace Gpx.Platform.Windows;

/// <summary>Win32 implementation of <see cref="IPlatform"/>: message loop, windows, menus, clipboard, cursors, displays, file dialogs,
/// appearance and keyboard layout. Create it on the thread that will run the UI (see <see cref="Gpx.Application"/>); that thread
/// becomes the UI thread and every member except the dispatcher must be called on it.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class WindowsPlatform : IPlatformBackend
{
    internal const string WindowClassName = "GpxWindow";
    static WindowsPlatform? s_current;
    readonly WindowsDispatcher _dispatcher;
    readonly IWindowsPlatformNative _native;
    readonly Lazy<DirectWriteTextSystem> _textSystem = new(() => new DirectWriteTextSystem());
    readonly List<Action> _onQuit = [], _onReopen = [];
    internal readonly Dictionary<nint, WindowsWindow> Windows = new();
    internal readonly VsyncThread Vsync;
    internal nint Instance { get; }
    IReadOnlyList<PlatformMenu> _menus = [];
    readonly Dictionary<uint, PlatformMenuItem> _menuItems = new();
    CursorStyle _cursor = CursorStyle.Arrow;
    bool _running, _quitting, _shutdown;
    bool _oleInitialized, _processingMessages;

    /// <summary>Creates the platform on the calling thread, which becomes the UI thread.</summary>
    public WindowsPlatform() : this(GetNative()) { }

    static IWindowsPlatformNative GetNative()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Gpx.Platform.Windows runs only on Windows");
        return Win32PlatformNative.Instance;
    }

    internal WindowsPlatform(IWindowsPlatformNative native, TimeProvider? clock = null)
    {
        _native = native;
        _dispatcher = new WindowsDispatcher(clock, native.PostDispatcherWake);
        Instance = native.GetModuleHandle();
        // Per-monitor v2: we get WM_DPICHANGED and real device pixels (no bitmap stretching by DWM).
        DpiAwareness = native.TrySetDpiAwareness() ? "per-monitor-v2" : "unchanged (already set)";
        // OLE drag & drop needs an STA UI thread (upstream calls OleInitialize too). If the host already made this thread MTA
        // (RPC_E_CHANGED_MODE: a .NET Main without [STAThread]) windows fall back to WM_DROPFILES and we say how to fix it, once.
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
            Vsync = new VsyncThread(this);
            _lowPowerMode = native.ReadLowPowerMode();
            s_current = this;
        }
        catch
        {
            Shutdown(notifyQuit: false);
            throw;
        }
    }

    internal static WindowsPlatform? Current => s_current;
    /// <summary>Result of the per-monitor-v2 DPI awareness request: "per-monitor-v2", or "unchanged (already set)" when the manifest or host
    /// already chose a mode.</summary>
    internal string DpiAwareness { get; }
    /// <summary>"ole" (IDropTarget: hover + drop) or "wm-dropfiles (...)" (drop only; the text names the cause and the fix).</summary>
    internal string DragDropMode { get; }
    /// <summary>The HRESULT OleInitialize returned on the UI thread (S_OK/S_FALSE, or RPC_E_CHANGED_MODE when the thread was MTA).</summary>
    internal int OleInitializeResult { get; }

    /// <summary>Desktop-integration facts for logs and results JSON: DPI awareness ("per-monitor-v2" or why it was unchanged), drag and
    /// drop mode ("ole", or "wm-dropfiles (...)" with the cause), the OleInitialize HRESULT, and the last file-dialog and shell errors.
    /// Pass them to <see cref="WindowsEnvironment.Json"/> to write one evidence object.</summary>
    public IEnumerable<KeyValuePair<string, string>> DesktopFacts()
    {
        yield return new("dpi_awareness", DpiAwareness);
        yield return new("drag_drop_mode", DragDropMode);
        yield return new("ole_initialize", "0x" + OleInitializeResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
        yield return new("last_dialog_error", LastDialogError ?? "");
        yield return new("last_shell_error", LastShellError ?? "");
    }
    internal bool OleDragDrop { get; }
    /// <summary>The UI-thread dispatcher.</summary>
    internal IPlatformDispatcher Dispatcher => _dispatcher;
    internal WindowsDispatcher WinDispatcher => _dispatcher;
    /// <summary>The DirectWrite text system, created on first use.</summary>
    internal IPlatformTextSystem TextSystem => _textSystem.Value;
    /// <summary>Always "windows-win32".</summary>
    public string Name => "windows-win32";
    /// <summary>Called on the UI thread with the action of a clicked menu bar item (WM_COMMAND).</summary>
    internal Action<IAction>? OnMenuAction { get; set; }

    /// <summary>Calls <paramref name="onFinishLaunching"/>, then runs the Win32 message loop until <see cref="Quit"/>. Blocks. Throws
    /// unless the caller is the UI thread, the one that constructed this platform. On exit runs OnQuit callbacks and disposes the remaining windows.</summary>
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

    /// <summary>Processes pending messages without blocking on the platform's UI thread. If used outside <see cref="Run"/>,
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
        if (notifyQuit)
            foreach (var callback in _onQuit.ToArray()) Release(callback, "OnQuit");
        foreach (var window in Windows.Values.ToArray()) Release(window.Dispose, "close window");
        Release(UnregisterPowerNotification, "unregister power notifications");
        if (Vsync is not null) Release(Vsync.Dispose, "stop vsync");

        nint broadcast = _broadcastWindow, message = _dispatcher.MessageWindow;
        _broadcastWindow = 0;
        _dispatcher.MessageWindow = 0;
        if (broadcast != 0) Release(() => _native.DestroyWindow(broadcast), "destroy broadcast window");
        if (message != 0) Release(() => _native.DestroyWindow(message), "destroy dispatcher window");
        if (ReferenceEquals(s_current, this)) s_current = null;
        if (_oleInitialized)
        {
            _oleInitialized = false;
            Release(_native.UninitializeOle, "uninitialize OLE");
        }
        if (notifyQuit) Release(DiscardQuitMessages, "remove quit messages");
    }

    void DiscardQuitMessages()
    {
        while (_native.TryDiscardQuitMessage()) { }
    }

    static void Release(Action release, string operation)
    {
        try { release(); } catch (Exception e) { ReportException(operation, e); }
    }

    /// <summary>Ends the message loop or shuts down a manually pumped platform. Safe from any thread: off the UI thread it is dispatched there.</summary>
    internal void Quit()
    {
        if (!_dispatcher.IsMainThread) { _dispatcher.DispatchOnMainThread(Quit); return; }
        if (_shutdown) return;
        if (!_running) { Shutdown(); return; }
        if (_quitting) return;
        _quitting = true;
        if (_processingMessages) _native.PostQuitMessage();
    }

    /// <summary>Shows and foregrounds the first open window. Windows may refuse to move a background process to the foreground, in which case
    /// the taskbar button flashes instead; <paramref name="ignoringOtherApps"/> has no Win32 equivalent. GPX_NO_ACTIVATE=1 disables it.</summary>
    internal void Activate(bool ignoringOtherApps)
    {
        if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1") return;
        foreach (var w in Windows.Values) { w.Activate(); break; }
    }

    /// <summary>Minimizes every window (Windows has no app-wide hide).</summary>
    internal void Hide() { foreach (var w in Windows.Values) User32.ShowWindow(w.Hwnd, User32.SW_MINIMIZE); }

    /// <summary>Creates a top-level window (<see cref="WindowsWindow"/>) with its renderer. UI thread only.</summary>
    internal IPlatformWindow OpenWindow(WindowOptions options)
    {
        // As upstream gpui_windows: no native anchored popup; callers fall back to an in-window Ui.Anchored overlay.
        if (options.Kind == WindowKind.AnchoredPopup) throw new PopupNotSupportedException();
        var w = new WindowsWindow(this, options);
        if (_menus.Count > 0) w.InstallMenu(BuildMenu());
        LastOpenedPlatformWindow = w;
        return w;
    }

    /// <summary>The most recently opened native window, for renderer readback and diagnostics.</summary>
    internal IPlatformWindow? LastOpenedPlatformWindow { get; private set; }

    /// <summary>Registers a callback that runs on the UI thread when the message loop ends.</summary>
    internal void OnQuit(Action callback) => _onQuit.Add(callback);
    /// <summary>Stored for API parity only: Windows has no Dock "reopen" event, so the callback never runs.</summary>
    internal void OnReopen(Action callback) => _onReopen.Add(callback); // Windows has no Dock re-open; kept for API parity

    // ---- menus -----------------------------------------------------------------------------------------------------------
    /// <summary>Builds a Win32 menu bar from <paramref name="menus"/> and attaches it to every window, current and future. Items whose action
    /// fails <see cref="IPlatformBackend.OnValidateMenuAction"/> are grayed when their menu opens.</summary>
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

    // ---- cursor --------------------------------------------------------------------------------------------------------------
    /// <summary>Sets the mouse cursor shape; the window re-applies it on every WM_SETCURSOR over its client area.</summary>
    internal void SetCursorStyle(CursorStyle style)
    {
        _cursor = style;
        User32.SetCursor(CursorHandle(style));
    }

    internal nint CurrentCursor => CursorHandle(_cursor);

    static nint CursorHandle(CursorStyle s) => User32.LoadCursorW(0, CursorId(s));

    /// <summary>The system cursor resource (IDC_*) for a style. Follows upstream's Windows mapping (crates/gpui_windows/src/util.rs)
    /// for the newer styles; Open/ClosedHand keep this backend's earlier hand/size-all choice (upstream uses the arrow): Windows has no separate edge, column/row, vertical-text, link, copy or context-menu cursors, so those use the
    /// nearest system shape, and DragCopy/ContextualMenu fall back to the arrow.</summary>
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

    // ---- window procedure -------------------------------------------------------------------------------------------------
    [ThreadStatic] internal static WindowsWindow? t_creating;

    [UnmanagedCallersOnly]
    static nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            var p = s_current;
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

    internal static void ReportException(string where, Exception e) => CallbackDiagnostics.Report("gpx-windows", where, e);

    static int s_warned;
    /// <summary>One stderr line per process for start-up configuration problems (e.g. an MTA UI thread).</summary>
    internal static void ReportWarning(string message)
    {
        if (Interlocked.Exchange(ref s_warned, 1) != 0) return;
        try { Console.Error.WriteLine("[gpx-windows] warning: " + message); } catch { }
    }
}

/// <summary>Frame pacing: one background thread waits for the compositor (DwmFlush ≈ vblank) only while some window has requested a
/// frame, then posts WM_GPX_FRAME to it. With no requests the thread blocks on an event (idle = no wakeups).</summary>
[SupportedOSPlatform("windows")]
internal sealed class VsyncThread : IDisposable
{
    internal const uint WM_GPX_FRAME = WM.APP + 2;
    readonly WindowsPlatform _platform;
    readonly HashSet<nint> _requested = [];
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _thread;
    volatile bool _stop;
    public long Ticks;

    public VsyncThread(WindowsPlatform platform)
    {
        _platform = platform;
        _thread = new Thread(Loop) { IsBackground = true, Name = "gpx-vsync" };
        _thread.Start();
    }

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
            Interlocked.Increment(ref Ticks);
            foreach (var h in targets) User32.PostMessageW(h, WM_GPX_FRAME, 0, 0);
        }
    }

    public void Dispose() { _stop = true; _wake.Set(); }
}
