// System integration of a Win32 window (upstream gpui_windows window.rs: toggle_fullscreen, DWMWA_USE_IMMERSIVE_DARK_MODE title
// bar, bounds; events.rs: HTCAPTION drags).
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    bool _fullscreen, _edited;
    RECT _lastFrame;

    public Action? OnMoved { get; set; }

    // WM_MOVE: OnMoved only when the frame kept its size (a resize from the left/top edge also moves it).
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

    public int AppIdResult { get; private set; } // HRESULT of setting WindowOptions.AppId (0 when none was given)

    // Bounds is the restore rectangle: the window is created with it, then maximized or made fullscreen. Windows can only maximize a
    // window by showing it (and it activates a window it maximizes), so a hidden Maximized window is maximized when first shown.
    // DisplayId without Bounds centers the frame in that monitor's work area (rcWork); an unknown id keeps the system default.
    void ApplyStartPlacement(WindowOptions options)
    {
        if (options.Bounds is null && options.DisplayId is { } id && WindowsPlatform.MonitorById(id) is var monitor && monitor != 0)
            for (int pass = 0; pass < 2; pass++) // a DPI change while moving (WM_DPICHANGED) resizes the frame: center again
                if (!CenterInWorkArea(monitor)) break;
        // AppUserModelID (taskbar grouping and pinning identity), set before the window is first shown.
        if (!string.IsNullOrEmpty(options.AppId)) AppIdResult = PropSys.SetAppUserModelId(_hwnd, options.AppId);
        if (options.StartState == WindowStartState.Fullscreen) ToggleFullscreen();
        else if (options.StartState == WindowStartState.Maximized) _pendingMaximize = true;
    }

    // Size without Bounds: 1024x700 logical, shrunk so the whole frame fits the work area of the target monitor (DisplayId's, else
    // the primary), since it is centered there; upstream clips its default to the display too. Explicit Bounds are never clamped.
    // Keeps the window fully visible on small desktops (a test VM: 640x480, work area 640x432).
    internal static Size DefaultClientSize(WindowOptions options, uint style, uint exStyle, uint systemDpi)
    {
        var preferred = new Size(1024, 700);
        nint monitor = options.DisplayId is { } id ? WindowsPlatform.MonitorById(id) : 0;
        if (monitor == 0) monitor = User32.MonitorFromWindow(0, User32.MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
        if (monitor == 0 || User32.GetMonitorInfoW(monitor, &info) == 0) return preferred;
        // rcWork is in target device pixels. Both the frame and the client must fit at that monitor's scale.
        uint dpi = WindowsPlatform.MonitorDpi(monitor, systemDpi);
        var frame = new RECT();
        User32.AdjustWindowRectExForDpi(&frame, style, 0, exStyle, dpi); // decoration around an empty client area
        return FitDefault(preferred, info.rcWork, frame, dpi / 96f);
    }

    // preferred (logical) shrunk so client + frame insets fit work (device pixels); never below 1 logical pixel.
    internal static Size FitDefault(Size preferred, RECT work, RECT frameInsets, float scale)
    {
        float maxW = (work.right - work.left - (frameInsets.right - frameInsets.left)) / scale;
        float maxH = (work.bottom - work.top - (frameInsets.bottom - frameInsets.top)) / scale;
        return new Size(MathF.Max(1, MathF.Floor(MathF.Min(preferred.Width, maxW))), MathF.Max(1, MathF.Floor(MathF.Min(preferred.Height, maxH))));
    }

    // False when the frame was already centered.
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

    // Client area in screen coordinates, logical pixels of this window's monitor.
    public Bounds ScreenBounds
    {
        get
        {
            var (x, y) = ClientOriginOnScreen();
            return new Bounds(new Point(x / ScaleFactor, y / ScaleFactor), ContentSize);
        }
    }

    // Puts the client area's top-left at origin; the frame ends up above and left of it, as on the other platforms.
    public void SetScreenPosition(Point origin)
    {
        RECT wr;
        User32.GetWindowRect(_hwnd, &wr);
        var (cx, cy) = ClientOriginOnScreen();
        int tx = (int)MathF.Round(origin.X * ScaleFactor), ty = (int)MathF.Round(origin.Y * ScaleFactor);
        User32.SetWindowPos(_hwnd, 0, tx - (cx - wr.left), ty - (cy - wr.top), 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
    }

    public bool IsMinimized => User32.IsIconic(_hwnd) != 0;
    public bool IsMaximized => User32.IsZoomed(_hwnd) != 0;
    public uint DisplayId => WindowsPlatform.DisplayIdOf(User32.MonitorFromWindow(_hwnd, User32.MONITOR_DEFAULTTONEAREST));
    public WindowAppearance Appearance => _platform.Appearance; // Windows applies it per app, not per window

    public bool IsFullscreen => _fullscreen;

    // A borderless popup covering the monitor (not exclusive mode); leaving restores the saved style and frame.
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
            // The client covers the whole monitor, as upstream (which has no Win32 menu bar): the menu bar is detached until exit.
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

    // Native move loop for custom title bars; posted so the mouse-down handler returns first.
    public void StartWindowMove()
    {
        if (!_options.Movable) return;
        User32.ReleaseCapture();
        User32.PostMessageW(_hwnd, WM.NCLBUTTONDOWN, User32.HTCAPTION, 0);
    }

    // Windows has no title-bar "edited" marker; the flag is only stored.
    public void SetEdited(bool edited) => _edited = edited;
    public bool IsEdited => _edited;

    internal void ApplyTitleBarAppearance(WindowAppearance appearance)
    {
        int dark = appearance is WindowAppearance.Dark or WindowAppearance.VibrantDark ? 1 : 0;
        Dwmapi.DwmSetWindowAttribute(_hwnd, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));
    }
}
