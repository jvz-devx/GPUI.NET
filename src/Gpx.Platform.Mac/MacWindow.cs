using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// NSWindow + CAMetalLayer-backed NSView (agent A). Frames are requested through a display link that only runs while a
/// frame is pending (idle window: zero frames). Live resize and backing-scale changes call OnResize then redraw
/// synchronously. Keys go to OnInput first; only unhandled keys reach the input method (NSTextInputClient) when the
/// focused element accepts text — the order gpui_macos/src/window.rs uses.
/// </summary>
public sealed unsafe partial class MacWindow : IPlatformWindow
{
    readonly MacPlatform _platform;
    readonly WindowOptions _options;
    readonly SceneSubmit _submit = new();
    readonly ExternalRendererLifetime _externalRenderer = new();
    readonly MetalContext? _metal;
    MetalSurfaceHost? _surfaces;
    GCHandle _self;
    nint _native;
    bool _closed, _switchingRenderer, _forceRendererFrame;
    Size _size;
    float _scale = 1;
    Modifiers _mods;
    bool _active;

    internal IPlatformInputHandler? InputHandler { get; private set; }

    internal MacWindow(MacPlatform platform, WindowOptions o)
    {
        _platform = platform;
        _stateOps = platform.WindowStateOps;
        _options = o;
        _metal = platform.BuiltInMetal;
        var request = MacPlatform.RendererRequest(Renderers.EnvironmentOverride, o.Renderer, platform.Options.Renderer);
        var lane = SelectWindowRenderer(_metal is not null, request, Renderers.Find, out var factory, out var reason);
        Lane? fallback = lane != Lane.External ? lane : _metal is not null ? Lane.Metal : null;
        var opts = new GpxWindowOptions
        {
            HasBounds = o.Bounds is null ? 0 : 1,
            X = o.Bounds?.Left ?? 0, Y = o.Bounds?.Top ?? 0, W = o.Bounds?.Width ?? 0, H = o.Bounds?.Height ?? 0,
            MinW = o.MinSize?.Width ?? 0, MinH = o.MinSize?.Height ?? 0,
            Focus = o.Focus ? 1 : 0, Show = o.Show ? 1 : 0, Resizable = o.Resizable ? 1 : 0, Movable = o.Movable ? 1 : 0,
            Kind = o.Kind switch { WindowKind.PopUp => 1, WindowKind.Floating => 2, WindowKind.Dialog => 3, _ => 0 },
            UseP3 = o.UseDisplayP3 ? 1 : 0,
            Appearance = (int)o.WindowBackground,
            TitlebarTransparent = o.Titlebar?.AppearsTransparent == true ? 1 : 0,
            HasTraffic = o.Titlebar?.TrafficLightPosition is null ? 0 : 1,
            TrafficX = o.Titlebar?.TrafficLightPosition?.X ?? 0, TrafficY = o.Titlebar?.TrafficLightPosition?.Y ?? 0,
            BgR = o.BackgroundColor.R, BgG = o.BackgroundColor.G, BgB = o.BackgroundColor.B, BgA = o.BackgroundColor.A,
            Renderer = lane switch { Lane.External => 2, Lane.Metal => 0, _ => 1 },
            Background = platform.Background ? 1 : 0,
            AppOwnsTitlebarDrag = o.AppOwnsTitlebarDrag ? 1 : 0,
            SheetParent = o.Kind == WindowKind.Dialog && platform.MainWindowForSheets is { _closed: false, _native: not 0 } main ? main._native : 0,
        };
        _rendererName = fallback is { } builtIn ? BuiltInRendererName(builtIn) : "none";
        _self = GCHandle.Alloc(this);
        Interlocked.Increment(ref MacDiagnostics.s_windowHandles);
        try { CreateWindow(o, opts, request, factory, fallback, reason); }
        catch
        {
            try { ReleaseWindowResources(); }
            catch (Exception cleanup) { MacDiagnostics.ReportException(cleanup); }
            throw;
        }
    }

    void CreateWindow(WindowOptions o, GpxWindowOptions opts, DesktopRendererRequest request,
        IRendererFactory? factory, Lane? fallback, string? selectionReason)
    {
        fixed (char* t = o.Title)
            _native = N.gpx_window_create(_metal?.Handle ?? 0, GCHandle.ToIntPtr(_self), &opts, t, o.Title.Length);
        if (_native == 0) throw new InvalidOperationException("NSWindow creation failed");
        RefreshInfo();
        ApplyStartOptions(_platform, o);
        var external = StartRenderer(request, factory, fallback, selectionReason, StartExternal, RestoreBuiltInMetal, out var reason);
        if (external is null)
        {
            _surfaces ??= new MetalSurfaceHost(fallback == Lane.Metal ? _metal : null);
            MacDiagnostics.EmitDiagOnce(RendererInfo, reason);
        }
        else
        {
            _externalRenderer.Watch(action => _platform.Dispatcher.DispatchOnMainThread(() =>
            {
                if (!_closed && _native != 0) action();
            }), InstallBuiltInMetal, () =>
            {
                _forceRendererFrame = true;
                RequestFrame();
            }, error =>
            {
                _rendererName = "none";
                MacDiagnostics.ReportException(error);
                Close();
            });
        }
    }

    IRenderer StartExternal(IRendererFactory selected)
    {
        var renderer = selected.CreateForSurface(Surface, DevicePixels, _scale);
        _externalRenderer.Set(renderer);
        _rendererName = renderer.Info.Renderer;
        return renderer;
    }

    bool RestoreBuiltInMetal()
    {
        _externalRenderer.Dispose();
        return InstallBuiltInMetal();
    }

    bool InstallBuiltInMetal()
    {
        if (_metal is null) return false;
        _switchingRenderer = true;
        try
        {
            if (N.gpx_window_use_builtin_metal(_native) == 0) return false;
            _surfaces = new MetalSurfaceHost(_metal);
            _rendererName = BuiltInRendererName(Lane.Metal);
            return true;
        }
        finally { _switchingRenderer = false; }
    }

    internal static IRenderer? StartRenderer(DesktopRendererRequest request, IRendererFactory? factory, Lane? fallback,
        string? selectionReason, Func<IRendererFactory, IRenderer> create, Func<bool> switchToMetal, out string? reason)
    {
        reason = selectionReason;
        if (factory is not null)
        {
            var renderer = request.TryCreate(factory, create, out reason, out var failure);
            if (renderer is not null) return renderer;
            bool switched;
            try { switched = fallback == Lane.Metal && switchToMetal(); }
            catch { switched = false; }
            if (!switched) ExceptionDispatchInfo.Capture(failure!).Throw();
        }
        if (fallback is { } builtIn) request.ReportFallback(reason, BuiltInRendererName(builtIn));
        return null;
    }

    // PARITY 2.1.6 (A2; B's WindowOptions fields, coord/issues/B-window-options-2-1-6.md). Behavior mirrors gpui_macos window.rs
    // (is_minimizable → style mask, tabbing_identifier → NSWindow tabbing, display_id → centered on that screen, WindowBounds::Maximized /
    // Fullscreen → zoom / toggleFullScreen: after opening with Bounds as the restore frame). AppId and Decorations are Linux hints: ignored here.
    void ApplyStartOptions(MacPlatform platform, WindowOptions o)
    {
        if (!o.Minimizable) N.gpx_window_set_minimizable(_native, 0);
        if (o.TabbingIdentifier is { Length: > 0 } tab) fixed (char* t = tab) N.gpx_window_set_tabbing_identifier(_native, t, tab.Length);
        if (o.Bounds is null && o.DisplayId is { } did)
        {
            foreach (var d in platform.Displays)
            {
                if (d.Id != did) continue;
                var cb = ScreenBounds; var vb = d.VisibleBounds;
                SetScreenPosition(new Point(MathF.Round(vb.Left + (vb.Width - cb.Width) / 2), MathF.Round(vb.Top + (vb.Height - cb.Height) / 2)));
                break;
            }
        }
        if (o.StartState == WindowStartState.Maximized && !IsMaximized) Zoom();
    }

    internal enum Lane { Metal, CoreGraphics, External }

    internal static Lane BuiltInLane(bool useCoreGraphics, bool metalAvailable) =>
        useCoreGraphics || !metalAvailable ? Lane.CoreGraphics : Lane.Metal;

    static string BuiltInRendererName(Lane lane) => lane == Lane.Metal ? "metal" : "coregraphics";

    internal static Lane SelectWindowRenderer(bool metalAvailable, DesktopRendererRequest request,
        Func<string, IRendererFactory?> find, out IRendererFactory? factory, out string? reason)
    {
        var lane = ChooseLane(false, metalAvailable, request, find, out factory, out reason);
        if (lane != Lane.External && !metalAvailable)
            throw new PlatformNotSupportedException("Built-in macOS rendering requires Metal, including CoreGraphics sprite rendering. "
                + "No built-in Metal context is available. Register and select an external renderer that supplies its own atlas and presentation."
                + (reason is null ? "" : " " + reason));
        return lane;
    }

    internal static Lane ChooseLane(bool useCoreGraphics, bool metalAvailable, DesktopRendererRequest request,
        Func<string, IRendererFactory?> find, out IRendererFactory? factory, out string? reason)
    {
        factory = null;
        reason = null;
        var builtIn = BuiltInLane(useCoreGraphics, metalAvailable);
        if (request.UsesCpu) return Lane.CoreGraphics;
        if (request.Choice == "metal")
        {
            if (builtIn == Lane.CoreGraphics)
                reason = metalAvailable ? "CoreGraphics is configured for this platform" : "Metal device unavailable";
            return builtIn;
        }
        if (request.Choice == "d3d11")
            throw new PlatformNotSupportedException("Direct3D11 is not implemented. On macOS use Auto, Wgpu, Metal or CoreGraphics.");
        if (request.IsAutomatic && useCoreGraphics) return builtIn;
        factory = request.ResolveFactory(find(request.FactoryName), SurfaceKind.MetalLayer, out reason);
        return factory is null ? builtIn : Lane.External;
    }

    IRenderer? _external => _externalRenderer.Current;
    string _rendererName;
    IntSize DevicePixels => new((int)MathF.Round(_size.Width * _scale), (int)MathF.Round(_size.Height * _scale));

    /// <summary>The external renderer (e.g. wgpu) drawing this window, or null for the built-in Metal/CoreGraphics lanes.</summary>
    public IRenderer? ExternalRenderer => _external;

    /// <summary>MetalLayer surface (CAMetalLayer*) for external renderers; None for the CoreGraphics lane.</summary>
    public PlatformSurface Surface
    {
        get
        {
            if (_native == 0) return PlatformSurface.None;
            var layer = N.gpx_window_metal_layer(_native);
            return layer == 0 ? PlatformSurface.None : new PlatformSurface(SurfaceKind.MetalLayer, layer, 0);
        }
    }

    /// <summary>What renders this window.</summary>
    public RendererInfo RendererInfo => _external?.Info ?? (_rendererName switch
    {
        "metal" => _metal!.Info,
        "coregraphics" => CoreGraphicsInfo,
        _ => new RendererInfo("none", "None", "", "Unknown", false, ""),
    });

    internal static readonly RendererInfo CoreGraphicsInfo =
        new("coregraphics", "None", "CoreGraphics", "Cpu", true, "Gpx CoreGraphics drawing with a Metal sprite atlas (libgpx_native ABI " + N.AbiVersion + "; surfaces: ISurfaceHost, CPU upload drawn as CGImage)");

    nint H => _native != 0 ? _native : throw new ObjectDisposedException(nameof(MacWindow));

    void RefreshInfo()
    {
        if (_native == 0) return;
        GpxWindowInfo info;
        N.gpx_window_info(_native, &info);
        if (info.Width > 0) { _size = new Size(info.Width, info.Height); _scale = info.Scale > 0 ? info.Scale : 1; }
        _active = info.Active != 0;
    }

    /// <inheritdoc/>
    public Size ContentSize { get { RefreshInfo(); return _size; } }
    /// <inheritdoc/>
    public float ScaleFactor { get { RefreshInfo(); return _scale; } }
    /// <inheritdoc/>
    public Point MousePosition
    {
        get
        {
            if (_native == 0) return Point.Zero;
            GpxWindowInfo info; N.gpx_window_info(_native, &info);
            return new Point(info.MouseX, info.MouseY);
        }
    }
    /// <inheritdoc/>
    public Modifiers Modifiers => _mods;
    /// <inheritdoc/>
    public bool IsActive { get { RefreshInfo(); return _active; } }
    /// <inheritdoc/>
    public string RendererName => _rendererName;
    /// <summary>True once the native window closed (OnClose has fired).</summary>
    public bool IsClosed => _closed;

    /// <inheritdoc/>
    public void SetTitle(string title) { fixed (char* t = title) N.gpx_window_set_title(H, t, title.Length); }
    /// <inheritdoc/>
    public void Activate() => N.gpx_window_activate(H);
    /// <inheritdoc/>
    public void Minimize() => N.gpx_window_minimize(H);
    /// <inheritdoc/>
    public void Zoom() => N.gpx_window_zoom(H);
    /// <inheritdoc/>
    public void Resize(Size contentSize) => N.gpx_window_resize(H, contentSize.Width, contentSize.Height);

    GpxWindowState State() { GpxWindowState s = default; if (_native != 0) N.gpx_window_state(_native, &s); return s; }
    static Bounds B(GpxRect r) => new(r.X, r.Y, r.W, r.H);
    /// <summary>Content area in screen coordinates (logical px, top-left of the primary display, y down).</summary>
    public Bounds ScreenBounds => B(State().Content);
    /// <summary>Whole window frame (titlebar included) in screen coordinates.</summary>
    public Bounds FrameBounds => B(State().Frame);
    /// <summary>The content bounds the window returns to from zoom (maximized) or fullscreen, in ScreenBounds coordinates; the current
    /// ScreenBounds otherwise (GPUI window_bounds restore size). Recorded when AppKit zooms (windowShouldZoom:toFrame:) or enters
    /// fullscreen.</summary>
    public Bounds RestoreBounds
    {
        get
        {
            if (_closed || _native == 0) return ScreenBounds;
            if (_simpleFullscreen is { } simple) return simple.Bounds;   // M5: upstream window_bounds → the bounds before simple fullscreen
            GpxRect r;
            return N.gpx_window_restore_content(_native, &r) != 0 ? B(r) : ScreenBounds;
        }
    }
    /// <summary>Plays the system alert sound (NSBeep; GPUI play_system_bell). Never called by the tests (it would be audible).</summary>
    public void PlaySystemBell() => N.gpx_system_bell();
    /// <inheritdoc/>
    public void SetScreenPosition(Point origin) { if (!_closed && _native != 0) N.gpx_window_set_content_origin(_native, origin.X, origin.Y); }
    /// <inheritdoc/>
    public bool IsFullscreen => State().Fullscreen != 0;
    /// <summary>The window can enter native fullscreen (normal, resizable windows).</summary>
    public bool CanFullscreen => State().CanFullscreen != 0;
    /// <summary>Native macOS fullscreen (own Space, animated). Asynchronous: IsFullscreen flips when the transition ends.</summary>
    public void ToggleFullscreen()
    {
        if (_closed || _native == 0) return;
        _platform.Dispatcher.DispatchOnMainThread(() =>
        {
            if (!_closed && _native != 0) _stateOps.ToggleFullscreen(this);
        });
    }
    /// <inheritdoc/>
    public bool IsMinimized => State().Minimized != 0;
    /// <inheritdoc/>
    public bool IsMaximized => !IsSimpleFullscreen && State().Zoomed != 0;
    /// <inheritdoc/>
    public bool IsVisible => State().Visible != 0;
    /// <inheritdoc/>
    public uint DisplayId => State().DisplayId;
    /// <summary>DX13 surfaces: the built-in Metal and CoreGraphics lanes implement ISurfaceHost; an external renderer (wgpu) is
    /// forwarded when it implements it, else null (core then reports SurfaceStatus.Unsupported).</summary>
    public ISurfaceHost? SurfaceHost => _external is not null ? _external as ISurfaceHost : _surfaces;
    /// <inheritdoc/>
    public WindowAppearance Appearance => _native == 0 ? WindowAppearance.Light : (WindowAppearance)N.gpx_window_appearance(_native);
    /// <inheritdoc/>
    public void Close() { if (!_closed && _native != 0) N.gpx_window_close(_native); }
    /// <inheritdoc/>
    public void RequestFrame() { if (!_closed && _native != 0) N.gpx_window_request_frame(_native); }

    /// <inheritdoc/>
    public void Draw(Scene scene)
    {
        if (_closed || _native == 0) return;
        var vp = scene.ViewportSize;
        if (vp.Width <= 0 || vp.Height <= 0) vp = DevicePixels;
        if (_external is not null) { _external.Draw(scene); return; }
        _submit.Submit(scene, SceneSubmit.Target.Window, _native, vp, null, null, _surfaces);
    }

    /// <inheritdoc/>
    public IPlatformAtlas SpriteAtlas => _external?.Atlas ?? _metal?.Atlas ?? throw new InvalidOperationException("No active macOS renderer atlas.");

    /// <inheritdoc/>
    public void SetInputHandler(IPlatformInputHandler? handler)
    {
        InputHandler = handler;
        if (_native != 0) N.gpx_window_set_ime_enabled(_native, handler is not null ? 1 : 0);
        SetSecureTextFocus(handler?.IsSecure == true);   // core signal (lane C3): secure event input while a password field has focus
    }

    /// <inheritdoc/>
    public RgbaImage? CaptureFrame()
    {
        if (_closed || _native == 0) return null;
        if (_external is not null) return _external.Capture();
        int w, h;
        if (N.gpx_window_capture(_native, null, 0, &w, &h) == 0 || w <= 0 || h <= 0) return null;
        var pixels = new byte[w * h * 4];
        fixed (byte* p = pixels)
            if (N.gpx_window_capture(_native, p, pixels.Length, &w, &h) == 0) return null;
        return pixels.Length == w * h * 4 ? new RgbaImage(w, h, pixels) : null;
    }

    /// <summary>GPU/CPU timing of the last frame and frame counters (benchmarks).</summary>
    public FrameStats FrameStats
    {
        get { FrameStats s = default; if (_native != 0) N.gpx_window_frame_stats(_native, &s); return s; }
    }

    /// <summary>Appends per-frame timings completed since the last call (ring of 256 per window; older entries are dropped).</summary>
    public int DrainFrameTimings(List<FrameTiming> into)
    {
        if (_native == 0) return 0;
        GpxFrameTiming* buf = stackalloc GpxFrameTiming[64];
        int total = 0, n;
        while ((n = N.gpx_window_drain_timings(_native, buf, 64)) > 0)
        {
            for (int i = 0; i < n; i++)
            {
                var t = buf[i];
                into.Add(new FrameTiming((long)t.N, t.CpuMs, RendererName == "metal" ? t.GpuMs : null, t.CommitNs,
                    t.PresentedNs == 0 ? null : t.PresentedNs, t.Capture != 0));
            }
            total += n;
        }
        return total;
    }

    /// <inheritdoc/>
    public Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    /// <inheritdoc/>
    public Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
    /// <inheritdoc/>
    public Action<bool>? OnActiveStatusChange { get; set; }
    /// <summary>The window moved on screen without a size change (windowDidMove:; GPUI on_moved).</summary>
    public Action? OnMoved { get; set; }
    internal void HandleMoved() { if (!_closed) OnMoved?.Invoke(); }
    /// <inheritdoc/>
    public Action<Size, float>? OnResize { get; set; }
    /// <inheritdoc/>
    public Func<bool>? OnShouldClose { get; set; }
    /// <inheritdoc/>
    public Action? OnClose { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        ReleaseWindowResources();
        _platform.WindowGone(this);
        InputHandler = null;
    }

    void ReleaseWindowResources()
    {
        try
        {
            _externalRenderer.Dispose();   // before the layer goes away
            _surfaces?.Dispose(); _surfaces = null;
            LeaveSimpleFullscreenOnClose();
            CancelPrompt();   // before the window (the sheet's parent) goes
        }
        finally
        {
            if (_native != 0)
            {
                var native = _native;
                _native = 0;
                N.gpx_window_destroy(native);
            }
            _submit.Clear();
            if (_self.IsAllocated) { _self.Free(); Interlocked.Decrement(ref MacDiagnostics.s_windowHandles); }
        }
    }

    // ------------------------------------------------------------------ native → managed
    internal void HandleFrame(bool force)
    {
        if (_closed || _switchingRenderer) return;
        force |= _forceRendererFrame;
        _forceRendererFrame = false;
        OnRequestFrame?.Invoke(new RequestFrameOptions(false, force));
    }

    internal void HandleResize(float w, float h, float scale)
    {
        _size = new Size(w, h);
        _scale = scale;
        _external?.Resize(DevicePixels, scale);
        OnResize?.Invoke(_size, scale);
    }

    internal void HandleActive(bool active) { _active = active; _platform.UpdateSecureEventInput(); OnActiveStatusChange?.Invoke(active); }
    internal bool HandleShouldClose() => OnShouldClose?.Invoke() ?? true;

    internal void HandleClosed()
    {
        if (_closed) return;
        _closed = true;
        _platform.UpdateSecureEventInput();   // M3: a closed window gives up secure event input
        CancelPrompt();
        LeaveSimpleFullscreenOnClose();       // M5: upstream close_window gives back the presentation options
        OnClose?.Invoke();
    }

    internal sealed class ExternalRendererLifetime : IDisposable
    {
        Action? _unsubscribe;
        internal IRenderer? Current { get; private set; }
        internal void Set(IRenderer renderer) => Current = renderer;

        internal void Watch(Action<Action> post, Func<bool> installBuiltIn, Action redraw, Action<Exception> fail)
        {
            if (Current is not IPresentGatedRenderer gated) return;
            var source = Current;
            int requested = 0;
            gated.FallbackRequested += DeferFallback;
            _unsubscribe = () => gated.FallbackRequested -= DeferFallback;

            void DeferFallback(string reason)
            {
                if (Interlocked.Exchange(ref requested, 1) != 0) return;
                post(() =>
                {
                    if (!ReferenceEquals(Current, source)) return;
                    try
                    {
                        Dispose();
                        if (!installBuiltIn()) throw new InvalidOperationException("Built-in Metal renderer is unavailable.");
                    }
                    catch (Exception error)
                    {
                        fail(new InvalidOperationException($"macOS renderer stopped presenting ({reason}); closing the window.", error));
                        return;
                    }
                    redraw();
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

    /// <summary>IME edits change the document; ask for a frame so the element repaints.</summary>
    internal void AfterImeEdit() => RequestFrame();

    static Modifiers Mods(uint m, bool dropFunction = false) => new(
        Control: (m & Ev.Ctrl) != 0, Alt: (m & Ev.Alt) != 0, Shift: (m & Ev.Shift) != 0, Platform: (m & Ev.Cmd) != 0,
        Function: !dropFunction && (m & Ev.Fn) != 0);

    static MouseButton Button(int b) => b switch { 0 => MouseButton.Left, 1 => MouseButton.Right, 2 => MouseButton.Middle, _ => MouseButton.Navigate };

    /// <summary>Converts a native event into a PlatformInput (null when not representable).</summary>
    internal static PlatformInput? Convert(GpxEvent* e)
    {
        var pos = new Point(e->X, e->Y);
        switch (e->Type)
        {
            case Ev.KeyDown:
            case Ev.KeyUp:
            {
                var unmod = new ReadOnlySpan<char>(e->CharsUnmod, e->CharsUnmodLen);
                var chars = new ReadOnlySpan<char>(e->Chars, e->CharsLen);
                var mods = Mods(e->Modifiers, KeyMap.IsFunctionKey(e->KeyCode));
                var key = KeyMap.KeyName(e->KeyCode, unmod);
                string? keyChar = null;
                if (!mods.Control && !mods.Platform)
                {
                    if (key == "space") keyChar = " ";
                    else if (key.Length > 0 && !KeyMap.IsFunctionKey(e->KeyCode) && key is not ("enter" or "tab" or "escape" or "backspace")
                             && KeyMap.IsPrintable(chars)) keyChar = chars.ToString();
                }
                var ks = new Keystroke(mods, key, keyChar);
                return e->Type == Ev.KeyDown ? new KeyDownEvent(ks, e->IsRepeat != 0) : new KeyUpEvent(ks);
            }
            case Ev.FlagsChanged: return new ModifiersChangedEvent(Mods(e->Modifiers));
            case Ev.MouseDown: return new MouseDownEvent(Button(e->Button), pos, Mods(e->Modifiers), Math.Max(1, e->ClickCount), e->FirstMouse != 0);
            case Ev.MouseUp: return new MouseUpEvent(Button(e->Button), pos, Mods(e->Modifiers), Math.Max(1, e->ClickCount));
            case Ev.MouseMove: return new MouseMoveEvent(pos, e->Button >= 0 ? Button(e->Button) : null, Mods(e->Modifiers));
            case Ev.MouseExit: return new MouseExitEvent(pos, e->Button >= 0 ? Button(e->Button) : null, Mods(e->Modifiers));
            case Ev.Scroll:
                return new ScrollWheelEvent(pos, new ScrollDelta(new Point(e->Dx, e->Dy), e->Precise != 0), Mods(e->Modifiers),
                    e->Phase == 0 ? TouchPhase.Started : e->Phase == 2 ? TouchPhase.Ended : TouchPhase.Moved);
            case Ev.Pressure:
                return new MousePressureEvent(pos, e->Dx, e->Button switch { 2 => PressureStage.Force, 1 => PressureStage.Normal, _ => PressureStage.Zero }, Mods(e->Modifiers));
            case Ev.Magnify:
                return new PinchEvent(pos, e->Dx, Mods(e->Modifiers), e->Phase == 0 ? TouchPhase.Started : e->Phase == 2 ? TouchPhase.Ended : TouchPhase.Moved);
            default: return null;
        }
    }

    /// <summary>Paths of the OS file drag currently over this window (set on Entered, cleared after Submit/Exited).</summary>
    internal string[] NativeDragPaths()
    {
        int n = N.gpx_window_drag_paths(_native, null, 0);
        if (n <= 0) return [];
        var buf = new char[n];
        fixed (char* b = buf) N.gpx_window_drag_paths(_native, b, n);
        return new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    internal bool HandleNativeEvent(GpxEvent* e)
    {
        if (e->Type != Ev.Scroll && e->Type != Ev.MouseExit && e->Type != Ev.FileDrop) _mods = Mods(e->Modifiers);
        var input = e->Type == Ev.FileDrop
            ? new FileDropEvent((FileDropPhase)Math.Clamp(e->Button, 0, 3), new Point(e->X, e->Y),
                e->Button == 0 ? new ExternalPaths(NativeDragPaths()) : null)
            : Convert(e);
        if (input is null) return false;
        if (input is ModifiersChangedEvent mc) _mods = mc.Modifiers;
        LastInput = input;
        var r = OnInput?.Invoke(input) ?? DispatchEventResult.Unhandled;
        return !r.Propagate;
    }

    /// <summary>The last PlatformInput delivered to OnInput (diagnostics/tests).</summary>
    public PlatformInput? LastInput { get; private set; }

    // ------------------------------------------------------------------ diagnostics: synthetic input through AppKit
    static uint NativeMods(Modifiers m) =>
        (m.Control ? Ev.Ctrl : 0) | (m.Alt ? Ev.Alt : 0) | (m.Shift ? Ev.Shift : 0) | (m.Platform ? Ev.Cmd : 0) | (m.Function ? Ev.Fn : 0);

    /// <summary>Posts key down + key up NSEvents for each space-separated keystroke ("cmd-a backspace x") through
    /// [NSWindow sendEvent:] (US ANSI key codes). Needs no Accessibility permission (in-process only).</summary>
    public void SimulateKeystrokes(string keystrokes)
    {
        foreach (var part in keystrokes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var k = Keystroke.Parse(part);
            SimulateKey(k, down: true);
            SimulateKey(k, down: false);
        }
    }

    /// <summary>Types text: US-ANSI-typeable characters as key events (keyDown → interpretKeyEvents → insertText:), all others
    /// (non-ASCII, emoji, CJK) through insertText: like an input method commit.</summary>
    public void SimulateText(string text)
    {
        var pending = new System.Text.StringBuilder();
        void Flush() { if (pending.Length > 0) { SimulateImeInsert(pending.ToString()); pending.Clear(); } }
        foreach (var rune in text.EnumerateRunes())
        {
            var s = rune.ToString();
            Keystroke? k = s switch
            {
                " " => new Keystroke(default, "space", " "),
                "\n" => new Keystroke(default, "enter"),
                "\t" => new Keystroke(default, "tab"),
                _ when s.Length == 1 && s[0] < 128 && KeyMap.TryEncode(new Keystroke(default, char.ToLowerInvariant(s[0]).ToString()), out _, out _, out _)
                    => ShiftedKeystroke(s[0]),
                _ => null,
            };
            if (k is null) { pending.Append(s); continue; }
            Flush();
            SimulateKey(k, true); SimulateKey(k, false);
        }
        Flush();
    }

    static Keystroke? ShiftedKeystroke(char c)
    {
        // Find the key whose unshifted or shifted US character is c.
        const string shifted = "~!@#$%^&*()_+{}|:\"<>?";
        const string bases = "\u0060" + "1234567890-=[]\\;',./";
        if (char.IsAsciiLetterUpper(c)) return new Keystroke(new Modifiers(Shift: true), char.ToLowerInvariant(c).ToString(), c.ToString());
        int i = shifted.IndexOf(c);
        if (i >= 0) return new Keystroke(new Modifiers(Shift: true), bases[i].ToString(), c.ToString());
        return new Keystroke(default, c.ToString(), c.ToString());
    }

    /// <summary>Posts a single key down or up NSEvent.</summary>
    public void SimulateKey(Keystroke k, bool down, bool isRepeat = false)
    {
        if (!KeyMap.TryEncode(k, out var code, out var chars, out var unmod))
            throw new ArgumentException($"no US-ANSI key code for '{k}'");
        var mods = NativeMods(k.Modifiers);
        if (KeyMap.IsFunctionKey(code)) mods |= Ev.Fn;
        fixed (char* c = chars)
        fixed (char* u = unmod)
            N.gpx_window_post_key(_native, down ? 1 : 0, code, mods, isRepeat ? 1 : 0, c, chars.Length, u, unmod.Length);
    }

    /// <summary>Posts mouse down + up (a click) at a logical position.</summary>
    public void SimulateClick(Point position, MouseButton button = MouseButton.Left, Modifiers modifiers = default, int clickCount = 1)
    {
        SimulateMouseDown(position, button, modifiers, clickCount);
        SimulateMouseUp(position, button, modifiers, clickCount);
    }
    /// <summary>Posts a mouse-down NSEvent through AppKit (window-content logical px; tests and self-tests).</summary>
    public void SimulateMouseDown(Point p, MouseButton button = MouseButton.Left, Modifiers m = default, int clickCount = 1)
        => N.gpx_window_post_mouse(_native, Ev.MouseDown, (int)button, p.X, p.Y, NativeMods(m), clickCount);
    /// <summary>Posts a mouse-up NSEvent through AppKit (window-content logical px).</summary>
    public void SimulateMouseUp(Point p, MouseButton button = MouseButton.Left, Modifiers m = default, int clickCount = 1)
        => N.gpx_window_post_mouse(_native, Ev.MouseUp, (int)button, p.X, p.Y, NativeMods(m), clickCount);
    /// <summary>Mouse move (pressedButton null) or drag.</summary>
    public void SimulateMouseMove(Point p, MouseButton? pressedButton = null, Modifiers m = default)
        => N.gpx_window_post_mouse(_native, Ev.MouseMove, pressedButton is { } b ? (int)b : -1, p.X, p.Y, NativeMods(m), 0);
    /// <summary>Posts a mouse-exited event for the content view.</summary>
    public void SimulateMouseExit(Point p) => N.gpx_window_post_mouse(_native, Ev.MouseExit, -1, p.X, p.Y, 0, 0);
    /// <summary>Scroll wheel event built from a CGEvent (precise = pixel deltas with phases, else line deltas).</summary>
    public void SimulateScroll(Point p, Point delta, bool precise = true, TouchPhase phase = TouchPhase.Moved, Modifiers m = default)
        => N.gpx_window_post_scroll(_native, p.X, p.Y, delta.X, delta.Y, precise ? 1 : 0, phase == TouchPhase.Started ? 0 : phase == TouchPhase.Ended ? 2 : 1, NativeMods(m));

    /// <summary>Calls the view's NSTextInputClient insertText:replacementRange: (what an input method does on commit).</summary>
    public void SimulateImeInsert(string text, Utf16Range? replacementRange = null)
    {
        var r = replacementRange ?? default;
        fixed (char* t = text) N.gpx_window_ime_insert_text(_native, t, text.Length, replacementRange is null ? 0 : 1, new GpxRange(r.Start, r.End));
    }

    /// <summary>Calls setMarkedText:selectedRange:replacementRange: (composition in progress).</summary>
    public void SimulateImeSetMarkedText(string text, Utf16Range selectedRange, Utf16Range? replacementRange = null)
    {
        var r = replacementRange ?? default;
        fixed (char* t = text)
            N.gpx_window_ime_set_marked_text(_native, t, text.Length, new GpxRange(selectedRange.Start, selectedRange.End),
                replacementRange is null ? 0 : 1, new GpxRange(r.Start, r.End));
    }

    /// <summary>Calls unmarkText (composition committed as-is).</summary>
    public void SimulateImeUnmark() => N.gpx_window_ime_unmark(_native);

    /// <summary>firstRectForCharacterRange:actualRange: in screen coordinates (where the IME candidate window goes).</summary>
    public Bounds? ImeFirstRect(Utf16Range range)
    {
        GpxRect r;
        return N.gpx_window_ime_first_rect(_native, new GpxRange(range.Start, range.End), &r) != 0 ? new Bounds(r.X, r.Y, r.W, r.H) : null;
    }
}
