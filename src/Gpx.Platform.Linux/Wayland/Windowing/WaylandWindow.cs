using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.Rendering;
using Gpx.Platform.Linux.Wayland.Input;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Rendering;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Windowing;

[SupportedOSPlatform("linux")]
internal sealed class WaylandWindowHostCallbacks
{
    internal Action<WaylandWindow, CursorStyle>? RequestCursorStyle { get; init; }
    internal Action<WaylandWindow>? RequestActivate { get; init; }
    internal Action<WaylandWindow>? OnClosed { get; init; }
    internal Action<WaylandWindow>? OnInputHandlerChanged { get; init; }
    internal Action<WaylandWindow>? OnCursorBoundsChanged { get; init; }
    internal Action<WaylandWindow>? OnModalStateChanged { get; init; }
    internal Func<WaylandWindow, IPlatformAccessibility, AtspiWindow>? AttachAtspi { get; init; }
    internal Action<WaylandWindow>? OnScaleChanged { get; init; }
    internal Func<WindowAppearance>? GetAppearance { get; init; }
}

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandWindow : IPlatformWindow, IWindowAccessibility, IWaylandInputTarget
{
    readonly WaylandConnection _connection;
    readonly IPlatformDispatcher _dispatcher;
    readonly WindowOptions _options;
    readonly WaylandWindowHostCallbacks _host;
    readonly WaylandWindow? _parent;
    readonly WaylandChildren<WaylandWindow> _children = new();
    readonly WaylandFrameLoop _frames;
    readonly List<WaylandWindow> _popupStack = [];
    WaylandWindow? _popupOwner;
    bool _grabbed, _shown;
    readonly HashSet<nint> _outputs = [];
    readonly SoftwareAtlas _initialAtlas = new();
    WaylandProxy _surface = null!, _xdg = null!;
    WaylandProxy? _top, _popup, _dialog, _decoration, _viewport, _fractional;
    // The frame callback requested for the next presented frame (kept across a failed present: it rides the next commit), and
    // the callbacks of presented frames still waiting for wl_callback.done.
    WaylandProxy? _nextCallback;
    readonly List<WaylandProxy> _callbacks = [];
    // Picks 1 or 2 frames in flight for GPU renderers. The software renderer always uses 1: it has two wl_buffers, and the
    // compositor holds the one it shows.
    readonly WaylandFramePacing _pacing = new();
    long _tickStart;
    int TargetDepth => _renderer is WaylandSoftwareRenderer ? 1 : _pacing.Depth;
    internal WaylandFramePacing Pacing => _pacing;
    internal IReadOnlyList<WaylandProxy> FrameCallbacks => _callbacks;
    WaylandWindowState _state, _pendingState;
    WindowDecorations _mode, _pendingMode;
    WindowControls _controls = new();
    Size? _pendingSize;
    uint _fractionalScale, _repositionToken;
    int _preferredScale;
    bool _closed, _published, _forceFrame = true, _parentRegistered;
    readonly DesktopRendererRequest.Selection _rendererSelection;
    readonly GatedRendererLifetime _rendering = new();
    IRenderer? _renderer => _rendering.Current;
    WindowBackgroundAppearance _background;
    Size _restoreSize;

    internal WaylandWindow(WaylandConnection connection, WindowOptions options, IPlatformDispatcher dispatcher,
        WaylandWindow? parent = null, WaylandWindowHostCallbacks? host = null, DesktopRendererRequest.Selection? rendererSelection = null)
    {
        _rendererSelection = rendererSelection ?? SelectRenderer(options.Renderer);
        _connection = connection;
        _options = options;
        _dispatcher = dispatcher;
        _host = host ?? new();
        _parent = parent;
        _frames = new(ScheduleFrame,
            () => dispatcher.DispatchAfter(TimeSpan.FromSeconds(1d / 60), () => RunFrame(true)));
        if (parent != null && (parent._connection != connection || parent._closed))
            throw new ArgumentException("The parent must be an open window on the same display.", nameof(parent));
        if (options.Kind == WindowKind.AnchoredPopup && (parent == null || options.Popup == null))
            throw new ArgumentException("An anchored popup requires its Wayland parent and PopupOptions.", nameof(options));
        Title = options.Title;
        _background = options.WindowBackground;
        _pendingMode = _mode = options.Decorations;
        ContentSize = _restoreSize = LogicalSize(options.Bounds?.Size ?? new Size(800, 600));
        var compositor = connection.Globals.Compositor ?? throw new InvalidOperationException("Missing wl_compositor.");
        var shell = connection.Globals.XdgWmBase ?? throw new InvalidOperationException("Missing xdg_wm_base.");
        try
        {
            _surface = compositor.MarshalNewObject(WlCompositorOp.CreateSurface, WaylandInterfaces.WlSurface, listener: OnSurface);
            WlSurfaceHandle = _surface.Handle;
            _xdg = shell.MarshalNewObject(XdgWmBaseOp.GetXdgSurface, WaylandInterfaces.XdgSurface,
                [FromNewId(), FromObject(WlSurfaceHandle)], listener: OnXdg);
            if (options.Kind == WindowKind.AnchoredPopup) CreatePopup(shell);
            else CreateToplevel();
            AttachScaleObjects();
            if (options.Show) Show();
            if (_popup != null)
            {
                _popupOwner = _parent!._popupOwner ?? _parent;
                _popupOwner._popupStack.Add(this);
            }
            if (parent != null)
            {
                bool wasBlocked = parent.IsBlockedByModal;
                parent._children.Add(this, options.Kind == WindowKind.Dialog);
                _parentRegistered = true;
                if (parent.IsBlockedByModal != wasBlocked) parent._host.OnModalStateChanged?.Invoke(parent);
            }
            _published = true;
        }
        catch { Dispose(); throw; }
    }

    internal nint WlSurfaceHandle { get; }
    internal WaylandProxy XdgSurfaceProxy => _xdg;
    internal WaylandProxy? XdgToplevelProxy => _top;
    internal bool HasDialogRole => _dialog is { IsAlive: true };
    internal bool IsConfigured { get; private set; }
    internal bool Disposed => _closed;
    internal bool IsBlockedByModal => _children.Blocked;
    internal IPlatformInputHandler? InputHandler => IsBlockedByModal || _closed ? null : _inputHandler;
    internal long DrawCount { get; private set; }
    internal bool IdleDrawCheck => _frames.State == FrameState.Parked;
    internal int LogicalWidth => (int)ContentSize.Width;
    internal int LogicalHeight => (int)ContentSize.Height;
    internal WindowBackgroundAppearance BackgroundAppearance => _background;
    public Size ContentSize { get; private set; }
    public Bounds ScreenBounds => new(Point.Zero, ContentSize);
    public Bounds RestoreBounds => new(Point.Zero, _restoreSize);
    public float ScaleFactor { get; private set; } = 1;
    public PlatformDisplay? Display => CurrentOutput()?.Display;
    public uint DisplayId => Display?.Id ?? 0;
    public Point MousePosition { get; private set; }
    public Modifiers Modifiers { get; private set; }
    public bool IsActive { get; private set; }
    public WindowAppearance Appearance => _host.GetAppearance?.Invoke() ?? WindowAppearance.Light;
    public WindowControls WindowControls => _controls;
    public Decorations Decorations => _state.Chrome(_decoration != null, _mode);
    public WindowVisibility Visibility => _state.Visibility;
    public bool IsFullscreen => _state.Fullscreen;
    public bool IsMaximized => _state.Maximized;
    public bool IsResizable => _options.Resizable;
    public bool IsMinimizable => _options.Minimizable && _top != null && _controls.Minimize;
    public string Title { get; private set; }
    public PlatformSurface Surface => _closed ? PlatformSurface.None : _connection.CreatePlatformSurface(WlSurfaceHandle);
    public string RendererName => RendererInfo.Renderer;
    public RendererInfo RendererInfo => _renderer?.Info ?? new("pending", "None", "", "Unknown", false, "Awaiting initial configure");
    public string? FallbackReason { get; private set; }
    public IPlatformAtlas SpriteAtlas => _renderer?.Atlas ?? _initialAtlas;
    public ISurfaceHost? SurfaceHost => _renderer as ISurfaceHost;
    AtspiWindow? _atspi;
    public IPlatformAccessibility? Accessibility
    {
        get;
        set
        {
            if (ReferenceEquals(value, field)) return;
            _atspi?.Dispose();
            _atspi = null;
            field = value;
            if (value != null && !_closed) _atspi = _host.AttachAtspi?.Invoke(this, value);
        }
    }

    nint IWaylandInputTarget.WlSurfaceHandle => WlSurfaceHandle;
    bool IWaylandInputTarget.IsBlockedByModal => IsBlockedByModal;
    IPlatformInputHandler? IWaylandInputTarget.InputHandler => InputHandler;
    bool IWaylandInputTarget.IsFocusedInputSecure => InputHandler?.IsSecure == true;
    DispatchEventResult IWaylandInputTarget.DispatchInput(PlatformInput input) => DispatchInput(input);
    void IWaylandInputTarget.SetKeyboardFocused(bool focused) => SetActiveState(focused);
    public Action<RequestFrameOptions>? OnRequestFrame { get; set; }
    public Func<PlatformInput, DispatchEventResult>? OnInput { get; set; }
    public Action<bool>? OnActiveStatusChange { get; set; }
    public Action<WindowVisibility>? OnVisibilityChange { get; set; }
    public Action<Size, float>? OnResize { get; set; }
    public Func<bool>? OnShouldClose { get; set; }
    public Action? OnClose { get; set; }

    internal DispatchEventResult DispatchInput(PlatformInput input)
    {
        if (IsBlockedByModal || _closed) return DispatchEventResult.Handled;
        StartWaitingFrameNow();
        (MousePosition, Modifiers) = input switch
        {
            MouseDownEvent e => (e.Position, e.Modifiers),
            MouseUpEvent e => (e.Position, e.Modifiers),
            MouseMoveEvent e => (e.Position, e.Modifiers),
            MouseExitEvent e => (e.Position, e.Modifiers),
            ScrollWheelEvent e => (e.Position, e.Modifiers),
            PinchEvent e => (e.Position, e.Modifiers),
            FileDropEvent e => (e.Position, Modifiers),
            KeyDownEvent e => (MousePosition, e.Keystroke.Modifiers),
            KeyUpEvent e => (MousePosition, e.Keystroke.Modifiers),
            ModifiersChangedEvent e => (MousePosition, e.Modifiers),
            _ => (MousePosition, Modifiers)
        };
        return OnInput?.Invoke(input) ?? DispatchEventResult.Unhandled;
    }
    internal void SetActiveState(bool active)
    {
        if (_closed || IsActive == active) return;
        IsActive = active;
        _atspi?.OnActiveChanged(active);
        OnActiveStatusChange?.Invoke(active);
    }
    internal void SetCursorStyle(CursorStyle style) => _host.RequestCursorStyle?.Invoke(this, style);
    internal void CursorBoundsChanged() => _host.OnCursorBoundsChanged?.Invoke(this);
    public void SetInputHandler(IPlatformInputHandler? handler)
    {
        _inputHandler = handler;
        _host.OnInputHandlerChanged?.Invoke(this);
        if (InputHandler != null) CursorBoundsChanged();
    }
    IPlatformInputHandler? _inputHandler;
    void Show()
    {
        if (_shown) return;
        _shown = true;
        _surface.MarshalVoid(WlSurfaceOp.Commit);
    }
    public void Activate()
    {
        if (_closed) return;
        Show();
        _host.RequestActivate?.Invoke(this);
    }
    public void RequestAttention() => Activate();
    public void SetTitle(string title)
    {
        Title = title;
        _top?.MarshalString(XdgToplevelOp.SetTitle, title);
    }
    public void Minimize() { if (IsMinimizable) _top?.MarshalVoid(XdgToplevelOp.SetMinimized); }
    public void Zoom()
    {
        if (_controls.Maximize && IsResizable) _top?.MarshalVoid(IsMaximized ? XdgToplevelOp.UnsetMaximized : XdgToplevelOp.SetMaximized);
    }
    public void ToggleFullscreen()
    {
        if (!_controls.Fullscreen) return;
        if (IsFullscreen) _top?.MarshalVoid(XdgToplevelOp.UnsetFullscreen);
        else _top?.MarshalVoid(XdgToplevelOp.SetFullscreen, [FromObject(0)]);
    }
    public void StartWindowMove()
    {
        if (_options.Movable && !IsBlockedByModal && _connection.Globals.Seat is {} seat && _connection.Serials.LatestInputSerial is {} serial)
            _top?.MarshalVoid(XdgToplevelOp.Move, [FromObject(seat.Handle), FromUInt(serial)]);
    }
    public void PlaySystemBell()
    {
        if (!_closed && _top != null) WaylandSystemBell.Ring(_connection.Globals, WlSurfaceHandle);
    }

    public void RequestDecorations(WindowDecorations decorations) => _decoration?.MarshalVoid(
        ZxdgToplevelDecorationV1Op.SetMode, [FromUInt(decorations == WindowDecorations.Server ? 2u : 1u)]);
    public void SetBackgroundAppearance(WindowBackgroundAppearance appearance)
    {
        if (_closed || _background == appearance) return;
        _background = appearance;
        if (IsConfigured) { SetOpaqueRegion(); ForceFrame(); }
    }

    public void RequestFrame() { if (!_closed) _frames.Request(); }
    void ForceFrame() { _forceFrame = true; RequestFrame(); }

    // A frame unblocked by wl_callback.done may start late (WaylandFramePacing.NextStartDelayNs): OnFrameDone sets the delay
    // for the schedule it causes. Each delayed start carries a generation, so a timer left over from an earlier wait (input
    // started that frame at once) cannot start a later frame early. GPX_WAYLAND_LATE_START=0 turns it off.
    static readonly bool s_lateStart = Environment.GetEnvironmentVariable("GPX_WAYLAND_LATE_START") != "0";
    internal bool LateStart { get; set; } = s_lateStart;
    long _doneDelayNs;
    int _startGeneration;
    bool _startWaiting;

    void ScheduleFrame()
    {
        long delay = _doneDelayNs;
        _doneDelayNs = 0;
        _pacing.FrameStarting(delay);
        _startWaiting = false;
        int generation = ++_startGeneration;
        if (delay <= 0) { _dispatcher.DispatchOnMainThread(() => RunFrame(false)); return; }
        _startWaiting = true;
        _dispatcher.DispatchAfter(TimeSpan.FromTicks(delay / 100), () =>
        {
            if (generation != _startGeneration) return;
            _startWaiting = false;
            RunFrame(false);
        });
    }

    /// <summary>Input during a delayed start starts the frame at once: the delay was sized from earlier frames, and the input
    /// may make this one dearer.</summary>
    void StartWaitingFrameNow()
    {
        if (!_startWaiting) return;
        _startWaiting = false;
        _pacing.FrameStarting(0);
        int generation = ++_startGeneration;
        _dispatcher.DispatchOnMainThread(() => { if (generation == _startGeneration) RunFrame(false); });
    }

    void RunFrame(bool retry)
    {
        if (_closed || !_frames.BeginTick(retry)) return;
        _tickStart = Stopwatch.GetTimestamp();
        try
        {
            bool force = _forceFrame;
            _forceFrame = false;
            OnRequestFrame?.Invoke(new(false, force));
        }
        finally
        {
            _frames.EndTick();
            if (_frames.State == FrameState.AwaitingCallback && IdleCollection) CollectWhileWaiting();
        }
    }

    /// <summary>Collects young garbage while the window waits for <c>wl_callback.done</c>, when the runtime says the young
    /// generation's budget is nearly used (GCCollectionMode.Optimized collects only with less than about 30% of it left), so the
    /// collection runs in the wait instead of inside the next frame, where it would push the commit past the compositor's
    /// latch (docs/WAYLAND-BACKEND.md section 7.3). <c>GPX_WAYLAND_IDLE_GC=0</c> turns it off.</summary>
    static void CollectWhileWaiting() => GC.Collect(0, GCCollectionMode.Optimized, blocking: true);
    static readonly bool IdleCollection = Environment.GetEnvironmentVariable("GPX_WAYLAND_IDLE_GC") != "0";

    public void Draw(Scene scene)
    {
        if (PresentPrecondition() != null || _renderer == null) return;
        if (_popup != null && _parent!.DrawCount == 0) return;
        if (_frames.State is not (FrameState.Ticking or FrameState.RescheduleRequested))
        {
            // Core also draws directly for refresh/capture. Respect the compositor's outstanding frame.
            if (_frames.State == FrameState.AwaitingCallback) { ForceFrame(); return; }
            _frames.Request();
            if (!_frames.BeginTick()) return;
            _tickStart = Stopwatch.GetTimestamp();
            try { Present(scene); } finally { _frames.EndTick(); }
        }
        else Present(scene);
    }

    void Present(Scene scene)
    {
        _frames.Depth = TargetDepth;
        _nextCallback ??= _surface.MarshalNewObject(WlSurfaceOp.Frame, WaylandInterfaces.WlCallback,
            versionOverride: 1, listener: OnFrameDone);
        bool success = false;
        try
        {
            _renderer!.Draw(scene);
            success = _renderer switch
            {
                IPresentationResult result => result.LastDrawPresented,
                IPresentGatedRenderer gpu => gpu.PresentBlockedReason == null,
                _ => true
            };
            if (success)
            {
                _callbacks.Add(_nextCallback!);
                _nextCallback = null;
                _pacing.FramePresented((long)Stopwatch.GetElapsedTime(_tickStart).TotalNanoseconds);
                _atspi?.AfterFrame();
            }
            if (success && ++DrawCount == 1)
            {
                // A popup can receive configure before its parent has attached its first buffer.
                foreach (var child in (_popupOwner ?? this)._popupStack)
                    if (child._parent == this && child.IsConfigured) child.ForceFrame();
            }
        }
        finally
        {
            if (!success) _forceFrame = true;
            _frames.Presented(success);
        }
    }

    void OnFrameDone(WaylandProxy callback, uint opcode, WlEventArgs args)
    {
        callback.Dispose();
        if (ReferenceEquals(callback, _nextCallback))
        {
            _nextCallback = null;
            _frames.CallbackDone(presentedFrame: false);
            return;
        }
        _callbacks.Remove(callback);
        _pacing.CallbackDone((long)(Stopwatch.GetTimestamp() * (1e9 / Stopwatch.Frequency)), _frames.TakeContinuous());
        _frames.Depth = TargetDepth;
        _doneDelayNs = LateStart && _renderer is not WaylandSoftwareRenderer ? _pacing.NextStartDelayNs() : 0;
        _frames.CallbackDone();
        _doneDelayNs = 0;
    }

    string? PresentPrecondition() => !_closed && IsConfigured && LogicalWidth > 0 && LogicalHeight > 0
        ? null : "Wayland surface is closed, unconfigured or empty";

    internal static DesktopRendererRequest.Selection SelectRenderer(RendererPreference preference) =>
        LinuxRendererSelection.Resolve(Renderers.EnvironmentOverride, preference, SurfaceKind.WaylandSurface, Renderers.FindBackend("wgpu"));

    bool StartRenderer()
    {
        try
        {
            var renderer = _rendererSelection.Create(factory => factory.CreateForSurface(Surface, BufferGeometry.Pixels, ScaleFactor),
                CreateSoftware, out var reason);
            FallbackReason = reason;
            _rendering.Replace(renderer);
            if (renderer is IPresentGatedRenderer gated)
            {
                gated.PresentPrecondition = PresentPrecondition;
                _rendering.Watch(_dispatcher.DispatchOnMainThread, CreateSoftware, fallbackReason =>
                {
                    FallbackReason = fallbackReason;
                    ForceFrame();
                }, (fallbackReason, error) =>
                {
                    FallbackReason = fallbackReason;
                    IsConfigured = false;
                    LinuxPlatform.ReportException($"Wayland renderer fallback ({fallbackReason}); closing window", error);
                }, Close, fallback => fallback.Resize(BufferGeometry.Pixels, ScaleFactor));
            }
            // With fractional scaling the buffer scale is 1, so a viewport source in buffer pixels is valid: the GPU renderer may
            // keep a larger swapchain through a live resize and show its top-left part (ISurfaceCrop).
            if (renderer is ISurfaceCrop crop && _viewport != null && _fractional != null) crop.EnableCrop(SetViewportSource);
            IsConfigured = true;
            renderer.Resize(BufferGeometry.Pixels, ScaleFactor);
            return true;
        }
        catch (Exception exception)
        {
            IsConfigured = false;
            LinuxPlatform.ReportException("Wayland renderer startup", exception);
            Close();
            return false;
        }
    }
    void SetViewportSource(IntSize client, IntSize buffer)
    {
        if (_closed || _viewport == null) return;
        if (client == buffer || client.Width <= 0 || client.Height <= 0 || client.Width > buffer.Width || client.Height > buffer.Height)
            _viewport.MarshalVoid(WpViewportOp.SetSource, [FromFixed(-256), FromFixed(-256), FromFixed(-256), FromFixed(-256)]);
        else
            _viewport.MarshalVoid(WpViewportOp.SetSource, [FromFixed(0), FromFixed(0), FromFixed(client.Width * 256), FromFixed(client.Height * 256)]);
    }

    IRenderer CreateSoftware(string? reason) => new WaylandSoftwareRenderer(_surface,
        _connection.Globals.Shm ?? throw new InvalidOperationException("The software renderer requires wl_shm."))
        { Opaque = IsOpaque };
    public RgbaImage? CaptureFrame() => _renderer?.Capture();

    public void Close() => Shutdown(notify: true);
    public void Dispose() => Shutdown(notify: false);
    void Shutdown(bool notify)
    {
        if (_closed) return;
        List<(WaylandWindow Window, bool Notify)> closed = [];
        ReleaseTree(notify, closed);
        foreach (var entry in closed) entry.Window.NotifyClosed(entry.Notify);
    }

    void ReleaseTree(bool notify, List<(WaylandWindow Window, bool Notify)> closed)
    {
        if (_closed) return;
        _closed = true;
        _frames.Stop();
        Accessibility = null;
        if (_popupOwner is {} owner)
        {
            int index = owner._popupStack.IndexOf(this);
            while (index >= 0 && owner._popupStack.Count > index + 1)
                owner._popupStack[^1].ReleaseTree(true, closed);
            owner._popupStack.Remove(this);
        }
        _children.CloseAll(child => child.ReleaseTree(true, closed));
        _nextCallback?.Dispose();
        _nextCallback = null;
        foreach (var callback in _callbacks) callback.Dispose();
        _callbacks.Clear();
        try { _rendering.Dispose(); }
        catch (Exception ex) { LinuxPlatform.ReportException("Wayland renderer disposal", ex); }
        _decoration?.MarshalDestroy(ZxdgToplevelDecorationV1Op.Destroy);
        _dialog?.MarshalDestroy(XdgDialogV1Op.Destroy);
        _top?.MarshalDestroy(XdgToplevelOp.Destroy);
        _popup?.MarshalDestroy(XdgPopupOp.Destroy);
        _xdg?.MarshalDestroy(XdgSurfaceOp.Destroy);
        _fractional?.MarshalDestroy(WpFractionalScaleV1Op.Destroy);
        _viewport?.MarshalDestroy(WpViewportOp.Destroy);
        _surface?.MarshalDestroy(WlSurfaceOp.Destroy);
        if (_parentRegistered && _parent != null)
        {
            _parent._children.Remove(this);
            _parentRegistered = false;
        }
        closed.Add((this, notify));
    }

    void NotifyClosed(bool notify)
    {
        // Observers may close an ancestor or open another popup. All affected protocol roles are gone first.
        try
        {
            if (_published) _host.OnClosed?.Invoke(this);
            if (_options.Kind == WindowKind.Dialog && _parent is { _closed: false } && !_parent.IsBlockedByModal)
                _parent._host.OnModalStateChanged?.Invoke(_parent);
        }
        catch (Exception ex) { LinuxPlatform.ReportException("Wayland window host", ex); }
        try { if (notify) OnClose?.Invoke(); }
        catch (Exception ex) { LinuxPlatform.ReportException("Wayland OnClose", ex); }
    }
}
