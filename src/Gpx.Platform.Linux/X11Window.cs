// X11 window (agent L). GPUI: PlatformWindow; behavior mirrors gpui_linux/src/linux/x11/window.rs + client.rs event handling
// (WM_DELETE_WINDOW close request, ConfigureNotify resize, Expose redraw, focus in/out = active, pointer/wheel/key translation,
// held keys via detectable auto-repeat, text from unhandled key presses goes to the input handler) — not its code.
// Rendering goes through an IRenderer: the registered "wgpu" factory (agent W: wgpu-native on Vulkan) on
// Surface = (XlibWindow, Display*, Window), or the labelled CPU fallback X11SoftwareRenderer (SoftwareRaster + XPutImage).
using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Rendering;

namespace Gpx.Platform.Linux;

/// <summary>A top-level X11 window implementing <see cref="IPlatformWindow"/>.</summary>
[SupportedOSPlatform("linux")]
public sealed unsafe class X11Window : IPlatformWindow
{
    readonly LinuxPlatform _p;
    readonly WindowOptions _options;
    readonly ClickCounter _clicks = new();
    readonly HashSet<uint> _downKeys = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();
    RendererLifetime? _rendering;
    IRenderer? _renderer => _rendering?.Current;
    IPlatformInputHandler? _inputHandler;
    int _devW, _devH;
    XEvent? _activationOnMap;
    bool _active, _mapped, _closed, _disposed, _wantFocus, _fullscreen;
    Point _mouse;
    Modifiers _mods;

    internal X11Window(LinuxPlatform platform, WindowOptions options)
    {
        _p = platform;
        _options = options;
        var kind = X11WindowKindPlan.For(options.Kind); // lane L6 (WC3): AnchoredPopup throws PopupNotSupportedException before any X call
        float s = platform.ScaleFactor;
        var size = options.Bounds?.Size ?? new Size(1024, 700);
        _devW = Math.Max(1, (int)MathF.Round(size.Width * s));
        _devH = Math.Max(1, (int)MathF.Round(size.Height * s));
        int x, y;
        if (options.Bounds is { } b) { x = (int)MathF.Round(b.Origin.X * s); y = (int)MathF.Round(b.Origin.Y * s); }
        else { x = Math.Max(0, (X.XDisplayWidth(platform.Display, platform.Screen) - _devW) / 2); y = Math.Max(0, (X.XDisplayHeight(platform.Display, platform.Screen) - _devH) / 2); }
        var bg = options.BackgroundColor;
        byte* attrs = stackalloc byte[XOff.XSetWindowAttributes_size];
        new Span<byte>(attrs, XOff.XSetWindowAttributes_size).Clear();
        *(nuint*)(attrs + XOff.SWA_background_pixel) = ((nuint)(byte)(bg.R * 255) << 16) | ((nuint)(byte)(bg.G * 255) << 8) | (byte)(bg.B * 255);
        *(nint*)(attrs + XOff.SWA_event_mask) = (nint)(X.KeyPressMask | X.KeyReleaseMask | X.ButtonPressMask | X.ButtonReleaseMask | X.EnterWindowMask |
            X.LeaveWindowMask | X.PointerMotionMask | X.ExposureMask | X.StructureNotifyMask | X.FocusChangeMask | X.PropertyChangeMask);
        nuint valueMask = (nuint)(X.CWBackPixel | X.CWEventMask);
        if (kind.OverrideRedirect) { *(int*)(attrs + XOff.SWA_override_redirect) = 1; valueMask |= X11WindowKindPlan.CWOverrideRedirect; } // lane L6 (WC3): PopUp
        XWindow = X.XCreateWindow(platform.Display, platform.Root, x, y, (uint)_devW, (uint)_devH, 0, 0, X.InputOutput, 0, valueMask, attrs);
        if (XWindow == 0) throw new InvalidOperationException("XCreateWindow failed");
        platform.Windows[XWindow] = this;
        nint del = platform.Atoms.WM_DELETE_WINDOW;
        X.XSetWMProtocols(platform.Display, XWindow, &del, 1);
        int pid = Environment.ProcessId; nint pidL = pid;
        X.XChangeProperty(platform.Display, XWindow, platform.Atoms.NET_WM_PID, X.XA_CARDINAL, 32, X.PropModeReplace, (byte*)&pidL, 1);
        SetTitle(options.Title);
        if (X11WindowHints.WmClass(options.AppId) is { } wmClass)
            fixed (byte* data = wmClass)
                X.XChangeProperty(platform.Display, XWindow, X11WindowHints.WM_CLASS, X.XA_STRING, 8, X.PropModeReplace, data, wmClass.Length);
        if (options.Decorations == WindowDecorations.Client) SetDecorations(options.Decorations);
        if (X11WindowIcon.Encode(options.Icon) is { } icon) SetIcon(icon);
        ApplySizeHints();
        // agent L2: XDND target (version 5) and XInput 2 pointer events (core events remain the fallback).
        _drop = new X11DropTarget(this);
        nint xdndVersion = 5;
        X.XChangeProperty(platform.Display, XWindow, platform.Dnd.XdndAware, X.XA_ATOM, 32, X.PropModeReplace, (byte*)&xdndVersion, 1);
        platform.XInput2?.SelectWindow(XWindow);
        X.XDefineCursor(platform.Display, XWindow, platform.CursorFor(platform.CursorStyle));
        try { CreateRenderer(); }
        catch
        {
            try { Dispose(); }
            catch (Exception error) { LinuxPlatform.ReportException("window cleanup", error); }
            throw;
        }
        ApplyKind(kind);
        if (options.Show)
        {
            _wantFocus = options.Focus && Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1";
            X.XMapRaised(platform.Display, XWindow);
        }
        X.XFlush(platform.Display);
    }

    /// <summary>The X11 window id (XID). Tests target synthetic input at exactly this window.</summary>
    public nint XWindow { get; private set; }
    /// <summary>The <see cref="LinuxPlatform"/> (X display connection) that owns this window.</summary>
    public LinuxPlatform Platform => _p;
    /// <summary>True between the server's MapNotify and UnmapNotify (the window is viewable).</summary>
    public bool IsMapped => _mapped;

    WindowDecorations _decorations = WindowDecorations.Server;
    Decorations IPlatformWindow.Decorations => new(_decorations);

    void IPlatformWindow.RequestDecorations(WindowDecorations decorations)
    {
        SetDecorations(decorations);
        X.XFlush(_p.Display);
    }

    void SetDecorations(WindowDecorations decorations)
    {
        var hints = X11WindowHints.Motif(decorations);
        nint atom = X.Atom(_p.Display, "_MOTIF_WM_HINTS");
        fixed (nuint* data = hints)
            X.XChangeProperty(_p.Display, XWindow, atom, atom, 32, X.PropModeReplace, (byte*)data, hints.Length);
        _decorations = decorations;
    }

    void SetIcon(nuint[] words)
    {
        // XMaxRequestSize is in four-byte wire units. A ChangeProperty request uses six for its header.
        int maxWords = (int)X.XMaxRequestSize(_p.Display) - 6;
        fixed (nuint* data = words)
        {
            int offset = 0;
            while (offset < words.Length)
            {
                int count = Math.Min(words.Length - offset, maxWords);
                int mode = offset == 0 ? X.PropModeReplace : X.PropModeAppend;
                X.XChangeProperty(_p.Display, XWindow, _p.Atoms.NET_WM_ICON, X.XA_CARDINAL, 32, mode, (byte*)(data + offset), count);
                offset += count;
            }
        }
    }

    // ---- window kinds (lane L6, WC3; X11WindowKinds.cs) ----------------------------------------------------------------------
    readonly List<X11Window> _modalChildren = [];
    X11Window? _modalParent;
    /// <summary>True while a Dialog opened from this window is open: its input is dropped and its cursor stays the arrow (upstream is_blocked).</summary>
    internal bool IsBlocked => _modalChildren.Count > 0;

    void ApplyKind(X11WindowKindPlan kind)
    {
        nint d = _p.Display;
        if (kind.WindowType is { } type)
        {
            nint t = X.Atom(d, type);
            X.XChangeProperty(d, XWindow, X.Atom(d, "_NET_WM_WINDOW_TYPE"), X.XA_ATOM, 32, X.PropModeReplace, (byte*)&t, 1);
        }
        if (kind.TransientForFocused && _p.KeyboardFocusedWindow is { } parent)
        {
            nint pw = parent.XWindow;
            X.XChangeProperty(d, XWindow, X.Atom(d, "WM_TRANSIENT_FOR"), X11WindowKindPlan.XA_WINDOW, 32, X.PropModeReplace, (byte*)&pw, 1);
            if (kind.Modal) { _modalParent = parent; parent.AddModalChild(this); }
        }
        if (kind.Modal)
        {
            nint m = X.Atom(d, "_NET_WM_STATE_MODAL");
            X.XChangeProperty(d, XWindow, _p.Atoms.NET_WM_STATE, X.XA_ATOM, 32, X.PropModeReplace, (byte*)&m, 1);
        }
    }

    void AddModalChild(X11Window child)
    {
        if (_modalChildren.Contains(child)) return;
        _modalChildren.Add(child);
        Count("blocked");
        if (_modalChildren.Count == 1 && !_disposed) X.XDefineCursor(_p.Display, XWindow, _p.CursorFor(CursorStyle.Arrow));
    }

    void RemoveModalChild(X11Window child)
    {
        if (!_modalChildren.Remove(child) || _modalChildren.Count > 0 || _disposed) return;
        Count("unblocked");
        X.XDefineCursor(_p.Display, XWindow, _p.CursorFor(_p.CursorStyle));
        X.XFlush(_p.Display);
    }

    void ApplySizeHints()
    {
        byte* h = stackalloc byte[XOff.XSizeHints_size];
        new Span<byte>(h, XOff.XSizeHints_size).Clear();
        long flags = 0;
        float s = _p.ScaleFactor;
        if (_options.MinSize is { } min)
        {
            flags |= X.PMinSize;
            *(int*)(h + XOff.SizeHints_min_width) = (int)MathF.Round(min.Width * s);
            *(int*)(h + XOff.SizeHints_min_height) = (int)MathF.Round(min.Height * s);
        }
        if (!_options.Resizable)
        {
            flags |= X.PMinSize | X.PMaxSize;
            *(int*)(h + XOff.SizeHints_min_width) = _devW; *(int*)(h + XOff.SizeHints_min_height) = _devH;
            *(int*)(h + XOff.SizeHints_max_width) = _devW; *(int*)(h + XOff.SizeHints_max_height) = _devH;
        }
        *(nint*)(h + XOff.SizeHints_flags) = (nint)flags;
        X.XSetWMNormalHints(_p.Display, XWindow, h);
    }

    // ---- renderer --------------------------------------------------------------------------------------------------------------
    /// <summary>Why the GPU renderer was not used (null when it was).</summary>
    public string? RendererFallbackReason { get; private set; }
    /// <summary>The renderer drawing this window: wgpu through an XlibWindow surface when a "wgpu" factory is registered and works, else the
    /// labelled CPU fallback <see cref="X11SoftwareRenderer"/> (reason in <see cref="RendererFallbackReason"/>). Null after Dispose.</summary>
    public IRenderer? Renderer => _renderer;

    void CreateRenderer()
    {
        var renderer = LinuxRendererSelection.Create(Renderers.EnvironmentOverride, _options.Renderer,
            SurfaceKind.XlibWindow, Renderers.Find("wgpu"), factory => factory.CreateForSurface(Surface, new IntSize(_devW, _devH), ScaleFactor),
            CreateSoftware, out var fallbackReason);
        RendererFallbackReason = fallbackReason;
        _rendering = new RendererLifetime(renderer, _p.Dispatcher.DispatchOnMainThread, CreateSoftware, reason =>
        {
            RendererFallbackReason = reason;
            ForceFrame = true;
            RequestFrame();
        }, (reason, error) =>
        {
            RendererFallbackReason = reason;
            LinuxPlatform.ReportException("renderer fallback; closing X11 window", error);
            Close();
        });
    }

    IRenderer CreateSoftware(string? reason) => new X11SoftwareRenderer(_p.Display, XWindow, _p.Screen, reason);

    internal sealed class RendererLifetime : IDisposable
    {
        Action? _unsubscribe;
        internal IRenderer? Current { get; private set; }

        internal RendererLifetime(IRenderer renderer, Action<Action> post, Func<string, IRenderer> createSoftware,
            Action<string> redraw, Action<string, Exception> fail)
        {
            Current = renderer;
            if (renderer is not IPresentGatedRenderer gated) return;
            int requested = 0;
            gated.FallbackRequested += DeferFallback;
            _unsubscribe = () => gated.FallbackRequested -= DeferFallback;

            void DeferFallback(string reason)
            {
                if (Interlocked.Exchange(ref requested, 1) != 0) return;
                post(() =>
                {
                    if (!ReferenceEquals(Current, renderer)) return;
                    try
                    {
                        Dispose();
                        Current = createSoftware(reason);
                    }
                    catch (Exception error)
                    {
                        fail(reason, error);
                        return;
                    }
                    redraw(reason);
                });
            }
        }

        public void Dispose()
        {
            var renderer = Current;
            Current = null;
            var unsubscribe = _unsubscribe;
            _unsubscribe = null;
            try { unsubscribe?.Invoke(); }
            finally { renderer?.Dispose(); }
        }
    }

    /// <summary>Short renderer name from <see cref="RendererInfo"/> ("wgpu", "software"), or "none" after Dispose.</summary>
    public string RendererName => _renderer?.Info.Renderer ?? "none";
    /// <summary>Backend, adapter and driver description of the active renderer (all "none"/empty after Dispose).</summary>
    public RendererInfo RendererInfo => _renderer?.Info ?? new RendererInfo("none", "None", "", "Unknown", false, "");
    /// <summary>Native surface handed to renderer factories: <see cref="SurfaceKind.XlibWindow"/> with the Display* and this window's XID.</summary>
    public PlatformSurface Surface => new(SurfaceKind.XlibWindow, _p.Display, XWindow);
    /// <summary>Glyph/image atlas of the active renderer; the core rasterizes sprites into it. Valid until Dispose.</summary>
    public IPlatformAtlas SpriteAtlas => _renderer!.Atlas;
    /// <summary>DX13 app surfaces: the active renderer when it implements <see cref="ISurfaceHost"/> (agent W's WgpuRenderer, which also
    /// offers INativeSurfaceHost); null on the <see cref="X11SoftwareRenderer"/> fallback and after Dispose, so core reports
    /// SurfaceStatus.Unsupported there. Same forwarding as WindowsWindow/MacWindow.</summary>
    public ISurfaceHost? SurfaceHost => _renderer as ISurfaceHost;

    /// <summary>Renders scene with the active renderer and flushes the X connection; records <see cref="LastDrawMs"/> and <see cref="DrawCount"/>.
    /// UI thread only; does nothing after Dispose.</summary>
    public void Draw(Scene scene)
    {
        if (_disposed || _renderer is null) return;
        var sw = Stopwatch.StartNew();
        _renderer.Draw(scene);
        X.XFlush(_p.Display);
        LastDrawMs = sw.Elapsed.TotalMilliseconds;
        if (DrawCount++ == 0) FirstDrawAt = DateTime.Now;
        _atspi?.AfterFrame(); // L2 (AT-SPI): caret/text/title events after each frame
    }

    // L2 (AT-SPI): accessibility bridge hook (Accessibility/AtspiWindow.cs). Core hands over the window's tree on the first frame.
    IPlatformAccessibility? _a11ySource;
    Accessibility.AtspiWindow? _atspi;
    IPlatformAccessibility? IPlatformWindow.Accessibility
    {
        get => _a11ySource;
        set
        {
            if (ReferenceEquals(value, _a11ySource)) return;
            _atspi?.Dispose(); _atspi = null;
            _a11ySource = value;
            if (value is not null && !_disposed)
                try { _atspi = _p.AttachAtspi(this, value); } catch (Exception e) { LinuxPlatform.ReportException("AT-SPI attach", e); }
        }
    }
    /// <summary>The window's AT-SPI2 adapter (null until core handed over the accessibility tree, and after Dispose).</summary>
    internal Accessibility.AtspiWindow? Atspi => _atspi;

    /// <summary>Local time when the first frame finished presenting (launch-to-first-frame measurements).</summary>
    public DateTime? FirstDrawAt { get; private set; }

    /// <summary>Frames presented so far.</summary>
    public long DrawCount { get; private set; }
    /// <summary>Wall-clock milliseconds the last <see cref="Draw"/> took (renderer draw + XFlush).</summary>
    public double LastDrawMs { get; private set; }
    /// <summary>Renderer readback of the last frame (what was rendered).</summary>
    public RgbaImage? CaptureFrame() => _renderer?.Capture();

    /// <summary>Reads the window's pixels back from the X server (XGetImage): what the server actually shows for this window,
    /// independent of the renderer. Works on our own Xvfb display; needs no permission.</summary>
    public RgbaImage? CaptureFromServer()
    {
        if (_disposed || !_mapped) return null;
        X.XSync(_p.Display, 0);
        nint img = X.XGetImage(_p.Display, XWindow, 0, 0, (uint)_devW, (uint)_devH, nuint.MaxValue, X.ZPixmap);
        if (img == 0) return null;
        try
        {
            byte* b = (byte*)img;
            int w = *(int*)(b + XOff.XImage_width), h = *(int*)(b + XOff.XImage_height), bpl = *(int*)(b + XOff.XImage_bytes_per_line);
            int bpp = *(int*)(b + XOff.XImage_bits_per_pixel);
            ulong rm = *(ulong*)(b + XOff.XImage_red_mask), bm = *(ulong*)(b + XOff.XImage_blue_mask);
            byte* data = *(byte**)(b + XOff.XImage_data);
            if (bpp != 32 || rm != 0xff0000 || bm != 0xff) throw new NotSupportedException($"XGetImage format bpp={bpp} red=0x{rm:x} blue=0x{bm:x} (expected 32-bit xRGB)");
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                uint* row = (uint*)(data + y * bpl);
                for (int x = 0; x < w; x++)
                {
                    uint v = row[x]; int i = (y * w + x) * 4;
                    px[i] = (byte)(v >> 16); px[i + 1] = (byte)(v >> 8); px[i + 2] = (byte)v; px[i + 3] = 255;
                }
            }
            return new RgbaImage(w, h, px);
        }
        finally { X.XDestroyImage(img); }
    }

    // ---- geometry / state ------------------------------------------------------------------------------------------------------
    /// <summary>Device pixels per logical pixel: the platform-wide <see cref="LinuxPlatform.ScaleFactor"/> (X11 has one scale per display connection).</summary>
    public float ScaleFactor => _p.ScaleFactor;
    /// <summary>Content size in device pixels, as last reported by the server (ConfigureNotify).</summary>
    public IntSize DevicePixelSize => new(_devW, _devH);
    readonly X11DropTarget _drop;
    bool _maximized, _minimized;
    /// <summary>Maximized according to the window manager's _NET_WM_STATE (always false without a window manager).</summary>
    public bool IsMaximized => _maximized;
    /// <summary>Iconified according to WM_STATE / _NET_WM_STATE_HIDDEN (always false without a window manager).</summary>
    public bool IsMinimized => _minimized;

    /// <summary>Content area in root-window coordinates (logical px), read from the server.</summary>
    public Bounds ScreenBounds
    {
        get
        {
            int x, y; nint child;
            X.XTranslateCoordinates(_p.Display, XWindow, _p.Root, 0, 0, &x, &y, &child);
            return new Bounds(new Point(x / ScaleFactor, y / ScaleFactor), ContentSize);
        }
    }

    /// <summary>Moves the window (XMoveWindow; without a window manager this takes effect directly).</summary>
    public void SetScreenPosition(Point origin)
    {
        X.XMoveWindow(_p.Display, XWindow, (int)MathF.Round(origin.X * ScaleFactor), (int)MathF.Round(origin.Y * ScaleFactor));
        X.XFlush(_p.Display);
    }

    /// <summary>Display (see LinuxPlatform.Displays) that contains the window's center; 0 if none.</summary>
    public uint DisplayId
    {
        get
        {
            var b = ScreenBounds;
            var c = new Point(b.Origin.X + b.Size.Width / 2, b.Origin.Y + b.Size.Height / 2);
            foreach (var d in _p.DisplayInfos)
                if (d.Screen == _p.Screen && c.X >= d.Display.Bounds.Origin.X && c.Y >= d.Display.Bounds.Origin.Y
                    && c.X < d.Display.Bounds.Origin.X + d.Display.Bounds.Size.Width && c.Y < d.Display.Bounds.Origin.Y + d.Display.Bounds.Size.Height)
                    return d.Display.Id;
            return 0;
        }
    }
    /// <summary>Content size in logical pixels (<see cref="DevicePixelSize"/> divided by <see cref="ScaleFactor"/>).</summary>
    public Size ContentSize => new(_devW / ScaleFactor, _devH / ScaleFactor);
    /// <summary>Last pointer position inside the window in logical pixels (top-left origin), from the most recent pointer event.</summary>
    public Point MousePosition => _mouse;
    /// <summary>Modifier keys as of the most recent key, pointer or modifier-change event.</summary>
    public Modifiers Modifiers => _mods;
    /// <summary>True while the window has X keyboard focus (FocusIn without a grab); changes raise <see cref="OnActiveStatusChange"/>.</summary>
    public bool IsActive => _active;
    /// <summary>The app-wide appearance (portal color-scheme; X11 has no per-window appearance).</summary>
    public WindowAppearance Appearance => _p.Appearance;
    /// <summary>Fullscreen according to the window manager's _NET_WM_STATE (always false without a window manager).</summary>
    public bool IsFullscreen => _fullscreen;

    /// <summary>Sets the title as WM_NAME and as UTF-8 _NET_WM_NAME (what window managers show).</summary>
    public void SetTitle(string title)
    {
        var z = new Utf8Z(title);
        fixed (byte* p = z.Bytes)
        {
            X.XStoreName(_p.Display, XWindow, p);
            X.XChangeProperty(_p.Display, XWindow, _p.Atoms.NET_WM_NAME, _p.Atoms.UTF8_STRING, 8, X.PropModeReplace, p, z.Bytes.Length - 1);
        }
        Title = title;
    }
    /// <summary>The title last set with <see cref="SetTitle"/>.</summary>
    public string Title { get; private set; } = "";

    /// <summary>Requests activation from the window manager and maps the window if iconified.</summary>
    public void Activate()
    {
        if (_closed) return;
        var request = X11Activation.Request(XWindow, _p.Atoms.NET_ACTIVE_WINDOW, _p.LastX11PressTime,
            _p.KeyboardFocusedWindow?.XWindow ?? 0);
        _wantFocus = false;
        if (_minimized) X.XMapWindow(_p.Display, XWindow);
        else if (!_mapped)
        {
            _activationOnMap = request;
            return;
        }
        _activationOnMap = null;
        SendRootMessage(request);
    }

    /// <summary>XIconifyWindow = ICCCM WM_CHANGE_STATE(IconicState) to the root (needs a window manager to have an effect; Xvfb has none).</summary>
    public void Minimize() { X.XIconifyWindow(_p.Display, XWindow, _p.Screen); X.XFlush(_p.Display); }
    /// <summary>EWMH _NET_WM_STATE maximize toggle request (add when not maximized, else remove). Honored only by a window manager;
    /// IsMaximized follows the WM's _NET_WM_STATE property, so without one it stays false.</summary>
    public void Zoom() => SendWmState(_maximized ? 0 : 1, _p.Atoms.NET_WM_STATE_MAXIMIZED_VERT, _p.Atoms.NET_WM_STATE_MAXIMIZED_HORZ);
    /// <summary>EWMH fullscreen toggle request. IsFullscreen follows the WM's _NET_WM_STATE property (agent L2: no longer flipped
    /// locally, so it does not claim a state no window manager applied).</summary>
    public void ToggleFullscreen() => SendWmState(_fullscreen ? 0 : 1, _p.Atoms.NET_WM_STATE_FULLSCREEN, 0);

    /// <summary>Re-reads _NET_WM_STATE and WM_STATE (written by a window manager) into IsFullscreen/IsMaximized/IsMinimized.</summary>
    void ReadWmState()
    {
        nint actual; int fmt; nuint n, after; byte* data = null;
        bool fs = false, mv = false, mh = false, hidden = false;
        if (X.XGetWindowProperty(_p.Display, XWindow, _p.Atoms.NET_WM_STATE, 0, 64, 0, X.XA_ATOM, &actual, &fmt, &n, &after, &data) == 0 && data != null)
            for (nuint i = 0; i < n; i++)
            {
                nint a = ((nint*)data)[i];
                if (a == _p.Atoms.NET_WM_STATE_FULLSCREEN) fs = true;
                else if (a == _p.Atoms.NET_WM_STATE_MAXIMIZED_VERT) mv = true;
                else if (a == _p.Atoms.NET_WM_STATE_MAXIMIZED_HORZ) mh = true;
                else if (a == _p.Atoms.NET_WM_STATE_HIDDEN) hidden = true;
            }
        if (data != null) { X.XFree(data); data = null; }
        bool iconic = false;
        if (X.XGetWindowProperty(_p.Display, XWindow, _p.Atoms.WM_STATE, 0, 2, 0, _p.Atoms.WM_STATE, &actual, &fmt, &n, &after, &data) == 0 && data != null && n > 0)
            iconic = *(nint*)data == 3; // IconicState
        if (data != null) X.XFree(data);
        _fullscreen = fs; _maximized = mv && mh; _minimized = iconic || hidden;
        Count("wm-state");
    }

    void SendWmState(int action, nint a1, nint a2) =>
        SendRootMessage(XEvent.ClientMessage(XWindow, _p.Atoms.NET_WM_STATE, action, a1, a2, 1));

    void SendRootMessage(XEvent ev)
    {
        X.XSendEvent(_p.Display, _p.Root, 0, (nint)(X.SubstructureRedirectMask | X.SubstructureNotifyMask), &ev);
        X.XFlush(_p.Display);
    }

    /// <summary>Requests a new content size in logical pixels (XResizeWindow, at least 1 device px). The new size takes effect when the
    /// server sends ConfigureNotify, which raises <see cref="OnResize"/>.</summary>
    public void Resize(Size contentSize)
    {
        int w = Math.Max(1, (int)MathF.Round(contentSize.Width * ScaleFactor)), h = Math.Max(1, (int)MathF.Round(contentSize.Height * ScaleFactor));
        X.XResizeWindow(_p.Display, XWindow, (uint)w, (uint)h);
        X.XFlush(_p.Display);
    }

    /// <summary>Closes the window: raises <see cref="OnClose"/> once, then disposes it (destroys the X window and the renderer).</summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        foreach (var child in _modalChildren.ToArray()) child.Close();
        try { OnClose?.Invoke(); } catch (Exception e) { LinuxPlatform.ReportException("OnClose", e); }
        Dispose();
    }

    // ---- frames ----------------------------------------------------------------------------------------------------------------
    internal bool FrameRequested { get; private set; }
    internal bool ForceFrame { get; private set; }
    /// <summary>Asks for one frame: the platform calls <see cref="OnRequestFrame"/> at its next frame tick (60 Hz by default, GPX_FRAME_HZ).
    /// Idle windows get no frames.</summary>
    public void RequestFrame() => FrameRequested = true;

    internal void DeliverFrame(bool force)
    {
        FrameRequested = false; ForceFrame = false;
        if (_disposed) return;
        try { OnRequestFrame?.Invoke(new RequestFrameOptions(false, force)); }
        catch (Exception e) { LinuxPlatform.ReportException("OnRequestFrame", e); }
    }

    /// <summary>Sets the text input handler of the focused editable element: the input method (GPX_LINUX_IME, lane L3) drives marked
    /// text and commits through it, and the text of an unhandled key press is inserted through it (ReplaceTextInRange).</summary>
    public void SetInputHandler(IPlatformInputHandler? handler) { _inputHandler = handler; _p.Ime?.InputHandlerChanged(this); /* lane L3 IME hook */ }
    /// <summary>The handler set with <see cref="SetInputHandler"/>, or null.</summary>
    public IPlatformInputHandler? InputHandler => _inputHandler;

    /// <summary>Called on the UI thread when a requested frame is due, and forced after map, expose and resize.</summary>
    public Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    /// <summary>Called on the UI thread with each translated input event (keys, pointer, scroll, file drops); positions in logical pixels.</summary>
    public Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
    /// <summary>Called with true/false when the window gains or loses keyboard focus (FocusIn/FocusOut, grabs ignored).</summary>
    public Action<bool>? OnActiveStatusChange { get; set; }
    /// <summary>Called with the new content size (logical px) and scale factor after the server resized the window.</summary>
    public Action<Size, float>? OnResize { get; set; }
    /// <summary>Asked when the window manager sends WM_DELETE_WINDOW (close button); return false to keep the window open. Null means close.</summary>
    public Func<bool>? OnShouldClose { get; set; }
    /// <summary>Called once when the window closes (<see cref="Close"/>, an accepted close request, or the server destroyed it).</summary>
    public Action? OnClose { get; set; }

    /// <summary>X events this window translated, by kind (tests assert the real X path delivered them).</summary>
    public Dictionary<string, int> EventCounts { get; } = new();
    void Count(string k) => EventCounts[k] = EventCounts.TryGetValue(k, out var n) ? n + 1 : 1;
    internal void CountEvent(string k) => Count(k);
    internal DispatchEventResult SendInput(PlatformInput e) => Send(e);

    // ---- XInput 2 (agent L2) ---------------------------------------------------------------------------------------------------
    /// <summary>Core-like state bits (modifiers + Button1..3Mask) from an XI2 modifier state and button mask.</summary>
    static uint XiState(byte* mods, byte* buttons)
    {
        uint st = (uint)*(int*)(mods + XOff.XIModifierState_effective);
        int len = *(int*)(buttons + XOff.XIButtonState_mask_len);
        byte* mask = *(byte**)(buttons + XOff.XIButtonState_mask);
        var span = mask == null ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(mask, len);
        if (Input.X11ScrollValuators.MaskBit(span, 1)) st |= X.Button1Mask;
        if (Input.X11ScrollValuators.MaskBit(span, 2)) st |= X.Button2Mask;
        if (Input.X11ScrollValuators.MaskBit(span, 3)) st |= X.Button3Mask;
        return st;
    }

    /// <summary>Translates an XI2 device/enter event (XIDeviceEvent / XIEnterEvent memory as Xlib delivers it).</summary>
    internal void HandleXI2(int evtype, byte* d)
    {
        if (IsBlocked) return;
        var xi = _p.XInput2;
        switch (evtype)
        {
            case XI.XI_ButtonPress:
            case XI.XI_ButtonRelease:
            {
                bool press = evtype == XI.XI_ButtonPress;
                if (press) MousePressed();
                uint btn = (uint)*(int*)(d + XOff.XIDev_detail);
                uint st = XiState(d + XOff.XIDev_mods, d + XOff.XIDev_buttons);
                var mods = X11InputMapping.ModifiersFromState(st);
                var p = new Point((float)(*(double*)(d + XOff.XIDev_event_x) / ScaleFactor), (float)(*(double*)(d + XOff.XIDev_event_y) / ScaleFactor));
                _mouse = p;
                if (X11InputMapping.WheelLines(btn) is { } lines)
                {
                    if (!press) break;
                    // A device with scroll valuators sends emulated wheel buttons next to its smooth XI_Motion events; the motion
                    // events carry the scroll, so the emulated presses are skipped (as upstream does).
                    if ((*(int*)(d + XOff.XIDev_flags) & XI.XIPointerEmulated) != 0) { Count("xi2-wheel-emulated-skipped"); break; }
                    _mods = mods;
                    Count("xi2-wheel");
                    Send(new ScrollWheelEvent(p, new ScrollDelta(lines, false), mods));
                    break;
                }
                if (X11InputMapping.Button(btn) is not { } b) break;
                if (press)
                {
                    Count("xi2-button-press");
                    _mods = mods;
                    int clicks = _clicks.Register(b, p, _clock.ElapsedMilliseconds);
                    Send(new MouseDownEvent(b, p, mods, clicks, FirstMouse: !_active));
                    LastClickCount = clicks;
                }
                else
                {
                    Count("xi2-button-release");
                    Send(new MouseUpEvent(b, p, mods, Math.Max(1, LastClickCount)));
                }
                break;
            }
            case XI.XI_Motion:
            {
                uint st = XiState(d + XOff.XIDev_mods, d + XOff.XIDev_buttons);
                var mods = X11InputMapping.ModifiersFromState(st);
                var p = new Point((float)(*(double*)(d + XOff.XIDev_event_x) / ScaleFactor), (float)(*(double*)(d + XOff.XIDev_event_y) / ScaleFactor));
                byte* vs = d + XOff.XIDev_valuators;
                int len = *(int*)(vs + XOff.XIValuatorState_mask_len);
                byte* maskp = *(byte**)(vs + XOff.XIValuatorState_mask);
                double* values = *(double**)(vs + XOff.XIValuatorState_values);
                var mask = maskp == null ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(maskp, len);
                int nvals = 0; for (int i = 0; i < len * 8; i++) if (Input.X11ScrollValuators.MaskBit(mask, i)) nvals++;
                var vals = values == null ? ReadOnlySpan<double>.Empty : new ReadOnlySpan<double>(values, nvals);
                _mouse = p; _mods = mods;
                // Pointer motion only when x/y valuators (0/1) changed: scroll-only motion events must not look like moves.
                if (Input.X11ScrollValuators.MaskBit(mask, 0) || Input.X11ScrollValuators.MaskBit(mask, 1))
                {
                    Count("xi2-motion");
                    Send(new MouseMoveEvent(p, X11InputMapping.PressedButton(st), mods));
                }
                if (xi?.Scroll.Delta(*(int*)(d + XOff.XIDev_sourceid), mask, vals) is { } delta)
                {
                    Count("xi2-smooth-scroll");
                    Send(new ScrollWheelEvent(p, new ScrollDelta(delta, false), mods));
                }
                break;
            }
            case XI.XI_Enter:
            case XI.XI_Leave:
            {
                // The valuators are global: forget the last values so re-entering does not produce a jump.
                xi?.Scroll.ResetAll();
                if (*(int*)(d + XOff.XIEnter_mode) is 1 or 2) break; // NotifyGrab / NotifyUngrab
                uint st = XiState(d + XOff.XIEnter_mods, d + XOff.XIEnter_buttons);
                var p = new Point((float)(*(double*)(d + XOff.XIEnter_event_x) / ScaleFactor), (float)(*(double*)(d + XOff.XIEnter_event_y) / ScaleFactor));
                _mouse = p;
                if (evtype == XI.XI_Enter) { Count("xi2-enter"); Send(new MouseMoveEvent(p, X11InputMapping.PressedButton(st), X11InputMapping.ModifiersFromState(st))); }
                else { Count("xi2-leave"); Count("leave"); Send(new MouseExitEvent(p, X11InputMapping.PressedButton(st), X11InputMapping.ModifiersFromState(st))); }
                break;
            }
        }
    }

    // ---- event translation -----------------------------------------------------------------------------------------------------
    DispatchEventResult Send(PlatformInput e)
    {
        if (IsBlocked) { Count("input-blocked"); return new DispatchEventResult(false, false); } // lane L6 (WC3): a Dialog blocks this window
        try { return OnInput?.Invoke(e) ?? DispatchEventResult.Unhandled; }
        catch (Exception ex) { LinuxPlatform.ReportException("OnInput " + e.GetType().Name, ex); return DispatchEventResult.Unhandled; }
    }

    void MousePressed()
    {
        _p.Ime?.MouseDown(this);
        if (_p.KeyboardFocusedWindow == this && _p.Keyboard.Compose.MouseDown(_inputHandler)) RequestFrame();
    }

    Point Pos(int x, int y) => new(x / ScaleFactor, y / ScaleFactor);

    internal void Handle(ref XEvent ev)
    {
        switch (ev.Type)
        {
            case X.KeyPress: case X.KeyRelease: HandleKey(ref ev, ev.Type == X.KeyPress); break;
            case X.ButtonPress:
            {
                if (IsBlocked) break;
                MousePressed();
                Count("button-press");
                uint btn = ev.U32(XOff.Button_button);
                var mods = X11InputMapping.ModifiersFromState(ev.U32(XOff.Button_state)); _mods = mods;
                var p = Pos(ev.I32(XOff.Button_x), ev.I32(XOff.Button_y)); _mouse = p;
                if (X11InputMapping.WheelLines(btn) is { } lines) { Count("wheel"); Send(new ScrollWheelEvent(p, new ScrollDelta(lines, false), mods)); break; }
                if (X11InputMapping.Button(btn) is { } b)
                {
                    int clicks = _clicks.Register(b, p, _clock.ElapsedMilliseconds);
                    Send(new MouseDownEvent(b, p, mods, clicks, FirstMouse: !_active));
                    LastClickCount = clicks;
                }
                break;
            }
            case X.ButtonRelease:
            {
                Count("button-release");
                uint btn = ev.U32(XOff.Button_button);
                if (X11InputMapping.Button(btn) is { } b)
                {
                    var p = Pos(ev.I32(XOff.Button_x), ev.I32(XOff.Button_y)); _mouse = p;
                    Send(new MouseUpEvent(b, p, X11InputMapping.ModifiersFromState(ev.U32(XOff.Button_state)), Math.Max(1, LastClickCount)));
                }
                break;
            }
            case X.MotionNotify:
            {
                Count("motion");
                uint st = ev.U32(XOff.Motion_state);
                _mouse = Pos(ev.I32(XOff.Motion_x), ev.I32(XOff.Motion_y));
                Send(new MouseMoveEvent(_mouse, X11InputMapping.PressedButton(st), X11InputMapping.ModifiersFromState(st)));
                break;
            }
            case X.EnterNotify:
            {
                uint st = ev.U32(XOff.Crossing_state);
                _mouse = Pos(ev.I32(XOff.Crossing_x), ev.I32(XOff.Crossing_y));
                Send(new MouseMoveEvent(_mouse, X11InputMapping.PressedButton(st), X11InputMapping.ModifiersFromState(st)));
                break;
            }
            case X.LeaveNotify:
            {
                Count("leave");
                uint st = ev.U32(XOff.Crossing_state);
                _mouse = Pos(ev.I32(XOff.Crossing_x), ev.I32(XOff.Crossing_y));
                Send(new MouseExitEvent(_mouse, X11InputMapping.PressedButton(st), X11InputMapping.ModifiersFromState(st)));
                break;
            }
            case X.FocusIn: case X.FocusOut:
            {
                int mode = ev.I32(XOff.Focus_mode);
                if (mode == 1 /*NotifyGrab*/ || mode == 2 /*NotifyUngrab*/) break;
                bool active = ev.Type == X.FocusIn;
                if (active == _active) break;
                _active = active;
                Count(active ? "focus-in" : "focus-out");
                if (!active) _downKeys.Clear();
                if (active) _p.KeyboardFocusedWindow = this;
                else if (_p.KeyboardFocusedWindow == this)
                {
                    _p.KeyboardFocusedWindow = null;
                    if (_p.Keyboard.Compose.FocusOut(_inputHandler)) RequestFrame();
                }
                _p.Ime?.FocusChanged(this, active); // lane L3 IME hook
                try { OnActiveStatusChange?.Invoke(active); } catch (Exception e) { LinuxPlatform.ReportException("OnActiveStatusChange", e); }
                _atspi?.OnActiveChanged(active); // L2 (AT-SPI): window Activate/Deactivate events
                break;
            }
            case X.Expose:
                Count("expose");
                if (ev.I32(XOff.Expose_count) == 0) { (_renderer as X11SoftwareRenderer)?.Present(); ForceFrame = true; }
                break;
            case X.MapNotify:
                _mapped = true; Count("map");
                if (_activationOnMap is {} activation)
                {
                    _activationOnMap = null;
                    SendRootMessage(activation);
                }
                else if (_wantFocus) { _wantFocus = false; X.XSetInputFocus(_p.Display, XWindow, 2, X.CurrentTime); }
                ForceFrame = true;
                break;
            case X.UnmapNotify: _mapped = false; break;
            case X.ConfigureNotify:
            {
                int w = ev.I32(XOff.Configure_width), h = ev.I32(XOff.Configure_height);
                if (w == _devW && h == _devH) break;
                Count("resize");
                _devW = Math.Max(1, w); _devH = Math.Max(1, h);
                _renderer?.Resize(new IntSize(_devW, _devH), ScaleFactor);
                try { OnResize?.Invoke(ContentSize, ScaleFactor); } catch (Exception e) { LinuxPlatform.ReportException("OnResize", e); }
                ForceFrame = true;
                break;
            }
            case X.ClientMessage when _p.Dnd.IsXdnd(ev.Ptr(XOff.Client_message_type)):
            {
                nint t = ev.Ptr(XOff.Client_message_type);
                if (t == _p.Dnd.XdndStatus || t == _p.Dnd.XdndFinished) { if (_p.DragSources.TryGetValue(XWindow, out var src)) src.HandleClientMessage(ref ev, t); }
                else _drop.HandleClientMessage(ref ev, t);
                break;
            }
            case X.SelectionRequest:
                if (ev.Ptr(XOff.SelReq_selection) == _p.Dnd.XdndSelection && _p.DragSources.TryGetValue(XWindow, out var source)) source.HandleSelectionRequest(ref ev);
                break;
            case X.SelectionNotify:
                if (ev.Ptr(XOff.Sel_selection) == _p.Dnd.XdndSelection) _drop.HandleSelectionNotify(ref ev);
                break;
            case X.PropertyNotify:
            {
                nint atom = ev.Ptr(XOff.Property_atom);
                if (atom == _p.Atoms.NET_WM_STATE || atom == _p.Atoms.WM_STATE) ReadWmState();
                break;
            }
            case X.ClientMessage:
                if (ev.Ptr(XOff.Client_message_type) == _p.Atoms.WM_PROTOCOLS && ev.Ptr(XOff.Client_data) == _p.Atoms.WM_DELETE_WINDOW)
                {
                    Count("delete-request");
                    bool close = true;
                    try { close = OnShouldClose?.Invoke() ?? true; } catch (Exception e) { LinuxPlatform.ReportException("OnShouldClose", e); }
                    if (close) Close();
                }
                break;
            case X.DestroyNotify:
                if (!_closed && ev.Ptr(XOff.Configure_window) == XWindow) { _destroyedByServer = true; Close(); }
                break;
        }
    }

    bool _destroyedByServer;
    internal int LastClickCount { get; private set; }

    void HandleKey(ref XEvent ev, bool press)
    {
        if (IsBlocked) { Count("input-blocked"); return; } // lane L6 (WC3): keys to a window a Dialog blocks are dropped
        if (_p.Ime is { } ime && ime.OfferKey(this, ref ev, press)) return; // lane L3 IME hook: the input method sees every key first
        HandleKeyCore(ref ev, press);
    }

    /// <summary>Key handling without an input method (also the path for keys the IM did not consume; lane L3).</summary>
    internal void HandleKeyCore(ref XEvent ev, bool press)
    {
        if (IsBlocked) { Count("input-blocked"); return; } // lane L6 (WC3)
        uint keycode = ev.U32(XOff.Key_keycode);
        var before = X11InputMapping.ModifiersFromState(ev.U32(XOff.Key_state));
        var (sym, key, typed) = _p.Keyboard.Translate(ref ev);
        if (X11InputMapping.ModifierOf(sym) is not null)
        {
            var after = X11InputMapping.Apply(before, sym, press);
            Count("modifiers");
            if (after != _mods) { _mods = after; Send(new ModifiersChangedEvent(after)); }
            return;
        }
        _mods = before;
        // Lane L6 (IME5): dead keys and compose sequences without an input method; every non-modifier press feeds the compose state
        // (Input/X11Compose.cs, as upstream's X11 KeyPress handler).
        ComposeOutcome composed = default;
        if (press)
        {
            composed = _p.Keyboard.Compose.Press(sym, _inputHandler);
            if (composed.Status != ComposeStatus.Nothing) Count("compose-" + composed.Status.ToString().ToLowerInvariant());
            if (composed.TextChanged) RequestFrame();
            if (composed.Status == ComposeStatus.Composed && composed.KeyName is { } composedName) key = composedName;
        }
        key ??= _p.Keyboard.Compose.KeysymName(sym);
        if (key is null) { Count("key-unnamed"); return; }
        if (!press)
        {
            _downKeys.Remove(keycode);
            Count("key-up");
            Send(new KeyUpEvent(new Keystroke(before, key)));
            return;
        }
        bool held = !_downKeys.Add(keycode);
        string? keyChar = X11InputMapping.KeyChar(composed.ReplacesKeyChar ? composed.KeyChar : typed, before);
        // Shift is part of the keystroke only where it changes meaning, as upstream does for named keys; the key name stays unshifted.
        var ks = new Keystroke(before, key, keyChar);
        Count("key-down");
        var r = Send(new KeyDownEvent(ks, held));
        // Text of an unhandled key press goes straight to the focused input handler (GPUI's Linux clients do the same when no
        // input method is active, and for keys the input method passed through; lane L3).
        if (r.Propagate && keyChar is not null && _inputHandler is { AcceptsTextInput: true } h)
        {
            try { h.ReplaceTextInRange(null, keyChar); Count("text-inserted"); }
            catch (Exception e) { LinuxPlatform.ReportException("input handler", e); }
        }
    }

    /// <summary>Disposes the renderer and any active drag source and destroys the X window (unless the server already did). Does not raise
    /// <see cref="OnClose"/>; use <see cref="Close"/> for that. Idempotent.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _atspi?.Dispose(); } catch (Exception e) { LinuxPlatform.ReportException("AT-SPI detach", e); } // L2 (AT-SPI)
        _atspi = null;
        try { _rendering?.Dispose(); } catch (Exception e) { LinuxPlatform.ReportException("renderer dispose", e); }
        if (_p.DragSources.TryGetValue(XWindow, out var src)) src.Dispose();
        foreach (var child in _modalChildren.ToArray()) child.Dispose();
        _modalParent?.RemoveModalChild(this);
        _modalParent = null;
        if (_p.KeyboardFocusedWindow == this)
        {
            _p.KeyboardFocusedWindow = null;
            _p.Keyboard.Compose.FocusOut(_inputHandler);
        }
        _p.Ime?.WindowClosed(this); // lane L3 IME hook
        _p.Windows.Remove(XWindow);
        if (!_destroyedByServer && XWindow != 0) { X.XDestroyWindow(_p.Display, XWindow); X.XFlush(_p.Display); }
        _closed = true;
    }
}
