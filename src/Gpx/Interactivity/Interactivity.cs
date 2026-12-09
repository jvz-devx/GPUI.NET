// Interactivity follows GPUI's behavior (gpui/src/elements/div.rs):
// hitbox insertion, hover/active/focus/focus-visible/group style refinements, mouse/click/scroll/key/action listeners,
// focus tracking + tab stops, key contexts, overflow scrolling with clamping.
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
    public HitboxId TooltipHitbox;
    public int TooltipGeneration;
    public bool TooltipScheduled;
    public int TooltipHideGeneration; // hoverable tooltips: pending delayed hide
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
    public StyleRefinement BaseStyle { get; }

    /// <summary>Creates an interaction configuration with an empty base style.</summary>
    public Interactivity() : this(new()) { }

    internal Interactivity(StyleRefinement style) => BaseStyle = style;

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

    static List<T> OrEmpty<T>(List<T>? list) => list ?? EmptyListeners<T>.Value;

    static class EmptyListeners<T>
    {
        public static readonly List<T> Value = [];
    }

    // listeners
    List<Action<MouseDownEvent, DispatchPhase, Hitbox, Window, App>>? _mouseDownListeners;
    internal List<Action<MouseDownEvent, DispatchPhase, Hitbox, Window, App>> MouseDownListeners => _mouseDownListeners ??= [];
    List<Action<MouseUpEvent, DispatchPhase, Hitbox, Window, App>>? _mouseUpListeners;
    internal List<Action<MouseUpEvent, DispatchPhase, Hitbox, Window, App>> MouseUpListeners => _mouseUpListeners ??= [];
    List<Action<MouseMoveEvent, DispatchPhase, Hitbox, Window, App>>? _mouseMoveListeners;
    internal List<Action<MouseMoveEvent, DispatchPhase, Hitbox, Window, App>> MouseMoveListeners => _mouseMoveListeners ??= [];
    List<Action<MouseExitEvent, DispatchPhase, Hitbox, Window, App>>? _mouseExitListeners;
    internal List<Action<MouseExitEvent, DispatchPhase, Hitbox, Window, App>> MouseExitListeners => _mouseExitListeners ??= [];
    List<Action<ScrollWheelEvent, DispatchPhase, Hitbox, Window, App>>? _scrollWheelListeners;
    internal List<Action<ScrollWheelEvent, DispatchPhase, Hitbox, Window, App>> ScrollWheelListeners => _scrollWheelListeners ??= [];
    List<Action<ClickEvent, Window, App>>? _clickListeners;
    internal List<Action<ClickEvent, Window, App>> ClickListeners => _clickListeners ??= [];
    List<Action<ClickEvent, Window, App>>? _auxClickListeners;
    internal List<Action<ClickEvent, Window, App>> AuxClickListeners => _auxClickListeners ??= [];
    List<Action<KeyDownEvent, DispatchPhase, Window, App>>? _keyDownListeners;
    internal List<Action<KeyDownEvent, DispatchPhase, Window, App>> KeyDownListeners => _keyDownListeners ??= [];
    List<Action<KeyUpEvent, DispatchPhase, Window, App>>? _keyUpListeners;
    internal List<Action<KeyUpEvent, DispatchPhase, Window, App>> KeyUpListeners => _keyUpListeners ??= [];
    List<Action<ModifiersChangedEvent, Window, App>>? _modifiersChangedListeners;
    internal List<Action<ModifiersChangedEvent, Window, App>> ModifiersChangedListeners => _modifiersChangedListeners ??= [];
    List<(Type Type, Action<IAction, DispatchPhase, Window, App> Listener)>? _actionListeners;
    internal List<(Type Type, Action<IAction, DispatchPhase, Window, App> Listener)> ActionListeners => _actionListeners ??= [];
    internal Action<bool, Window, App>? HoverListener;
    internal DragSource? DragListener;
    internal Func<Window, App, AnyView>? TooltipBuilder;
    internal bool TooltipHoverable; //.HoverableTooltip
    internal TimeSpan? TooltipShowDelay; //.TooltipShowDelay
    List<(Type Type, Action<object, Window, App> Listener)>? _dropListeners;
    internal List<(Type Type, Action<object, Window, App> Listener)> DropListeners => _dropListeners ??= [];
    List<(Type Type, Func<StyleRefinement, StyleRefinement> Style)>? _dragOverStyles;
    internal List<(Type Type, Func<StyleRefinement, StyleRefinement> Style)> DragOverStyles => _dragOverStyles ??= [];
    List<(Type Type, string Group, StyleRefinement Style)>? _groupDragOverStyles;
    internal List<(Type Type, string Group, StyleRefinement Style)> GroupDragOverStyles => _groupDragOverStyles ??= [];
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
    PaintInput? _interactionInput;
    PaintInput InteractionInput => _interactionInput ??= new();
    bool InteractionAffectsLayout => HoverStyle?.AffectsLayout == true || GroupHoverStyle?.Style.AffectsLayout == true
        || ActiveStyle?.AffectsLayout == true || GroupActiveStyle?.Style.AffectsLayout == true;

    internal bool IsScrollable => BaseStyle.OverflowX == Overflow.Scroll || BaseStyle.OverflowY == Overflow.Scroll || TrackedScrollHandle is not null;

    R WithState<T, R>(GlobalElementId? id, Window window, T args, Func<InteractiveElementState?, Window, T, R> f)
    {
        if (id is null)
        {
            List<string>? needs = null;
            if (ActiveStyle is not null) (needs ??= []).Add(".Active");
            if ((_clickListeners?.Count ?? 0) > 0) (needs ??= []).Add(".OnClick");
            if ((_auxClickListeners?.Count ?? 0) > 0) (needs ??= []).Add(".OnAuxClick");
            if (DragListener is not null) (needs ??= []).Add(".OnDrag");
            if (TooltipBuilder is not null) (needs ??= []).Add(".Tooltip");
            if (SurfacePointerListeners.Count > 0) (needs ??= []).Add(".OnSurfacePointer");
            if (Focusable && TrackedFocusHandle is null) (needs ??= []).Add(".Focusable/.TabIndex");
            if ((BaseStyle.OverflowX == Overflow.Scroll || BaseStyle.OverflowY == Overflow.Scroll) && TrackedScrollHandle is null) (needs ??= []).Add(".OverflowScroll");
            if (needs is not null)
                throw new InvalidOperationException(
                    $"{string.Join(", ", needs)} keeps state between frames, so the element needs an id. Add .Id(\"some-name\") to it " +
                    "(unique among its siblings), or for scrolling pass your own handle with .TrackScroll(handle) and for focus .TrackFocus(handle).");
            return f(null, window, args);
        }
        return window.WithElementState<InteractiveElementState, (T Args, Func<InteractiveElementState?, Window, T, R> Callback), R>(id, (args, f), static (state, w, call) =>
        {
            state ??= new InteractiveElementState();
            return (call.Callback(state, w, call.Args), state);
        });
    }

    // ------------------------------------------------------------------------------------------------ layout

    /// <summary>Layout phase: resolves state (focus/scroll handles) and the style for layout, then calls f to request the layout node.</summary>
    public LayoutId RequestLayout(GlobalElementId? id, Window window, App cx, Func<Style, Window, App, LayoutId> f)
        => RequestLayout(id, window, cx, f, static (style, w, app, callback) => callback(style, w, app), shareStyle: false);

    internal LayoutId RequestLayout<T>(GlobalElementId? id, Window window, App cx, T args, Func<Style, Window, App, T, LayoutId> f, bool shareStyle = true,
        DivFrameState? frame = null)
    {
        return WithState(id, window, (Owner: this, App: cx, args, f, shareStyle, frame), static (state, w, call) =>
        {
            var (owner, app, args, callback, shareStyle, frame) = call;
            if (owner.InteractionAffectsLayout) Window.TrackPaintInput(owner.InteractionInput);
            if (state is not null)
            {
                if (owner.Focusable && owner.TrackedFocusHandle is null)
                    owner.TrackedFocusHandle = state.FocusHandle ??= app.FocusHandle();
                if (owner.TrackedScrollHandle is null && (owner.BaseStyle.OverflowX == Overflow.Scroll || owner.BaseStyle.OverflowY == Overflow.Scroll))
                    state.Scroll ??= new ScrollHandle();
            }
            if (owner.TrackedFocusHandle is { } h)
            {
                if (owner.TabIndex is { } ti) h.TabIndex(ti).TabStop(owner.TabStop ?? true);
                else if (owner.TabStop is { } ts) h.TabStop(ts);
            }
            owner._layoutState = state;
            var style = owner.ComputeStyleInternal(null, state, w, app, shareStyle, frame);
            return callback(style, w, app, args);
        });
    }

    ScrollHandle? ScrollFor(InteractiveElementState? state) => TrackedScrollHandle ?? state?.Scroll;

    /// <summary>Prepaint phase: inserts the hitbox, applies scroll requests and clamps the offset, then calls f with the style, scroll offset and hitbox.</summary>
    public void Prepaint(GlobalElementId? id, Bounds bounds, Size contentSize, Window window, App cx,
                         Action<Style, Point, Hitbox?, Window, App> f)
        => Prepaint(id, bounds, contentSize, window, cx, f, static (style, offset, hitbox, w, app, callback) => callback(style, offset, hitbox, w, app), shareStyle: false);

    internal void Prepaint<T>(GlobalElementId? id, Bounds bounds, Size contentSize, Window window, App cx, T args,
        Action<Style, Point, Hitbox?, Window, App, T> f, bool shareStyle = true, DivFrameState? frame = null)
    {
        _contentSize = contentSize;
        if (GroupHoverStyle is not null || (_groupDragOverStyles?.Count ?? 0) != 0) window.TrackGroupHover();
        WithState(id, window, (Owner: this, id, bounds, App: cx, args, f, shareStyle, frame), static (state, w, call) =>
        {
            var (owner, elementId, bounds, app, args, callback, shareStyle, frame) = call;
            var style = owner.ComputeStyleInternal(null, state, w, app, shareStyle, frame);
            if (state is not null) owner.Active = state.ClickedElement;
            using var text = w.PushTextStyleScope(style.Text);
            using var mask = w.PushContentMaskScope(OverflowMask(style, bounds));
            Hitbox? hitbox = owner.ShouldInsertHitbox(style) ? w.InsertHitbox(bounds, owner.HitboxBehavior) : null;
            if (hitbox is not null && elementId is not null) w.SetHitboxOwner(hitbox.Id, elementId);
            var offset = owner.ClampScroll(owner.ScrollFor(state), bounds, style, w);
            owner._scrollOffset = offset;
            callback(style, offset, hitbox, w, app, args);
            return true;
        });
    }

    internal static Bounds? OverflowMask(Style style, Bounds bounds)
    {
        bool clipX = style.OverflowX != Overflow.Visible, clipY = style.OverflowY != Overflow.Visible;
        if (!clipX && !clipY) return null;
        const float Big = 1e7f;
        float l = clipX ? bounds.Left : -Big, r = clipX ? bounds.Right : Big;
        float t = clipY ? bounds.Top : -Big, b = clipY ? bounds.Bottom : Big;
        return Bounds.FromCorners(new Point(l, t), new Point(r, b));
    }

    // The state RequestLayout last saw; prepaint and paint of the same frame get the same object from WithState.
    InteractiveElementState? _layoutState;

    static bool IsEmpty<T>(List<T>? list) => list is not { Count: > 0 };

    /// <summary>
    /// True when this element's prepaint and paint register nothing but its scene primitives and a bare dispatch node (with
    /// its element id): no hitbox (so no cursor, hover, press, click, drag, drop, group or surface input), no key context or
    /// key, action or modifier listener, no focus handle or tab group, no scroll handle, no tooltip and no accessibility node.
    /// Keep it in step with ShouldInsertHitbox, Prepaint and Paint: Div skips the prepaint and paint of such subtrees when
    /// nothing they paint can show inside the content mask (Div.CanCull).
    /// </summary>
    internal bool IsPaintInert =>
        HitboxBehavior == HitboxBehavior.Normal && BaseStyle.Cursor is null && Group is null && !IsScrollable
        && TrackedFocusHandle is null && !Focusable && !TabGroup && KeyContext is null && Aria is null
        && HoverStyle is null && ActiveStyle is null && GroupHoverStyle is null && GroupActiveStyle is null
        && HoverListener is null && TooltipBuilder is null && DragListener is null
        && SurfacePointerListeners.Count == 0 && MousePressureListeners.Count == 0 && PinchListeners.Count == 0
        && IsEmpty(_mouseDownListeners) && IsEmpty(_mouseUpListeners) && IsEmpty(_mouseMoveListeners) && IsEmpty(_mouseExitListeners)
        && IsEmpty(_scrollWheelListeners) && IsEmpty(_clickListeners) && IsEmpty(_auxClickListeners)
        && IsEmpty(_keyDownListeners) && IsEmpty(_keyUpListeners) && IsEmpty(_modifiersChangedListeners) && IsEmpty(_actionListeners)
        && IsEmpty(_dropListeners) && IsEmpty(_dragOverStyles) && IsEmpty(_groupDragOverStyles)
        && _layoutState?.Scroll is null;

    /// <summary>Sets what prepaint and paint of a paint-inert element (IsPaintInert) would have set, for a frame that skips
    /// them: the pressed state from the element state, and no hover since there is no hitbox.</summary>
    internal void SkipPrepaintAndPaint()
    {
        if (_layoutState is { } state) Active = state.ClickedElement;
        Hovered = null;
    }

    bool ShouldInsertHitbox(Style style) =>
        HitboxBehavior != HitboxBehavior.Normal || style.Cursor is not null || Group is not null || IsScrollable
        || TrackedFocusHandle is not null || HoverStyle is not null || GroupHoverStyle is not null || HoverListener is not null || TooltipBuilder is not null
        || SurfacePointerListeners.Count > 0 || (_mouseDownListeners?.Count ?? 0) > 0 || (_mouseUpListeners?.Count ?? 0) > 0 || (_mouseMoveListeners?.Count ?? 0) > 0 || (_mouseExitListeners?.Count ?? 0) > 0
        || (_scrollWheelListeners?.Count ?? 0) > 0 || (_clickListeners?.Count ?? 0) > 0 || (_auxClickListeners?.Count ?? 0) > 0 || DragListener is not null
        || MousePressureListeners.Count > 0 || PinchListeners.Count > 0
        || (_dropListeners?.Count ?? 0) > 0 || (_dragOverStyles?.Count ?? 0) > 0 || (_groupDragOverStyles?.Count ?? 0) > 0
        || ActiveStyle is not null || GroupActiveStyle is not null;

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
                      : WithState(id, window, (Owner: this, hitbox, App: cx), static (state, w, call) =>
                          call.Owner.ComputeStyleInternal(call.hitbox, state, w, call.App));

    // shareStyle: while no state refinement applies, the element may use the base style shared with other divs
    // (Window.ResolveDivBaseStyle); frame, when given, keeps the div's base style checked once per frame. Hover, active, focus,
    // group and drag state is decided per call, in upstream order, and a private Style is made only for the first layer that applies.
    Style ComputeStyleInternal(Hitbox? hitbox, InteractiveElementState? state, Window window, App cx, bool shareStyle = false, DivFrameState? frame = null)
    {
        // Most interactive elements have no state layer but hover; they skip the walk below.
        if (shareStyle && ActiveStyle is null && GroupHoverStyle is null && GroupActiveStyle is null
            && (TrackedFocusHandle is null || (FocusStyle is null && InFocusStyle is null && FocusVisibleStyle is null))
            && (hitbox is null || window.ActiveDrag is null))
        {
            if (HoverStyle is { } hover && window.ActiveDrag is null &&
                (hitbox is not null ? window.IsHitboxHovered(hitbox.Id, false, track: false) : state?.Hovered == true))
                return new Style().Refine(BaseStyle).Refine(hover);
            return frame is null ? window.ResolveDivBaseStyle(BaseStyle, null) : window.ResolveFrameDivBaseStyle(BaseStyle, frame);
        }

        Style? style = shareStyle ? null : new Style().Refine(BaseStyle);
        if (TrackedFocusHandle is { } fh && (InFocusStyle is not null || FocusStyle is not null || FocusVisibleStyle is not null))
        {
            if (InFocusStyle is not null && fh.WithinFocused(window)) Layer(ref style, InFocusStyle);
            if (FocusStyle is not null && fh.IsFocused(window)) Layer(ref style, FocusStyle);
            if (FocusVisibleStyle is not null && fh.IsFocused(window) && window.LastInputWasKeyboard) Layer(ref style, FocusVisibleStyle);
        }
        bool dragging = window.ActiveDrag is not null;
        if (!dragging)
        {
            if (GroupHoverStyle is { } gh)
            {
                // The group stack only exists while ancestors paint; layout/prepaint use the state the mouse-move listener stored.
                bool groupHovered = window.GroupHitbox(gh.Group) is { } gid ? window.IsHitboxHovered(gid, false, track: false) : state?.GroupHovered ?? false;
                if (groupHovered) Layer(ref style, gh.Style);
            }
            if (HoverStyle is not null)
            {
                bool hovered = hitbox is not null ? window.IsHitboxHovered(hitbox.Id, false, track: false) : state?.Hovered ?? false;
                if (hovered) Layer(ref style, HoverStyle);
            }
        }
        else if (hitbox is not null && window.ActiveDrag is { } drag)
        {
            // div.rs order: group drag-over styles, then the element's own drag-over styles.
            bool can = CanDrop?.Invoke(drag.Value, window, cx) ?? true;
            if (can)
            {
                foreach (var (t, group, s) in OrEmpty(_groupDragOverStyles))
                    if (t.IsInstanceOfType(drag.Value) && window.GroupHitbox(group) is { } gid && window.IsHitboxHovered(gid, false)) Layer(ref style, s);
                if (hitbox.IsHovered(window))
                    foreach (var (t, f) in OrEmpty(_dragOverStyles))
                        if (t.IsInstanceOfType(drag.Value)) Layer(ref style, f(new StyleRefinement()));
            }
        }
        if (state is not null)
        {
            if (state.ClickedGroup && GroupActiveStyle is { } ga) Layer(ref style, ga.Style);
            if (state.ClickedElement && ActiveStyle is not null) Layer(ref style, ActiveStyle);
        }
        return style ?? (frame is null ? window.ResolveDivBaseStyle(BaseStyle, null) : window.ResolveFrameDivBaseStyle(BaseStyle, frame));
    }

    // Refines a private copy of the base style with one state layer; the shared base style is never written.
    void Layer(ref Style? style, StyleRefinement refinement) => (style ??= new Style().Refine(BaseStyle)).Refine(refinement);

    // ------------------------------------------------------------------------------------------------ paint

    /// <summary>Paint phase: registers listeners, focus, cursor, tooltips and accessibility, then calls paintChildren inside the style's paint.</summary>
    public void Paint(GlobalElementId? id, Bounds bounds, Hitbox? hitbox, Window window, App cx, Action<Style, Window, App> paintChildren)
        => Paint(id, bounds, hitbox, window, cx, paintChildren, static (style, w, app, callback) => callback(style, w, app), shareStyle: false);

    internal void Paint<T>(GlobalElementId? id, Bounds bounds, Hitbox? hitbox, Window window, App cx, T args,
        Action<Style, Window, App, T> paintChildren, bool shareStyle = true, DivFrameState? frame = null)
    {
        Hovered = hitbox is null ? null : window.IsHitboxHovered(hitbox.Id, ignoreKeyboardModality: false, track: false);
        WithState(id, window, (Owner: this, id, bounds, hitbox, App: cx, args, paintChildren, shareStyle, frame), static (state, w, call) =>
        {
            var (owner, elementId, bounds, hitbox, app, args, callback, shareStyle, frame) = call;
            var style = owner.ComputeStyleInternal(hitbox, state, w, app, shareStyle, frame);
            owner.WatchHover(hitbox, state, w);
            owner.PaintSurfacePointerListeners(hitbox, state, w);
            if (w.CollectInputNodes) w.RecordInputNode(owner.DescribeNode(elementId, bounds, hitbox, state, style, w));
            if (elementId is not null) w.SetDispatchNodeElementId(elementId);
            if (style.Visibility == Visibility.Hidden) return true;
            int a11y = owner.RecordAccessibility(elementId, bounds, state, w, app);
            style.Paint(bounds, w, app, (owner, elementId, hitbox, state, a11y, args, callback), static (style, bounds, window, cx, call) =>
            {
                var (owner, elementId, hitbox, state, a11y, args, callback) = call;
                using var text = window.PushTextStyleScope(style.Text);
                using var mask = window.PushContentMaskScope(OverflowMask(style, bounds));
                if (owner.TabGroup) window.BeginTabGroup(owner.TabIndex ?? 0);
                if (owner.TrackedFocusHandle is { } fh)
                {
                    window.SetFocusHandle(fh, cx);
                    if (elementId is not null) window.SetFocusOwner(fh.Id, elementId);
                    if (owner.Aria is { Secure: true }) window.MarkSecureFocus(fh.Id);   // recorder redaction + IPlatformInputHandler.IsSecure
                }
                if (hitbox is not null)
                {
                    if (window.ActiveDrag is { CursorStyle: { } dc }) window.SetWindowCursorStyle(dc);
                    else if (style.Cursor is { } cur) window.SetCursorStyle(cur, hitbox);
                    if (owner.Group is not null) window.PushGroupHitbox(owner.Group, hitbox.Id);
                    owner.PaintMouseListeners(hitbox, state, bounds, window, cx);
                    owner.PaintScrollListener(hitbox, state, style, window);
                }
                owner.PaintKeyboardListeners(hitbox, state, window);
                if (a11y >= 0) window.PushAccessibilityParent(a11y);
                callback(style, window, cx, args);
                if (a11y >= 0) window.PopAccessibilityParent();
                if (hitbox is not null && owner.ScrollFor(state) is { } sh && !style.ScrollbarHidden) owner.PaintScrollbars(sh, bounds, style, window);
                if (hitbox is not null && owner.Group is not null) window.PopGroupHitbox(owner.Group);
                if (owner.TabGroup) window.EndTabGroup();
            });
            return true;
        });
    }

    InputNodeInfo DescribeNode(GlobalElementId? id, Bounds bounds, Hitbox? hitbox, InteractiveElementState? state, Style style, Window window)
    {
        var fh = TrackedFocusHandle;
        var listeners = new List<string>();
        void Add(string name, int count) { if (count > 0) listeners.Add(count == 1 ? name : $"{name}×{count}"); }
        Add("MouseDown", (_mouseDownListeners?.Count ?? 0)); Add("MouseUp", (_mouseUpListeners?.Count ?? 0)); Add("MouseMove", (_mouseMoveListeners?.Count ?? 0));
        Add("MouseExit", (_mouseExitListeners?.Count ?? 0)); Add("ScrollWheel", (_scrollWheelListeners?.Count ?? 0)); Add("Click", (_clickListeners?.Count ?? 0));
        Add("AuxClick", (_auxClickListeners?.Count ?? 0)); Add("KeyDown", (_keyDownListeners?.Count ?? 0)); Add("KeyUp", (_keyUpListeners?.Count ?? 0));
        Add("ModifiersChanged", (_modifiersChangedListeners?.Count ?? 0)); Add("Drop", (_dropListeners?.Count ?? 0));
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
            Listeners: listeners, Actions: OrEmpty(_actionListeners).Select(a => a.Type.Name).Distinct().ToList(),
            ScrollOffset: scroll?.Offset, ScrollMax: scroll?.MaxOffset);
    }

    void PaintMouseListeners(Hitbox hitbox, InteractiveElementState? state, Bounds bounds, Window window, App cx)
    {
        // The fixed handlers (focus on press, OnHover, active state, click and drag) are static and read per-paint state objects;
        // other closures are made only in the branches that register them. Registration order is unchanged.
        var handlers = state is not null || TrackedFocusHandle is not null ? new MouseHandlers(this, hitbox, state) : null;
        if (TrackedFocusHandle is { } focusHandle)
        {
            handlers!.Focus = focusHandle;
            window.OnMouseEvent<MouseDownEvent>(handlers, MouseHandlers.FocusOnPress);
        }
        RegisterHitboxListeners(_mouseDownListeners, hitbox, window);
        RegisterHitboxListeners(_mouseUpListeners, hitbox, window);
        RegisterHitboxListeners(_mouseMoveListeners, hitbox, window);
        RegisterHitboxListeners(_mouseExitListeners, hitbox, window);
        RegisterHitboxListeners(_scrollWheelListeners, hitbox, window);
        RegisterHitboxListeners(MousePressureListeners, hitbox, window);
        RegisterHitboxListeners(PinchListeners, hitbox, window);

        if (_dropListeners is { Count: > 0 } dropListeners) PaintDropListener(dropListeners.ToArray(), CanDrop, hitbox, window);

        if (state is null) return;

        if ((_clickListeners?.Count ?? 0) > 0 || (_auxClickListeners?.Count ?? 0) > 0 || DragListener is not null)
        {
            var click = new ClickHandlers(hitbox, state, _clickListeners?.ToArray() ?? [], _auxClickListeners?.ToArray() ?? [], DragListener);
            window.OnMouseEvent<MouseDownEvent>(click, ClickHandlers.Press);
            if (DragListener is not null) window.OnMouseEvent<MouseMoveEvent>(click, ClickHandlers.StartDrag);
            window.OnMouseEvent<MouseUpEvent>(click, ClickHandlers.Release);
        }

        if (TooltipBuilder is { } tooltip) PaintTooltipListeners(tooltip, TooltipHoverable, TooltipShowDelay ?? Window.TooltipDelay, hitbox, state, window);

        if (HoverListener is { } hoverListener)
        {
            handlers!.HoverListener = hoverListener;
            window.OnMouseEvent<MouseMoveEvent>(handlers, MouseHandlers.HoverMove);
            window.OnMouseEvent<MouseExitEvent>(handlers, MouseHandlers.HoverExit);
        }

        // Active (pressed) state: always registered so a mouse up arriving before the next frame still clears it.
        handlers!.StyledActive = ActiveStyle is not null || GroupActiveStyle is not null;
        if (handlers.StyledActive) Window.TrackPaintInput(InteractionInput);
        window.OnMouseEvent<MouseUpEvent>(handlers, MouseHandlers.ActiveRelease);
        handlers.ActiveGroup = GroupActiveStyle is { } gas ? window.GroupHitbox(gas.Group) : null;
        window.OnMouseEvent<MouseDownEvent>(handlers, MouseHandlers.ActivePress);
    }

    static void RegisterHitboxListeners<TEvent>(List<Action<TEvent, DispatchPhase, Hitbox, Window, App>>? listeners, Hitbox hitbox, Window window)
        where TEvent : PlatformInput
    {
        if (listeners is null) return;
        foreach (var listener in listeners) window.OnMouseEvent<TEvent>(new HitboxListener<TEvent>(listener, hitbox), HitboxListener<TEvent>.Dispatch);
    }

    static void PaintDropListener((Type Type, Action<object, Window, App> Listener)[] drops, Func<object, Window, App, bool>? canDrop, Hitbox hitbox, Window window)
    {
        window.OnMouseEvent<MouseUpEvent>((e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble || w.ActiveDrag is not { } drag || !hitbox.IsHovered(w)) return;
            foreach (var (t, l) in drops)
            {
                if (!t.IsInstanceOfType(drag.Value)) continue;
                if (canDrop is not null && !canDrop(drag.Value, w, app)) continue;
                w.EndActiveDrag();
                l(drag.Value, w, app);
                app.StopPropagation();
                return;
            }
        });
    }

    // An element's own mouse listener with the hitbox it was painted with.
    sealed class HitboxListener<TEvent>(Action<TEvent, DispatchPhase, Hitbox, Window, App> listener, Hitbox hitbox) where TEvent : PlatformInput
    {
        readonly Action<TEvent, DispatchPhase, Hitbox, Window, App> _listener = listener;
        readonly Hitbox _hitbox = hitbox;

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> Dispatch = static (self, input, phase, w, app) =>
        {
            if (input is not TEvent e) return;
            var l = (HitboxListener<TEvent>)self;
            l._listener(e, phase, l._hitbox, w, app);
        };
    }

    // Per-paint state of the focus-on-press, OnHover and active-state handlers. A frame's listeners read the hitbox and group
    // they were painted with while the next frame paints, so every paint makes its own.
    sealed class MouseHandlers(Interactivity owner, Hitbox hitbox, InteractiveElementState? state)
    {
        readonly Interactivity _owner = owner;
        readonly Hitbox _hitbox = hitbox;
        readonly InteractiveElementState? _state = state;
        public FocusHandle? Focus;
        public Action<bool, Window, App>? HoverListener;
        public HitboxId? ActiveGroup;
        public bool StyledActive;

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> FocusOnPress = static (self, input, phase, w, app) =>
        {
            if (input is not MouseDownEvent) return;
            var h = (MouseHandlers)self;
            if (phase == DispatchPhase.Bubble && h._hitbox.IsHovered(w) && !w.DefaultPrevented)
            {
                w.Focus(h.Focus!);
                w.PreventDefault(); // a focusable ancestor must not steal focus back
            }
        };

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> HoverMove = static (self, input, phase, w, app) =>
        {
            if (input is not MouseMoveEvent || phase != DispatchPhase.Bubble) return;
            var h = (MouseHandlers)self;
            h.UpdateHover(h._state!.PendingMouseDown is null && w.ActiveDrag is null && h._hitbox.IsHovered(w), w, app);
        };

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> HoverExit = static (self, input, phase, w, app) =>
        {
            if (input is MouseExitEvent && phase == DispatchPhase.Bubble) ((MouseHandlers)self).UpdateHover(false, w, app);
        };

        void UpdateHover(bool hovered, Window w, App app)
        {
            var state = _state!;
            if (state.HoverListenerState == hovered) return;
            state.HoverListenerState = hovered;
            HoverListener!(hovered, w, app);
        }

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> ActiveRelease = static (self, input, phase, w, app) =>
        {
            if (input is not MouseUpEvent) return;
            var h = (MouseHandlers)self;
            var state = h._state!;
            if (phase == DispatchPhase.Capture && (state.ClickedElement || state.ClickedGroup))
            {
                state.ClickedElement = state.ClickedGroup = false;
                h._owner.Active = false;
                h.RefreshActive(w);
            }
        };

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> ActivePress = static (self, input, phase, w, app) =>
        {
            if (input is not MouseDownEvent) return;
            var h = (MouseHandlers)self;
            if (phase != DispatchPhase.Bubble || w.DefaultPrevented && h._owner.TrackedFocusHandle is null) return;
            var state = h._state!;
            bool groupHovered = h.ActiveGroup is { } g && w.IsHitboxHovered(g, false);
            bool hovered = h._hitbox.IsHovered(w);
            if ((groupHovered || hovered) && (state.ClickedElement != hovered || state.ClickedGroup != groupHovered))
            {
                state.ClickedElement = hovered; state.ClickedGroup = groupHovered;
                h._owner.Active = hovered;
                h.RefreshActive(w);
            }
        };

        void RefreshActive(Window w)
        {
            if (!StyledActive)
            {
                if (w.CollectInputNodes) w.RefreshTrackedPaint();
                return;
            }
            _owner.InteractionInput.Invalidate();
            if (_owner.ActiveStyle?.AffectsLayout == true || _owner.GroupActiveStyle?.Style.AffectsLayout == true || w.InspectingInteractionLayout)
                w.RefreshInteractionLayout();
            else w.RefreshTrackedPaint();
        }
    }

    // Per-paint state of the click and drag handlers: the listeners as painted, and the press captured between capture and bubble.
    sealed class ClickHandlers(Hitbox hitbox, InteractiveElementState state, Action<ClickEvent, Window, App>[] clicks,
        Action<ClickEvent, Window, App>[] aux, DragSource? drag)
    {
        readonly Hitbox _hitbox = hitbox;
        readonly InteractiveElementState _state = state;
        readonly Action<ClickEvent, Window, App>[] _clicks = clicks, _aux = aux;
        readonly DragSource? _drag = drag;
        MouseDownEvent? _captured;

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> Press = static (self, input, phase, w, app) =>
        {
            if (input is not MouseDownEvent e) return;
            var c = (ClickHandlers)self;
            if (phase == DispatchPhase.Bubble && (e.Button == MouseButton.Left || c._aux.Length > 0) && c._hitbox.IsHovered(w))
            {
                c._state.PendingMouseDown = e;
            }
        };

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> StartDrag = static (self, input, phase, w, app) =>
        {
            if (input is not MouseMoveEvent e) return;
            var c = (ClickHandlers)self;
            var state = c._state;
            if (phase != DispatchPhase.Bubble || state.PendingMouseDown is not { Button: MouseButton.Left } down || w.ActiveDrag is not null) return;
            var d = e.Position - down.Position;
            if (MathF.Sqrt(d.X * d.X + d.Y * d.Y) <= DragSource.Threshold) return;
            state.ClickedElement = state.ClickedGroup = false;
            state.PendingMouseDown = null;
            var drag = c._drag!;
            var cursorOffset = e.Position - c._hitbox.Bounds.Origin;
            ulong firstNewEntity = app.Core.NextEntityId;
            var preview = drag.Render(drag.Value, cursorOffset, w, app);
            var ownsPreview = ReferenceEquals(preview.Entity.Slot.Core, app.Core) && preview.EntityId.Value >= firstNewEntity;
            w.StartDrag(new ActiveDrag(drag.Value, preview, cursorOffset, drag.CursorStyle), ownsPreview);
            app.StopPropagation();
        };

        public static readonly Action<object, PlatformInput, DispatchPhase, Window, App> Release = static (self, input, phase, w, app) =>
        {
            if (input is not MouseUpEvent e) return;
            var c = (ClickHandlers)self;
            if (phase == DispatchPhase.Capture)
            {
                // Cleared in capture so a listener that stops propagation can't leave a stale press behind.
                if (c._state.PendingMouseDown is { } pd) { c._captured = c._hitbox.IsHovered(w) ? pd : null; c._state.PendingMouseDown = null; }
            }
            else if (c._captured is { } down)
            {
                c._captured = null;
                var click = new ClickEvent { Down = down, Up = e, Bounds = c._hitbox.Bounds };
                foreach (var l in down.Button == MouseButton.Left ? c._clicks : c._aux) l(click, w, app);
            }
        };
    }

    // Tooltip: shown after the mouse rests on the hitbox for the show delay (Window.TooltipDelay unless .TooltipShowDelay); hidden when
    // the mouse leaves, a button is pressed or a drag starts (GPUI: div.rs register_tooltip / handle_tooltip_mouse_move). A hoverable
    // tooltip (GPUI: hoverable_tooltip) stays while the mouse is over the element or the tooltip, survives presses inside the tooltip,
    // and hides Window.HoverableTooltipHideDelay after the mouse left both (GPUI: handle_tooltip_check_visible_and_update).
    static void PaintTooltipListeners(Func<Window, App, AnyView> build, bool hoverable, TimeSpan showDelay, Hitbox hitbox, InteractiveElementState state, Window window)
    {
        state.TooltipHitbox = hitbox.Id;
        void CancelHide() { if (state.TooltipHidePending) { state.TooltipHidePending = false; state.TooltipHideGeneration++; } }
        void Hide(Window w) { w.CancelTooltipShow(state); CancelHide(); w.HideTooltip(state); }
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
            int gen = w.ScheduleTooltipShow(state);
            app.Platform.Dispatcher.DispatchAfter(showDelay, () =>
            {
                if (state.TooltipGeneration != gen || !state.TooltipScheduled || w.IsClosed) return;
                w.ShowTooltip(build, state);
            });
        });
        window.OnMouseEvent<MouseDownEvent>((e, phase, w, app) =>
        {
            if (phase == DispatchPhase.Capture && !(hoverable && Shown(w) && w.IsMouseOverTooltip)) Hide(w);
        });
        window.OnMouseEvent<MouseExitEvent>((e, phase, w, app) => { if (phase == DispatchPhase.Bubble) Hide(w); });
    }

    void WatchHover(Hitbox? hitbox, InteractiveElementState? state, Window window)
    {
        if (HoverStyle is { } hover && hitbox is not null)
            window.WatchHover(hitbox.Id, state, group: false, InteractionInput, hover.AffectsLayout);
        if (GroupHoverStyle is { } group && window.GroupHitbox(group.Group) is { } groupHitbox)
            window.WatchHover(groupHitbox, state, group: true, InteractionInput, group.Style.AffectsLayout);
    }

    void PaintKeyboardListeners(Hitbox? hitbox, InteractiveElementState? state, Window window)
    {
        if (KeyContext is not null) window.SetKeyContext(KeyContext);
        foreach (var l in OrEmpty(_keyDownListeners)) window.OnKeyEvent<KeyDownEvent>(l);
        foreach (var l in OrEmpty(_keyUpListeners)) window.OnKeyEvent<KeyUpEvent>(l);
        foreach (var l in OrEmpty(_modifiersChangedListeners)) window.OnModifiersChanged(l);
        foreach (var (t, l) in OrEmpty(_actionListeners)) window.OnActionListener(t, l);

        // Keyboard activation: Enter/Space down then up on the focused element fires click listeners, unless focus moved
        // or another key was released in between (behavior mirrors div.rs keyboard click handling).
        if (state is not null && _clickListeners is { Count: > 0 } clickListeners && TrackedFocusHandle is { } fh && fh.IsFocused(window))
            PaintKeyboardActivation(clickListeners.ToArray(), hitbox?.Bounds ?? default, state, window);
    }

    static void PaintKeyboardActivation(Action<ClickEvent, Window, App>[] clicks, Bounds bounds, InteractiveElementState state, Window window)
    {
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

    void PaintScrollListener(Hitbox hitbox, InteractiveElementState? state, Style style, Window window)
    {
        if (ScrollFor(state) is not { } scroll) return;
        PaintScrollWheel(hitbox, scroll, style.OverflowX, style.OverflowY, style.RestrictScrollToAxis, window.TextStyle().LineHeightPx(window.RemSize), window);
    }

    static void PaintScrollWheel(Hitbox hitbox, ScrollHandle scroll, Overflow ox, Overflow oy, bool restrict, float lineHeight, Window window)
    {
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
