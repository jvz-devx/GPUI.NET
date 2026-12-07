// Owner: agent C (took over from B's minimal phase-1 version). GPUI's Interactivity (gpui/src/elements/div.rs) behavior:
// hitbox insertion, hover/active/focus/focus-visible/group style refinements, mouse/click/scroll/key/action listeners,
// focus tracking + tab stops, key contexts, overflow scrolling with clamping. Clean-room implementation.
namespace Gpx;

/// <summary>Elements that carry an <see cref="Gpx.Interactivity"/> (GPUI: InteractiveElement).</summary>
public interface IInteractiveElement
{
    /// <summary>The element's interactivity state (listeners, state styles, focus, scroll); the fluent builders write to it.</summary>
    Interactivity Interactivity { get; }
}

/// <summary>Interactive elements with an id (GPUI: StatefulInteractiveElement). In Gpx the id is a runtime property:
/// stateful features (click, active, scroll, Focusable) need <c>.Id(..)</c> and throw at paint time without one.</summary>
public interface IStatefulInteractiveElement : IInteractiveElement { }

/// <summary>Retained per-element interaction state (keyed by GlobalElementId; GPUI: InteractiveElementState).</summary>
internal sealed class InteractiveElementState
{
    public FocusHandle? FocusHandle;
    public bool ClickedElement, ClickedGroup;
    public bool Hovered, GroupHovered, SurfaceHovered, SurfacePressed;
    public bool? HoverListenerState;
    public MouseDownEvent? PendingMouseDown;
    public long? PendingKeyboardDown;
    public ScrollHandle? Scroll;
    public DragState? Drag;
    public int TooltipGeneration;
    public bool TooltipScheduled;
    public int TooltipHideGeneration;   // hoverable tooltips: pending delayed hide (lane C4)
    public bool TooltipHidePending;
}

internal sealed class DragState
{
    public Point Start;
    public bool Active;
}

/// <summary>Per-element interaction configuration and state composition used by Div (GPUI: Interactivity).</summary>
public sealed partial class Interactivity
{
    /// <summary>Element id; required for state kept between frames (click, active, focus, scroll, tooltip).</summary>
    public ElementId? ElementId { get; set; }
    /// <summary>The element's base style; Styled fluent methods write here.</summary>
    public StyleRefinement BaseStyle { get; } = new();

    // style refinements
    /// <summary>Refinement applied while hovered (.Hover).</summary>
    public StyleRefinement? HoverStyle;
    /// <summary>Refinement applied while pressed (.Active).</summary>
    public StyleRefinement? ActiveStyle;
    /// <summary>Refinement applied while the focus handle is focused (.Focus).</summary>
    public StyleRefinement? FocusStyle;
    /// <summary>Refinement applied while focus is inside this element (.InFocus).</summary>
    public StyleRefinement? InFocusStyle;
    /// <summary>Refinement applied while focused after keyboard input (.FocusVisible).</summary>
    public StyleRefinement? FocusVisibleStyle;
    /// <summary>Group name that descendants refer to with GroupHover/GroupActive/GroupDragOver (.Group).</summary>
    public string? Group;
    /// <summary>Refinement applied while the named group is hovered (.GroupHover).</summary>
    public (string Group, StyleRefinement Style)? GroupHoverStyle;
    /// <summary>Refinement applied while the named group is pressed (.GroupActive).</summary>
    public (string Group, StyleRefinement Style)? GroupActiveStyle;

    // focus / keyboard
    /// <summary>Key context added to the dispatch path (.KeyContext).</summary>
    public KeyContext? KeyContext;
    /// <summary>Focus handle attached with .TrackFocus (or created for .TabIndex).</summary>
    public FocusHandle? TrackedFocusHandle;
    /// <summary>True when .TabIndex made the element focusable without an explicit handle.</summary>
    public bool Focusable;
    /// <summary>Tab index (.TabIndex).</summary>
    public int? TabIndex;
    /// <summary>Tab stop override (.TabStop).</summary>
    public bool? TabStop;
    /// <summary>Keeps the children together in tab order (.TabGroup).</summary>
    public bool TabGroup;
    /// <summary>Scroll handle attached with .TrackScroll.</summary>
    public ScrollHandle? TrackedScrollHandle;
    /// <summary>Hit-test behavior: Normal, BlockMouse (.Occlude) or BlockMouseExceptScroll.</summary>
    public HitboxBehavior HitboxBehavior = HitboxBehavior.Normal;

    // listeners
    internal readonly List<Action<MouseDownEvent, DispatchPhase, Hitbox, Window, App>> MouseDownListeners = [];
    internal readonly List<Action<MouseUpEvent, DispatchPhase, Hitbox, Window, App>> MouseUpListeners = [];
    internal readonly List<Action<MouseMoveEvent, DispatchPhase, Hitbox, Window, App>> MouseMoveListeners = [];
    internal readonly List<Action<MouseExitEvent, DispatchPhase, Hitbox, Window, App>> MouseExitListeners = [];
    internal readonly List<Action<ScrollWheelEvent, DispatchPhase, Hitbox, Window, App>> ScrollWheelListeners = [];
    internal readonly List<Action<ClickEvent, Window, App>> ClickListeners = [];
    internal readonly List<Action<ClickEvent, Window, App>> AuxClickListeners = [];
    internal readonly List<Action<KeyDownEvent, DispatchPhase, Window, App>> KeyDownListeners = [];
    internal readonly List<Action<KeyUpEvent, DispatchPhase, Window, App>> KeyUpListeners = [];
    internal readonly List<Action<ModifiersChangedEvent, Window, App>> ModifiersChangedListeners = [];
    internal readonly List<(Type Type, Action<IAction, DispatchPhase, Window, App> Listener)> ActionListeners = [];
    internal Action<bool, Window, App>? HoverListener;
    internal DragSource? DragListener;
    internal Func<Window, App, AnyView>? TooltipBuilder;
    internal bool TooltipHoverable;        // .HoverableTooltip (lane C4)
    internal TimeSpan? TooltipShowDelay;   // .TooltipShowDelay (lane C4)
    internal readonly List<(Type Type, Action<object, Window, App> Listener)> DropListeners = [];
    internal readonly List<(Type Type, Func<StyleRefinement, StyleRefinement> Style)> DragOverStyles = [];
    internal readonly List<(Type Type, string Group, StyleRefinement Style)> GroupDragOverStyles = [];
    internal Func<object, Window, App, bool>? CanDrop;

    /// <summary>Set after paint: whether the element's hitbox was hovered (GPUI: Interactivity.hovered).</summary>
    public bool? Hovered { get; private set; }
    /// <summary>Set after prepaint: whether the element is pressed (GPUI: Interactivity.active).</summary>
    public bool? Active { get; private set; }

    Point _scrollOffset;
    Size _contentSize;

    /// <summary>Elements report their children's bounds (window px, after prepaint) so ScrollHandle item queries and
    /// ScrollToItem work. Div calls this after prepainting its children.</summary>
    public void RecordChildBounds(IReadOnlyList<Bounds> childBounds)
    {
        if (_lastScroll is { } s) s.SetChildBounds(childBounds);
    }
    ScrollHandle? _lastScroll;

    bool IsScrollable => BaseStyle.OverflowX == Overflow.Scroll || BaseStyle.OverflowY == Overflow.Scroll || TrackedScrollHandle is not null;

    bool NeedsState => ClickListeners.Count > 0 || AuxClickListeners.Count > 0 || ActiveStyle is not null || GroupActiveStyle is not null
        || (Focusable && TrackedFocusHandle is null) || IsScrollable || HoverListener is not null || DragListener is not null
        || HoverStyle is not null || TooltipBuilder is not null || SurfacePointerListeners.Count > 0;

    T WithState<T>(GlobalElementId? id, Window window, Func<InteractiveElementState?, T> f)
    {
        if (id is null)
        {
            var needs = new List<string>();
            if (ActiveStyle is not null) needs.Add(".Active");
            if (ClickListeners.Count > 0) needs.Add(".OnClick");
            if (AuxClickListeners.Count > 0) needs.Add(".OnAuxClick");
            if (DragListener is not null) needs.Add(".OnDrag");
            if (TooltipBuilder is not null) needs.Add(".Tooltip");
            if (SurfacePointerListeners.Count > 0) needs.Add(".OnSurfacePointer");
            if (Focusable && TrackedFocusHandle is null) needs.Add(".Focusable/.TabIndex");
            if ((BaseStyle.OverflowX == Overflow.Scroll || BaseStyle.OverflowY == Overflow.Scroll) && TrackedScrollHandle is null) needs.Add(".OverflowScroll");
            if (needs.Count > 0)
                throw new InvalidOperationException(
                    $"{string.Join(", ", needs)} keeps state between frames, so the element needs an id. Add .Id(\"some-name\") to it " +
                    "(unique among its siblings), or for scrolling pass your own handle with .TrackScroll(handle) and for focus .TrackFocus(handle).");
            return f(null);
        }
        return window.WithElementState<InteractiveElementState, T>(id, (s, _) =>
        {
            s ??= new InteractiveElementState();
            return (f(s), s);
        });
    }

    // ------------------------------------------------------------------------------------------------ layout

    /// <summary>Layout phase: resolves state (focus/scroll handles) and the style for layout, then calls f to request the layout node.</summary>
    public LayoutId RequestLayout(GlobalElementId? id, Window window, App cx, Func<Style, Window, App, LayoutId> f)
    {
        return WithState(id, window, state =>
        {
            if (state is not null)
            {
                if (Focusable && TrackedFocusHandle is null)
                    TrackedFocusHandle = state.FocusHandle ??= cx.FocusHandle();
                if (TrackedScrollHandle is null && (BaseStyle.OverflowX == Overflow.Scroll || BaseStyle.OverflowY == Overflow.Scroll))
                    state.Scroll ??= new ScrollHandle();
            }
            if (TrackedFocusHandle is { } h)
            {
                if (TabIndex is { } ti) h.TabIndex(ti).TabStop(TabStop ?? true);
                else if (TabStop is { } ts) h.TabStop(ts);
            }
            var style = ComputeStyleInternal(null, state, window, cx);
            return f(style, window, cx);
        });
    }

    ScrollHandle? ScrollFor(InteractiveElementState? state) => TrackedScrollHandle ?? state?.Scroll;

    /// <summary>Prepaint phase: inserts the hitbox, applies scroll requests and clamps the offset, then calls f with the style, scroll offset and hitbox.</summary>
    public void Prepaint(GlobalElementId? id, Bounds bounds, Size contentSize, Window window, App cx,
                         Action<Style, Point, Hitbox?, Window, App> f)
    {
        _contentSize = contentSize;
        if (GroupHoverStyle is not null || GroupDragOverStyles.Count != 0) window.TrackGroupHover();
        WithState(id, window, state =>
        {
            var style = ComputeStyleInternal(null, state, window, cx);
            if (state is not null) Active = state.ClickedElement;
            window.WithTextStyle(style.Text, () =>
            window.WithContentMask(OverflowMask(style, bounds), () =>
            {
                Hitbox? hitbox = ShouldInsertHitbox(style) ? window.InsertHitbox(bounds, HitboxBehavior) : null;
                if (hitbox is not null && id is not null) window.SetHitboxOwner(hitbox.Id, id);
                var offset = ClampScroll(ScrollFor(state), bounds, style, window);
                _scrollOffset = offset;
                f(style, offset, hitbox, window, cx); // opacity is applied by the element around Paint (Div)
            }));
            return true;
        });
    }

    static Bounds? OverflowMask(Style style, Bounds bounds)
    {
        bool clipX = style.OverflowX != Overflow.Visible, clipY = style.OverflowY != Overflow.Visible;
        if (!clipX && !clipY) return null;
        const float Big = 1e7f;
        float l = clipX ? bounds.Left : -Big, r = clipX ? bounds.Right : Big;
        float t = clipY ? bounds.Top : -Big, b = clipY ? bounds.Bottom : Big;
        return Bounds.FromCorners(new Point(l, t), new Point(r, b));
    }

    bool ShouldInsertHitbox(Style style) =>
        HitboxBehavior != HitboxBehavior.Normal || style.Cursor is not null || Group is not null || IsScrollable
        || TrackedFocusHandle is not null || HoverStyle is not null || GroupHoverStyle is not null || HoverListener is not null || TooltipBuilder is not null
        || SurfacePointerListeners.Count > 0 || MouseDownListeners.Count > 0 || MouseUpListeners.Count > 0 || MouseMoveListeners.Count > 0 || MouseExitListeners.Count > 0
        || ScrollWheelListeners.Count > 0 || ClickListeners.Count > 0 || AuxClickListeners.Count > 0 || DragListener is not null
        || MousePressureListeners.Count > 0 || PinchListeners.Count > 0
        || DropListeners.Count > 0 || DragOverStyles.Count > 0 || GroupDragOverStyles.Count > 0 || ActiveStyle is not null;

    // The element passes a content size that already includes its trailing padding (Div/UniformList), so the scroll range
    // is content - bounds (GPUI: div.rs clamp_scroll_position). Axes that don't scroll keep a zero offset.
    Point ClampScroll(ScrollHandle? scroll, Bounds bounds, Style style, Window window)
    {
        if (scroll is null) return Point.Zero;
        scroll.Window = window;
        scroll.SetLayout(bounds, _contentSize);
        _lastScroll = scroll;
        scroll.ApplyPendingRequests();
        var o = scroll.Offset;
        return new Point(style.OverflowX == Overflow.Scroll ? o.X : 0, style.OverflowY == Overflow.Scroll ? o.Y : 0);
    }

    // ------------------------------------------------------------------------------------------------ style

    /// <summary>The style after state refinements (hover, active, focus, group, drag-over), in upstream precedence order.</summary>
    public Style ComputeStyle(GlobalElementId? id, Hitbox? hitbox, Window window, App cx)
        => id is null ? ComputeStyleInternal(hitbox, null, window, cx)
                      : WithState(id, window, s => ComputeStyleInternal(hitbox, s, window, cx));

    Style ComputeStyleInternal(Hitbox? hitbox, InteractiveElementState? state, Window window, App cx)
    {
        var style = new Style().Refine(BaseStyle);
        if (TrackedFocusHandle is { } fh)
        {
            if (InFocusStyle is not null && fh.WithinFocused(window)) style.Refine(InFocusStyle);
            if (FocusStyle is not null && fh.IsFocused(window)) style.Refine(FocusStyle);
            if (FocusVisibleStyle is not null && fh.IsFocused(window) && window.LastInputWasKeyboard) style.Refine(FocusVisibleStyle);
        }
        bool dragging = window.ActiveDrag is not null;
        if (!dragging)
        {
            if (GroupHoverStyle is { } gh)
            {
                // The group stack only exists while ancestors paint; layout/prepaint use the state the mouse-move listener stored.
                bool groupHovered = window.GroupHitbox(gh.Group) is { } gid ? window.IsHitboxHovered(gid, false) : state?.GroupHovered ?? false;
                if (groupHovered) style.Refine(gh.Style);
            }
            if (HoverStyle is not null)
            {
                bool hovered = hitbox is not null ? hitbox.IsHovered(window) : state?.Hovered ?? false;
                if (hovered) style.Refine(HoverStyle);
            }
        }
        else if (hitbox is not null && window.ActiveDrag is { } drag)
        {
            // div.rs order: group drag-over styles, then the element's own drag-over styles.
            bool can = CanDrop?.Invoke(drag.Value, window, cx) ?? true;
            if (can)
            {
                foreach (var (t, group, s) in GroupDragOverStyles)
                    if (t.IsInstanceOfType(drag.Value) && window.GroupHitbox(group) is { } gid && window.IsHitboxHovered(gid, false)) style.Refine(s);
                if (hitbox.IsHovered(window))
                    foreach (var (t, f) in DragOverStyles)
                        if (t.IsInstanceOfType(drag.Value)) style.Refine(f(new StyleRefinement()));
            }
        }
        if (state is not null)
        {
            if (state.ClickedGroup && GroupActiveStyle is { } ga) style.Refine(ga.Style);
            if (state.ClickedElement && ActiveStyle is not null) style.Refine(ActiveStyle);
        }
        return style;
    }

    // ------------------------------------------------------------------------------------------------ paint

    /// <summary>Paint phase: registers listeners, focus, cursor, tooltips and accessibility, then calls paintChildren inside the style's paint.</summary>
    public void Paint(GlobalElementId? id, Bounds bounds, Hitbox? hitbox, Window window, App cx, Action<Style, Window, App> paintChildren)
    {
        Hovered = hitbox?.IsHovered(window);
        WithState(id, window, state =>
        {
            var style = ComputeStyleInternal(hitbox, state, window, cx);
            // Hover state for layout/prepaint is written only by the mouse-move listener (GPUI parity: div.rs compares the live
            // hitbox with hover_state on mouse move). Writing it here would hide a change that layout has not seen yet.
            PaintHoverStateListener(hitbox, state, window);
            PaintSurfacePointerListeners(hitbox, state, window);
            if (window.CollectInputNodes) window.RecordInputNode(DescribeNode(id, bounds, hitbox, state, style, window));
            if (id is not null) window.SetDispatchNodeElementId(id);
            if (style.Visibility == Visibility.Hidden) return true;
            int a11y = RecordAccessibility(id, bounds, state, window, cx);
            style.Paint(bounds, window, cx, () =>
            window.WithTextStyle(style.Text, () =>
            window.WithContentMask(OverflowMask(style, bounds), () =>
            {
                if (TabGroup) window.BeginTabGroup(TabIndex ?? 0);
                if (TrackedFocusHandle is { } fh)
                {
                    window.SetFocusHandle(fh, cx);
                    if (id is not null) window.SetFocusOwner(fh.Id, id);
                    if (Aria is { Secure: true }) window.MarkSecureFocus(fh.Id);   // recorder redaction + IPlatformInputHandler.IsSecure
                }
                if (hitbox is not null)
                {
                    if (window.ActiveDrag is { CursorStyle: { } dc }) window.SetWindowCursorStyle(dc);
                    else if (style.Cursor is { } cur) window.SetCursorStyle(cur, hitbox);
                    if (Group is not null) window.PushGroupHitbox(Group, hitbox.Id);
                    PaintMouseListeners(hitbox, state, bounds, window, cx);
                    PaintScrollListener(hitbox, state, style, window);
                }
                PaintKeyboardListeners(hitbox, state, window);
                if (a11y >= 0) window.PushAccessibilityParent(a11y);
                paintChildren(style, window, cx);
                if (a11y >= 0) window.PopAccessibilityParent();
                if (hitbox is not null && ScrollFor(state) is { } sh && !style.ScrollbarHidden) PaintScrollbars(sh, bounds, style, window);
                if (hitbox is not null && Group is not null) window.PopGroupHitbox(Group);
                if (TabGroup) window.EndTabGroup();
            })));
            return true;
        });
    }

    InputNodeInfo DescribeNode(GlobalElementId? id, Bounds bounds, Hitbox? hitbox, InteractiveElementState? state, Style style, Window window)
    {
        var fh = TrackedFocusHandle;
        var listeners = new List<string>();
        void Add(string name, int count) { if (count > 0) listeners.Add(count == 1 ? name : $"{name}×{count}"); }
        Add("MouseDown", MouseDownListeners.Count); Add("MouseUp", MouseUpListeners.Count); Add("MouseMove", MouseMoveListeners.Count);
        Add("MouseExit", MouseExitListeners.Count); Add("ScrollWheel", ScrollWheelListeners.Count); Add("Click", ClickListeners.Count);
        Add("AuxClick", AuxClickListeners.Count); Add("KeyDown", KeyDownListeners.Count); Add("KeyUp", KeyUpListeners.Count);
        Add("ModifiersChanged", ModifiersChangedListeners.Count); Add("Drop", DropListeners.Count);
        Add("MousePressure", MousePressureListeners.Count); Add("Pinch", PinchListeners.Count);
        if (HoverListener is not null) listeners.Add("Hover");
        if (DragListener is not null) listeners.Add("Drag");
        if (TooltipBuilder is not null) listeners.Add("Tooltip");
        var scroll = ScrollFor(state);
        return new InputNodeInfo(
            Id: id, Bounds: bounds, Hitbox: hitbox?.Id, HitboxBehavior: hitbox?.Behavior,
            Hovered: hitbox?.IsHovered(window) ?? false, Active: state?.ClickedElement ?? false,
            Focus: fh?.Id, Focused: fh?.IsFocused(window) ?? false, FocusVisible: (fh?.IsFocused(window) ?? false) && window.LastInputWasKeyboard,
            ContainsFocus: fh?.WithinFocused(window) ?? false, TabStop: fh?.IsTabStop ?? false, TabIndex: fh?.TabIndexValue ?? 0,
            KeyContext: KeyContext?.ToString(), Group: Group, Cursor: style.Cursor,
            Listeners: listeners, Actions: ActionListeners.Select(a => a.Type.Name).Distinct().ToList(),
            ScrollOffset: scroll?.Offset, ScrollMax: scroll?.MaxOffset);
    }

    void PaintMouseListeners(Hitbox hitbox, InteractiveElementState? state, Bounds bounds, Window window, App cx)
    {
        if (TrackedFocusHandle is { } focusHandle)
        {
            window.OnMouseEvent<MouseDownEvent>((e, phase, w, app) =>
            {
                if (phase == DispatchPhase.Bubble && hitbox.IsHovered(w) && !w.DefaultPrevented)
                {
                    w.Focus(focusHandle);
                    w.PreventDefault(); // a focusable ancestor must not steal focus back
                }
            });
        }
        foreach (var l in MouseDownListeners) window.OnMouseEvent<MouseDownEvent>((e, p, w, app) => l(e, p, hitbox, w, app));
        foreach (var l in MouseUpListeners) window.OnMouseEvent<MouseUpEvent>((e, p, w, app) => l(e, p, hitbox, w, app));
        foreach (var l in MouseMoveListeners) window.OnMouseEvent<MouseMoveEvent>((e, p, w, app) => l(e, p, hitbox, w, app));
        foreach (var l in MouseExitListeners) window.OnMouseEvent<MouseExitEvent>((e, p, w, app) => l(e, p, hitbox, w, app));
        foreach (var l in ScrollWheelListeners) window.OnMouseEvent<ScrollWheelEvent>((e, p, w, app) => l(e, p, hitbox, w, app));
        foreach (var l in MousePressureListeners) window.OnMouseEvent<MousePressureEvent>((e, p, w, app) => l(e, p, hitbox, w, app));
        foreach (var l in PinchListeners) window.OnMouseEvent<PinchEvent>((e, p, w, app) => l(e, p, hitbox, w, app));

        if (DropListeners.Count > 0)
        {
            var drops = DropListeners.ToArray(); var canDrop = CanDrop;
            window.OnMouseEvent<MouseUpEvent>((e, phase, w, app) =>
            {
                if (phase != DispatchPhase.Bubble || w.ActiveDrag is not { } drag || !hitbox.IsHovered(w)) return;
                foreach (var (t, l) in drops)
                {
                    if (!t.IsInstanceOfType(drag.Value)) continue;
                    if (canDrop is not null && !canDrop(drag.Value, w, app)) continue;
                    w.ActiveDrag = null;
                    l(drag.Value, w, app);
                    w.Refresh();
                    app.StopPropagation();
                    return;
                }
            });
        }

        if (state is null) return;

        if (ClickListeners.Count > 0 || AuxClickListeners.Count > 0 || DragListener is not null)
        {
            var clicks = ClickListeners.ToArray(); var aux = AuxClickListeners.ToArray(); var drag = DragListener;
            window.OnMouseEvent<MouseDownEvent>((e, phase, w, app) =>
            {
                if (phase == DispatchPhase.Bubble && (e.Button == MouseButton.Left || aux.Length > 0) && hitbox.IsHovered(w))
                {
                    state.PendingMouseDown = e;
                    w.Refresh();
                }
            });
            if (drag is not null)
            {
                window.OnMouseEvent<MouseMoveEvent>((e, phase, w, app) =>
                {
                    if (phase != DispatchPhase.Bubble || state.PendingMouseDown is not { Button: MouseButton.Left } down || w.ActiveDrag is not null) return;
                    var d = e.Position - down.Position;
                    if (MathF.Sqrt(d.X * d.X + d.Y * d.Y) <= DragSource.Threshold) return;
                    state.ClickedElement = state.ClickedGroup = false;
                    state.PendingMouseDown = null;
                    var cursorOffset = e.Position - hitbox.Bounds.Origin;
                    w.ActiveDrag = new ActiveDrag(drag.Value, drag.Render(drag.Value, cursorOffset, w, app), cursorOffset, drag.CursorStyle);
                    w.Refresh();
                    app.StopPropagation();
                });
            }
            MouseDownEvent? captured = null;
            window.OnMouseEvent<MouseUpEvent>((e, phase, w, app) =>
            {
                if (phase == DispatchPhase.Capture)
                {
                    // Cleared in capture so a listener that stops propagation can't leave a stale press behind.
                    if (state.PendingMouseDown is { } pd) { captured = hitbox.IsHovered(w) ? pd : null; state.PendingMouseDown = null; w.Refresh(); }
                }
                else if (captured is { } down)
                {
                    captured = null;
                    var click = new ClickEvent { Down = down, Up = e, Bounds = hitbox.Bounds };
                    foreach (var l in down.Button == MouseButton.Left ? clicks : aux) l(click, w, app);
                }
            });
        }

        if (TooltipBuilder is { } tooltip) PaintTooltipListeners(tooltip, TooltipHoverable, TooltipShowDelay ?? Window.TooltipDelay, hitbox, state, window);

        if (HoverListener is { } hoverListener)
        {
            void Update(bool hovered, Window w, App app)
            {
                if (state.HoverListenerState == hovered) return;
                state.HoverListenerState = hovered;
                hoverListener(hovered, w, app);
            }
            window.OnMouseEvent<MouseMoveEvent>((e, phase, w, app) =>
            {
                if (phase == DispatchPhase.Bubble) Update(state.PendingMouseDown is null && w.ActiveDrag is null && hitbox.IsHovered(w), w, app);
            });
            window.OnMouseEvent<MouseExitEvent>((e, phase, w, app) => { if (phase == DispatchPhase.Bubble) Update(false, w, app); });
        }

        // Active (pressed) state: always registered so a mouse up arriving before the next frame still clears it.
        window.OnMouseEvent<MouseUpEvent>((e, phase, w, app) =>
        {
            if (phase == DispatchPhase.Capture && (state.ClickedElement || state.ClickedGroup))
            {
                state.ClickedElement = state.ClickedGroup = false;
                w.Refresh();
            }
        });
        var activeGroup = GroupActiveStyle is { } gas ? window.GroupHitbox(gas.Group) : null;
        window.OnMouseEvent<MouseDownEvent>((e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble || w.DefaultPrevented && TrackedFocusHandle is null) return;
            bool groupHovered = activeGroup is { } g && w.IsHitboxHovered(g, false);
            bool hovered = hitbox.IsHovered(w);
            if (groupHovered || hovered)
            {
                state.ClickedElement = hovered; state.ClickedGroup = groupHovered;
                w.Refresh();
            }
        });
    }

    // Tooltip: shown after the mouse rests on the hitbox for the show delay (Window.TooltipDelay unless .TooltipShowDelay); hidden when
    // the mouse leaves, a button is pressed or a drag starts (GPUI: div.rs register_tooltip / handle_tooltip_mouse_move). A hoverable
    // tooltip (GPUI: hoverable_tooltip) stays while the mouse is over the element or the tooltip, survives presses inside the tooltip,
    // and hides Window.HoverableTooltipHideDelay after the mouse left both (GPUI: handle_tooltip_check_visible_and_update).
    static void PaintTooltipListeners(Func<Window, App, AnyView> build, bool hoverable, TimeSpan showDelay, Hitbox hitbox, InteractiveElementState state, Window window)
    {
        void CancelHide() { if (state.TooltipHidePending) { state.TooltipHidePending = false; state.TooltipHideGeneration++; } }
        void Hide(Window w) { state.TooltipScheduled = false; state.TooltipGeneration++; CancelHide(); w.HideTooltip(state); }
        bool Shown(Window w) => w.ActiveTooltip?.Owner == state;
        void ScheduleHide(Window w, App app)
        {
            if (state.TooltipHidePending) return;
            state.TooltipHidePending = true;
            int gen = ++state.TooltipHideGeneration;
            app.Platform.Dispatcher.DispatchAfter(Window.HoverableTooltipHideDelay, () =>
            {
                if (state.TooltipHideGeneration != gen || !state.TooltipHidePending || w.IsClosed) return;
                state.TooltipHidePending = false;
                app.Core.Batch(() => w.HideTooltip(state));
            });
        }
        window.OnMouseEvent<MouseMoveEvent>((e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble) return;
            bool hovered = hitbox.IsHovered(w) && w.ActiveDrag is null && e.PressedButton is null;
            if (hoverable && Shown(w) && w.ActiveDrag is null)
            {
                if (hitbox.IsHovered(w) || w.IsMouseOverTooltip) CancelHide(); else ScheduleHide(w, app);
                return;
            }
            if (!hovered) { if (state.TooltipScheduled || Shown(w)) Hide(w); return; }
            if (state.TooltipScheduled || Shown(w)) return;
            state.TooltipScheduled = true;
            int gen = ++state.TooltipGeneration;
            app.Platform.Dispatcher.DispatchAfter(showDelay, () =>
            {
                if (state.TooltipGeneration != gen || !state.TooltipScheduled || w.IsClosed) return;
                state.TooltipScheduled = false;
                w.ShowTooltip(build, state);
            });
        });
        window.OnMouseEvent<MouseDownEvent>((e, phase, w, app) =>
        {
            if (phase == DispatchPhase.Capture && !(hoverable && Shown(w) && w.IsMouseOverTooltip)) Hide(w);
        });
        window.OnMouseEvent<MouseExitEvent>((e, phase, w, app) => { if (phase == DispatchPhase.Bubble) Hide(w); });
    }

    // GPUI parity (div.rs paint_mouse_listeners, hover/group-hover blocks): a mouse move that changes hover stores the new value
    // in the element state *before* refreshing, so the next frame's request_layout/prepaint (which resolve text style for
    // children without a hitbox) already see it. Without this, hover text color only shows one frame late.
    void PaintHoverStateListener(Hitbox? hitbox, InteractiveElementState? state, Window window)
    {
        if (state is null) return;
        var hb = HoverStyle is not null ? hitbox : null;
        HitboxId? group = GroupHoverStyle is { } g ? window.GroupHitbox(g.Group) : null;
        if (hb is null && group is null) return;
        window.OnMouseEvent<MouseMoveEvent>((e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Capture) return;
            bool changed = false;
            if (hb is not null && hb.IsHovered(w) is var h && h != state.Hovered) { state.Hovered = h; changed = true; }
            if (group is { } gid && w.IsHitboxHovered(gid, false) is var gh && gh != state.GroupHovered) { state.GroupHovered = gh; changed = true; }
            if (changed) w.Refresh();
        });
    }

    void PaintKeyboardListeners(Hitbox? hitbox, InteractiveElementState? state, Window window)
    {
        if (KeyContext is not null) window.SetKeyContext(KeyContext);
        foreach (var l in KeyDownListeners) window.OnKeyEvent<KeyDownEvent>(l);
        foreach (var l in KeyUpListeners) window.OnKeyEvent<KeyUpEvent>(l);
        foreach (var l in ModifiersChangedListeners) window.OnModifiersChanged(l);
        foreach (var (t, l) in ActionListeners) window.OnActionListener(t, l);

        // Keyboard activation: Enter/Space down then up on the focused element fires click listeners, unless focus moved
        // or another key was released in between (behavior mirrors div.rs keyboard click handling).
        if (state is not null && ClickListeners.Count > 0 && TrackedFocusHandle is { } fh && fh.IsFocused(window))
        {
            var clicks = ClickListeners.ToArray();
            var bounds = hitbox?.Bounds ?? default;
            window.OnKeyEvent<KeyDownEvent>((e, phase, w, app) =>
            {
                if (phase != DispatchPhase.Bubble || w.DefaultPrevented) return;
                var k = e.Keystroke;
                bool activation = (k.Key is "enter" or "space") && !k.Modifiers.Any;
                state.PendingKeyboardDown = activation ? w.FocusGeneration : null;
            });
            window.OnKeyEvent<KeyUpEvent>((e, phase, w, app) =>
            {
                if (phase != DispatchPhase.Bubble || w.DefaultPrevented) return;
                var k = e.Keystroke;
                if ((k.Key is "enter" or "space") && !k.Modifiers.Any)
                {
                    var pending = state.PendingKeyboardDown; state.PendingKeyboardDown = null;
                    if (pending != w.FocusGeneration) return;
                    var click = new ClickEvent { Keyboard = k.Key == "enter" ? KeyboardButton.Enter : KeyboardButton.Space, Bounds = bounds };
                    foreach (var l in clicks) l(click, w, app);
                }
                else state.PendingKeyboardDown = null;
            });
        }
    }

    void PaintScrollListener(Hitbox hitbox, InteractiveElementState? state, Style style, Window window)
    {
        if (ScrollFor(state) is not { } scroll) return;
        var ox = style.OverflowX; var oy = style.OverflowY;
        bool restrict = style.RestrictScrollToAxis;
        float lineHeight = window.TextStyle().LineHeightPx(window.RemSize);
        window.OnMouseEvent<ScrollWheelEvent>((e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble || !hitbox.ShouldHandleScroll(w)) return;
            var delta = e.Delta.PixelDelta(lineHeight);
            // RestrictScrollToAxis: trackpad gestures keep the axis they started on (GPUI: OngoingScroll::filter).
            if (restrict && e.Delta.Precise) delta = scroll.AxisLock.Filter(delta, e.Phase, app.Platform.Dispatcher.Now);
            // A vertical wheel scrolls a horizontal-only container (and vice versa), like GPUI, unless RestrictScrollToAxis is set.
            float dx = ox == Overflow.Scroll ? (delta.X != 0 ? delta.X : (!restrict && oy != Overflow.Scroll ? delta.Y : 0)) : 0;
            float dy = oy == Overflow.Scroll ? (delta.Y != 0 ? delta.Y : (!restrict && ox != Overflow.Scroll ? delta.X : 0)) : 0;
            if (dx != 0 && dy != 0) { if (MathF.Abs(dx) > MathF.Abs(dy)) dy = 0; else dx = 0; }
            var old = scroll.Offset;
            var max = scroll.MaxOffset;
            var next = new Point(Math.Clamp(old.X + dx, -max.Width, 0), Math.Clamp(old.Y + dy, -max.Height, 0));
            if (next != old)
            {
                scroll.Offset = next; // schedules a paint-only frame (ScrollHandle.Window.RefreshPaint)
                app.StopPropagation(); // consumed: outer scroll containers only get deltas an inner one can't use
            }
        });
    }

    void PaintScrollbars(ScrollHandle scroll, Bounds bounds, Style style, Window window)
    {
        var max = scroll.MaxOffset;
        const float Thickness = 6, Inset = 2, MinThumb = 16;
        var color = new Rgba(0, 0, 0, 0.35f);
        if (max.Height > 0 && style.OverflowY == Overflow.Scroll)
        {
            float track = bounds.Height - 2 * Inset;
            float thumb = MathF.Max(MinThumb, track * bounds.Height / (bounds.Height + max.Height));
            float top = bounds.Top + Inset + (track - thumb) * (-scroll.Offset.Y / max.Height);
            window.PaintQuad(new PaintQuad(new Bounds(bounds.Right - Thickness - Inset, top, Thickness, thumb), Corners.All(Thickness / 2), color, Edges.Zero, Rgba.Transparent));
        }
        if (max.Width > 0 && style.OverflowX == Overflow.Scroll)
        {
            float track = bounds.Width - 2 * Inset;
            float thumb = MathF.Max(MinThumb, track * bounds.Width / (bounds.Width + max.Width));
            float left = bounds.Left + Inset + (track - thumb) * (-scroll.Offset.X / max.Width);
            window.PaintQuad(new PaintQuad(new Bounds(left, bounds.Bottom - Thickness - Inset, thumb, Thickness), Corners.All(Thickness / 2), color, Edges.Zero, Rgba.Transparent));
        }
    }
}
