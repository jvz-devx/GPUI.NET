// Win32 window (GPUI: PlatformWindow; behavior mirrors gpui_windows/src/window.rs + events.rs). Rendering is delegated to an
// IRenderer: the registered "wgpu" factory (agent W: wgpu-native, DX12 on Windows) drawing to Surface = (Win32Hwnd, hwnd, hinstance),
// or the labelled CPU fallback (SoftwareGdiRenderer) when no GPU renderer is registered / it failed to start.
using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Input;
using Gpx.Platform.Windows.Interop;
using Gpx.Platform.Windows.Rendering;

namespace Gpx.Platform.Windows;

/// <summary>A Win32 top-level window: per-monitor DPI, keyboard/mouse/IME input, UI Automation, drag and drop, and a renderer drawing into
/// its HWND (wgpu/DX12 when registered, otherwise the labelled software fallback). Created by <see cref="WindowsPlatform.OpenWindow"/>;
/// use it on the UI thread only. Sizes and positions are logical pixels (device pixels / <see cref="ScaleFactor"/>) unless a
/// member says otherwise.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class WindowsWindow : IPlatformWindow
{
    readonly WindowsPlatform _platform;
    readonly WindowOptions _options;
    nint _hwnd;
    nint _menu;
    IRenderer? _renderer;
    uint _dpi = 96;
    bool _active, _disposed, _closed;
    Point _mouse;
    IPlatformInputHandler? _inputHandler;

    internal WindowsWindow(WindowsPlatform platform, WindowOptions options)
    {
        _platform = platform;
        _options = options;
        try { CreateWindow(platform, options); }
        catch
        {
            ReleaseDialogOwner(activate: false);
            Dispose();
            throw;
        }
    }

    void CreateWindow(WindowsPlatform platform, WindowOptions options)
    {
        var (style, exStyle) = WindowKindStyle.For(options.Kind, options.Resizable, options.Minimizable);
        _style = style; _exStyle = exStyle;
        uint sysDpi = User32.GetDpiForSystem();
        float scale = sysDpi / 96f;
        var size = options.Bounds?.Size ?? DefaultClientSize(options, style, exStyle, sysDpi); // explicit Bounds are never clamped (as upstream)
        var r = new RECT { left = 0, top = 0, right = (int)MathF.Round(size.Width * scale), bottom = (int)MathF.Round(size.Height * scale) };
        User32.AdjustWindowRectExForDpi(&r, style, 0, exStyle, sysDpi);
        int x = options.Bounds is { } b ? (int)MathF.Round(b.Origin.X * scale) : User32.CW_USEDEFAULT;
        int y = options.Bounds is { } b2 ? (int)MathF.Round(b2.Origin.Y * scale) : User32.CW_USEDEFAULT;
        TakeDialogOwner();
        WindowsPlatform.t_creating = this;
        try
        {
            fixed (char* cls = WindowsPlatform.WindowClassName)
            fixed (char* title = options.Title)
                _hwnd = User32.CreateWindowExW(exStyle, cls, title, style, x, y, r.right - r.left, r.bottom - r.top, _owner, 0, platform.Instance, null);
        }
        finally { WindowsPlatform.t_creating = null; }
        if (_hwnd == 0)
            throw new WindowsApiException("CreateWindowExW", System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
        platform.Windows[_hwnd] = this;
        _dpi = User32.GetDpiForWindow(_hwnd) is var d and > 0 ? d : sysDpi;
        if (_dpi != sysDpi) // created on a monitor with another DPI: keep the logical size
            SetClientSizeDevice((int)MathF.Round(size.Width * ScaleFactor), (int)MathF.Round(size.Height * ScaleFactor));
        ApplyTitleBarAppearance(platform.Appearance);
        RecordFrame();
        RegisterDropTarget();
        CreateRenderer();
        CenterUnplacedDialog();
        ApplyStartPlacement(options);
        if (options.Show)
        {
            bool activate = options.Focus && Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1";
            if (_pendingMaximize) { _pendingMaximize = false; User32.ShowWindow(_hwnd, User32.SW_MAXIMIZE); }
            else User32.ShowWindow(_hwnd, activate ? User32.SW_SHOW : User32.SW_SHOWNA);
        }
    }

    internal void AttachHandle(nint hwnd) { _hwnd = hwnd; _platform.Windows[hwnd] = this; }
    /// <summary>The window handle (0 after it was destroyed).</summary>
    public nint Hwnd => _hwnd;

    // ---- renderer ----------------------------------------------------------------------------------------------------------
    /// <summary>Why the GPU renderer was not used (null when it was).</summary>
    public string? RendererFallbackReason { get; private set; }

    /// <summary>The swap-chain preflight this window ran before creating a wgpu surface (null when wgpu was not asked for).</summary>
    internal SurfacePreflight? Preflight { get; private set; }

    void CreateRenderer()
    {
        // Lane W2: the preflight runs before wgpu touches the HWND, because a failing wgpuSurfaceConfigure aborts the process
        // (Rendering/RendererSelection.cs). A predicted failure falls back to software-gdi with the reason.
        var choice = RendererSelection.Choice(Renderers.EnvironmentOverride, _options.Renderer);
        _renderer = RendererSelection.TryCreateWgpu(choice, Renderers.Find("wgpu"),
            () => (Preflight = SwapChainPreflight.Run()).Value,
            f => f.CreateForSurface(Surface, DevicePixelSize, ScaleFactor),
            out var reason, e => WindowsPlatform.ReportException("wgpu renderer", e));
        if (_renderer is null)
        {
            RendererFallbackReason = reason;
            _renderer = new SoftwareGdiRenderer(_hwnd, reason);
        }
        else if (_renderer is IPresentGatedRenderer)
        {
            // Lane WG1: every later surface configure/acquire is gated too (desktop/session checks), and a block that persists switches
            // this window to software-gdi (posted, so the renderer is never disposed inside its own Draw). Lane C2: once the gate stays
            // open again (RDP reconnect), the window switches back to wgpu (Rendering/RendererSwitcher.cs).
            _rendererChoice = choice;
            PresentGate = WindowsPresentGate.ForWindow(_hwnd);
            Switcher = new RendererSwitcher(new SwitchHost(this), PresentGate.Check, SwitchBackOptions.FromEnvironment());
            Switcher.Attach(_renderer);
        }
    }

    /// <summary>The present gate handed to the wgpu renderer (null on software-gdi from the start).</summary>
    public WindowsPresentGate? PresentGate { get; private set; }
    string _rendererChoice = "auto";
    bool _inDraw;

    /// <summary>Lane WG1 + C2: switches between the gated wgpu renderer and software-gdi in both directions (null when the window started
    /// on software-gdi).</summary>
    internal RendererSwitcher? Switcher { get; private set; }

    /// <summary>Times this window switched renderer: wgpu → software-gdi after its presenting stayed blocked, and back to wgpu once the
    /// present gate stayed open again (both directions count).</summary>
    public int RendererSwitches => Switcher?.Switches ?? 0;

    /// <summary>Lane C2: the window side of <see cref="RendererSwitcher"/>.</summary>
    sealed class SwitchHost(WindowsWindow w) : IRendererSwitchHost
    {
        public IRenderer? Renderer { get => w._renderer; set => w._renderer = value; }
        public string? FallbackReason { get => w.RendererFallbackReason; set => w.RendererFallbackReason = value; }
        public bool InDraw => w._inDraw;
        public bool Disposed => w._disposed || w._closed;
        public IRenderer CreateSoftware(string reason) => new SoftwareGdiRenderer(w._hwnd, reason);
        public IRenderer? TryCreateGpu(out string? reason) => RendererSelection.TryCreateWgpu(w._rendererChoice, Renderers.Find("wgpu"),
            () => (w.Preflight = SwapChainPreflight.Run()).Value,
            f => f.CreateForSurface(w.Surface, w.DevicePixelSize, w.ScaleFactor),
            out reason, e => WindowsPlatform.ReportException("wgpu renderer (switch back)", e));
        public void PostFallbackRequest() => User32.PostMessageW(w._hwnd, WindowsPresentGate.WM_GPX_RENDERER_FALLBACK, 0, 0);
        public void SetPollTimer(TimeSpan interval) => SwitchBackTimer.Set(w._hwnd, interval);
        public void AfterSwitch()
        {
            var size = w.DevicePixelSize;
            w.OnResize?.Invoke(new Size(size.Width / w.ScaleFactor, size.Height / w.ScaleFactor), w.ScaleFactor);
            w.ForceFrame();
        }
        public void Log(string line) => Console.Error.WriteLine("[gpx-windows] " + line);
        public void ReportException(string what, Exception e) => WindowsPlatform.ReportException(what, e);
    }

    /// <summary>The active renderer, or null after the window was destroyed.</summary>
    public IRenderer? Renderer => _renderer;
    /// <summary>DX13 app surfaces: the renderer when it implements <see cref="ISurfaceHost"/> (agent W's WgpuRenderer, which also
    /// offers INativeSurfaceHost); null on the software-gdi fallback, so core reports SurfaceStatus.Unsupported there.</summary>
    public ISurfaceHost? SurfaceHost => _renderer as ISurfaceHost;
    /// <summary>Short renderer name ("wgpu", "software-gdi", or "none").</summary>
    public string RendererName => _renderer?.Info.Renderer ?? "none";
    /// <summary>Renderer, backend and adapter facts (for evidence files and the DevTools overlay).</summary>
    public RendererInfo RendererInfo => _renderer?.Info ?? new RendererInfo("none", "None", "", "Unknown", false, "");
    /// <summary>The native surface handed to renderers: <see cref="SurfaceKind.Win32Hwnd"/> with the HWND and the module's HINSTANCE.</summary>
    public PlatformSurface Surface => new(SurfaceKind.Win32Hwnd, _hwnd, _platform.Instance);
    /// <summary>Glyph and image atlas of the active renderer.</summary>
    public IPlatformAtlas SpriteAtlas => _renderer!.Atlas;

    /// <summary>Renders <paramref name="scene"/> and presents it. UI thread; ignored after the window was destroyed.</summary>
    public void Draw(Scene scene)
    {
        if (_disposed) return;
        UiAutomation?.RefreshText(_inputHandler);
        if (_renderer is null) return;
        var sw = Stopwatch.StartNew();
        _inDraw = true;
        try { _renderer.Draw(scene); }
        finally { _inDraw = false; }
        LastDrawMs = sw.Elapsed.TotalMilliseconds;
        DrawCount++;
    }

    /// <summary>Number of frames drawn (diagnostics and tests).</summary>
    public long DrawCount { get; private set; }

    const uint WM_GETOBJECT = 0x003D;
    /// <summary>UI Automation export of this window: created when core hands over the accessibility tree
    /// (<see cref="IPlatformWindow.Accessibility"/>, first frame); null before that and after the window is destroyed.</summary>
    public global::Gpx.Platform.Windows.Accessibility.WindowsAccessibility? UiAutomation { get; internal set; }

    IPlatformAccessibility? _a11ySource;
    IPlatformAccessibility? IPlatformWindow.Accessibility
    {
        get => _a11ySource;
        set
        {
            if (ReferenceEquals(value, _a11ySource)) return;
            UiAutomation?.Dispose();
            _a11ySource = value;
            if (value is not null && Hwnd != 0) UiAutomation = new global::Gpx.Platform.Windows.Accessibility.WindowsAccessibility(this, value);
        }
    }
    internal IPlatformInputHandler? InputHandler => _inputHandler;
    internal IPlatformDispatcher PlatformDispatcher => _platform.Dispatcher;

    /// <summary>Screen position of the client area's top-left corner (device pixels).</summary>
    public (int X, int Y) ClientOriginOnScreen()
    {
        var p = new POINT();
        User32.ClientToScreen(_hwnd, &p);
        return (p.x, p.y);
    }
    /// <summary>Wall-clock time of the last <see cref="Draw"/> in milliseconds (CPU side, including the renderer's submit).</summary>
    public double LastDrawMs { get; private set; }
    /// <summary>Reads back the last frame (RGBA, device pixels) when the renderer supports it, else null.</summary>
    public RgbaImage? CaptureFrame() => _renderer?.Capture();

    // ---- geometry ------------------------------------------------------------------------------------------------------------
    /// <summary>Device pixels per logical pixel (DPI / 96). Changes with WM_DPICHANGED when the window moves to another monitor.</summary>
    public float ScaleFactor => _dpi / 96f;
    /// <summary>Current DPI of the window's monitor (96 = 100 %).</summary>
    public uint Dpi => _dpi;

    /// <summary>Client area in device pixels (GetClientRect).</summary>
    public IntSize DevicePixelSize
    {
        get { RECT r; User32.GetClientRect(_hwnd, &r); return new IntSize(Math.Max(1, r.right - r.left), Math.Max(1, r.bottom - r.top)); }
    }

    /// <summary>Client area size in logical pixels.</summary>
    public Size ContentSize { get { var s = DevicePixelSize; return new Size(s.Width / ScaleFactor, s.Height / ScaleFactor); } }

    void SetClientSizeDevice(int w, int h)
    {
        var r = new RECT { right = w, bottom = h };
        User32.AdjustWindowRectExForDpi(&r, _style, MenuBarShown ? 1 : 0, _exStyle, _dpi);
        User32.SetWindowPos(_hwnd, 0, 0, 0, r.right - r.left, r.bottom - r.top, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_NOMOVE);
    }

    /// <summary>Sets the client area to <paramref name="contentSize"/> logical pixels (rounded to device pixels); the frame grows around it.</summary>
    public void Resize(Size contentSize) => SetClientSizeDevice((int)MathF.Round(contentSize.Width * ScaleFactor), (int)MathF.Round(contentSize.Height * ScaleFactor));
    /// <summary>Last mouse position over the client area, logical pixels from its top-left corner.</summary>
    public Point MousePosition => _mouse;
    /// <summary>Modifier keys held right now (GetKeyState, so it reflects the message being processed).</summary>
    public Modifiers Modifiers => CurrentModifiers();
    /// <summary>True while this window is the active (foreground) window.</summary>
    public bool IsActive => _active;

    /// <summary>Sets the title bar and taskbar text.</summary>
    public void SetTitle(string title) { fixed (char* t = title) User32.SetWindowTextW(_hwnd, t); }
    /// <summary>Shows the window and asks Windows to bring it to the foreground. Windows may refuse for a background process (the taskbar
    /// button flashes instead). A hidden window opened with <see cref="WindowStartState.Maximized"/> is maximized here, when it is first
    /// shown. GPX_NO_ACTIVATE=1 disables it.</summary>
    public void Activate()
    {
        if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1") return;
        if (_pendingMaximize) { _pendingMaximize = false; User32.ShowWindow(_hwnd, User32.SW_MAXIMIZE); }
        else User32.ShowWindow(_hwnd, User32.SW_SHOW);
        User32.SetForegroundWindow(_hwnd);
    }
    /// <summary>Minimizes the window.</summary>
    public void Minimize() => User32.ShowWindow(_hwnd, User32.SW_MINIMIZE);
    /// <summary>Maximizes the window, or restores it when it is already maximized.</summary>
    public void Zoom() => User32.ShowWindow(_hwnd, User32.IsZoomed(_hwnd) != 0 ? User32.SW_RESTORE : User32.SW_MAXIMIZE);
    /// <summary>Destroys the window (WM_DESTROY runs OnClose). Does not ask OnShouldClose; the close button and Alt+F4 do.</summary>
    public void Close() { if (!_closed && _hwnd != 0) User32.DestroyWindow(_hwnd); }

    /// <summary>Asks for a frame at the next vsync tick; <see cref="OnRequestFrame"/> runs on the UI thread then. Repeated requests merge.</summary>
    public void RequestFrame() { if (!_disposed) _platform.Vsync.Request(_hwnd); }
    /// <summary>Sets the text input target used for WM_CHAR and IME composition (null: typed text is not delivered).</summary>
    public void SetInputHandler(IPlatformInputHandler? handler) => _inputHandler = handler;

    /// <summary>Replaces the window's menu bar (0 removes it). While fullscreen the bar is only stored and comes back on exit.</summary>
    internal void InstallMenu(nint menu)
    {
        nint old = _menu;
        _menu = menu;
        if (!_fullscreen) { User32.SetMenu(_hwnd, menu); User32.DrawMenuBar(_hwnd); }
        if (old != 0) User32.DestroyMenu(old);
    }

    /// <summary>True while a Win32 menu bar is attached (a menu exists and the window is not fullscreen).</summary>
    bool MenuBarShown => _menu != 0 && !_fullscreen;
    /// <summary>The menu bar handle installed by SetMenus (0: none); attached unless the window is fullscreen (tests).</summary>
    internal nint MenuHandle => _menu;

    /// <summary>Called on the UI thread when a requested frame is due (vsync) or the window must repaint (WM_PAINT, resize).</summary>
    public Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    /// <summary>Called on the UI thread for every keyboard, mouse, wheel and file-drop event; the result decides whether default handling
    /// (e.g. Alt menu activation) still runs.</summary>
    public Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
    /// <summary>Called with true when the window becomes active and false when it loses activation (WM_ACTIVATE).</summary>
    public Action<bool>? OnActiveStatusChange { get; set; }
    /// <summary>Called after the client size or DPI changed: new size in logical pixels and the new scale factor.</summary>
    public Action<Size, float>? OnResize { get; set; }
    /// <summary>Asked when the user closes the window (close button, Alt+F4, WM_CLOSE); return false to keep it open.</summary>
    public Func<bool>? OnShouldClose { get; set; }
    /// <summary>Called once when the window is destroyed.</summary>
    public Action? OnClose { get; set; }

    void ForceFrame() => OnRequestFrame?.Invoke(new RequestFrameOptions(false, true));

    /// <summary>Runs one forced frame synchronously (render → layout → paint → Draw) instead of waiting for the vsync thread.
    /// For tests and smoke runs; normal apps let RequestFrame pace frames.</summary>
    public void DrawNow() => ForceFrame();

    // ---- message handling ----------------------------------------------------------------------------------------------------
    internal bool HandleMessage(uint msg, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (msg)
        {
            case VsyncThread.WM_GPX_FRAME:
                OnRequestFrame?.Invoke(new RequestFrameOptions(false, false));
                return true;
            case WindowsPresentGate.WM_GPX_RENDERER_FALLBACK:
                Switcher?.HandleFallbackRequest();
                return true;
            case SwitchBackTimer.WM_TIMER when wParam == SwitchBackTimer.TimerId:
                if (Switcher is { } switcher) switcher.Poll(); else SwitchBackTimer.Set(_hwnd, TimeSpan.Zero);
                return true;
            case WM.PAINT:
                User32.ValidateRect(_hwnd, null);
                if (_renderer is SoftwareGdiRenderer sw && DrawCount > 0) sw.Present();
                ForceFrame();
                return true;
            case WM.ERASEBKGND:
                result = 1;
                return true;
            case WM.SIZE:
            {
                RecordFrame();
                var size = DevicePixelSize;
                _renderer?.Resize(size, ScaleFactor);
                OnResize?.Invoke(new Size(size.Width / ScaleFactor, size.Height / ScaleFactor), ScaleFactor);
                ForceFrame(); // synchronous redraw so resized content never shows stretched/stale frames
                return true;
            }
            case WM.DPICHANGED:
            {
                _dpi = (uint)(wParam & 0xFFFF);
                var suggested = (RECT*)lParam;
                User32.SetWindowPos(_hwnd, 0, suggested->left, suggested->top, suggested->right - suggested->left, suggested->bottom - suggested->top,
                    User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                var size = DevicePixelSize;
                _renderer?.Resize(size, ScaleFactor);
                OnResize?.Invoke(new Size(size.Width / ScaleFactor, size.Height / ScaleFactor), ScaleFactor);
                ForceFrame();
                return true;
            }
            case WM.GETMINMAXINFO:
                if (_options.MinSize is { } min && _hwnd != 0)
                {
                    var r = new RECT { right = (int)MathF.Ceiling(min.Width * ScaleFactor), bottom = (int)MathF.Ceiling(min.Height * ScaleFactor) };
                    User32.AdjustWindowRectExForDpi(&r, _style, MenuBarShown ? 1 : 0, _exStyle, _dpi);
                    var mmi = (MINMAXINFO*)lParam;
                    mmi->ptMinTrackSize = new POINT { x = r.right - r.left, y = r.bottom - r.top };
                    return true;
                }
                return false;
            case WM.ACTIVATE:
            {
                bool active = (wParam & 0xFFFF) != 0;
                if (active != _active) { _active = active; OnActiveStatusChange?.Invoke(active); }
                return false;
            }
            case WM.SETCURSOR:
                if ((lParam & 0xFFFF) == User32.HTCLIENT) { User32.SetCursor(_platform.CurrentCursor); result = 1; return true; }
                return false;
            case WM.COMMAND:
                if ((wParam >> 16) == 0 && lParam == 0) { _platform.OnMenuCommand((uint)(wParam & 0xFFFF)); return true; }
                return false;
            case WM.CLOSE:
                if (OnShouldClose?.Invoke() ?? true) User32.DestroyWindow(_hwnd);
                return true;
            case WM_GETOBJECT:
                if (UiAutomation is { } a11y && (int)(long)lParam == UiaIds.UiaRootObjectId) { result = a11y.OnGetObject(wParam, lParam); return true; }
                return false;
            case WM.SETTINGCHANGE:
                _platform.OnSettingChange(lParam);
                return false;
            case WM.MOVE:
                HandleMove();
                return false;
            case WM.INITMENUPOPUP:
                _platform.OnInitMenuPopup((nint)wParam);
                return false;
            case WM.INPUTLANGCHANGE:
                _platform.OnInputLanguageChange();
                return false;
            case WM.DROPFILES:
                HandleDropFiles((nint)wParam);
                return true;
            case WM.DESTROY:
                if (!string.IsNullOrEmpty(_options.AppId)) PropSys.SetAppUserModelId(_hwnd, null); // the shell asks apps to clear it before destroy
                UiAutomation?.Dispose();
                RevokeDropTarget();
                CancelPrompts();
                _closed = true;
                _platform.Windows.Remove(_hwnd);
                ReleaseDialogOwner(activate: true); // lane W5: as upstream handle_destroy_msg, before the close callback
                try { OnClose?.Invoke(); }
                finally { ReleaseRenderer(); }
                return true;
        }
        return HandleInputMessage(msg, wParam, lParam, out result);
    }

    void ReleaseRenderer()
    {
        var r = _renderer;
        _renderer = null;
        r?.Dispose();
    }

    /// <summary>Destroys the HWND if it still exists and releases the renderer. Idempotent.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_closed && _hwnd != 0 && User32.IsWindow(_hwnd) != 0) User32.DestroyWindow(_hwnd);
        ReleaseRenderer();
    }
}
