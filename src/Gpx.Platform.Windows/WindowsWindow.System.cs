// System integration of a Win32 window (agent A's PARITY 3.x contract members on IPlatformWindow). Behaviors mirror
// gpui_windows/src/window.rs (toggle_fullscreen, title-bar dark mode via DWMWA_USE_IMMERSIVE_DARK_MODE, window bounds) and
// events.rs (HTCAPTION drags): own implementation.
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsWindow
{
    bool _fullscreen, _edited;
    RECT _lastFrame;

    /// <summary>B's contract (CHANGELOG 01:46): called after the window moved on screen without a size change (core runs its
    /// bounds observers, GPUI on_moved).</summary>
    public Action? OnMoved { get; set; }

    /// <summary>WM_MOVE: fire OnMoved only when the frame kept its size (a resize from the left/top edge also moves it).</summary>
    void HandleMove()
    {
        RECT r;
        if (User32.GetWindowRect(_hwnd, &r) == 0) return;
        var prev = _lastFrame;
        _lastFrame = r;
        bool sameSize = r.right - r.left == prev.right - prev.left && r.bottom - r.top == prev.bottom - prev.top;
        bool moved = r.left != prev.left || r.top != prev.top;
        if (sameSize && moved) OnMoved?.Invoke();
    }

    bool _pendingMaximize;

    /// <summary>HRESULT of applying <see cref="WindowOptions.AppId"/> as the window's AppUserModelID (0 when no AppId was given).</summary>
    public int AppIdResult { get; private set; }

    // ---- WindowOptions placement (B's PARITY 2.1.6; GPUI WindowBounds + display_id) -------------------------------------------
    // Bounds is the restore rectangle: the window is created with it, then maximized or made fullscreen. Windows can only maximize a
    // window by showing it (and it activates a window it maximizes), so a hidden Maximized window is maximized when first shown.
    // DisplayId without Bounds centers the frame in that monitor's work area (rcWork); an unknown id keeps the system default.
    void ApplyStartPlacement(WindowOptions options)
    {
        if (options.Bounds is null && options.DisplayId is { } id && WindowsPlatform.MonitorById(id) is var monitor && monitor != 0)
            for (int pass = 0; pass < 2; pass++) // a DPI change while moving (WM_DPICHANGED) resizes the frame: center again
                if (!CenterInWorkArea(monitor)) break;
        // AppId → the window's AppUserModelID (taskbar grouping and pinning identity), set before the window is first shown.
        if (!string.IsNullOrEmpty(options.AppId)) AppIdResult = PropSys.SetAppUserModelId(_hwnd, options.AppId);
        if (options.StartState == WindowStartState.Fullscreen) ToggleFullscreen();
        else if (options.StartState == WindowStartState.Maximized) _pendingMaximize = true;
    }

    /// <summary>The window size when WindowOptions.Bounds is null: 1024x700 logical, shrunk so the whole frame fits the work area of
    /// the target monitor (DisplayId's, else the primary). Upstream (gpui window.rs default_bounds + PlatformDisplay::default_bounds at
    /// the pinned revision) likewise clips its default size (1536x1095) to the display; explicit Bounds are never clamped there or
    /// here. Gpx clips to the work area minus the frame because it centers this default in the work area (upstream's
    /// Bounds::centered clips to the visible bounds too), so it stays fully visible on small desktops (a Windows test VM: 640x480, work area
    /// 640x432).</summary>
    internal static Size DefaultClientSize(WindowOptions options, uint style, uint exStyle, uint dpi)
    {
        var preferred = new Size(1024, 700);
        nint monitor = options.DisplayId is { } id ? WindowsPlatform.MonitorById(id) : 0;
        if (monitor == 0) monitor = User32.MonitorFromWindow(0, User32.MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
        if (monitor == 0 || User32.GetMonitorInfoW(monitor, &info) == 0) return preferred;
        var frame = new RECT();
        User32.AdjustWindowRectExForDpi(&frame, style, 0, exStyle, dpi); // decoration around an empty client area
        return FitDefault(preferred, info.rcWork, frame, dpi / 96f);
    }

    /// <summary>Pure part of <see cref="DefaultClientSize"/>: <paramref name="preferred"/> (logical) shrunk so client + frame
    /// insets fit <paramref name="work"/> (device pixels); never below 1 logical pixel.</summary>
    internal static Size FitDefault(Size preferred, RECT work, RECT frameInsets, float scale)
    {
        float maxW = (work.right - work.left - (frameInsets.right - frameInsets.left)) / scale;
        float maxH = (work.bottom - work.top - (frameInsets.bottom - frameInsets.top)) / scale;
        return new Size(MathF.Max(1, MathF.Floor(MathF.Min(preferred.Width, maxW))), MathF.Max(1, MathF.Floor(MathF.Min(preferred.Height, maxH))));
    }

    /// <summary>Centers the frame in the monitor's work area; false when it was already there.</summary>
    bool CenterInWorkArea(nint monitor)
    {
        var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
        if (User32.GetMonitorInfoW(monitor, &info) == 0) return false;
        RECT wr;
        if (User32.GetWindowRect(_hwnd, &wr) == 0) return false;
        var work = info.rcWork;
        int w = wr.right - wr.left, h = wr.bottom - wr.top;
        int x = work.left + Math.Max(0, (work.right - work.left - w) / 2), y = work.top + Math.Max(0, (work.bottom - work.top - h) / 2);
        if (x == wr.left && y == wr.top) return false;
        User32.SetWindowPos(_hwnd, 0, x, y, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        return true;
    }

    void RecordFrame() { RECT r; if (User32.GetWindowRect(_hwnd, &r) != 0) _lastFrame = r; }
    nint _savedStyle;
    RECT _savedRect;

    /// <summary>Content (client) area in screen coordinates, logical pixels of this window's monitor.</summary>
    public Bounds ScreenBounds
    {
        get
        {
            var (x, y) = ClientOriginOnScreen();
            return new Bounds(new Point(x / ScaleFactor, y / ScaleFactor), ContentSize);
        }
    }

    /// <summary>Moves the window so its client area's top-left lands on <paramref name="origin"/> (logical screen coordinates);
    /// the frame/title bar ends up above and left of it, as on the other platforms.</summary>
    public void SetScreenPosition(Point origin)
    {
        RECT wr;
        User32.GetWindowRect(_hwnd, &wr);
        var (cx, cy) = ClientOriginOnScreen();
        int tx = (int)MathF.Round(origin.X * ScaleFactor), ty = (int)MathF.Round(origin.Y * ScaleFactor);
        User32.SetWindowPos(_hwnd, 0, tx - (cx - wr.left), ty - (cy - wr.top), 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
    }

    /// <summary>True while the window is minimized (IsIconic).</summary>
    public bool IsMinimized => User32.IsIconic(_hwnd) != 0;
    /// <summary>True while the window is maximized (IsZoomed).</summary>
    public bool IsMaximized => User32.IsZoomed(_hwnd) != 0;
    /// <summary>Id of the monitor showing most of the window, matching <see cref="PlatformDisplay.Id"/> from <see cref="WindowsPlatform.Displays"/>.</summary>
    public uint DisplayId => WindowsPlatform.DisplayIdOf(User32.MonitorFromWindow(_hwnd, User32.MONITOR_DEFAULTTONEAREST));
    /// <summary>The system light/dark setting; Windows applies it per app, not per window.</summary>
    public WindowAppearance Appearance => _platform.Appearance;

    // ---- fullscreen: borderless popup covering the monitor, previous style + frame restored on exit --------------------------
    /// <summary>True while <see cref="ToggleFullscreen"/> has turned the window into a borderless popup covering its monitor.</summary>
    public bool IsFullscreen => _fullscreen;

    /// <summary>Enters or leaves fullscreen: a borderless popup covering the whole monitor (not exclusive mode). Leaving restores the saved
    /// style and frame.</summary>
    public void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
            if (User32.GetMonitorInfoW(User32.MonitorFromWindow(_hwnd, User32.MONITOR_DEFAULTTONEAREST), &info) == 0) return;
            _fullscreenRestore = IsMaximized || IsMinimized ? RestoreBounds : ScreenBounds;
            _savedStyle = User32.GetWindowLongPtrW(_hwnd, User32.GWL_STYLE);
            RECT r; User32.GetWindowRect(_hwnd, &r); _savedRect = r;
            nint visible = _savedStyle & (nint)User32.WS_VISIBLE;
            User32.SetWindowLongPtrW(_hwnd, User32.GWL_STYLE, unchecked((nint)User32.WS_POPUP) | visible);
            var m = info.rcMonitor;
            _fullscreen = true;
            // The client covers the whole monitor, as upstream (which has no Win32 menu bar): detach the menu bar while fullscreen, it
            // comes back on exit. (Lane W3: a menu installed by an earlier test made system/fullscreen fail in full runs, client 20 px short.)
            if (_menu != 0) User32.SetMenu(_hwnd, 0);
            User32.SetWindowPos(_hwnd, 0, m.left, m.top, m.right - m.left, m.bottom - m.top,
                User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_FRAMECHANGED);
        }
        else
        {
            _fullscreen = false;
            // keep the current visibility; everything else comes back from before
            nint visible = User32.GetWindowLongPtrW(_hwnd, User32.GWL_STYLE) & (nint)User32.WS_VISIBLE;
            User32.SetWindowLongPtrW(_hwnd, User32.GWL_STYLE, (_savedStyle & ~(nint)User32.WS_VISIBLE) | visible);
            if (_menu != 0) User32.SetMenu(_hwnd, _menu); // the menu bar (possibly replaced by SetMenus meanwhile) comes back
            var r = _savedRect;
            User32.SetWindowPos(_hwnd, 0, r.left, r.top, r.right - r.left, r.bottom - r.top,
                User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_FRAMECHANGED);
        }
    }

    /// <summary>Starts a native move loop as if the title bar was pressed (for custom title bars). Posted, so the calling
    /// mouse-down handler returns first; DefWindowProc runs the drag until the button is released.</summary>
    public void StartWindowMove()
    {
        if (!_options.Movable) return;
        User32.ReleaseCapture();
        User32.PostMessageW(_hwnd, WM.NCLBUTTONDOWN, User32.HTCAPTION, 0);
    }

    /// <summary>Windows has no standard "document edited" indicator (macOS shows a dot in the close button); the flag is only
    /// stored so <see cref="IsEdited"/> round-trips.</summary>
    public void SetEdited(bool edited) => _edited = edited;
    /// <summary>The last value passed to <see cref="SetEdited"/>. Windows has no title-bar "edited" marker, so it is only stored.</summary>
    public bool IsEdited => _edited;

    /// <summary>Title bar follows the system light/dark app mode (DWM immersive dark mode, Windows 10 2004+ / 11).</summary>
    internal void ApplyTitleBarAppearance(WindowAppearance appearance)
    {
        int dark = appearance is WindowAppearance.Dark or WindowAppearance.VibrantDark ? 1 : 0;
        Dwmapi.DwmSetWindowAttribute(_hwnd, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));
    }}
