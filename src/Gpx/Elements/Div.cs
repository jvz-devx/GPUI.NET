// The general-purpose container element (GPUI: div() in gpui/src/elements/div.rs). Styling via Styled extension
// methods, children via ParentElement extensions, interaction via the composed Interactivity.
namespace Gpx;

/// <summary>Elements that accept children (GPUI: ParentElement).</summary>
public interface IParentElement
{
    /// <summary>Adds a type-erased child.</summary>
    void AddChild(AnyElement child);
}

/// <summary>Child helpers for elements that take children (Div and others).</summary>
public static class ParentElementExtensions
{
    /// <summary>Adds a child element (GPUI: .child()).</summary>
    public static T Child<T>(this T e, IIntoElement child) where T : IParentElement { e.AddChild(child.IntoElement()); return e; }
    /// <summary>Adds a text child.</summary>
    public static T Child<T>(this T e, string text) where T : IParentElement { e.AddChild(new StyledText(text).IntoElement()); return e; }
    /// <summary>Adds children (GPUI: .children()).</summary>
    public static T Children<T>(this T e, IEnumerable<IIntoElement> children) where T : IParentElement
    {
        foreach (var c in children) e.AddChild(c.IntoElement());
        return e;
    }
    /// <summary>Adds the children in order.</summary>
    public static T Children<T>(this T e, params IIntoElement[] children) where T : IParentElement => e.Children((IEnumerable<IIntoElement>)children);
    /// <summary>Adds one text child per string.</summary>
    public static T Children<T>(this T e, IEnumerable<string> texts) where T : IParentElement
    {
        foreach (var s in texts) e.AddChild(new StyledText(s).IntoElement());
        return e;
    }
}

/// <summary>Per-frame layout state of a Div.</summary>
public sealed class DivFrameState
{
    static readonly List<AnyElement> EmptyChildren = [];
    List<AnyElement>? _children;
    internal List<AnyElement> Children => _children ??= new();
    internal List<AnyElement> LayoutChildren => _children ?? EmptyChildren;
    internal Hitbox? Hitbox;
    internal Style? Style;
    // The base style (refinement without state styles) and the frame stamp it was last checked in
    // (Window.ResolveFrameDivBaseStyle).
    internal Style? BaseStyle;
    internal long BaseStyleStamp;

    internal void SetChildren(List<AnyElement>? children)
    {
        _children?.Clear();
        if (children is { Count: > 0 }) (_children ??= new()).AddRange(children);
    }
}

/// <summary>A flex/block container with style, children and interactivity (GPUI: Div).</summary>
public sealed class Div : Element<DivFrameState, DivFrameState>, IStyled, IParentElement, IStatefulInteractiveElement
{
    List<AnyElement>? _children;
    readonly DivFrameState _state = new();
    Interactivity? _interactivity;

    /// <summary>Listeners, state and style of the div.</summary>
    public Interactivity Interactivity => _interactivity ??= new(Style);
    /// <summary>Base style (same object as Interactivity.BaseStyle). A div resolves it once per frame, so restyle a div before its
    /// layout: a change made later in the same frame shows from the next frame.</summary>
    public StyleRefinement Style { get; } = new();
    /// <inheritdoc/>
    public override ElementId? ElementId => _interactivity?.ElementId;
    /// <summary>The children added so far.</summary>
    public IReadOnlyList<AnyElement> ChildElements => _children ??= new();
    /// <summary>Adds an already type-erased child.</summary>
    public void AddChild(AnyElement child) => (_children ??= new()).Add(child);

    Interactivity? InteractivityForFrame => _interactivity ??
        (Style.Cursor is not null || Style.OverflowX == Overflow.Scroll || Style.OverflowY == Overflow.Scroll ? Interactivity : null);

    /// <inheritdoc/>
    public override (LayoutId, DivFrameState) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var state = _state;
        state.SetChildren(_children);
        var layoutId = (InteractivityForFrame ?? (id is null ? null : Interactivity)) is { } interactivity
            ? interactivity.RequestLayout(id, window, cx, state, LayoutChildren, frame: state)
            : LayoutChildren(window.ResolveFrameDivBaseStyle(Style, state), window, cx, state);
        return (layoutId, state);
    }

    static LayoutId LayoutChildren(Style style, Window window, App cx, DivFrameState frame)
    {
        frame.Style = style;
        var children = frame.LayoutChildren;
        var ids = children.Count == 0 ? [] : new LayoutId[children.Count];
        using (window.PushTextStyleScope(style.Text))
            for (int index = 0; index < ids.Length; index++) ids[index] = children[index].RequestLayout(window, cx);
        return window.RequestLayout(style, ids, cx);
    }

    /// <inheritdoc/>
    public override DivFrameState Prepaint(GlobalElementId? id, Bounds bounds, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        if ((InteractivityForFrame ?? (id is null ? null : Interactivity)) is not { } interaction)
        {
            var style = st.Style = window.ResolveFrameDivBaseStyle(Style, st);
            st.Hitbox = null;
            using var mask = window.PushContentMaskScope(Gpx.Interactivity.OverflowMask(style, bounds));
            PrepaintChildren(style, bounds, Point.Zero, window, cx, st);
            return st;
        }
        // Content size = extent of children (plus trailing padding), used for scroll limits.
        float right = bounds.Right, bottom = bounds.Bottom;
        foreach (var c in st.LayoutChildren)
        {
            var cb = window.LayoutBounds(c.LayoutId);
            right = MathF.Max(right, cb.Right); bottom = MathF.Max(bottom, cb.Bottom);
        }
        if (st.Style is { } s0)
        {
            right += s0.PaddingRight.ResolveAbsolute(window.RemSize, bounds.Width) + s0.BorderRight.ResolveAbsolute(window.RemSize);
            bottom += s0.PaddingBottom.ResolveAbsolute(window.RemSize, bounds.Width) + s0.BorderBottom.ResolveAbsolute(window.RemSize);
        }
        var contentSize = new Size(MathF.Max(bounds.Width, right - bounds.Left), MathF.Max(bounds.Height, bottom - bounds.Top));
        interaction.Prepaint(id, bounds, contentSize, window, cx, (st, bounds, interaction), static (style, scrollOffset, hitbox, w, c, args) =>
        {
            var (frame, bounds, interactivity) = args;
            frame.Hitbox = hitbox;
            frame.Style = style;
            if (style.Display == Display.None) return;
            PrepaintChildren(style, bounds, scrollOffset, w, c, frame);
            // Scroll containers report child bounds for ScrollHandle item queries and ScrollToItem.
            if (style.OverflowX == Overflow.Scroll || style.OverflowY == Overflow.Scroll || interactivity.TrackedScrollHandle is not null)
            {
                var children = frame.LayoutChildren;
                var childBounds = new Bounds[children.Count];
                for (int i = 0; i < childBounds.Length; i++) childBounds[i] = children[i].Bounds;
                interactivity.RecordChildBounds(childBounds);
            }
        }, frame: st);
        return st;
    }

    static void PrepaintChildren(Style style, Bounds bounds, Point scrollOffset, Window window, App cx, DivFrameState frame)
    {
        if (style.Display == Display.None) return;
        using (window.PushElementOpacityScope(style.Opacity))
        using (window.PushTextStyleScope(style.Text))
        using (window.PushContentMaskScope(ClipMask(style, bounds, window.RemSize)))
        using (window.PushElementOffsetScope(scrollOffset))
            foreach (var child in frame.LayoutChildren) child.Prepaint(window, cx);
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref DivFrameState layout, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        if (st.Style is { Display: Display.None }) return;
        using var opacity = window.PushElementOpacityScope(st.Style?.Opacity);
        if ((InteractivityForFrame ?? (window.CollectInputNodes || id is not null ? Interactivity : null)) is { } interaction)
        {
            interaction.Paint(id, bounds, st.Hitbox, window, cx, (st, bounds, id), static (style, w, c, args) =>
                PaintChildren(style, args.bounds, w, c, args.st, args.id), frame: st);
        }
        else
        {
            var style = window.ResolveFrameDivBaseStyle(Style, st);
            style.Paint(bounds, window, cx, st, static (style, bounds, w, c, frame) =>
            {
                using var mask = w.PushContentMaskScope(Gpx.Interactivity.OverflowMask(style, bounds));
                PaintChildren(style, bounds, w, c, frame, null);
            });
        }
    }

    static void PaintChildren(Style style, Bounds bounds, Window window, App cx, DivFrameState frame, GlobalElementId? id)
    {
        using var text = window.PushTextStyleScope(style.Text);
        using var mask = window.PushContentMaskScope(ClipMask(style, bounds, window.RemSize));
#if DEBUG
        PaintDebugLabel(id, frame.Hitbox, style, window, cx);
#endif
        foreach (var child in frame.LayoutChildren) child.Paint(window, cx);
    }

#if DEBUG
    // gpui div.rs paint_debug_info (debug builds): an element with an id and a hitbox, under debug / debug_below, shows its global id as
    // 10px text at its top-left while hovered (before its children, like upstream). Source-location jumps are not ported.
    static void PaintDebugLabel(GlobalElementId? id, Hitbox? hitbox, Style style, Window window, App cx)
    {
        if (id is not { } gid || hitbox is null || !(style.Debug || style.DebugBelow || window.DebugBelowDepth > 0) || !hitbox.IsHovered(window)) return;
        var text = gid.ToString();
        if (text.Length == 0) return;
        var line = window.TextSystem.ShapeLine(text, 10, [window.TextStyle().ToRun(text.Length)]);
        line.Paint(hitbox.Bounds.Origin, 10, window, cx);
    }
#endif

    /// <summary>Clip rectangle for overflow (null when both axes are visible).</summary>
    internal static Bounds? ClipMask(Style style, Bounds bounds, float remSize = 16)
    {
        bool cx = style.OverflowX != Overflow.Visible, cy = style.OverflowY != Overflow.Visible;
        if (!cx && !cy) return null;
        // Children are clipped inside a visible border (gpui/src/style.rs Style::overflow_mask).
        if (style.BorderColor is { A: > 0 }) bounds = bounds.Inset(style.ResolvedBorderWidths(remSize));
        const float Big = 1e7f;
        float l = cx ? bounds.Left : -Big, r = cx ? bounds.Right : Big;
        float t = cy ? bounds.Top : -Big, b = cy ? bounds.Bottom : Big;
        return Bounds.FromCorners(new Point(l, t), new Point(r, b));
    }
}
