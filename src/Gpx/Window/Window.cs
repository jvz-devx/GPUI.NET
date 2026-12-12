// Window: frame loop, layout/prepaint/paint driving, element state, stacks, paint APIs.
// Input/focus/actions live in Window.Input.cs / Window.Focus.cs / Window.Actions.cs.
// Frame pipeline mirrors gpui/src/window.rs Window::draw: render root → request layout → compute layout → prepaint → paint.
using System.ComponentModel;

namespace Gpx;

/// <summary>Identifies a window within an app.</summary>
public readonly record struct WindowId(ulong Value);

/// <summary>A paint request for a rounded rectangle in logical px (GPUI: PaintQuad / quad() / fill() / outline()).</summary>
/// <param name="Bounds">The rectangle, in window coordinates.</param>
/// <param name="CornerRadii">The corner radii.</param>
/// <param name="Background">The fill.</param>
/// <param name="BorderWidths">The border width of each edge.</param>
/// <param name="BorderColor">The border color.</param>
/// <param name="BorderStyle">The border line style (default solid).</param>
public readonly record struct PaintQuad(Bounds Bounds, Corners CornerRadii, Background Background, Edges BorderWidths, Rgba BorderColor, BorderStyle BorderStyle = BorderStyle.Solid);

/// <summary>
/// A native window plus Gpx's per-window frame state (GPUI: Window). All coordinates in the public API are logical
/// pixels in window content space; scene primitives are emitted in device pixels.
/// </summary>
public sealed partial class Window
{
    readonly AppCore _core;
    internal readonly IPlatformWindow PlatformWindow;
    internal readonly List<EntitySlot> OwnedEntities = new();
    AnyView? _root;
    bool _dirty = true;
    HashSet<EntityId> _renderedEntities = new(), _nextRenderedEntities = new();
    readonly Scene _scene = new();
    LayoutEngine _layout = new();
    readonly TextSystem.LineFrame _textLines = new();
    internal sealed class ElementPath(ElementPath? parent, ElementId id)
    {
        public readonly ElementPath? Parent = parent;
        public readonly ElementId Id = id;
        public readonly int Depth = (parent?.Depth ?? 0) + 1;
        public GlobalElementId? GlobalId;
        public ulong LastUsed;
    }
    readonly Dictionary<(ElementPath?, ElementId), ElementPath> _elementPaths = new();
    readonly List<(ElementPath?, ElementId)> _unusedElementPaths = new();
    List<ElementPath> _rootLayoutPaths = new(), _nextRootLayoutPaths = new();
    ElementPath? _elementPath;
    readonly List<Point> _offsetStack = new();
    readonly List<Bounds> _maskStack = new();
    readonly TextStyleStack _textStyleStack = new();
    readonly List<float> _opacityStack = new();
    readonly List<EntityId> _viewStack = new();
    Dictionary<(GlobalElementId, Type), object?> _renderedState = new(), _nextState = new();
    readonly HashSet<(GlobalElementId, Type)> _borrowedState = new();
    readonly HashSet<(GlobalElementId, Type)> _layoutPhaseStateKeys = new();
    Func<Window, App, bool>? _shouldClose;
    readonly List<Action<Window, App>> _nextFrameCallbacks = new();
    Size _viewport;
    float _scale;
    bool _paintDirty;
    bool _forceFramePending;
    bool _frameRetryQueued;
    bool _inputFramePending;
    bool _openAccepted;
    AnyElement? _lastRoot;
    int _layoutNodeMark;
    Size _layoutViewport;
    float _layoutScale, _layoutRem;
    TextStyle? _baseTextStyle;

    internal Window(AppCore core, IPlatformWindow platformWindow, WindowId id)
    {
        _core = core;
        PlatformWindow = platformWindow;
        Id = id;
        Handle = new AnyWindowHandle(this);
        StackSeq = ++core.StackCounter;
        Diagnostics.Owner = this;
        _viewport = platformWindow.ContentSize;
        _scale = platformWindow.ScaleFactor;
        _appearance = platformWindow.Appearance;
        platformWindow.OnRequestFrame = OnPlatformRequestFrame;
        platformWindow.OnInput = DispatchInputThrottled;
        platformWindow.OnActiveStatusChange = active => OnPlatformEvent(() => ApplyPlatformActivation(active));
        platformWindow.OnMoved = () => OnPlatformEvent(ApplyPlatformMove);
        platformWindow.OnResize = (size, scale) => OnPlatformEvent(() => ApplyPlatformResize(size, scale));
        platformWindow.OnShouldClose = () => core.Batch(() => _shouldClose?.Invoke(this, core.Root) ?? true);
        platformWindow.OnClose = () => core.Batch(() => CloseInternal(fromPlatform: true));
    }

    // Activation, move and resize: run now in a batch, or after the update that is running (platform events are rare).
    void OnPlatformEvent(Action apply)
    {
        if (IsClosed) return;
        if (_core.UpdateDepth != 0) _core.Defer(_ => apply());
        else _core.Batch(apply);
    }

    void ApplyPlatformActivation(bool active)
    {
        if (IsClosed) return;
        if (active)
        {
            StackSeq = ++_core.StackCounter;
            if (_openAccepted) _core.WindowTabs.WindowActivated(this);
        }
        OnWindowActivationChanged(active, _core.Root);
        MarkDirty(InvalidationKind.Activation, null, active ? "active" : "inactive");
        var errors = new CallbackErrors();
        _core.RunListObservers(_activationObservers, null, ref errors, this);
        if (active) errors.Run(() => _core.WindowTabs.UpdateLastActive(Id));
        errors.Run(RetryDeferredFrameNow);
        errors.ThrowPrimary();
    }

    void ApplyPlatformMove()
    {
        if (!IsClosed) RunObservers(_boundsObservers);
    }

    void ApplyPlatformResize(Size size, float scale)
    {
        if (IsClosed) return;
        _viewport = size;
        _scale = scale;
        MarkDirty(InvalidationKind.Resize, null, _reasons is null ? null : $"{size.Width}x{size.Height}@{scale}");
        RunObservers(_boundsObservers);
    }

    internal static WindowHandle<V> Open<V>(AppCore core, WindowOptions options, Func<Window, App, Entity<V>> build) where V : class, IRender<V>
    {
        core.CheckThread("OpenWindow");
        core.CheckCanCreate();
        return core.Batch(() => OpenCore(core, options, build));
    }

    static WindowHandle<V> OpenCore<V>(AppCore core, WindowOptions options, Func<Window, App, Entity<V>> build) where V : class, IRender<V>
    {
        var pw = core.Platform.OpenWindow(options);
        var window = new Window(core, pw, new WindowId(core.NextWindowId()));
        window._scene.ClearColor = options.BackgroundColor;
        window.InitFrameThrottle(options);
        core.AddWindow(window);
        var prev = core.BuildingWindow;
        core.BuildingWindow = window;
        Entity<V> root;
        try
        {
            root = build(window, core.Root);
            core.CheckOwner(root.Slot);
            if (!window.IsClosed && root.IsReleased) throw AppCore.ReleasedError(root.Slot);
        }
        catch (Exception error)
        {
            core.BuildingWindow = prev;
            try { window.CloseInternal(fromPlatform: false); }
            catch (Exception cleanup) { CallbackErrors.PreservePrimary(error, cleanup); }
            throw;
        }
        finally { core.BuildingWindow = prev; }
        window._root = root.ToAnyView();
        var handle = new WindowHandle<V>(window, root);
        window.Handle = handle;
        window._openAccepted = true;
        if (window.IsClosed) core.OnWindowClosed(window);
        else
        {
            core.WindowTabs.WindowOpened(window);
            if (window.IsActive) core.WindowTabs.UpdateLastActive(window.Id);
            window.MarkDirty(InvalidationKind.Initial);
        }
        return handle;
    }

    internal void CheckApp(App cx)
    {
        if (!ReferenceEquals(_core, cx.Core))
            throw new InvalidOperationException($"Window {Id.Value} belongs to a different application (another Application or TestAppContext), " +
                "so this App cannot draw, lay out or update it. Fix: use the App or Context of the application that opened the window.");
    }

    // ---------------- properties ----------------
    /// <summary>Id of the window.</summary>
    public WindowId Id { get; }
    /// <summary>Type-erased handle of this window (GPUI: window.window_handle()).</summary>
    public AnyWindowHandle Handle { get; private set; }
    /// <summary>Whether the platform window is in fullscreen (GPUI: is_fullscreen).</summary>
    public bool IsFullscreen => PlatformWindow.IsFullscreen;
    /// <summary>Toggles fullscreen (GPUI: toggle_fullscreen). No-op on platforms without fullscreen support.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void ToggleFullscreen() { _core.CheckThread("Window.ToggleFullscreen"); PlatformWindow.ToggleFullscreen(); }
    /// <summary>Whether the window is in simple (borderless) fullscreen, covering the whole screen including the menu bar (GPUI:
    /// is_simple_fullscreen). Always false on platforms other than macOS.</summary>
    public bool IsSimpleFullscreen => PlatformWindow.IsSimpleFullscreen;
    /// <summary>Toggles simple (borderless) fullscreen (GPUI: toggle_simple_fullscreen): the window covers its whole screen including the
    /// menu bar and the area around a notch, without moving to its own Space as <see cref="ToggleFullscreen"/> does. macOS only; applied
    /// on the next run-loop turn; ignored while the window is in native fullscreen.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void ToggleSimpleFullscreen() { _core.CheckThread("Window.ToggleSimpleFullscreen"); PlatformWindow.ToggleSimpleFullscreen(); }
    /// <summary>Content size in logical px.</summary>
    public Size ViewportSize => _viewport;
    /// <summary>Device pixels per logical pixel.</summary>
    public float ScaleFactor => _scale;
    /// <summary>Size of 1 rem in logical px (default 16).</summary>
    /// <remarks>Setting it requests no frame; the next frame lays out again with the new size (call <see cref="Refresh()"/> to
    /// draw one now).</remarks>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public float RemSize { get; set { _core.CheckThread("Window.RemSize"); field = value; } } = 16;
    /// <summary>The app-wide text system.</summary>
    public TextSystem TextSystem => _core.TextSystem;
    /// <summary>True when the window is the key (active) window.</summary>
    public bool IsActive => PlatformWindow.IsActive;
    /// <summary>True after the window was closed.</summary>
    public bool IsClosed { get; private set; }
    /// <summary>Whether a redraw is pending.</summary>
    internal bool IsDirty => !IsClosed && (HasFullFrameDemand || _paintDirty || _animationFramePending || _forceFramePending);
    bool HasFullFrameDemand => _dirty || _nextFrameCallbacks.Count != 0;
    /// <summary>Number of frames drawn (painted and handed to the platform).</summary>
    public long FrameCount { get; private set; }
    /// <summary>Renderer name reported by the platform window ("metal", "headless", ...).</summary>
    public string RendererName => PlatformWindow.RendererName;
    /// <summary>What renders this window's frames: renderer, GPU API, adapter, device type, whether it is a CPU rasterizer, and the
    /// driver. Platforms without that detail report "Unknown" fields.</summary>
    public RendererInfo RendererInfo => PlatformWindow.RendererInfo;
    /// <summary>Reads back the last presented frame as straight-alpha RGBA8 in device pixels, or null when the renderer cannot read
    /// back (no OS permission involved). For self-tests and pixel checks; it stalls on the GPU, so don't call it every frame. Call it
    /// on the UI thread.</summary>
    /// <returns>The last presented frame, or null when the renderer cannot read back.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public RgbaImage? CaptureFrame() { _core.CheckThread("Window.CaptureFrame"); return PlatformWindow.CaptureFrame(); }
    /// <summary>The root view.</summary>
    public AnyView? Root => _root;
    /// <summary>The scene of the last drawn frame (device px). Reused between frames.</summary>
    public Scene Scene => _scene;
    /// <summary>Frame counters for tests and benchmarks (layout vs paint-only frames).</summary>
    public WindowDiagnostics Diagnostics { get; } = new();
    /// <summary>The view currently rendering/painting (innermost), if any.</summary>
    public EntityId? CurrentView => _viewStack.Count > 0 ? _viewStack[^1] : null;

    /// <summary>Sets the title bar text (GPUI: set_window_title).</summary>
    /// <param name="title">The new title; also used as the window's tab title in a native tab group.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetTitle(string title)
    {
        _core.CheckThread("Window.SetTitle");
        PlatformWindow.SetTitle(title);
        _core.WindowTabs.UpdateTabTitle(Id, title);
    }
    /// <summary>Brings the window to front and makes it key (GPUI: activate_window).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Activate() { _core.CheckThread("Window.Activate"); PlatformWindow.Activate(); }
    /// <summary>Minimizes the window (GPUI: minimize_window).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Minimize() { _core.CheckThread("Window.Minimize"); PlatformWindow.Minimize(); }
    /// <summary>Zooms (maximizes) the window (GPUI: zoom_window).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Zoom() { _core.CheckThread("Window.Zoom"); PlatformWindow.Zoom(); }
    /// <summary>Resizes the content area to contentSize logical px (GPUI: resize).</summary>
    /// <remarks>The platform applies the size; <see cref="ViewportSize"/> and <see cref="ObserveBounds(Action{Window, App})"/>
    /// observers follow when the platform reports the resize.</remarks>
    /// <param name="contentSize">The new content size in logical pixels, excluding the title bar and frame.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Resize(Size contentSize) { _core.CheckThread("Window.Resize"); PlatformWindow.Resize(contentSize); }
    /// <summary>Content bounds in logical px, origin at the content top-left (layout space). For the position on screen use <see cref="ScreenBounds"/>.</summary>
    public Bounds Bounds => new(new Point(0, 0), _viewport);

    readonly List<SubEntry> _boundsObservers = new(), _activationObservers = new();
    readonly HashSet<SubEntry> _scopedSubscriptions = [];
    internal Subscription AddBoundsObserver(Action<Window, App> f, EntitySlot subscriber) => AddObs(_boundsObservers, f, subscriber);
    internal Subscription AddActivationObserver(Action<Window, App> f, EntitySlot subscriber) => AddObs(_activationObservers, f, subscriber);
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveBounds(Func<Window, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls f after the window moved on screen or its content size or scale factor changed (GPUI:
    /// observe_window_bounds).</summary>
    /// <param name="f">Called on the UI thread with this window and the app.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when the window closes; on a closed window an inactive
    /// subscription is returned and f never runs.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveBounds(Action<Window, App> f)
    {
        _core.CheckThread("Window.ObserveBounds");
        return AddObs(_boundsObservers, f);
    }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveActivation(Func<Window, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls f after the window became active or inactive (GPUI: observe_window_activation).</summary>
    /// <param name="f">Called on the UI thread with this window and the app; read <see cref="IsActive"/> for the new state.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when the window closes; on a closed window an inactive
    /// subscription is returned and f never runs.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveActivation(Action<Window, App> f)
    {
        _core.CheckThread("Window.ObserveActivation");
        return AddObs(_activationObservers, f);
    }
    Subscription AddObs(List<SubEntry> list, Action<Window, App> f, EntitySlot? subscriber = null)
        => _core.AddListObserver(list, (_, app) => f(this, app), subscriber, this);

    internal void TrackSubscription(SubEntry entry)
    {
        _scopedSubscriptions.Add(entry);
        entry.Unlink += item => _scopedSubscriptions.Remove(item);
    }
    void RunObservers(List<SubEntry> list)
    {
        var errors = new CallbackErrors();
        _core.RunListObservers(list, null, ref errors, this);
        errors.ThrowPrimary();
    }
    /// <summary>Called before a user-initiated close; return false to keep the window open.</summary>
    /// <remarks>Only a close the platform asks for (the close button, the system menu) consults f; <see cref="Close"/> closes
    /// without asking. A window holds one such callback: a second call replaces the first.</remarks>
    /// <param name="f">Returns true to let the window close, false to keep it open.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void OnShouldClose(Func<Window, App, bool> f) { _core.CheckThread("Window.OnShouldClose"); _shouldClose = f; }
    /// <summary>Rejects async listeners. Start async work with <c>cx.Spawn</c> inside a synchronous listener.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Action<E, Window, App> ListenerFor<T, E>(Entity<T> entity, Func<T, E, Window, Context<T>, ValueTask> f) where T : class
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects async handlers. Start async work with <c>cx.Spawn</c> inside a synchronous handler.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Action<Window, App> HandlerFor<T>(Entity<T> entity, Func<T, Window, Context<T>, ValueTask> f) where T : class
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Closes the window: entities it owns (the root view tree) are released.</summary>
    /// <remarks>Also cancels the subscriptions scoped to this window, closes the platform window and runs the app's
    /// OnWindowClosed callbacks. <see cref="OnShouldClose"/> is not consulted. Closing a closed window does nothing.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Close()
    {
        _core.CheckThread("Window.Close");
        _core.Batch(() => CloseInternal(fromPlatform: false));
    }
    /// <summary>Schedules a full redraw: render, layout, prepaint, paint (GPUI: window.refresh).</summary>
    /// <remarks>Does nothing on a closed window.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Refresh() { _core.CheckThread("Window.Refresh"); MarkDirty(); }

    /// <summary>
    /// Schedules a paint-only frame (.NET extension; GPUI always re-renders): the last frame's element tree and layout are
    /// reused and only prepaint + paint run again. Use it when only paint-affecting state changed (scroll offset, hover
    /// colors, opacity). Falls back to a full frame when the viewport, scale or rem size changed or a full refresh is pending.
    /// Cached views whose subtree holds only divs, text and empty elements replay their last paint on that frame (see
    /// CachedViewReplay), so a change made directly to such a view's kept element objects needs a notify of the view instead.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RefreshPaint()
    {
        _core.CheckThread("Window.RefreshPaint");
        if (!IsClosed) { _paintRequested = true; NoteInvalidation(); } // a full frame that absorbs this request must not replay cached views
        if (_reasons is not null && !IsClosed) Invalidated(InvalidationKind.RefreshPaint);
        if (IsClosed || _dirty || _paintDirty) return;
        _paintDirty = true;
        PlatformWindow.RequestFrame();
    }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnNextFrame(Func<Window, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Runs f before the next frame is drawn and schedules that frame (GPUI: on_next_frame / request_animation_frame).</summary>
    /// <remarks>f runs once, at the start of the next full frame. On a closed window f is dropped.</remarks>
    /// <param name="f">Called once on the UI thread with this window and the app.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void OnNextFrame(Action<Window, App> f)
    {
        _core.CheckThread("Window.OnNextFrame");
        if (IsClosed) return;
        _nextFrameCallbacks.Add(f);
        MarkDirty(InvalidationKind.NextFrame);
    }

    void RunNextFrameCallbacks(App app)
    {
        var callbacks = _nextFrameCallbacks.ToArray();
        _nextFrameCallbacks.Clear();
        var errors = new CallbackErrors();
        foreach (var callback in callbacks)
        {
            try { callback(this, app); }
            catch (Exception error) { errors.Add(error); }
            if (IsClosed) break;
        }
        // A callback that registers another one runs while _dirty is still set for this frame, so MarkDirty requested nothing.
        if (_nextFrameCallbacks.Count != 0 && !IsClosed && !errors.HasErrors) PlatformWindow.RequestFrame();
        if (!errors.HasErrors) return;
        if (!IsClosed)
        {
            _dirty = true;
            errors.Run(PlatformWindow.RequestFrame);
        }
        errors.ThrowPrimary();
    }
    /// <summary>Schedules another frame (for animations).</summary>
    /// <remarks>Called while a view renders or paints, it also marks that view changed, so a cached view renders again (GPUI
    /// parity). Does nothing on a closed window.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RequestAnimationFrame()
    {
        _core.CheckThread("Window.RequestAnimationFrame");
        if (IsClosed) return;
        NoteInvalidation();
        if (_reasons is not null) Invalidated(InvalidationKind.AnimationFrame, null, null);
        if (CurrentView is { } view) MarkViewDirty(view); // GPUI: request_animation_frame notifies the current view (cached views re-render)
        else _renderAllViews = true; // from outside any view: every plain view renders, as without view reuse
        if (_animationFramePending) return;
        _animationFramePending = true;
        PlatformWindow.RequestAnimationFrame();
    }
    bool _animationFramePending;

    internal void MarkDirty(InvalidationReason r) => MarkDirty(r.Kind, r.Entity, r.Detail);
    internal void MarkDirty(InvalidationKind kind = InvalidationKind.Refresh, EntityId? entity = null, string? detail = null)
    {
        if (IsClosed) return;
        NoteInvalidation();
        if (_reasons is not null) Invalidated(kind, entity, detail);
        if (kind is not (InvalidationKind.EntityNotified or InvalidationKind.AnimationFrame or InvalidationKind.NextFrame)) _refreshAll = true;
        if (_dirty && FrameCount > 0) return;
        _dirty = true;
        PlatformWindow.RequestFrame();
    }

    internal void PushView(EntityId id) => _viewStack.Add(id);
    internal void PopView() => _viewStack.RemoveAt(_viewStack.Count - 1);

    internal void CloseInternal(bool fromPlatform)
    {
        _core.CheckThread("Window.Close");
        if (IsClosed) return;
        IsClosed = true;
        var errors = new CallbackErrors();
        _nextFrameCallbacks.Clear();
        _testRoot = null;
        foreach (var subscription in _scopedSubscriptions.ToArray()) subscription.Cancel();
        errors.Run(() => PlatformWindow.OnVisibilityChange = null);
        errors.Run(() => PlatformWindow.OnSystemWindowTabAction = null);
        errors.Run(CloseInput);
        AccessibilityClose();
        errors.Run(ClearCompletedImages);
        TextSystem.ReleaseLineFrame(_textLines);
        _core.RemoveWindow(this);
        if (_core.Windows.Count == 0)
        {
            TextSystem.ClearStandaloneLines();
            TextSystem.ClearRasterCache();
            errors.Run(() => SvgSourceCache.Clear(_core));
        }
        _scene.Clear(); _lastRoot = null;
        _renderedEntities.Clear(); _rootLayoutEntities.Clear();
        _animatedViews.Clear(); _pendingAnimations.Clear(); _notifiedDuringDraw = false;
        _elementPaths.Clear(); _unusedElementPaths.Clear();
        _rootLayoutPaths.Clear(); _nextRootLayoutPaths.Clear();
        if (!_trackingFrame)
        {
            _deferred.Clear();
            _layout = new();
        }
        errors.Run(() => _core.WindowTabs.RemoveTab(Id));
        errors.Run(ClosePrompt);
        var owned = OwnedEntities.ToArray();
        for (int index = owned.Length - 1; index >= 0; index--)
            errors.Run(() => _core.ReleaseEntity(owned[index]));
        OwnedEntities.Clear();
        errors.Run(() => DropElementStates(_renderedState));
        errors.Run(() => DropElementStates(_nextState));
        errors.Run(SurfacesClose);
        if (!fromPlatform) errors.Run(PlatformWindow.Close);
        errors.Run(PlatformWindow.Dispose);
        if (_openAccepted) errors.Run(() => _core.OnWindowClosed(this));
        errors.ThrowPrimary();
    }

    void OnPlatformRequestFrame(RequestFrameOptions options)
    {
        if (IsClosed) return;
        bool force = options.ForceRender || _forceFramePending;
        // Idle ticks neither take a frame slot nor arm a retry: only frames with work are limited (GPUI: has_frame_demand).
        if (!force && !IsDirty)
        {
            if (_inputFramePending) _inputFramePending = false;
            return;
        }
        if (FrameBlocked)
        {
            _forceFramePending = force;
            QueueFrameRetry();
            return;
        }
        _inputFramePending = false;
        if (_animationFramePending) { _animationFramePending = false; _dirty = true; }
        // ForceRender is a redraw the OS needs now (live resize, a window being uncovered): never limited (GPUI: require_presentation).
        if (DeferFrameForThrottle(mandatory: force)) return;
        _forceFramePending = false;
        if (force && _reasons is not null) Invalidated(InvalidationKind.Forced);
        if (force) _renderAllViews = true; // a redraw the OS asked for renders every plain view, as without view reuse
        DrawFrame(paintOnly: !HasFullFrameDemand && !force);
    }

    bool FrameBlocked => _core.UpdateDepth != 0 || _inputWalks != 0;

    void QueueFrameRetry()
    {
        if (_inputWalks != 0) _inputFramePending = true;
        if (_frameRetryQueued) return;
        _frameRetryQueued = true;
        if (_core.UpdateDepth != 0) _core.Defer(_ => RequestDeferredFrame());
    }

    void RequestDeferredFrame()
    {
        if (!_frameRetryQueued || _inputWalks != 0) return;
        _frameRetryQueued = false;
        if (!IsClosed) PlatformWindow.RequestFrame();
    }

    // ---------------- frame ----------------
    /// <summary>Renders, lays out, prepaints and paints the root view, then hands the scene to the platform.</summary>
    sealed record TestRoot(Func<Window, App, IIntoElement> Build, Point Origin, AvailableSize Space);
    TestRoot? _testRoot;
    internal Bounds LastTestDrawBounds;

    /// <summary>Test support (VisualTestContext.Draw): runs one full frame that lays out build's element with space at origin
    /// instead of the root view, presents it, and returns the element's bounds. The next frame renders the root view.</summary>
    internal Bounds DrawElementForTest(Func<Window, App, IIntoElement> build, Point origin, AvailableSize space)
    {
        _testRoot = new TestRoot(build, origin, space);
        Draw();
        return LastTestDrawBounds;
    }

    internal void Draw(bool paintOnly = false)
    {
        if (IsClosed || _root is null) return;
        if (!paintOnly) _renderAllViews = true;
        if (FrameBlocked)
        {
            if (paintOnly) _paintDirty = true;
            else _forceFramePending = true;
            QueueFrameRetry();
            return;
        }
        DrawFrame(paintOnly);
    }

    void DrawFrame(bool paintOnly)
    {
        if (IsClosed || _root is null || _root.Entity.IsReleased) return; // a released root closes the window (OnEntitiesRetired)
        if (paintOnly && (_notifiedDuringDraw || _lastRoot is null || PlatformWindow.ContentSize != _layoutViewport || PlatformWindow.ScaleFactor != _layoutScale || RemSize != _layoutRem))
            paintOnly = false;
        var previous = TextSystem.SetLineFrame(_textLines);
        try
        {
            if (paintOnly) DrawPaintOnly();
            else DrawFull();
        }
        finally
        {
            TextSystem.DiscardCurrentLines(_textLines);
            TextSystem.SetLineFrame(previous);
        }
    }

    void DrawFull()
    {
        var app = _core.Root;
        _core.Batch(() =>
        {
            long? callbackStart = null;
            if (_nextFrameCallbacks.Count > 0)
            {
                if (InspectorActive) callbackStart = System.Diagnostics.Stopwatch.GetTimestamp();
                RunNextFrameCallbacks(app);
                if (IsClosed) return;
            }
            InspectorBeginFrame();
            if (callbackStart is { } start) _t0 = start;
            var prevDrawing = _core.DrawingWindow;
            _core.DrawingWindow = this;
            bool committed = false;
            var focusErrors = new CallbackErrors();
            Exception? primary = null;
            try
            {
                _dirty = false;
                _paintDirty = false;
                _animationFramePending = false;
                _notifiedDuringDraw = false;
                _viewport = PlatformWindow.ContentSize;
                _scale = PlatformWindow.ScaleFactor;
                InputBeginFrame();
                if (IsClosed || _root is not { } rootView) return;
                ReplayBeginFrame();
                ViewsBeginFrame(paintOnly: false);
                _scene.Clear();
                _scene.ScaleFactor = _scale;
                _scene.ViewportSize = new IntSize((int)MathF.Ceiling(_viewport.Width * _scale), (int)MathF.Ceiling(_viewport.Height * _scale));
                _layout.Clear();
                ResetFrameStacks();
                _baseTextStyle = null;

                _phase = FramePhase.Layout;
                var testRoot = _testRoot; _testRoot = null;
                var root = testRoot is { } tr ? tr.Build(this, app).IntoElement() : rootView.IntoElement();
                if (IsClosed) return;
                Diagnostics.RenderPasses++;
                _deferred.Clear();
                _layoutPhaseStateKeys.Clear();
                root.LayoutAsRoot(testRoot?.Space ?? AvailableSize.Definite(_viewport), this, app);
                _nextRootLayoutEntities.UnionWith(_nextRenderedEntities);
                if (_layout.LastComputeReused) Diagnostics.LayoutReuses++; else Diagnostics.LayoutPasses++;
                InspectorLayoutDone();
                _layoutNodeMark = _layout.NodeCount;
                _layoutViewport = _viewport; _layoutScale = _scale; _layoutRem = RemSize;
                PrepaintAndPaint(root, testRoot?.Origin ?? Point.Zero, app);
                if (IsClosed) return;
                // A test-drawn element is a one-off: the next frame renders the root view again (full frame).
                _lastRoot = testRoot is null ? root : null;
                if (testRoot is not null) LastTestDrawBounds = root.Bounds;

                // Element state not touched this frame is dropped (GPUI: rendered_frame/next_frame element_states swap).
                CommitElementStates();
                FinishFrame(ref focusErrors);
                if (IsClosed) return;
                CommitViewDependencies(paintOnly: false);
                SurfacesEndPaint();
                if (IsClosed) return;
                committed = true;
            }
            catch (Exception error) { primary = error; throw; }
            finally { CompleteDrawingFrame(prevDrawing, committed, primary, paintOnly: false, ref focusErrors); }
        });
    }

    /// <summary>Reuses the last element tree and layout; runs prepaint and paint only.</summary>
    void DrawPaintOnly()
    {
        var app = _core.Root;
        var root = _lastRoot!;
        InspectorBeginFrame();
        _core.Batch(() =>
        {
            var prevDrawing = _core.DrawingWindow;
            _core.DrawingWindow = this;
            bool committed = false;
            var focusErrors = new CallbackErrors();
            Exception? primary = null;
            try
            {
                _paintDirty = false;
                InputBeginFrame();
                if (IsClosed) return;
                ReplayBeginFrame();
                ViewsBeginFrame(paintOnly: true);
                _scene.Clear();
                _layout.Truncate(_layoutNodeMark);
                ResetFrameStacks();
                _deferred.Clear();
                PrepaintAndPaint(root, Point.Zero, app);
                if (IsClosed) return;
                Diagnostics.PaintOnlyFrames++;
                // Render/layout did not run: keep state and entity dependencies that only those phases touch.
                // Only states touched during the last full frame's layout phase are carried over; states of elements created
                // in prepaint/paint (list rows scrolled out of view) are dropped, so long paint-only scrolls stay bounded.
                foreach (var key in _layoutPhaseStateKeys)
                    if (!_nextState.ContainsKey(key) && _renderedState.Remove(key, out var kept)) _nextState[key] = kept;
                CommitElementStates();
                FinishFrame(ref focusErrors, paintOnly: true);
                if (IsClosed) return;
                CommitViewDependencies(paintOnly: true);
                SurfacesEndPaint();
                if (IsClosed) return;
                committed = true;
            }
            catch (Exception error) { primary = error; throw; }
            finally { CompleteDrawingFrame(prevDrawing, committed, primary, paintOnly: true, ref focusErrors); }
        });
    }

    void CompleteDrawingFrame(Window? previous, bool committed, Exception? primary, bool paintOnly, ref CallbackErrors focusErrors)
    {
        try
        {
            EndDrawingFrame(previous, committed, primary);
            if (!paintOnly) ClearCompletedImages();
            if (committed) PresentFrame(paintOnly);
        }
        catch (Exception error)
        {
            if (primary is null)
            {
                focusErrors.PreserveAsSecondary(error);
                throw;
            }
            CallbackErrors.PreservePrimary(primary, error);
        }

        if (primary is null) focusErrors.ThrowPrimary();
        else focusErrors.PreserveAsSecondary(primary);
    }

    void EndDrawingFrame(Window? previous, bool committed, Exception? primary)
    {
        var errors = new CallbackErrors();
        if (!committed) errors.Run(SurfacesAbortPaint);
        errors.Run(() => EndViewFrame(committed));
        _core.DrawingWindow = previous;
        _phase = FramePhase.Idle;
        _inFrame = false;
        if (IsClosed)
        {
            ClearClosedInput();
            _layout = new();
            _scene.Clear();
        }
        try { errors.ThrowPrimary(); }
        catch (Exception cleanup) when (primary is not null) { CallbackErrors.PreservePrimary(primary, cleanup); }
    }

    void ResetFrameStacks()
    {
        _elementPath = null; _offsetStack.Clear(); _maskStack.Clear(); _textStyleStack.Clear(); _opacityStack.Clear(); _viewStack.Clear();
    }

    void PrepaintAndPaint(AnyElement root, Point origin, App app)
    {
        if (IsClosed) return;
        _phase = FramePhase.Prepaint;
        root.PrepaintAt(origin, this, app);
        if (IsClosed) return;
        PrepaintDeferredDraws(app);
        if (IsClosed) return;
        PrepaintPrompt(app);
        if (IsClosed) return;
        _phase = FramePhase.Paint;
        root.Paint(this, app);
        if (IsClosed) return;
        PaintDeferredDraws(app);
        if (IsClosed) return;
        PaintPrompt(app);
        if (IsClosed) return;
        InspectorPaintOverlay(app);
        Diagnostics.PaintPasses++;
        Diagnostics.LayoutNodes = _layout.NodeCount;
    }

    void CommitElementStates()
    {
        (_renderedState, _nextState) = (_nextState, _renderedState);
        DropElementStates(_nextState);
        Diagnostics.ElementStates = _renderedState.Count;
    }

    void FinishFrame(ref CallbackErrors focusErrors, bool paintOnly = false)
    {
        if (IsClosed) return;
        _core.TextSystem.FinishFrame(paintOnly);
        InputEndFrame(ref focusErrors);
    }

    void PresentFrame(bool paintOnly)
    {
        FrameCount++;
        Diagnostics.Frames++;
        InspectorBeforePlatformDraw();
        PlatformWindow.Draw(_scene);
        AtlasMaintenance.Collect(PlatformWindow.SpriteAtlas, _scene);
        InspectorEndFrame(paintOnly);
    }

    // ---------------- layout ----------------
    /// <summary>Requests a layout node with children (GPUI: window.request_layout).</summary>
    /// <param name="style">The node's layout style; rem lengths resolve against <see cref="RemSize"/>.</param>
    /// <param name="children">Nodes requested earlier in this layout pass, in order.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>The new node's id in this window's current layout pass.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    /// <exception cref="ArgumentException">A child id belongs to a different window.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A child id is beyond the nodes requested in the current layout pass.</exception>
    public LayoutId RequestLayout(Style style, IEnumerable<LayoutId> children, App cx)
    {
        _core.CheckThread("Window.RequestLayout");
        CheckApp(cx);
        return _layout.RequestLayout(style, RemSize, children);
    }
    /// <summary>Span form for elements that collect child ids in a stack buffer.</summary>
    internal LayoutId RequestLayout(Style style, ReadOnlySpan<LayoutId> children, App cx)
    {
        _core.CheckThread("Window.RequestLayout");
        CheckApp(cx);
        return _layout.RequestLayout(style, RemSize, children);
    }
    /// <summary>Requests a leaf node sized by measure (GPUI: window.request_measured_layout).</summary>
    /// <param name="style">The node's layout style; rem lengths resolve against <see cref="RemSize"/>.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <param name="measure">Called during <see cref="ComputeLayout"/>, possibly several times, with the known dimensions and the
    /// available space; returns the node's size in logical pixels.</param>
    /// <returns>The new node's id in this window's current layout pass.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public LayoutId RequestMeasuredLayout(Style style, App cx, MeasureFunc measure)
    {
        _core.CheckThread("Window.RequestMeasuredLayout");
        CheckApp(cx);
        return _layout.RequestMeasuredLayout(style, RemSize, measure, this, cx, null);
    }
    /// <summary>
    /// Like RequestMeasuredLayout, with a reuse key (Gpx extension). Equal keys (Equals) in consecutive frames promise equal measure
    /// results for equal constraints; when the whole layout tree of a full frame matches the previous frame (styles, children,
    /// keys, viewport), Gpx reuses the previous layout instead of running the layout pass, and measure is not called. Elements
    /// must then get what measure would have computed some other way (Text reshapes in prepaint). Without a key the frame
    /// always runs layout.
    /// </summary>
    /// <param name="style">The node's layout style; rem lengths resolve against <see cref="RemSize"/>.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <param name="measure">Called during <see cref="ComputeLayout"/> unless the previous layout is reused; returns the node's
    /// size in logical pixels.</param>
    /// <param name="reuseKey">Compared with Equals against the previous frame's key for this node.</param>
    /// <returns>The new node's id in this window's current layout pass.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public LayoutId RequestMeasuredLayout(Style style, App cx, MeasureFunc measure, object reuseKey)
    {
        _core.CheckThread("Window.RequestMeasuredLayout");
        CheckApp(cx);
        return _layout.RequestMeasuredLayout(style, RemSize, measure, this, cx, reuseKey);
    }
    /// <summary>Text leaves: the node holds the element itself, so the request allocates no delegate.</summary>
    internal LayoutId RequestMeasuredLayout(Style style, App cx, ILeafMeasure measure, object reuseKey)
    {
        _core.CheckThread("Window.RequestMeasuredLayout");
        CheckApp(cx);
        return _layout.RequestMeasuredLayout(style, RemSize, measure, this, cx, reuseKey);
    }
    /// <summary>Computes layout for the subtree rooted at id with the given available space.</summary>
    /// <param name="id">The subtree's root, requested in this layout pass.</param>
    /// <param name="availableSpace">The space in logical pixels the root may fill.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    /// <exception cref="ArgumentException"><paramref name="id"/> belongs to a different window.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is beyond the nodes requested in the current layout pass.</exception>
    public void ComputeLayout(LayoutId id, AvailableSize availableSpace, App cx)
    {
        _core.CheckThread("Window.ComputeLayout");
        CheckApp(cx);
        if (_rootSpaces is not null) InspectorRootSpace(id, availableSpace);
        bool top = _phase == FramePhase.Layout && _layout.IsFirstCompute;
        var before = _trackedReads;
        _layout.ComputeLayout(id, availableSpace, _scale);
        if (top) _nextMeasuredEntity = before != _trackedReads;
    }
    /// <summary>Bounds of a laid-out node in window coordinates: position within its layout root plus the current element offset.</summary>
    /// <param name="id">A node laid out by <see cref="ComputeLayout"/>.</param>
    /// <returns>The node's bounds in logical pixels, offset by <see cref="ElementOffset"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> belongs to a different window.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is neither in the current layout pass nor in a kept earlier layout.</exception>
    public Bounds LayoutBounds(LayoutId id) { var b = _layout.LayoutBounds(id); return b.Offset(ElementOffset); }
    internal Size LayoutSize(LayoutId id) => _layout.LayoutBounds(id).Size;

    // ---------------- element ids & state ----------------
    internal void PushElementId(ElementId id)
    {
        var key = (_elementPath, id);
        if (!_elementPaths.TryGetValue(key, out var path)) _elementPaths[key] = path = new(_elementPath, id);
        RetainElementPath(path);
        _accessScope.Capture?.AddPath(path);
        if (_phase == FramePhase.Layout) _nextRootLayoutPaths.Add(path);
        _elementPath = path;
    }

    void RetainElementPath(ElementPath path)
    {
        for (var segment = path; segment is not null && segment.LastUsed != _viewFrame; segment = segment.Parent)
            segment.LastUsed = _viewFrame;
    }

    internal void PopElementId() => _elementPath = _elementPath!.Parent;

    internal GlobalElementId CurrentGlobalElementId()
    {
        if (_elementPath is not { } path) return new GlobalElementId();
        if (path.GlobalId is { } existing) return existing;
        var ids = new ElementId[path.Depth];
        for (var segment = path; segment is not null; segment = segment.Parent) ids[segment.Depth - 1] = segment.Id;
        // The freshly filled array is private to the key. It never escapes as mutable storage.
        return path.GlobalId = new GlobalElementId(System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(ids));
    }

    void TrimElementPaths()
    {
        foreach (var (key, path) in _elementPaths)
            if (path.LastUsed != _viewFrame) _unusedElementPaths.Add(key);
        foreach (var key in _unusedElementPaths) _elementPaths.Remove(key);
        _unusedElementPaths.Clear();
    }

    /// <summary>Runs f with id pushed on the element id stack; f receives the resulting global id (null if id is null).</summary>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="id">The id to push; null runs f without pushing.</param>
    /// <param name="f">Called once with the global id: the path of element ids from the root to <paramref name="id"/>.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public R WithElementId<R>(ElementId? id, Func<GlobalElementId?, R> f)
    {
        _core.CheckThread("Window.WithElementId");
        if (id is not { } eid) return f(null);
        PushElementId(eid);
        try { return f(CurrentGlobalElementId()); } finally { PopElementId(); }
    }

    /// <summary>
    /// Accesses state of type S retained across frames for element id (GPUI: with_element_state). f receives the state
    /// from the previous frame (or default when absent) and returns (result, new state). State survives as long as the
    /// element calls this every frame; it is dropped after a frame in which it was not accessed.
    /// </summary>
    /// <remarks>State is keyed by <paramref name="id"/> and <typeparamref name="S"/>. A replaced or dropped state that is
    /// <see cref="IDisposable"/> is disposed. If f throws, the previous state is kept while the window is open.</remarks>
    /// <typeparam name="S">The state type.</typeparam>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="id">The element's global id (see <see cref="WithElementId"/>).</param>
    /// <param name="f">Called once with the previous state (default on first access) and this window; returns the result and
    /// the state to keep.</param>
    /// <returns>The result part of what <paramref name="f"/> returns.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or the same state is already being accessed (a nested
    /// call for the same id and state type).</exception>
    public R WithElementState<S, R>(GlobalElementId id, Func<S?, Window, (R Result, S State)> f)
    {
        _core.CheckThread("Window.WithElementState");
        return WithElementState<S, Func<S?, Window, (R Result, S State)>, R>(id, f, static (state, window, callback) => callback(state, window));
    }

    internal R WithElementState<S, T, R>(GlobalElementId id, T args, Func<S?, Window, T, (R Result, S State)> f)
    {
        var key = (id, typeof(S));
        if (!_borrowedState.Add(key)) throw new InvalidOperationException($"Element state {id} ({typeof(S).Name}) is already borrowed.");
        try
        {
            var owner = _nextState.Remove(key, out var prior) ? _nextState :
                _renderedState.Remove(key, out prior) ? _renderedState : null;
            R result;
            S state;
            try { (result, state) = f(prior is null ? default : (S)prior, this, args); }
            catch (Exception primary)
            {
                if (!IsClosed && owner is not null) owner[key] = prior;
                else if (prior is IDisposable disposable)
                {
                    try { disposable.Dispose(); }
                    catch (Exception cleanup) { CallbackErrors.PreservePrimary(primary, cleanup); }
                }
                throw;
            }

            object? returned = state;
            bool closed = IsClosed;
            if (!closed)
            {
                _nextState[key] = returned;
                if (_phase == FramePhase.Layout) _layoutPhaseStateKeys.Add(key);
                _stateCapture?.Add(key);
            }
            var errors = new CallbackErrors();
            if (prior is IDisposable oldState && !typeof(S).IsValueType && !ReferenceEquals(prior, returned))
                errors.Run(oldState.Dispose);
            if (closed && returned is IDisposable newState)
                errors.Run(newState.Dispose);
            errors.ThrowPrimary();
            return result;
        }
        finally { _borrowedState.Remove(key); }
    }

    /// <summary>Like WithElementState, but a null id runs f without state.</summary>
    /// <typeparam name="S">The state type.</typeparam>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="id">The element's global id, or null to run <paramref name="f"/> with default state and keep nothing.</param>
    /// <param name="f">Called once with the previous state (default when absent) and this window.</param>
    /// <returns>The result part of what <paramref name="f"/> returns.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or the same state is already being accessed.</exception>
    public R WithOptionalElementState<S, R>(GlobalElementId? id, Func<S?, Window, (R Result, S? State)> f)
    {
        _core.CheckThread("Window.WithOptionalElementState");
        if (id is null) return f(default, this).Result;
        return WithElementState<S?, Func<S?, Window, (R Result, S? State)>, R>(id, f, static (state, window, callback) => callback(state, window));
    }

    // ---------------- offsets, masks, styles ----------------
    internal readonly ref struct FrameStackScope<T>(List<T>? stack)
    {
#if DEBUG
        readonly int _pushedCount = stack?.Count ?? 0;
#endif

        public void Dispose()
        {
            if (stack is not null)
            {
#if DEBUG
                System.Diagnostics.Debug.Assert(stack.Count == _pushedCount);
#endif
                stack.RemoveAt(stack.Count - 1);
            }
        }
    }

    static FrameStackScope<T> PushFrameStack<T>(List<T> stack, T value)
    {
        stack.Add(value);
        return new(stack);
    }

    internal FrameStackScope<Point> PushElementOffsetScope(Point offset) =>
        PushFrameStack(_offsetStack, ElementOffset + offset);

    internal FrameStackScope<Point> PushAbsoluteElementOffsetScope(Point offset)
    {
        _core.CheckThread("Window.PushAbsoluteElementOffsetScope");
        return PushFrameStack(_offsetStack, offset);
    }

    internal FrameStackScope<Bounds> PushContentMaskScope(Bounds? mask) =>
        mask is { } clip ? PushFrameStack(_maskStack, ContentMask.Intersect(clip)) : default;

    internal TextStyleScope PushTextStyleScope(TextStyleRefinement? style)
    {
        if (style is null || style.IsEmpty) return default;
        _textStyleStack.Push(style);
        return new(_textStyleStack);
    }

    internal readonly ref struct TextStyleScope(TextStyleStack? stack)
    {
#if DEBUG
        readonly int _pushedCount = stack?.Count ?? 0;
#endif

        public void Dispose()
        {
            if (stack is not null)
            {
#if DEBUG
                System.Diagnostics.Debug.Assert(stack.Count == _pushedCount);
#endif
                stack.Pop();
            }
        }
    }

    /// <summary>
    /// The text style refinements of the elements being laid out, prepainted or painted, and the style each depth resolves to.
    /// TextStyle() resolves the depths not resolved since a push at or below them, Clear or AddRange (deferred draws restore their
    /// captured stack), so a lookup in an unchanged stack refines nothing. A refinement is read when its depth is resolved.
    /// </summary>
    internal sealed class TextStyleStack
    {
        TextStyleRefinement?[] _items = new TextStyleRefinement?[8];
        // _resolved[d] is _resolved[0] (the base style) refined by _items[0..d), for d <= _valid.
        TextStyle?[] _resolved = new TextStyle?[9];
        int _count, _valid;

        internal int Count => _count;

        internal void Push(TextStyleRefinement style)
        {
            if (_count == _items.Length)
            {
                Array.Resize(ref _items, 2 * _count);
                Array.Resize(ref _resolved, 2 * _count + 1);
            }
            _items[_count] = style;
            _valid = Math.Min(_valid, _count);
            _count++;
        }

        internal void Pop() => _items[--_count] = null;

        internal void Clear()
        {
            Array.Clear(_items, 0, _count);
            _count = 0;
            _valid = 0;
        }

        internal void AddRange(TextStyleRefinement[] styles)
        {
            foreach (var style in styles) Push(style);
        }

        internal TextStyleRefinement[] ToArray() => _items.AsSpan(0, _count).ToArray()!;

        internal TextStyle Resolve(TextStyle baseStyle)
        {
            if (!ReferenceEquals(_resolved[0], baseStyle))
            {
                _resolved[0] = baseStyle;
                _valid = 0;
            }
            for (int depth = _valid; depth < _count; depth++) _resolved[depth + 1] = _resolved[depth]!.Refine(_items[depth]!);
            _valid = Math.Max(_valid, _count);
            return _resolved[_count]!;
        }
    }

    internal FrameStackScope<float> PushElementOpacityScope(float? opacity) =>
        opacity is { } alpha ? PushFrameStack(_opacityStack, ElementOpacity * Math.Clamp(alpha, 0, 1)) : default;

    /// <summary>Offset added to layout bounds during prepaint (scrolling, absolute placement).</summary>
    public Point ElementOffset => _offsetStack.Count > 0 ? _offsetStack[^1] : Point.Zero;
    /// <summary>Runs f with the element offset moved by offset (relative to the current one).</summary>
    /// <param name="offset">Added to <see cref="ElementOffset"/>, in logical pixels.</param>
    /// <param name="f">Runs once; the offset is restored when it returns or throws.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WithElementOffset(Point offset, Action f) { _core.CheckThread("Window.WithElementOffset"); WithAbsoluteElementOffset(ElementOffset + offset, f); }
    /// <summary>Runs f with the element offset set to offset.</summary>
    /// <param name="offset">The new <see cref="ElementOffset"/>, in logical pixels.</param>
    /// <param name="f">Runs once; the offset is restored when it returns or throws.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WithAbsoluteElementOffset(Point offset, Action f)
    {
        _core.CheckThread("Window.WithAbsoluteElementOffset");
        using var scope = PushFrameStack(_offsetStack, offset);
        f();
    }

    /// <summary>The current clip rectangle (logical px, window coordinates).</summary>
    public Bounds ContentMask => _maskStack.Count > 0 ? _maskStack[^1] : new Bounds(Point.Zero, _viewport);
    /// <summary>Intersects the content mask with mask while f runs (null = unchanged).</summary>
    /// <param name="mask">A clip rectangle in logical pixels, window coordinates; null leaves <see cref="ContentMask"/> as it is.</param>
    /// <param name="f">Runs once; the mask is restored when it returns or throws.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WithContentMask(Bounds? mask, Action f)
    {
        _core.CheckThread("Window.WithContentMask");
        using var scope = PushContentMaskScope(mask);
        f();
    }

    /// <summary>The inherited text style at this point of the tree.</summary>
    /// <returns>The default text style refined by every refinement pushed with <see cref="WithTextStyle(TextStyleRefinement?, Action)"/>
    /// around this call.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public TextStyle TextStyle()
    {
        _core.CheckThread("Window.TextStyle");
        return _textStyleStack.Resolve(_baseTextStyle ??= new TextStyle());
    }
    /// <summary>Pushes a text style refinement for descendants while f runs. A pushed refinement changed in place after a
    /// <see cref="TextStyle()"/> call is not seen until the next push at or below its depth.</summary>
    /// <param name="style">The refinement; null or empty pushes nothing.</param>
    /// <param name="f">Runs once; the refinement is popped when it returns or throws.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WithTextStyle(TextStyleRefinement? style, Action f)
    {
        _core.CheckThread("Window.WithTextStyle");
        using var scope = PushTextStyleScope(style);
        f();
    }
    /// <summary>Runs f with the text style refined by style for the elements inside. A pushed refinement changed in place after a
    /// <see cref="TextStyle()"/> call is not seen until the next push at or below its depth.</summary>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="style">The refinement; null or empty pushes nothing.</param>
    /// <param name="f">Runs once; the refinement is popped when it returns or throws.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public R WithTextStyle<R>(TextStyleRefinement? style, Func<R> f)
    {
        _core.CheckThread("Window.WithTextStyle");
        using var scope = PushTextStyleScope(style);
        return f();
    }

    /// <summary>Line height (logical px) of the current text style; used e.g. to convert line-based wheel deltas.</summary>
    /// <exception cref="InvalidOperationException">Read off the UI thread.</exception>
    public float LineHeight => TextStyle().LineHeightPx(RemSize);

    /// <summary>Current element opacity (product of ancestors' opacity).</summary>
    public float ElementOpacity => _opacityStack.Count > 0 ? _opacityStack[^1] : 1f;
    /// <summary>Runs f with the paint opacity multiplied by opacity (null leaves it unchanged).</summary>
    /// <param name="opacity">A factor clamped to 0..1, multiplied into <see cref="ElementOpacity"/>; null leaves it unchanged.</param>
    /// <param name="f">Runs once; the opacity is restored when it returns or throws.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WithElementOpacity(float? opacity, Action f)
    {
        _core.CheckThread("Window.WithElementOpacity");
        using var scope = PushElementOpacityScope(opacity);
        f();
    }

    // ---------------- paint APIs (emit device-pixel primitives) ----------------
    Bounds DeviceMask => ContentMask.Scale(_scale);
    /// <summary>The content mask in device pixels, for text paint that skips lines outside it.</summary>
    internal Bounds TextDeviceMask() { _core.CheckThread("Window.PaintGlyph"); return DeviceMask; }
    Rgba Fade(Rgba c) { var o = ElementOpacity; return o >= 1 ? c : c with { A = c.A * o }; }
    // Device form of a background: element opacity applied, pattern sizes (Stop0/Stop1 of PatternSlash/Checkerboard) scaled to device px.
    Background Fade(Background b)
    {
        if (b.IsPattern && _scale != 1) b = b with { Stop0 = b.Stop0 * _scale, Stop1 = b.Stop1 * _scale };
        var o = ElementOpacity;
        return o >= 1 ? b : b with { Color0 = b.Color0 with { A = b.Color0.A * o }, Color1 = b.Color1 with { A = b.Color1.A * o } };
    }

    /// <summary>Paints a rounded rectangle with optional border.</summary>
    /// <remarks>Clipped to <see cref="ContentMask"/>; colors are multiplied by <see cref="ElementOpacity"/>.</remarks>
    /// <param name="q">The quad in logical pixels, window coordinates.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintQuad(PaintQuad q)
    {
        _core.CheckThread("Window.PaintQuad");
        RequirePaintPhase(nameof(PaintQuad));
        _scene.Insert(new Quad
        {
            Bounds = q.Bounds.Scale(_scale),
            ContentMask = DeviceMask,
            Background = Fade(q.Background),
            BorderColor = Fade(q.BorderColor),
            CornerRadii = q.CornerRadii.Scale(_scale),
            BorderWidths = q.BorderWidths.Scale(_scale),
            BorderStyle = q.BorderStyle,
        });
    }

    /// <summary>
    /// Fills a path (GPUI: paint_path) with color, clipped to the current content mask, with the current element
    /// opacity. Call from paint. Non-zero winding fill; see <see cref="PathBuilder"/>.
    /// </summary>
    /// <param name="path">The path in logical pixels, window coordinates; fewer than 3 vertices paints nothing.</param>
    /// <param name="color">The fill.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintPath(PathBuilder path, Background color)
    {
        _core.CheckThread("Window.PaintPath");
        RequirePaintPhase(nameof(PaintPath));
        var src = path.Vertices;
        if (src.Count < 3) return;
        Span<PathVertex> buf = src.Count <= 1024 ? stackalloc PathVertex[src.Count] : new PathVertex[src.Count];
        for (int i = 0; i < src.Count; i++) buf[i] = new PathVertex(new Point(src[i].Xy.X * _scale, src[i].Xy.Y * _scale), src[i].St);
        _scene.Insert(new PathPrimitive { ContentMask = DeviceMask, Color = Fade(color) }, buf);
    }

    // One enum compare per paint call; the throw lives in a separate method so this one stays small enough to inline.
    void RequirePaintPhase(string operation)
    {
        if (_phase != FramePhase.Paint) ThrowOutsidePaint(operation);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    void ThrowOutsidePaint(string operation) =>
        throw new InvalidOperationException($"Window.{operation} was called during {_phase}, but paint calls write into the scene being " +
            "painted and are only valid in the paint phase. Fix: call it from an element's Paint or a Canvas paint callback.");

    /// <summary>Paints box shadows for a rounded rectangle (GPUI: paint_shadows).</summary>
    /// <param name="bounds">The shadow-casting rectangle in logical pixels, window coordinates.</param>
    /// <param name="cornerRadii">Its corner radii in logical pixels.</param>
    /// <param name="shadows">The shadows; inset entries are skipped (see <see cref="PaintInsetShadows"/>).</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintShadows(Bounds bounds, Corners cornerRadii, IReadOnlyList<BoxShadow> shadows)
    {
        _core.CheckThread("Window.PaintShadows");
        RequirePaintPhase(nameof(PaintShadows));
        for (int i = 0; i < shadows.Count; i++)   // an index loop: foreach over the interface allocates an enumerator
        {
            var s = shadows[i];
            if (s.Inset) continue; // painted after the background by PaintInsetShadows
            var b = bounds.Offset(s.Offset);
            b = new Bounds(b.Left - s.SpreadRadius, b.Top - s.SpreadRadius, MathF.Max(0, b.Width + 2 * s.SpreadRadius), MathF.Max(0, b.Height + 2 * s.SpreadRadius));
            _scene.Insert(new Shadow
            {
                Bounds = b.Scale(_scale),
                CornerRadii = cornerRadii.Scale(_scale),
                BlurRadius = s.BlurRadius * _scale,
                ContentMask = DeviceMask,
                Color = Fade(s.Color),
            });
        }
    }

    /// <summary>
    /// Paints the inset entries of shadows inside the rounded rect bounds/cornerRadii (GPUI: paint_inset_shadows). Call it after the
    /// element's background and before its children and border. Drop (non-inset) entries are ignored here. The hole is bounds offset by the
    /// shadow offset and shrunk by its spread; its radii shrink by the spread (never below 0). Each shadow is one <see cref="InsetShadow"/>.
    /// </summary>
    /// <param name="bounds">The element's rectangle in logical pixels, window coordinates.</param>
    /// <param name="cornerRadii">Its corner radii in logical pixels.</param>
    /// <param name="shadows">The shadows; non-inset and fully transparent entries are skipped.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintInsetShadows(Bounds bounds, Corners cornerRadii, IReadOnlyList<BoxShadow> shadows)
    {
        _core.CheckThread("Window.PaintInsetShadows");
        RequirePaintPhase(nameof(PaintInsetShadows));
        for (int i = 0; i < shadows.Count; i++)
        {
            var s = shadows[i];
            if (!s.Inset || s.Color.A <= 0) continue;
            var h = bounds.Offset(s.Offset);
            h = new Bounds(h.Left + s.SpreadRadius, h.Top + s.SpreadRadius, MathF.Max(0, h.Width - 2 * s.SpreadRadius), MathF.Max(0, h.Height - 2 * s.SpreadRadius));
            var hr = new Corners(MathF.Max(0, cornerRadii.TopLeft - s.SpreadRadius), MathF.Max(0, cornerRadii.TopRight - s.SpreadRadius),
                MathF.Max(0, cornerRadii.BottomRight - s.SpreadRadius), MathF.Max(0, cornerRadii.BottomLeft - s.SpreadRadius));
            _scene.Insert(new InsetShadow
            {
                Bounds = bounds.Scale(_scale),
                CornerRadii = cornerRadii.Scale(_scale),
                BlurRadius = s.BlurRadius * _scale,
                ContentMask = DeviceMask,
                Color = Fade(s.Color),
                HoleBounds = h.Scale(_scale),
                HoleCornerRadii = hr.Scale(_scale),
            });
        }
    }

    /// <summary>Paints an underline starting at origin (top-left of the line stroke), width logical px.</summary>
    /// <param name="origin">The stroke's top-left in logical pixels, window coordinates.</param>
    /// <param name="width">The line's length in logical pixels.</param>
    /// <param name="style">Thickness, wavy and an optional color that overrides <paramref name="color"/>.</param>
    /// <param name="color">The color used when <paramref name="style"/> has none.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintUnderline(Point origin, float width, UnderlineStyle style, Rgba color)
    {
        _core.CheckThread("Window.PaintUnderline");
        RequirePaintPhase(nameof(PaintUnderline));
        float t = style.Thickness;
        float h = style.Wavy ? t * 3 : t;
        _scene.Insert(new Underline
        {
            Bounds = new Bounds(origin, new Size(width, h)).Scale(_scale),
            ContentMask = DeviceMask,
            Color = Fade(style.Color ?? color),
            Thickness = t * _scale,
            Wavy = style.Wavy ? 1u : 0u,
        });
    }

    /// <summary>Paints a strikethrough line starting at origin, width logical px.</summary>
    /// <param name="origin">The stroke's top-left in logical pixels, window coordinates.</param>
    /// <param name="width">The line's length in logical pixels.</param>
    /// <param name="style">Thickness and an optional color that overrides <paramref name="color"/>.</param>
    /// <param name="color">The color used when <paramref name="style"/> has none.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintStrikethrough(Point origin, float width, StrikethroughStyle style, Rgba color)
    {
        _core.CheckThread("Window.PaintStrikethrough");
        RequirePaintPhase(nameof(PaintStrikethrough));
        _scene.Insert(new Underline
        {
            Bounds = new Bounds(origin, new Size(width, style.Thickness)).Scale(_scale),
            ContentMask = DeviceMask,
            Color = Fade(style.Color ?? color),
            Thickness = style.Thickness * _scale,
        });
    }

    /// <summary>Number of horizontal subpixel glyph variants (GPUI: SUBPIXEL_VARIANTS_X).</summary>
    internal const int SubpixelVariants = 4;

    /// <summary>Paints a monochrome glyph whose baseline origin is at origin (logical px), rasterized via the atlas.</summary>
    /// <param name="origin">The baseline origin in logical pixels, window coordinates.</param>
    /// <param name="font">The font, from the window's <see cref="TextSystem"/>.</param>
    /// <param name="glyph">The glyph in that font.</param>
    /// <param name="fontSize">The font size in logical pixels.</param>
    /// <param name="color">The glyph color, multiplied by <see cref="ElementOpacity"/>.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintGlyph(Point origin, FontId font, GlyphId glyph, float fontSize, Rgba color)
        => PaintGlyph(BeginGlyphRun(), origin, font, glyph, fontSize, color, out _);

    /// <summary>Paints a color (emoji) glyph whose baseline origin is at origin (logical px).</summary>
    /// <param name="origin">The baseline origin in logical pixels, window coordinates.</param>
    /// <param name="font">The font, from the window's <see cref="TextSystem"/>.</param>
    /// <param name="glyph">The glyph in that font.</param>
    /// <param name="fontSize">The font size in logical pixels.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase (during render, layout or
    /// prepaint, or outside a frame).</exception>
    public void PaintEmoji(Point origin, FontId font, GlyphId glyph, float fontSize)
    {
        // Named guards first, so a misuse reports PaintEmoji rather than the shared glyph-run entry point.
        _core.CheckThread("Window.PaintEmoji");
        RequirePaintPhase(nameof(PaintEmoji));
        PaintEmoji(BeginGlyphRun(), origin, font, glyph, fontSize, out _);
    }

    /// <summary>What PaintGlyph and PaintEmoji read from the window, read once for the glyphs of one text line segment.</summary>
    internal readonly struct GlyphRun(TextSystem text, IPlatformAtlas atlas, Bounds mask, float opacity, float scale)
    {
        internal readonly TextSystem Text = text;
        internal readonly IPlatformAtlas Atlas = atlas;
        /// <summary>The content mask in device pixels.</summary>
        internal readonly Bounds Mask = mask;
        internal readonly float Opacity = opacity;
        internal readonly float Scale = scale;
    }

    /// <summary>Starts painting the glyphs of a text line segment (one thread check for all of them).</summary>
    internal GlyphRun BeginGlyphRun()
    {
        _core.CheckThread("Window.PaintGlyph");
        RequirePaintPhase(nameof(PaintGlyph));
        return new(_core.TextSystem, PlatformWindow.SpriteAtlas, DeviceMask, ElementOpacity, _scale);
    }

    /// <summary>
    /// PaintGlyph with the window state of run. A sprite the scene would drop (outside the mask) skips the atlas lookup.
    /// raster is the glyph's raster in device pixels (empty when it has none), whether or not it was inserted.
    /// </summary>
    internal void PaintGlyph(in GlyphRun run, Point origin, FontId font, GlyphId glyph, float fontSize, Rgba color, out Bounds raster)
    {
        var o = origin * run.Scale;
        float fx = MathF.Floor(o.X), fy = MathF.Floor(o.Y);
        byte sx = (byte)Math.Clamp((int)((o.X - fx) * SubpixelVariants), 0, SubpixelVariants - 1);
        var p = new RenderGlyphParams(font, glyph, fontSize, sx, 0, run.Scale, false);
        var (rb, build) = run.Text.Raster(p);
        raster = default;
        if (rb.Width <= 0 || rb.Height <= 0) return;
        raster = new Bounds(fx + rb.X, fy + rb.Y, rb.Width, rb.Height);
        if (!raster.Intersects(run.Mask)) return;
        var tile = run.Atlas.GetOrInsertWith(new AtlasKey(AtlasTextureKind.Monochrome, p), build);
        if (tile is not { } t) return;
        _scene.Insert(new MonochromeSprite
        {
            Bounds = raster,
            ContentMask = run.Mask,
            Color = run.Opacity >= 1 ? color : color with { A = color.A * run.Opacity },
            Tile = t,
        });
    }

    /// <summary>PaintEmoji with the window state of run; see the PaintGlyph overload with a run.</summary>
    internal void PaintEmoji(in GlyphRun run, Point origin, FontId font, GlyphId glyph, float fontSize, out Bounds raster)
    {
        var o = origin * run.Scale;
        float fx = MathF.Floor(o.X), fy = MathF.Floor(o.Y);
        var p = new RenderGlyphParams(font, glyph, fontSize, 0, 0, run.Scale, true);
        var (rb, build) = run.Text.Raster(p);
        raster = default;
        if (rb.Width <= 0 || rb.Height <= 0) return;
        raster = new Bounds(fx + rb.X, fy + rb.Y, rb.Width, rb.Height);
        if (!raster.Intersects(run.Mask)) return;
        var tile = run.Atlas.GetOrInsertWith(new AtlasKey(AtlasTextureKind.Polychrome, p), build);
        if (tile is not { } t) return;
        _scene.Insert(new PolychromeSprite
        {
            Bounds = raster,
            ContentMask = run.Mask,
            Opacity = run.Opacity,
            Tile = t,
        });
    }
}

/// <summary>Per-window frame counters (tests/benchmarks). Layout and paint invalidation are distinct: a paint-only frame
/// (Window.RefreshPaint, scroll offset changes) increments PaintPasses but not RenderPasses/LayoutPasses.</summary>
public sealed partial class WindowDiagnostics
{
    /// <summary>Frames presented to the platform.</summary>
    public long Frames { get; internal set; }
    /// <summary>Times the root view was rendered (full frames).</summary>
    public long RenderPasses { get; internal set; }
    /// <summary>Times the window's layout tree was computed from scratch.</summary>
    public long LayoutPasses { get; internal set; }
    /// <summary>Full frames whose layout tree matched the previous frame, so the previous layout was reused instead of a layout
    /// pass (Gpx extension; only trees whose measured nodes all pass a reuse key, see Window.RequestMeasuredLayout).</summary>
    public long LayoutReuses { get; internal set; }
    /// <summary>Times prepaint + paint ran (every frame).</summary>
    public long PaintPasses { get; internal set; }
    /// <summary>Frames that reused the previous layout.</summary>
    public long PaintOnlyFrames { get; internal set; }
    /// <summary>Frame requests with pending work that waited for the window's frame-rate limit (see Window.MinimumFrameInterval).</summary>
    public long ThrottledFrames { get; internal set; }
    /// <summary>Layout nodes in the last full frame (including nested roots such as list items).</summary>
    public int LayoutNodes { get; internal set; }
    /// <summary>Element states (WithElementState entries) kept after the last frame. Bounded by what is on screen: states of
    /// elements not drawn in a frame are dropped (a 100k-row list keeps only the visible rows' state).</summary>
    public int ElementStates { get; internal set; }
    /// <inheritdoc/>
    public override string ToString() => $"frames={Frames} render={RenderPasses} layout={LayoutPasses} paint={PaintPasses} paintOnly={PaintOnlyFrames} nodes={LayoutNodes}";
}

/// <summary>Type-erased window handle (GPUI: AnyWindowHandle). Equal handles refer to the same window.</summary>
public class AnyWindowHandle
{
    internal AnyWindowHandle(Window window) { Window = window; }
    /// <summary>The window (check <see cref="IsOpen"/> before using it after awaits).</summary>
    public Window Window { get; }
    /// <summary>The window's id.</summary>
    public WindowId Id => Window.Id;
    /// <summary>False after the window closed.</summary>
    public bool IsOpen => !Window.IsClosed;
    /// <summary>The root view's entity type.</summary>
    public Type? RootViewType => Window.Root?.Entity.EntityType;
    /// <summary>Returns a typed handle if the root view is a V (GPUI: downcast), else null.</summary>
    /// <typeparam name="V">The expected root view type.</typeparam>
    /// <returns>The window's <see cref="WindowHandle{V}"/>, or null when its root view is another type.</returns>
    public WindowHandle<V>? Downcast<V>() where V : class, IRender<V> => Window.Handle as WindowHandle<V>;
    /// <summary>Runs f with the window (GPUI: AnyWindowHandle::update). Throws with a fix if the window closed.</summary>
    /// <remarks>f runs inside an update: effects it queues run when it returns, and an observer's exception propagates from
    /// this call.</remarks>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="cx">The context of the application that opened the window.</param>
    /// <param name="f">Called once, synchronously, with the window and <paramref name="cx"/>.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another
    /// application, or the window is closed.</exception>
    public R Update<R>(App cx, Func<Window, App, R> f)
    {
        Window.CheckApp(cx);
        cx.Core.CheckThread("Window.Update");
        if (Window.IsClosed) throw new InvalidOperationException($"window {Id.Value} is closed. Fix: check handle.IsOpen (or keep the handle only while the window lives, e.g. via cx.OnWindowClosed).");
        return cx.Core.Batch(() => f(Window, cx));
    }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Task Update(App cx, Func<Window, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Runs f with the window; see <see cref="Update{R}"/>.</summary>
    /// <param name="cx">The context of the application that opened the window.</param>
    /// <param name="f">Called once, synchronously, with the window and <paramref name="cx"/>.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another
    /// application, or the window is closed.</exception>
    public void Update(App cx, Action<Window, App> f) => Update<bool>(cx, (w, c) => { f(w, c); return true; });
    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is AnyWindowHandle h && h.Window == Window;
    /// <inheritdoc/>
    public override int GetHashCode() => Window.GetHashCode();
}

/// <summary>Typed handle to a window whose root view is V (GPUI: WindowHandle&lt;V&gt;).</summary>
public sealed class WindowHandle<V> : AnyWindowHandle where V : class, IRender<V>
{
    const string TypedUpdateArguments = "WindowHandle<V>.Update takes (view, window, cx). For window-only updates, call Update on an AnyWindowHandle. " + SynchronousCallback.UseSpawn;

    /// <summary>Rejects accidental window-only updates on a typed handle.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(TypedUpdateArguments, error: true)]
    public new void Update(App cx, Action<Window, App> f) => throw new NotSupportedException(TypedUpdateArguments);

    /// <summary>Rejects accidental window-only updates on a typed handle.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(TypedUpdateArguments, error: true)]
    public new R Update<R>(App cx, Func<Window, App, R> f) => throw new NotSupportedException(TypedUpdateArguments);

    /// <summary>Rejects accidental window-only updates on a typed handle.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(TypedUpdateArguments, error: true)]
    public new Task Update(App cx, Func<Window, App, ValueTask> f) => throw new NotSupportedException(TypedUpdateArguments);

    internal WindowHandle(Window window, Entity<V> root) : base(window) { RootView = root; }
    /// <summary>The root view of the window.</summary>
    public Entity<V> RootView { get; }
    /// <summary>Updates the root view with access to the window.</summary>
    /// <remarks>An <see cref="Entity{T}.Update{R}(App, Func{T, Context{T}, R})"/> of <see cref="RootView"/>: the same lease,
    /// effect flushing and exceptions apply.</remarks>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="cx">The context of the application that opened the window.</param>
    /// <param name="f">Called once, synchronously, with the root view's state, the window and the root view's context.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="EntityAlreadyBorrowedException">The root view is already being updated.</exception>
    /// <exception cref="EntityReleasedException">The root view was released while the window is still open (the window closes
    /// right after, from a deferred effect).</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another
    /// application, or the window is closed.</exception>
    public R Update<R>(App cx, Func<V, Window, Context<V>, R> f)
    {
        Window.CheckApp(cx);
        if (Window.IsClosed) throw new InvalidOperationException($"window {Id.Value} is closed. Fix: check handle.IsOpen before updating it.");
        return RootView.Update(cx, (v, c) => f(v, Window, c));
    }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Task Update(App cx, Func<V, Window, Context<V>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Updates the root view with the window and a context for it.</summary>
    /// <param name="cx">The context of the application that opened the window.</param>
    /// <param name="f">Called once, synchronously, with the root view's state, the window and the root view's context.</param>
    /// <exception cref="EntityAlreadyBorrowedException">The root view is already being updated.</exception>
    /// <exception cref="EntityReleasedException">The root view was released while the window is still open (the window closes
    /// right after, from a deferred effect).</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another
    /// application, or the window is closed.</exception>
    public void Update(App cx, Action<V, Window, Context<V>> f) => Update<bool>(cx, (v, w, c) => { f(v, w, c); return true; });
    /// <summary>Reads the root view.</summary>
    /// <param name="cx">The context of the application that opened the window.</param>
    /// <returns>The root view's state object (see <see cref="Entity{T}.Read(App)"/>).</returns>
    /// <exception cref="EntityReleasedException">The root view was released (closing the window releases it).</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The root view is being updated.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public V Read(App cx)
    {
        Window.CheckApp(cx);
        return RootView.Read(cx);
    }
}
