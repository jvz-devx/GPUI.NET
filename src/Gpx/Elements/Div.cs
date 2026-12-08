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
    internal readonly List<AnyElement> Children = new();
    internal Hitbox? Hitbox;
    internal Style? Style;
}

/// <summary>A flex/block container with style, children and interactivity (GPUI: Div).</summary>
public sealed class Div : Element<DivFrameState, DivFrameState>, IStyled, IParentElement, IStatefulInteractiveElement
{
    readonly List<AnyElement> _children = new();
    readonly DivFrameState _state = new();

    /// <summary>Listeners, state and style of the div.</summary>
    public Interactivity Interactivity { get; } = new();
    /// <summary>Base style (same object as Interactivity.BaseStyle).</summary>
    public StyleRefinement Style => Interactivity.BaseStyle;
    /// <inheritdoc/>
    public override ElementId? ElementId => Interactivity.ElementId;
    /// <summary>The children added so far.</summary>
    public IReadOnlyList<AnyElement> ChildElements => _children;
    /// <summary>Adds an already type-erased child.</summary>
    public void AddChild(AnyElement child) => _children.Add(child);

    /// <inheritdoc/>
    public override (LayoutId, DivFrameState) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var state = _state;
        state.Children.Clear();
        state.Children.AddRange(_children);
        var layoutId = Interactivity.RequestLayout(id, window, cx, state, static (style, w, c, frame) =>
        {
            frame.Style = style;
            var ids = frame.Children.Count == 0 ? [] : new LayoutId[frame.Children.Count];
            using (w.PushTextStyleScope(style.Text))
                for (int i = 0; i < ids.Length; i++) ids[i] = frame.Children[i].RequestLayout(w, c);
            return w.RequestLayout(style, ids, c);
        });
        return (layoutId, state);
    }

    /// <inheritdoc/>
    public override DivFrameState Prepaint(GlobalElementId? id, Bounds bounds, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        // Content size = extent of children (plus trailing padding), used for scroll limits.
        float right = bounds.Right, bottom = bounds.Bottom;
        foreach (var c in st.Children)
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
        Interactivity.Prepaint(id, bounds, contentSize, window, cx, (st, bounds, Interactivity), static (style, scrollOffset, hitbox, w, c, args) =>
        {
            var (frame, bounds, interactivity) = args;
            frame.Hitbox = hitbox;
            frame.Style = style;
            if (style.Display == Display.None) return;
            using (w.PushElementOpacityScope(style.Opacity))
            using (w.PushTextStyleScope(style.Text))
            using (w.PushContentMaskScope(ClipMask(style, bounds, w.RemSize)))
            using (w.PushElementOffsetScope(scrollOffset))
                foreach (var child in frame.Children) child.Prepaint(w, c);
            // Scroll containers report child bounds for ScrollHandle item queries and ScrollToItem.
            if (style.OverflowX == Overflow.Scroll || style.OverflowY == Overflow.Scroll || interactivity.TrackedScrollHandle is not null)
            {
                var childBounds = new Bounds[frame.Children.Count];
                for (int i = 0; i < childBounds.Length; i++) childBounds[i] = frame.Children[i].Bounds;
                interactivity.RecordChildBounds(childBounds);
            }
        }, previous: st.Style);
        return st;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref DivFrameState layout, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        if (st.Style is { Display: Display.None }) return;
        using var opacity = window.PushElementOpacityScope(st.Style?.Opacity);
        Interactivity.Paint(id, bounds, st.Hitbox, window, cx, (st, bounds, id), static (style, w, c, args) =>
        {
            using var text = w.PushTextStyleScope(style.Text);
            using var mask = w.PushContentMaskScope(ClipMask(style, args.bounds, w.RemSize));
#if DEBUG
            PaintDebugLabel(args.id, args.st.Hitbox, style, w, c);
#endif
            foreach (var child in args.st.Children) child.Paint(w, c);
        }, previous: st.Style);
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
