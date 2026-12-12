// Mouse/keyboard dispatch, hitboxes, cursor, IME bridge registration.
// Behavior mirrors gpui/src/window.rs (dispatch_event, dispatch_mouse_event, dispatch_key_event, insert_hitbox,
// set_cursor_style, handle_input) and gpui/src/key_dispatch.rs.
namespace Gpx;

// Callback is what Dispatch gets back: the user's delegate (OnMouseEvent), or the per-paint state of a static handler.
internal readonly record struct MouseListener(object Callback,
    Action<object, PlatformInput, DispatchPhase, Window, App> Dispatch, bool Moves)
{
    public void Invoke(PlatformInput input, DispatchPhase phase, Window window, App app) => Dispatch(Callback, input, phase, window, app);
}

internal sealed class MouseListenerList : List<MouseListener>
{
    public readonly List<MouseListener> Moves = [];
    public int Dispatches;
    public bool Detached;

    public new void Add(MouseListener listener)
    {
        base.Add(listener);
        if (listener.Moves) Moves.Add(listener);
    }

    public new void Clear()
    {
        base.Clear();
        Moves.Clear();
    }
}

internal readonly record struct HoverWatch(HitboxId Id, bool Hovered, bool IgnoreKeyboard, PaintInput? Input,
    InteractiveElementState? State = null, bool Group = false, bool AffectsLayout = false);

internal readonly record struct VisibleHitbox(HitboxId Id, HitboxBehavior Behavior, Bounds Bounds);

/// <summary>Per-frame input registrations (GPUI: the input-related parts of Frame).</summary>
internal sealed class InputFrame
{
    public readonly List<Hitbox> Hitboxes = [];
    public MouseListenerList MouseListeners = new();
    public readonly DispatchTree Dispatch = new();
    public readonly TabStopMap TabStops = new();
    public readonly List<InputNodeInfo> Nodes = [];
    public readonly Dictionary<HitboxId, GlobalElementId> HitboxOwners = [];
    public readonly Dictionary<FocusId, GlobalElementId> FocusOwners = [];
    /// <summary>Focus handles tracked by an element marked .AriaSecure() (password fields) in this frame.</summary>
    public readonly HashSet<FocusId> SecureFocus = [];
    public readonly List<(HitboxId? Hitbox, CursorStyle Style)> Cursors = [];
    public readonly List<HoverWatch> HoverWatches = [];
    public PlatformInputHandler? InputHandler;
    public FocusHandle? Focus;   // the focused handle if it was painted in this frame
    public bool WindowActive;

    public void Clear()
    {
        Hitboxes.Clear(); MouseListeners.Clear(); Dispatch.Clear(); TabStops.Clear(); Cursors.Clear(); HoverWatches.Clear(); Nodes.Clear(); HitboxOwners.Clear(); FocusOwners.Clear(); SecureFocus.Clear();
        InputHandler = null; Focus = null;
    }
}

public sealed partial class Window
{
    InputFrame _renderedInput = new();
    InputFrame _nextInput = new();
    HitTest _mouseHitTest = new();
    HitTest _mouseHitTestScratch = new();
    readonly List<VisibleHitbox> _visibleHitboxes = [];
    readonly Dictionary<HitboxId, int> _hoverWatchHeads = [];
    readonly List<int> _hoverWatchLinks = [];
    HashSet<HitboxId> _activeHoverWatches = [], _nextActiveHoverWatches = [];
    readonly Stack<MouseListenerList> _recycledMouseListeners = new();
    bool _hitTestStale;
    bool _mouseExited;
    bool _inFrame;
    int _inputWalks;
    ulong _nextHitboxId = 1;
    Point _mousePosition;
    Modifiers _modifiers;
    HitboxId? _capturedHitbox;
    bool _lastInputWasKeyboard;
    bool _defaultPrevented;
    CursorStyle? _lastCursor;
    PendingKeystrokes? _pending;
    int _pendingGeneration;
    /// <summary>How long a partial multi-keystroke binding waits for the next key (GPUI: 1 s).</summary>
    static readonly TimeSpan PendingInputTimeout = TimeSpan.FromSeconds(1);

    sealed class PendingKeystrokes
    {
        public List<Keystroke> Keystrokes = [];
        public FocusId? Focus;
    }

    /// <summary>Mouse position in window logical pixels, as of the last mouse event.</summary>
    public Point MousePosition => _mousePosition;
    /// <summary>Current modifier state, as of the last input event.</summary>
    public Modifiers Modifiers => _modifiers;
    /// <summary>True when the most recent input was a key press (hover is suppressed, focus-visible styles apply).</summary>
    public bool LastInputWasKeyboard => _lastInputWasKeyboard;
    /// <summary>True when a multi-keystroke binding is waiting for more keys.</summary>
    public bool HasPendingKeystrokes => _pending is not null;
    /// <summary>Keystrokes typed so far of a pending multi-stroke binding (empty when none).</summary>
    internal IReadOnlyList<Keystroke> PendingKeystrokeList => _pending?.Keystrokes ?? (IReadOnlyList<Keystroke>)[];

    // ---------------------------------------------------------------- frame hooks (called by Draw)

    internal void InputBeginFrame()
    {
        RecordResizeIfChanged();
        Accessibility.BeginFrame();
        _nextInput.Clear();
        _inFrame = true;
        _hitTestStale = true;
    }

    internal void PushDispatchNode() => _nextInput.Dispatch.PushNode();

    /// <summary>Opens the system character palette (emoji and symbols); the chosen text arrives through the focused element's
    /// text input handler like an IME commit (GPUI: Window::show_character_palette).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void ShowCharacterPalette() { _core.CheckThread("Window.ShowCharacterPalette"); PlatformWindow.ShowCharacterPalette(); }

    internal void SetDispatchNodeElementId(GlobalElementId id) => _nextInput.Dispatch.Active.ElementId ??= id;

    /// <summary>
    /// Root-to-focused path of the last rendered frame (for inspectors): for each dispatch node on the path that has an element id
    /// or a key context, its GlobalElementId and key context text. Empty when nothing is focused and no node has an id.
    /// </summary>
    public IReadOnlyList<(GlobalElementId? Id, string? KeyContext)> FocusPath
    {
        get
        {
            var tree = _renderedInput.Dispatch;
            var list = new List<(GlobalElementId?, string?)>();
            foreach (var n in tree.DispatchPath(FocusNode()))
            {
                var node = tree.Node(n);
                var ctx = node.Context?.ToString();
                if (node.ElementId is not null || !string.IsNullOrEmpty(ctx)) list.Add((node.ElementId, string.IsNullOrEmpty(ctx) ? null : ctx));
            }
            return list;
        }
    }

    /// <summary>
    /// Sees every platform input event for this window before dispatch (e.g. an inspector's pick mode). Return true to consume
    /// the event: no element listener, key binding or text input sees it. Null (the default) costs nothing.
    /// </summary>
    public Func<PlatformInput, Window, App, bool>? InputInterceptor
    {
        get;
        set { _core.CheckThread("Window.InputInterceptor"); field = value; }
    }
    internal void PopDispatchNode() => _nextInput.Dispatch.PopNode();

    void InputEndFrame(ref CallbackErrors focusErrors)
    {
        var cx = _core.Root;
        PaintActiveDrag(cx);
        if (IsClosed) return;
        PaintTooltip(cx);
        if (IsClosed) return;
        _groupHitboxes.Clear();
        var prevPath = FocusPathOf(_renderedInput);
        _nextInput.WindowActive = _windowActive;
        if (_focus is { } f && _nextInput.Dispatch.FocusableNode(f.Id) is not null) _nextInput.Focus = f;
        (_renderedInput, _nextInput) = (_nextInput, _renderedInput);
        if (_nextInput.MouseListeners.Dispatches > 0)
        {
            _nextInput.MouseListeners.Detached = true;
            _nextInput.MouseListeners = _recycledMouseListeners.TryPop(out var replacement) ? replacement : new();
        }
        _nextInput.Clear();
        _inFrame = false;
        IndexMouseInput();
        UpdateRenderedMouseHitTest(_mouseHitTest);
        _hitTestStale = false;
        PlatformWindow.SetInputHandler(_renderedInput.InputHandler);
        ResetCursorStyle(cx);
        Accessibility.EndFrame();
        if (IsClosed) return;
        var curPath = FocusPathOf(_renderedInput);
        FireFocusEvents(prevPath, curPath, cx, ref focusErrors);
    }

    void CloseInput()
    {
        ClearPendingKeystrokes();
        ClearClosedInput();
        var errors = new CallbackErrors();
        errors.Run(EndActiveDrag);
        errors.Run(CloseTooltip);
        errors.Run(() => PlatformWindow.OnInput = null);
        errors.Run(() => PlatformWindow.SetInputHandler(null));
        errors.ThrowPrimary();
    }

    void ClearClosedInput()
    {
        if (!IsClosed || _inputWalks != 0 || _phase != FramePhase.Idle || _inFrame) return;
        _renderedInput.Clear();
        _nextInput.Clear();
        _renderedInput.Dispatch.ReleasePool();
        _nextInput.Dispatch.ReleasePool();
        _recycledMouseListeners.Clear();
        _groupHitboxes.Clear();
        _focusListeners.Clear();
        _focus = null;
        _capturedHitbox = null;
        InputInterceptor = null;
    }

    void EndInputWalk()
    {
        _inputWalks--;
        ClearClosedInput();
        if (_frameRetryQueued && _core.UpdateDepth == 0) RequestDeferredFrame();
    }

    List<FocusHandle> FocusPathOf(InputFrame frame)
    {
        if (!frame.WindowActive || frame.Focus is null) return [];
        return frame.Dispatch.FocusPath(frame.Focus.Id);
    }

    HitTest CurrentHitTest()
    {
        if (_inFrame && _hitTestStale) { UpdateMouseHitTest(_mouseHitTest, _nextInput.Hitboxes); _hitTestStale = false; }
        return _mouseHitTest;
    }

    void UpdateMouseHitTest(HitTest result, List<Hitbox> hitboxes)
    {
        if (!_mouseExited) result.Update(hitboxes, _mousePosition);
        else { result.Ids.Clear(); result.HoverCount = 0; }
    }

    void IndexMouseInput()
    {
        _visibleHitboxes.Clear();
        foreach (var hitbox in _renderedInput.Hitboxes)
            _visibleHitboxes.Add(new(hitbox.Id, hitbox.Behavior, hitbox.VisibleBounds));

        _hoverWatchHeads.Clear();
        _hoverWatchLinks.Clear();
        _activeHoverWatches.Clear();
        var watches = _renderedInput.HoverWatches;
        for (int index = 0; index < watches.Count; index++) _hoverWatchLinks.Add(-1);
        for (int index = watches.Count - 1; index >= 0; index--)
        {
            var watch = watches[index];
            if (_hoverWatchHeads.TryGetValue(watch.Id, out int head)) _hoverWatchLinks[index] = head;
            _hoverWatchHeads[watch.Id] = index;
            if (watch.Hovered || watch.State is { } state && (watch.Group ? state.GroupHovered : state.Hovered))
                _activeHoverWatches.Add(watch.Id);
        }
    }

    void UpdateRenderedMouseHitTest(HitTest result)
    {
        var ids = result.Ids;
        ids.Clear();
        int hoverCount = -1;
        if (!_mouseExited)
        {
            var hitboxes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_visibleHitboxes);
            for (int index = hitboxes.Length - 1; index >= 0; index--)
            {
                ref readonly var hitbox = ref hitboxes[index];
                if (!hitbox.Bounds.Contains(_mousePosition)) continue;
                ids.Add(hitbox.Id);
                if (hoverCount < 0 && hitbox.Behavior == HitboxBehavior.BlockMouseExceptScroll) hoverCount = ids.Count;
                if (hitbox.Behavior == HitboxBehavior.BlockMouse) break;
            }
        }
        result.HoverCount = hoverCount < 0 ? ids.Count : hoverCount;
    }

    // ---------------------------------------------------------------- drag & drop, groups

    /// <summary>The drag in progress (started by an element's OnDrag), or null. Ends on the next mouse up.</summary>
    internal ActiveDrag? ActiveDrag { get; set; }
    /// <summary>True while a drag started by OnDrag is in progress.</summary>
    public bool HasActiveDrag => ActiveDrag is not null;
    AnyEntity? _ownedDragPreview;

    internal void StartDrag(ActiveDrag drag, bool ownsPreview)
    {
        if (IsClosed || ActiveDrag is not null)
        {
            if (ownsPreview) drag.View.Entity.Release(_core.Root);
            return;
        }
        if (drag.View.Entity.IsReleased)
        {
            drag = drag with { View = EmptyDragPreview.Create(_core.Root) };
            ownsPreview = true;
        }
        _ownedDragPreview = ownsPreview ? drag.View.Entity : null;
        ActiveDrag = drag;
        Refresh();
    }

    internal void EndActiveDrag()
    {
        if (ActiveDrag is null) return;
        var owned = _ownedDragPreview;
        _ownedDragPreview = null;
        ActiveDrag = null;
        if (!IsClosed) Refresh();
        owned?.Release(_core.Root);
    }

    // Each push gets a window-wide order, so a cached view can tell whether a group it resolved was pushed inside it.
    readonly Dictionary<string, List<(HitboxId Id, ulong Order)>> _groupHitboxes = [];
    ulong _groupOrder;
    internal void PushGroupHitbox(string group, HitboxId id)
    {
        if (!_groupHitboxes.TryGetValue(group, out var l)) _groupHitboxes[group] = l = [];
        l.Add((id, ++_groupOrder));
    }
    internal void PopGroupHitbox(string group) { if (_groupHitboxes.TryGetValue(group, out var l) && l.Count > 0) l.RemoveAt(l.Count - 1); }
    internal HitboxId? GroupHitbox(string group)
    {
        if (_groupHitboxes.TryGetValue(group, out var l) && l.Count > 0)
        {
            TrackGroupBinding(l[^1].Order);
            return l[^1].Id;
        }
        TrackGroupBinding(0);
        return null;
    }

    // Paints the drag preview on top of everything at the mouse position (GPUI draws the active drag after the root).
    void PaintActiveDrag(App cx)
    {
        if (ActiveDrag is not { } drag) return;
        if (drag.View.Entity.IsReleased)
        {
            EndActiveDrag();
            return;
        }
        var el = drag.View.IntoElement();
        el.PrepaintAsRoot(_mousePosition - drag.CursorOffset, AvailableSize.Definite(ViewportSize), this, cx);
        el.Paint(this, cx);
    }

    // ---------------------------------------------------------------- inspector data

    /// <summary>Collect <see cref="InputNodeInfo"/> for every interactive element each frame (on while an inspector is attached,
    /// or when set explicitly). Read the result with <see cref="InputSnapshot"/>.</summary>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public bool CollectInputNodes { get => _collectInputNodes || Inspector is not null; set { _core.CheckThread("Window.CollectInputNodes"); _collectInputNodes = value; } }
    bool _collectInputNodes;

    internal void RecordInputNode(InputNodeInfo node) => _nextInput.Nodes.Add(node);

    /// <summary>
    /// Input/focus state of the last drawn frame for inspectors: focus, dispatch path, keyboard modality, pending keystrokes,
    /// pointer capture, drag/tooltip, and per-element state (hover/active/focus/focus-visible/tab stop/key context/listeners).
    /// Per-element nodes are present only when <see cref="CollectInputNodes"/> was on during that frame. Join with the
    /// InspectorNode on <see cref="InputNodeInfo.Id"/> (GlobalElementId) or bounds.
    /// </summary>
    /// <returns>A new snapshot; later frames don't change it.</returns>
    public InputSnapshot InputSnapshot() => new(
        Focused: _focus?.Id,
        FocusRendered: _focus is not null && IsFocusRendered(_focus),
        DispatchPath: DescribeDispatchPath(),
        KeyboardModality: _lastInputWasKeyboard,
        PendingKeystrokes: PendingKeystrokeList.ToArray(),
        CapturedHitbox: _capturedHitbox,
        HoveredHitboxes: CurrentHitTest().Ids.Take(CurrentHitTest().HoverCount).ToArray(),
        MousePosition: _mousePosition,
        Cursor: CurrentCursorStyle,
        TabOrder: TabOrder.Select(f => f.Id).ToArray(),
        Dragging: ActiveDrag?.Value.GetType().Name,
        Tooltip: ActiveTooltip is not null,
        Nodes: _renderedInput.Nodes.ToArray());

    // ---------------------------------------------------------------- tooltips

    /// <summary>A tooltip being shown (GPUI: window tooltip_requests / ActiveTooltip).</summary>
    internal sealed record TooltipInfo(AnyView View, Point Anchor, object Owner);

    /// <summary>The tooltip on screen, or null.</summary>
    internal TooltipInfo? ActiveTooltip { get; private set; }
    List<InteractiveElementState>? _pendingTooltips;
    AnyEntity? _ownedTooltip;

    /// <summary>How long the mouse must rest on an element before its tooltip appears (GPUI: TOOLTIP_SHOW_DELAY, 500 ms).</summary>
    internal static TimeSpan TooltipDelay { get; set; } = TimeSpan.FromMilliseconds(500);
    /// <summary>How long a hoverable tooltip stays after the mouse left both its element and the tooltip (GPUI: HOVERABLE_TOOLTIP_HIDE_DELAY,
    /// 500 ms).</summary>
    internal static TimeSpan HoverableTooltipHideDelay { get; } = TimeSpan.FromMilliseconds(500);
    /// <summary>Where the tooltip was last painted in window pixels, or null if not painted.</summary>
    internal Bounds? TooltipBounds { get; private set; }
    internal bool IsMouseOverTooltip => ActiveTooltip is not null && TooltipBounds is { } b && b.Contains(_mousePosition);

    internal int ScheduleTooltipShow(InteractiveElementState owner)
    {
        (_pendingTooltips ??= []).Add(owner);
        owner.TooltipScheduled = true;
        return ++owner.TooltipGeneration;
    }

    internal void CancelTooltipShow(InteractiveElementState owner)
    {
        if (!owner.TooltipScheduled) return;
        owner.TooltipScheduled = false;
        _pendingTooltips?.Remove(owner);
    }

    static bool HasTooltipOwner(InputFrame frame, InteractiveElementState owner)
    {
        for (int index = frame.Hitboxes.Count - 1; index >= 0; index--)
            if (frame.Hitboxes[index].Id == owner.TooltipHitbox) return true;
        return false;
    }

    internal void ShowTooltip(Func<Window, App, AnyView> build, InteractiveElementState owner)
    {
        CancelTooltipShow(owner);
        if (ActiveDrag is not null || !HasTooltipOwner(_renderedInput, owner)
            || !IsHitboxHovered(owner.TooltipHitbox, ignoreKeyboardModality: false)) return;
        var cx = _core.Root;
        _core.Batch(() =>
        {
            HideTooltipNow(cx);
            var firstNewEntity = _core.NextEntityId;
            var view = build(this, cx);
            var entity = view.Entity;
            bool ownsView = ReferenceEquals(entity.Slot.Core, _core) && entity.Id.Value >= firstNewEntity;
            if (IsClosed || ActiveTooltip is not null || entity.IsReleased)
            {
                if (ownsView && ActiveTooltip?.View.EntityId != entity.Id) entity.Release(cx);
                return;
            }
            _ownedTooltip = ownsView ? entity : null;
            ActiveTooltip = new TooltipInfo(view, _mousePosition, owner);
            Refresh();
        });
    }

    internal void HideTooltip(object owner)
    {
        if (ActiveTooltip?.Owner != owner) return;
        HideTooltipNow(_core.Root);
        Refresh();
    }

    void HideTooltipNow(App cx)
    {
        if (ActiveTooltip?.Owner is InteractiveElementState owner) owner.TooltipHidePending = false;
        var owned = _ownedTooltip;
        _ownedTooltip = null;
        ActiveTooltip = null;
        TooltipBounds = null;
        owned?.Release(cx);
    }

    void CloseTooltip()
    {
        if (_pendingTooltips is { } pending)
        {
            foreach (var owner in pending) owner.TooltipScheduled = false;
            pending.Clear();
        }
        HideTooltipNow(_core.Root);
    }

    // Below-right of the anchor, flipped/clamped to stay inside the window.
    void PaintTooltip(App cx)
    {
        if (_pendingTooltips is { } pending)
            for (int index = pending.Count - 1; index >= 0; index--)
            {
                var owner = pending[index];
                if (ActiveDrag is null && HasTooltipOwner(_nextInput, owner)) continue;
                owner.TooltipScheduled = false;
                pending.RemoveAt(index);
            }
        if (ActiveTooltip is not { } t) return;
        if (ActiveDrag is not null || t.View.Entity.IsReleased
            || (t.Owner is InteractiveElementState ownerState && !HasTooltipOwner(_nextInput, ownerState)))
        {
            HideTooltipNow(cx);
            return;
        }
        var el = t.View.IntoElement();
        var size = el.LayoutAsRoot(AvailableSize.MaxContent, this, cx);
        var vp = ViewportSize;
        float x = t.Anchor.X + 4, y = t.Anchor.Y + 20;
        if (x + size.Width > vp.Width) x = MathF.Max(0, vp.Width - size.Width);
        if (y + size.Height > vp.Height) y = MathF.Max(0, t.Anchor.Y - size.Height - 4);
        TooltipBounds = new Bounds(new Point(x, y), size);
        el.PrepaintAt(new Point(x, y), this, cx);
        el.Paint(this, cx);
    }

    // ---------------------------------------------------------------- hitboxes / cursor

    // Registrations go into the frame being built. Outside a frame they land in a buffer the next frame clears first, so they
    // would be dropped without a trace. One bool test per registration.
    void RequireFrame(string operation)
    {
        if (!_inFrame) ThrowOutsideFrame(operation);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    static void ThrowOutsideFrame(string operation) =>
        throw new InvalidOperationException($"Window.{operation} was called outside a frame, so the registration would be dropped (the next frame " +
            "starts with none). Fix: call it from an element's Prepaint or Paint or a Canvas callback, or register through the element " +
            "methods (.OnKeyDown(...), .OnAction(...), .OnMouseMove(...)) in Render.");

    /// <summary>Registers a hitbox for the frame being drawn (call during prepaint). The current content mask clips it.</summary>
    /// <remarks>Hit testing and hover use the hitboxes of the last drawn frame; a hitbox lives for the frame it was inserted
    /// in.</remarks>
    /// <param name="bounds">The hit area in logical pixels, window coordinates.</param>
    /// <param name="behavior">How it affects the hitboxes behind it: no effect, or they are not hovered (and, for BlockMouse, get no scroll).</param>
    /// <returns>The hitbox, with a new id, its bounds and the current <see cref="ContentMask"/>.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public Hitbox InsertHitbox(Bounds bounds, HitboxBehavior behavior = HitboxBehavior.Normal)
    {
        _core.CheckThread("Window.InsertHitbox");
        RequireFrame(nameof(InsertHitbox));
        var h = new Hitbox(new HitboxId(_nextHitboxId++), bounds, ContentMask, behavior);
        _nextInput.Hitboxes.Add(h);
        _hitTestStale = true;
        return h;
    }

    internal bool IsHitboxHovered(HitboxId id, bool ignoreKeyboardModality, bool track = true)
    {
        bool hovered = _capturedHitbox == id || (ignoreKeyboardModality || !_lastInputWasKeyboard) && CurrentHitTest().Hovers(id);
        if (track && _inFrame && _phase == FramePhase.Paint && _inputDepth == 0)
        {
            PaintInput? input = null;
            if (_activePaintRecord is { } record)
            {
                input = record.HoverInput ??= new PaintInput();
                TrackPaintInput(input);
            }
            _nextInput.HoverWatches.Add(new(id, hovered, ignoreKeyboardModality, input));
        }
        return hovered;
    }

    internal void WatchHover(HitboxId id, InteractiveElementState? state, bool group, PaintInput input, bool affectsLayout)
    {
        TrackPaintInput(input);
        _nextInput.HoverWatches.Add(new(id, IsHitboxHovered(id, false, track: false), false, input, state, group, affectsLayout));
    }

    internal bool ShouldHitboxHandleScroll(HitboxId id) => CurrentHitTest().Contains(id);

    /// <summary>Sets the cursor shown while the mouse is over the hitbox (call during paint).</summary>
    /// <param name="style">The cursor.</param>
    /// <param name="hitbox">A hitbox of this frame; the cursor applies while it is hovered (or has captured the pointer).</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void SetCursorStyle(CursorStyle style, Hitbox hitbox) { _core.CheckThread("Window.SetCursorStyle"); RequireFrame(nameof(SetCursorStyle)); _nextInput.Cursors.Add((hitbox.Id, style)); }
    /// <summary>Sets the cursor for the whole window for this frame, overriding hitbox cursors painted before it.</summary>
    /// <param name="style">The cursor.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void SetWindowCursorStyle(CursorStyle style) { _core.CheckThread("Window.SetWindowCursorStyle"); RequireFrame(nameof(SetWindowCursorStyle)); _nextInput.Cursors.Add((null, style)); }

    void ResetCursorStyle(App cx)
    {
        CursorStyle style = CursorStyle.Arrow;
        var cursors = _renderedInput.Cursors;
        for (int i = cursors.Count - 1; i >= 0; i--)
        {
            var (hb, s) = cursors[i];
            if (hb is null) { style = s; break; }
            if (IsHitboxHovered(hb.Value, ignoreKeyboardModality: true)) { style = s; break; }
        }
        if (_lastCursor != style && _windowActive)
        {
            _lastCursor = style;
            cx.Backend.SetCursorStyle(style);
        }
    }

    /// <summary>The cursor style the rendered frame requests at the mouse position.</summary>
    public CursorStyle CurrentCursorStyle => _lastCursor ?? CursorStyle.Arrow;

    /// <summary>Routes all mouse events to this hitbox (it counts as hovered) until the next mouse up or ReleasePointer.</summary>
    /// <param name="id">The hitbox to capture to; it replaces any earlier capture.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void CapturePointer(HitboxId id) { _core.CheckThread("Window.CapturePointer"); _capturedHitbox = id; }
    /// <summary>Stops routing mouse events to the captured hitbox.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void ReleasePointer() { _core.CheckThread("Window.ReleasePointer"); _capturedHitbox = null; }

    // ---------------------------------------------------------------- listener registration (paint)

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnMouseEvent<TEvent>(Func<TEvent, DispatchPhase, Window, App, ValueTask> listener) where TEvent : PlatformInput
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Registers a mouse listener for the next frame. TEvent: MouseDownEvent, MouseUpEvent, MouseMoveEvent,
    /// MouseExitEvent or ScrollWheelEvent. Listeners run in Capture phase back-to-front, then Bubble front-to-back.</summary>
    /// <remarks>The listener is part of the frame being drawn and is replaced by the next frame's listeners.</remarks>
    /// <typeparam name="TEvent">The event type to listen for; other events are skipped.</typeparam>
    /// <param name="listener">Called with the event, the phase, this window and the app.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void OnMouseEvent<TEvent>(Action<TEvent, DispatchPhase, Window, App> listener) where TEvent : PlatformInput
    {
        _core.CheckThread("Window.OnMouseEvent");
        RequireFrame(nameof(OnMouseEvent));
        _nextInput.MouseListeners.Add(new(listener, static (callback, input, phase, window, app) =>
        {
            if (input is TEvent matched) ((Action<TEvent, DispatchPhase, Window, App>)callback)(matched, phase, window, app);
        }, typeof(TEvent) == typeof(MouseMoveEvent) || typeof(TEvent) == typeof(PlatformInput)));
    }

    /// <summary>Registers a static mouse handler for the next frame: dispatch passes state back and the handler checks the
    /// event type itself. TEvent only selects move-listener indexing, like <see cref="OnMouseEvent{TEvent}(Action{TEvent, DispatchPhase, Window, App})"/>.</summary>
    internal void OnMouseEvent<TEvent>(object state, Action<object, PlatformInput, DispatchPhase, Window, App> handler) where TEvent : PlatformInput
    {
        _core.CheckThread("Window.OnMouseEvent");
        _nextInput.MouseListeners.Add(new(state, handler, typeof(TEvent) == typeof(MouseMoveEvent) || typeof(TEvent) == typeof(PlatformInput)));
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnKeyEvent<TEvent>(Func<TEvent, DispatchPhase, Window, App, ValueTask> listener) where TEvent : PlatformInput
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Registers a key listener (KeyDownEvent / KeyUpEvent) on the current dispatch node.</summary>
    /// <remarks>It runs when focus is on this node or a descendant: Capture from the root down, then Bubble back up. The
    /// listener is part of the frame being drawn.</remarks>
    /// <typeparam name="TEvent">The event type to listen for; other events are skipped.</typeparam>
    /// <param name="listener">Called with the event, the phase, this window and the app.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void OnKeyEvent<TEvent>(Action<TEvent, DispatchPhase, Window, App> listener) where TEvent : PlatformInput
    {
        _core.CheckThread("Window.OnKeyEvent");
        RequireFrame(nameof(OnKeyEvent));
        _nextInput.Dispatch.OnKeyEvent((e, phase, w, cx) => { if (e is TEvent t) listener(t, phase, w, cx); });
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnModifiersChanged(Func<ModifiersChangedEvent, Window, App, ValueTask> listener)
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Registers a modifiers-changed listener on the current dispatch node (call during paint).</summary>
    /// <param name="listener">Called with the event, this window and the app.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void OnModifiersChanged(Action<ModifiersChangedEvent, Window, App> listener)
    {
        _core.CheckThread("Window.OnModifiersChanged");
        RequireFrame(nameof(OnModifiersChanged));
        _nextInput.Dispatch.OnModifiersChanged(listener);
    }

    /// <summary>Sets the key context of the current dispatch node (call during paint).</summary>
    /// <param name="context">The context key bindings' predicates match against when focus is on this node or a descendant.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void SetKeyContext(KeyContext context) { _core.CheckThread("Window.SetKeyContext"); RequireFrame(nameof(SetKeyContext)); _nextInput.Dispatch.SetKeyContext(context); }

    /// <summary>Associates the focus handle with the current dispatch node and inserts it into the tab order.</summary>
    /// <param name="handle">The handle; it joins Tab traversal only when <see cref="FocusHandle.IsTabStop"/> is set.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread or outside a frame, or <paramref name="cx"/> or
    /// <paramref name="handle"/> belongs to another application.</exception>
    public void SetFocusHandle(FocusHandle handle, App cx)
    {
        _core.CheckThread("Window.SetFocusHandle");
        CheckApp(cx);
        CheckFocusOwner(handle);
        RequireFrame(nameof(SetFocusHandle));
        _nextInput.Dispatch.SetFocus(handle);
        _nextInput.TabStops.Insert(handle);
    }

    internal void BeginTabGroup(int tabIndex) => _nextInput.TabStops.BeginGroup(tabIndex);
    internal void EndTabGroup() => _nextInput.TabStops.EndGroup();

    /// <summary>Registers the IME/text input handler for the focused element (call during paint).
    /// Ignored unless the handle is focused. The last registration in a frame wins.</summary>
    /// <param name="focusHandle">The element's focus handle.</param>
    /// <param name="handler">Receives text, IME composition and selection queries while the element is focused.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread or outside a frame, or <paramref name="cx"/> or
    /// <paramref name="focusHandle"/> belongs to another application.</exception>
    public void HandleInput(FocusHandle focusHandle, IElementInputHandler handler, App cx)
    {
        _core.CheckThread("Window.HandleInput");
        CheckApp(cx);
        RequireFrame(nameof(HandleInput));
        if (focusHandle.IsFocused(this)) _nextInput.InputHandler = new PlatformInputHandler(this, handler, _core.Root, focusHandle);
    }

    /// <summary>Marks a focus handle as belonging to a secure element (.AriaSecure()) for this frame (Interactivity paint).</summary>
    internal void MarkSecureFocus(FocusId id) => _nextInput.SecureFocus.Add(id);

    /// <summary>True when the element tracking this focus handle was marked .AriaSecure() in the last drawn frame.</summary>
    internal bool IsSecureFocusId(FocusId id) => _renderedInput.SecureFocus.Contains(id);

    /// <summary>True when keyboard input now goes to a secure (password) field: the focused element was marked .AriaSecure() in the
    /// last frame (Kit/Components TextInput.Secure does this), or the registered text input handler reports
    /// <see cref="IElementInputHandler.IsSecure"/>. The input recorder redacts that text always; platforms read the same answer
    /// through <see cref="IPlatformInputHandler.IsSecure"/> (e.g. macOS secure event input).</summary>
    public bool FocusIsSecure =>
        (_focus is { } f && IsSecureFocusId(f.Id)) || (_renderedInput.InputHandler is { } h && h.HandlerIsSecure);

    /// <summary>The input handler the platform currently talks to (null when no focused element accepts text).</summary>
    internal IPlatformInputHandler? CurrentInputHandler => _renderedInput.InputHandler;

    // ---------------------------------------------------------------- propagation

    /// <summary>Marks the event's default action as handled (e.g. a focusable parent should not take focus).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void PreventDefault() { _core.CheckThread("Window.PreventDefault"); _defaultPrevented = true; }
    /// <summary>True when a listener called PreventDefault for the current event.</summary>
    public bool DefaultPrevented => _defaultPrevented;

    // ---------------------------------------------------------------- dispatch entry (B wires IPlatformWindow.OnInput here)

    internal DispatchEventResult DispatchPlatformInput(PlatformInput e, App cx)
    {
        if (IsClosed) return new(Propagate: false, DefaultPrevented: true);
        _inputWalks++;
        try
        {
            if (InputInterceptor?.Invoke(e, this, cx) == true || IsClosed)
                return new(Propagate: false, DefaultPrevented: true);
            RecordInput(e);
            _inputDepth++;
            try { return DispatchPlatformInputCore(e, cx); }
            finally { _inputDepth--; }
        }
        finally { EndInputWalk(); }
    }

    DispatchEventResult DispatchPlatformInputCore(PlatformInput e, App cx)
    {
        bool wasKeyboard = _lastInputWasKeyboard;
        switch (e)
        {
            case KeyDownEvent: _lastInputWasKeyboard = true; break;
            case MouseMoveEvent or MouseDownEvent: _lastInputWasKeyboard = false; break;
        }
        if (wasKeyboard != _lastInputWasKeyboard) Refresh();

        cx.PropagateEvent = true;
        _defaultPrevented = false;

        switch (e)
        {
            case MouseMoveEvent mm: _mousePosition = mm.Position; _modifiers = mm.Modifiers; DispatchMouse(e, cx); break;
            case MouseDownEvent md: _mousePosition = md.Position; _modifiers = md.Modifiers; DispatchMouse(e, cx); break;
            case MouseUpEvent mu: _mousePosition = mu.Position; _modifiers = mu.Modifiers; DispatchMouse(e, cx); break;
            case MouseExitEvent mx: _modifiers = mx.Modifiers; DispatchMouse(e, cx); break;
            case ScrollWheelEvent sw: _mousePosition = sw.Position; _modifiers = sw.Modifiers; DispatchMouse(e, cx); break;
            case MousePressureEvent mp: _modifiers = mp.Modifiers; DispatchMouse(e, cx); break;
            case PinchEvent pe: _mousePosition = pe.Position; _modifiers = pe.Modifiers; DispatchMouse(e, cx); break;
            case FileDropEvent fd: return DispatchFileDrop(fd, cx);
            case ModifiersChangedEvent mc: _modifiers = mc.Modifiers; DispatchKey(e, cx); break;
            case KeyDownEvent kd: _modifiers = kd.Keystroke.Modifiers; DispatchKey(e, cx); break;
            case KeyUpEvent: DispatchKey(e, cx); break;
        }
        return new DispatchEventResult(!IsClosed && cx.PropagateEvent, IsClosed || _defaultPrevented);
    }

    void DispatchMouse(PlatformInput e, App cx)
    {
        _mouseExited = e is MouseExitEvent;
        UpdateRenderedMouseHitTest(_mouseHitTestScratch);
        (_mouseHitTest, _mouseHitTestScratch) = (_mouseHitTestScratch, _mouseHitTest);
        _hitTestStale = false;
        UpdateHoverWatches();

        var listeners = _renderedInput.MouseListeners;
        List<MouseListener> matching = e is MouseMoveEvent ? listeners.Moves : listeners;
        listeners.Dispatches++;
        try
        {
            // Capture: back to front (paint order).
            for (int index = 0; index < matching.Count; index++)
            {
                matching[index].Invoke(e, DispatchPhase.Capture, this, cx);
                if (IsClosed || !cx.PropagateEvent) break;
            }
            // Bubble: front to back.
            if (!IsClosed && cx.PropagateEvent)
                for (int index = matching.Count - 1; index >= 0; index--)
                {
                    matching[index].Invoke(e, DispatchPhase.Bubble, this, cx);
                    if (IsClosed || !cx.PropagateEvent) break;
                }
        }
        finally
        {
            if (--listeners.Dispatches == 0 && listeners.Detached)
            {
                listeners.Clear();
                listeners.Detached = false;
                _recycledMouseListeners.Push(listeners);
            }
        }
        if (IsClosed) return;
        if (ActiveDrag is not null)
        {
            if (e is MouseMoveEvent) Refresh();                       // preview follows the mouse
            else if (e is MouseUpEvent) EndActiveDrag();
        }
        if (e is MouseUpEvent && _capturedHitbox is not null)
        {
            _capturedHitbox = null;
            UpdateHoverWatches();
        }
        ResetCursorStyle(cx);
    }

    void UpdateHoverWatches()
    {
        var watches = _renderedInput.HoverWatches;
        bool repaint = false, layout = false;
        var hitTest = CurrentHitTest();
        _nextActiveHoverWatches.Clear();
        foreach (var id in _activeHoverWatches) Update(id);
        for (int index = 0; index < hitTest.HoverCount; index++)
        {
            var id = hitTest.Ids[index];
            if (!_activeHoverWatches.Contains(id)) Update(id);
        }
        if (_capturedHitbox is { } captured && !_activeHoverWatches.Contains(captured) && !hitTest.Hovers(captured))
            Update(captured);
        (_activeHoverWatches, _nextActiveHoverWatches) = (_nextActiveHoverWatches, _activeHoverWatches);
        if (layout || repaint && InspectorActive) RefreshInteractionLayout();
        else if (repaint) RefreshTrackedPaint();

        void Update(HitboxId id)
        {
            if (!_hoverWatchHeads.TryGetValue(id, out int index)) return;
            bool hit = hitTest.Hovers(id), captured = _capturedHitbox == id;
            for (; index >= 0; index = _hoverWatchLinks[index])
            {
                var watch = watches[index];
                bool hovered = captured || hit && (watch.IgnoreKeyboard || !_lastInputWasKeyboard);
                if (hovered) _nextActiveHoverWatches.Add(id);
                bool changed = watch.Hovered != hovered;
                if (watch.State is { } state)
                {
                    ref bool previous = ref (watch.Group ? ref state.GroupHovered : ref state.Hovered);
                    changed |= previous != hovered;
                    previous = hovered;
                }
                if (!changed) continue;
                watches[index] = watch with { Hovered = hovered };
                watch.Input?.Invalidate();
                repaint = true;
                layout |= watch.AffectsLayout;
            }
        }
    }

    int FocusNode()
    {
        var tree = _renderedInput.Dispatch;
        if (_focus is { } f && tree.FocusableNode(f.Id) is { } n) return n;
        return tree.UnfocusedTarget();
    }

    void DispatchKey(PlatformInput e, App cx)
    {
        int node = FocusNode();
        var tree = _renderedInput.Dispatch;
        var path = tree.DispatchPath(node);

        Keystroke? keystroke = e is KeyDownEvent kd ? kd.Keystroke : null;
        if (keystroke is null)
        {
            FinishKeyDispatch(e, path, cx);
            return;
        }

        var pending = _pending;
        _pending = null;
        if (pending is not null && pending.Focus != _focus?.Id) pending = null;
        var input = pending?.Keystrokes;
        var result = MatchKeys(input, keystroke, path);

        if (result.Replay is { Count: > 0 } replay)
        {
            ReplayKeys(replay, cx);
            if (IsClosed) return;
            cx.PropagateEvent = true;
        }

        if (result.Pending is { Count: > 0 } pendingInput)
        {
            _pending = new PendingKeystrokes { Keystrokes = pendingInput, Focus = _focus?.Id };
            int gen = ++_pendingGeneration;
            cx.Backend.Dispatcher.DispatchAfter(PendingInputTimeout, () => { if (gen == _pendingGeneration) FlushPendingInput(_core.Root); });
            cx.PropagateEvent = false;
            return;
        }
        _pendingGeneration++;

        if (result.Bindings is { } bindings)
            foreach (var b in bindings)
            {
                if (DispatchActionOnNode(node, b.Action, cx)) return;
                ReportUnhandledAction(b.Action);
                if (!cx.PropagateEvent) return;
            }
        if (result.Bindings is not { Count: > 0 } && result.Replay is not { Count: > 0 } && input is not { Count: > 0 })
            ReportUnmatchedKeystroke(keystroke);
        FinishKeyDispatch(e, path, cx);
        if (!IsClosed && cx.PropagateEvent && e is KeyDownEvent kdown) TabFallback(kdown.Keystroke, cx);
    }

    // Gpx convenience (GPUI leaves Tab to app bindings): an unhandled tab / shift-tab moves focus between tab stops.
    void TabFallback(Keystroke k, App cx)
    {
        if (k.Key != "tab" || k.Modifiers.Control || k.Modifiers.Alt || k.Modifiers.Platform || k.Modifiers.Function) return;
        if (k.Modifiers.Shift) FocusPrev(); else FocusNext();
        cx.PropagateEvent = false;
    }

    // A null part is empty.
    sealed class MatchResult
    {
        public List<Keystroke>? Pending;
        public List<KeyBinding>? Bindings;
        public List<(Keystroke Keystroke, List<KeyBinding> Bindings)>? Replay;
    }

    // Behavior mirrors gpui/src/key_dispatch.rs dispatch_key/replay_prefix: when a pending prefix stops matching,
    // the longest prefix that is itself bound is replayed and the rest is re-matched.
    MatchResult MatchKeys(List<Keystroke>? pendingInput, Keystroke keystroke, List<int> path)
    {
        var input = new List<Keystroke>((pendingInput?.Count ?? 0) + 1);
        if (pendingInput is not null) input.AddRange(pendingInput);
        input.Add(keystroke);
        var contexts = _renderedInput.Dispatch.ContextStack(path);
        var (bindings, isPending) = _core.Root.Keymap.BindingsForInputCore(input, contexts);
        if (isPending) return new MatchResult { Pending = input };
        if (bindings.Count > 0) return new MatchResult { Bindings = bindings };
        if (input.Count == 1) return new MatchResult();
        input.RemoveAt(input.Count - 1);
        var (suffix, replay) = ReplayPrefix(input, contexts);
        var r = MatchKeys(suffix, keystroke, path);
        if (r.Replay is not null) replay.AddRange(r.Replay);
        r.Replay = replay;
        return r;
    }

    (List<Keystroke> Suffix, List<(Keystroke, List<KeyBinding>)> Replay) ReplayPrefix(List<Keystroke> input, List<KeyContext> contexts)
    {
        var replay = new List<(Keystroke, List<KeyBinding>)>();
        for (int last = input.Count - 1; last >= 0; last--)
        {
            var (b, _) = _core.Root.Keymap.BindingsForInputCore(input.GetRange(0, last + 1), contexts);
            if (b.Count > 0)
            {
                replay.Add((input[last], b));
                return (input.GetRange(last + 1, input.Count - last - 1), replay);
            }
        }
        replay.Add((input[0], []));
        return (input.GetRange(1, input.Count - 1), replay);
    }

    void FlushPendingInput(App cx)
    {
        var p = _pending;
        if (p is null || p.Focus != _focus?.Id) { _pending = null; return; }
        _pending = null;
        var contexts = _renderedInput.Dispatch.ContextStack(_renderedInput.Dispatch.DispatchPath(FocusNode()));
        // Replay every pending keystroke: bound prefixes dispatch their action, the rest go to key listeners / text input.
        var replay = new List<(Keystroke, List<KeyBinding>)>();
        var rest = p.Keystrokes;
        while (rest.Count > 0)
        {
            var (suffix, r) = ReplayPrefix(rest, contexts);
            replay.AddRange(r);
            rest = suffix;
        }
        _inputWalks++;
        try { ReplayKeys(replay, cx); }
        finally { EndInputWalk(); }
        Refresh();
    }

    void ReplayKeys(List<(Keystroke Keystroke, List<KeyBinding> Bindings)> replays, App cx)
    {
        int node = FocusNode();
        var path = _renderedInput.Dispatch.DispatchPath(node);
        foreach (var (ks, bindings) in replays)
        {
            cx.PropagateEvent = true;
            bool handled = false;
            foreach (var b in bindings)
            {
                DispatchActionOnNode(node, b.Action, cx);
                if (IsClosed) return;
                if (!cx.PropagateEvent) { handled = true; break; }
            }
            if (handled) continue;
            var ev = new KeyDownEvent(ks);
            DispatchKeyDownUp(ev, path, cx);
            if (IsClosed) return;
            if (!cx.PropagateEvent) continue;
            if (ks.KeyChar is { Length: > 0 } text && !ks.Modifiers.Control && !ks.Modifiers.Platform && _renderedInput.InputHandler is { } h)
                h.ReplaceTextInRange(null, text);
        }
    }

    void FinishKeyDispatch(PlatformInput e, List<int> path, App cx)
    {
        DispatchKeyDownUp(e, path, cx);
        if (IsClosed || !cx.PropagateEvent) return;
        if (e is ModifiersChangedEvent mc)
        {
            var tree = _renderedInput.Dispatch;
            for (int i = path.Count - 1; i >= 0; i--)
                if (tree.Node(path[i]).ModifiersListeners is { } ls)
                    foreach (var l in ls.ToArray()) { l(mc, this, cx); if (IsClosed || !cx.PropagateEvent) return; }
        }
    }

    void DispatchKeyDownUp(PlatformInput e, List<int> path, App cx)
    {
        var tree = _renderedInput.Dispatch;
        foreach (var n in path)
            if (tree.Node(n).KeyListeners is { } ls)
                foreach (var l in ls.ToArray()) { l(e, DispatchPhase.Capture, this, cx); if (IsClosed || !cx.PropagateEvent) return; }
        for (int i = path.Count - 1; i >= 0; i--)
            if (tree.Node(path[i]).KeyListeners is { } ls)
                foreach (var l in ls.ToArray()) { l(e, DispatchPhase.Bubble, this, cx); if (IsClosed || !cx.PropagateEvent) return; }
    }

    /// <summary>Dispatches a keystroke as if typed (GPUI: dispatch_keystroke). If nothing handles it and it produces a character,
    /// the character goes to the focused text input handler. Returns true if something consumed it.</summary>
    /// <remarks>Dispatch is synchronous and uses the last drawn frame's listeners, bindings and focus. A keystroke with the
    /// Control or Platform modifier is never typed as text. On a closed window nothing is dispatched and it returns true.</remarks>
    /// <param name="keystroke">The keystroke, e.g. <c>Keystroke.Parse("cmd-s")</c>.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>True when a listener or binding stopped the key down, or its character went to the text input handler.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public bool DispatchKeystroke(Keystroke keystroke, App cx)
    {
        _core.CheckThread("Window.DispatchKeystroke");
        CheckApp(cx);
        var r = DispatchPlatformInput(new KeyDownEvent(keystroke), cx);
        if (!r.Propagate) return true;
        if (keystroke.KeyChar is { Length: > 0 } text && !keystroke.Modifiers.Control && !keystroke.Modifiers.Platform
            && _renderedInput.InputHandler is { } h)
        {
            h.ReplaceTextInRange(null, text);
            return true;
        }
        return false;
    }

    /// <summary>Clears a partially typed multi-keystroke binding.</summary>
    internal void ClearPendingKeystrokes() { _core.CheckThread("Window.ClearPendingKeystrokes"); _pending = null; _pendingGeneration++; }

    // ---------------------------------------------------------------- diagnostics

    /// <summary>
    /// Prints input diagnostics to stderr: actions nobody handled (with the dispatch path) and keystrokes that have bindings
    /// whose context never matched (with the likely fix). On when the environment variable GPX_DEBUG_INPUT=1 is set.
    /// </summary>
    internal static bool DebugInput { get; set; } = Environment.GetEnvironmentVariable("GPX_DEBUG_INPUT") == "1";

    /// <summary>Called with each diagnostic line when <see cref="DebugInput"/> is on (default: write to stderr).</summary>
    internal static Action<string> DebugInputSink { get; set; } = line => Console.Error.WriteLine(line);

    /// <summary>The key-context path and focus state used for dispatch, e.g. <c>Workspace &gt; Editor mode=full (focus #3)</c>.</summary>
    internal string DescribeDispatchPath()
    {
        var ctx = string.Join(" > ", ContextStack().Select(c => c.ToString()).Where(s => s.Length > 0));
        string focus = _focus is null ? "nothing focused"
            : IsFocusRendered(_focus) ? $"focus #{_focus.Id.Value}"
            : $"focus #{_focus.Id.Value} is not attached to any painted element";
        return ctx.Length == 0 ? $"(no key contexts; {focus})" : $"{ctx} ({focus})";
    }

    internal void ReportUnhandledAction(IAction action)
    {
        if (!DebugInput) return;
        var name = action.GetType().Name;
        DebugInputSink($"[gpx input] action {action.Name} was dispatched but nothing handled it. Dispatch path: {DescribeDispatchPath()}. " +
                       $"Handle it with .OnAction<{name}>(...) on the focused element or one of its ancestors, or app-wide with cx.OnAction<{name}>(...).");
    }

    void ReportUnmatchedKeystroke(Keystroke k)
    {
        if (!DebugInput) return;
        var candidates = _core.Root.Keymap.Bindings.Where(b => b.Classify([k]) != KeySequenceMatch.None && b.Action is not (NoAction or Unbind)).Take(4).ToList();
        if (candidates.Count == 0) return;
        var wants = string.Join("; ", candidates.Select(b => $"{b.Action.Name} in \"{b.Context}\""));
        string hint = _focus is null
            ? "Nothing is focused: call handle.Focus(window) and attach the handle with .TrackFocus(handle) on the element that sets .KeyContext(...)."
            : !IsFocusRendered(_focus)
                ? "The focused handle is not attached to any painted element: add .TrackFocus(handle) to the element with the .KeyContext(...)."
                : "The focused element is not inside an element with that .KeyContext(...).";
        DebugInputSink($"[gpx input] '{k}' has bindings ({wants}) but none match the current context path {DescribeDispatchPath()}. {hint}");
    }
}
