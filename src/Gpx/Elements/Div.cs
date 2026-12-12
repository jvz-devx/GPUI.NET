// The general-purpose container element (GPUI: div() in gpui/src/elements/div.rs). Styling via Styled extension
// methods, children via ParentElement extensions, interaction via the composed Interactivity.
namespace Gpx;

/// <summary>Elements that accept children (GPUI: ParentElement).</summary>
public interface IParentElement
{
    /// <summary>Adds a type-erased child.</summary>
    /// <param name="child">The child, appended after the children added so far.</param>
    void AddChild(AnyElement child);
}

/// <summary>Child helpers for elements that take children (Div and others).</summary>
public static class ParentElementExtensions
{
    /// <summary>Adds a child element (GPUI: .child()).</summary>
    /// <typeparam name="T">The parent element type, kept so the call chains.</typeparam>
    /// <param name="e">The parent.</param>
    /// <param name="child">The child, appended after the children added so far; an entity whose state implements
    /// <see cref="IRender{T}"/> is added as a view.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Child<T>(this T e, IIntoElement child) where T : IParentElement { e.AddChild(child.IntoElement()); return e; }
    /// <summary>Adds a text child.</summary>
    /// <typeparam name="T">The parent element type, kept so the call chains.</typeparam>
    /// <param name="e">The parent.</param>
    /// <param name="text">The text, shown with the inherited text style; null adds an empty text element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Child<T>(this T e, string text) where T : IParentElement { e.AddChild(new StyledText(text).IntoElement()); return e; }
    /// <summary>Adds children in order, inline or as a sequence (GPUI: .children()).</summary>
    /// <typeparam name="T">The parent element type, kept so the call chains.</typeparam>
    /// <param name="e">The parent.</param>
    /// <param name="children">The children, enumerated once and appended in order.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Children<T>(this T e, params IEnumerable<IIntoElement> children) where T : IParentElement
    {
        foreach (var c in children) e.AddChild(c.IntoElement());
        return e;
    }
    /// <summary>Adds one text child per string.</summary>
    /// <typeparam name="T">The parent element type, kept so the call chains.</typeparam>
    /// <param name="e">The parent.</param>
    /// <param name="texts">The strings, enumerated once; each becomes a text element with the inherited text style.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Children<T>(this T e, IEnumerable<string> texts) where T : IParentElement
    {
        foreach (var s in texts) e.AddChild(new StyledText(s).IntoElement());
        return e;
    }
}

/// <summary>Per-frame layout state of a Div.</summary>
public sealed class DivFrameState
{
    internal DivFrameState() { }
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
        ClearCulled();
        _children?.Clear();
        if (children is { Count: > 0 }) (_children ??= new()).AddRange(children);
    }

    // Culling state (Div.CanCull): the children the last prepaint skipped and the bounds they had then (paint skips the same
    // children), and whether this div's subtree held something that can never be culled as of its last layout. Null while
    // neither applies, the shared instance while only the latter does, so a div carries one field.
    CullState? _cull;

    sealed class CullState
    {
        internal bool[] Flags = [];
        internal Bounds[] Bounds = [];
        internal int Count;
        internal bool Uncullable;
    }

    // Uncullable with nothing culled. Shared, so never written.
    static readonly CullState UncullableOnly = new() { Uncullable = true };

    internal int CulledCount => _cull?.Count ?? 0;

    internal bool Uncullable
    {
        get => _cull is { Uncullable: true };
        set
        {
            if (_cull is null || ReferenceEquals(_cull, UncullableOnly)) _cull = value ? UncullableOnly : null;
            else _cull.Uncullable = value;
        }
    }

    internal void ClearCulled()
    {
        if (_cull is not { Count: > 0 } cull) return;
        Array.Clear(cull.Flags);
        cull.Count = 0;
    }

    internal void Cull(int index, int childCount, Bounds bounds)
    {
        var cull = _cull;
        if (cull is null || ReferenceEquals(cull, UncullableOnly)) _cull = cull = new() { Uncullable = cull is not null };
        if (cull.Flags.Length < childCount) { cull.Flags = new bool[childCount]; cull.Bounds = new Bounds[childCount]; }
        cull.Flags[index] = true;
        cull.Bounds[index] = bounds;
        cull.Count++;
    }

    internal bool IsCulled(int index) => _cull is { Count: > 0 } cull && cull.Flags[index];

    /// <summary>Bounds of child index as of the last prepaint (window coordinates), culled or not.</summary>
    internal Bounds ChildBounds(int index) => IsCulled(index) ? _cull!.Bounds[index] : LayoutChildren[index].Bounds;
}

/// <summary>A flex/block container with style, children and interactivity (GPUI: Div).</summary>
public sealed class Div : Element<DivFrameState, DivFrameState>, IStyled, IParentElement, IStatefulInteractiveElement
{
    List<AnyElement>? _children;
    readonly DivFrameState _state = new();
    Interactivity? _interactivity;

    /// <summary>Listeners, state and style of the div.</summary>
    public Interactivity Interactivity => _interactivity ??= new(Style);
    /// <summary>Overflows with Scroll on an axis or tracks a ScrollHandle (the same test Interactivity uses).</summary>
    internal bool IsScrollContainer => _interactivity?.IsScrollable
        ?? (Style.OverflowX == Overflow.Scroll || Style.OverflowY == Overflow.Scroll);
    /// <summary>Base style (same object as Interactivity.BaseStyle). A div resolves it once per frame, so restyle a div before its
    /// layout: a change made later in the same frame shows from the next frame.</summary>
    public StyleRefinement Style { get; } = new();
    /// <inheritdoc/>
    public override ElementId? ElementId => _interactivity?.ElementId;
    /// <summary>The children added so far.</summary>
    public IReadOnlyList<AnyElement> ChildElements => _children ??= new();
    /// <summary>Adds an already type-erased child.</summary>
    /// <param name="child">The child, appended after the children added so far.</param>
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
        state.Uncullable = HoldsUncullable(state);
        return (layoutId, state);
    }

    // True when this div or a descendant can never be culled as of this layout: a non-div element, or a div that isn't
    // paint-inert. Children had their layout requested first, so their flags are current. Prepaint skips the cull check for
    // such subtrees; it is only used to refuse, since listeners can change between layout and a paint-only frame.
    bool HoldsUncullable(DivFrameState state)
    {
        if (_interactivity is { } interactivity ? !interactivity.IsPaintInert
            : Style.Cursor is not null || Style.OverflowX == Overflow.Scroll || Style.OverflowY == Overflow.Scroll)
            return true;
        foreach (var child in state.LayoutChildren)
            if (child.Inner is not Div div || div._state.Uncullable) return true;
        return false;
    }

    static LayoutId LayoutChildren(Style style, Window window, App cx, DivFrameState frame)
    {
        frame.Style = style;
        var children = frame.LayoutChildren;
        // The ids only live until the layout engine copies them, so short child lists use a stack buffer.
        Span<LayoutId> ids = children.Count <= 32 ? stackalloc LayoutId[children.Count] : new LayoutId[children.Count];
        using (window.PushTextStyleScope(style.Text))
            for (int index = 0; index < ids.Length; index++) ids[index] = children[index].RequestLayout(window, cx);
        return window.RequestLayout(style, ids, cx);
    }

    /// <inheritdoc/>
    public override DivFrameState Prepaint(GlobalElementId? id, Bounds bounds, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        st.ClearCulled();
        if ((InteractivityForFrame ?? (id is null ? null : Interactivity)) is not { } interaction)
        {
            var style = st.Style = window.ResolveFrameDivBaseStyle(Style, st);
            st.Hitbox = null;
            using var mask = window.PushContentMaskScope(style.OverflowMask(bounds));
            PrepaintChildren(style, bounds, Point.Zero, window, cx, st);
            return st;
        }
        // Add trailing padding to the children, not to the viewport. Clamp to the viewport only
        // afterwards, otherwise every padded container scrolls even when its children fit.
        float right = bounds.Left, bottom = bounds.Top;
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
            if (interactivity.IsScrollable)
            {
                var childBounds = new Bounds[frame.LayoutChildren.Count];
                for (int i = 0; i < childBounds.Length; i++) childBounds[i] = frame.ChildBounds(i);
                interactivity.RecordChildBounds(childBounds);
            }
        }, frame: st);
        return st;
    }

    /// <summary>Skips the prepaint and paint of child subtrees that can't show inside the content mask (see CanCull). On by
    /// default; tests and benchmarks turn it off to compare.</summary>
    internal static bool CullOffscreenChildren = true;

    // How many clipping divs this thread is prepainting children of. Children are culled only inside a clipping div.
    [ThreadStatic] static int t_clipDepth;

    // Children this thread has culled so far; tests and benchmarks read it.
    [ThreadStatic] static long t_culledChildren;
    internal static long CulledChildren => t_culledChildren;

    /// <summary>True when the last prepaint culled child index of this div.</summary>
    internal bool ChildCulled(int index) => _state.IsCulled(index);

    static void PrepaintChildren(Style style, Bounds bounds, Point scrollOffset, Window window, App cx, DivFrameState frame)
    {
        if (style.Display == Display.None) return;
        var clip = ClipMask(style, bounds, window.RemSize);
        using (window.PushElementOpacityScope(style.Opacity))
        using (window.PushTextStyleScope(style.Text))
        using (window.PushContentMaskScope(clip))
        using (window.PushElementOffsetScope(scrollOffset))
        {
            if (clip is null)
            {
                PrepaintChildren(window, cx, frame);
                return;
            }
            t_clipDepth++;
            try { PrepaintChildren(window, cx, frame); }
            finally { t_clipDepth--; }
        }
    }

    static void PrepaintChildren(Window window, App cx, DivFrameState frame)
    {
        var children = frame.LayoutChildren;
        // Two or more children, so the dispatch node keeps its shape (PaintChildren).
        if (children.Count < 2 || t_clipDepth == 0 || !CullOffscreenChildren || window.CollectInputNodes || window.InspectorActive)
        {
            foreach (var child in children) child.Prepaint(window, cx);
            return;
        }
        var mask = window.ContentMask;
        float margin = CullMargin(window);
        for (int index = 0; index < children.Count; index++)
        {
            var child = children[index];
            if (child.Inner is Div { _state.Uncullable: false })
            {
                var childBounds = window.LayoutBounds(child.LayoutId);
                if (Misses(childBounds, margin, mask) && CanCull(child, childBounds, mask, margin, window))
                {
                    frame.Cull(index, children.Count, childBounds);
                    t_culledChildren++;
                    continue;
                }
            }
            child.Prepaint(window, cx);
        }
    }

    // True when skipping the prepaint and paint of element changes nothing but the work done. element must be a div whose
    // subtree is all divs that register only scene primitives and bare dispatch nodes (Interactivity.IsPaintInert), and the
    // scene must drop every primitive the subtree paints (Scene.Visible): no shadow, background or border extent meets the
    // content mask it is painted under. Masks follow the subtree's own clips as prepaint and paint push them (an intersection
    // of disjoint clips is an empty box that need not lie inside the outer mask). Element states are not lost: divs touch
    // theirs in layout, which still runs.
    // The masks come from prepaint, but the scene filters with the masks paint pushes. The two agree as long as the clipping
    // ancestors resolve the same style in both phases. Hover and group-hover styles can lag a hit test by one frame, and
    // drag-over styles apply only in paint: one that loosens a clip (overflow made visible, or a border that goes transparent
    // or narrower) would show a child that was culled against the tighter prepaint mask. Hitbox masks make the same assumption.
    static bool CanCull(AnyElement element, Bounds bounds, Bounds mask, float margin, Window window)
    {
        if (element.Inner is not Div div || div._state.Uncullable) return false;
        var refinement = div.Style;
        if (div._interactivity is { } interactivity)
        {
            if (!interactivity.IsPaintInert) return false;
        }
        else if (refinement.Cursor is not null || refinement.OverflowX == Overflow.Scroll || refinement.OverflowY == Overflow.Scroll)
            return false;
        if (!Misses(bounds, margin, mask)) return false;
        // Only shadows paint outside the bounds and only clips change the children's mask. Both read the style this frame's
        // prepaint and paint resolve.
        bool clips = refinement.OverflowX is { } ox && ox != Overflow.Visible || refinement.OverflowY is { } oy && oy != Overflow.Visible;
        var style = clips || refinement.BoxShadows is { Count: > 0 } ? window.ResolveFrameDivBaseStyle(refinement, div._state) : null;
        if (style?.BoxShadows is { } shadows)
            for (int i = 0; i < shadows.Count; i++)
                if (shadows[i] is { Inset: false } shadow
                    && !Misses(bounds.Offset(shadow.Offset), margin + MathF.Abs(shadow.SpreadRadius) + 2 * MathF.Abs(shadow.BlurRadius), mask))
                    return false;
        var children = div._state.LayoutChildren;
        if (children.Count > 0)
        {
            if (style is not null)
            {
                if (style.OverflowMask(bounds) is { } overflow) mask = mask.Intersect(overflow);
                if (ClipMask(style, bounds, window.RemSize) is { } clip) mask = mask.Intersect(clip);
            }
            foreach (var child in children)
                if (!CanCull(child, window.LayoutBounds(child.LayoutId), mask, margin, window)) return false;
        }
        return true;
    }

    // Scene.Visible compares device-pixel bounds with the device-pixel mask. Two device pixels, plus slack relative to the
    // coordinates, keep float rounding in that transform from turning a gap into an overlap.
    static float CullMargin(Window window) => 2f / (window.ScaleFactor > 0 ? window.ScaleFactor : 1f);

    // True when nothing painted within b, widened by `by`, can reach mask. A rect or mask with a non-finite coordinate never
    // misses: an infinite edge or size makes the widened rect's far edge -inf + inf = NaN, which fails every comparison in
    // Intersects, while Scene.Visible tests the unwidened device bounds and keeps the primitive. LayoutEngine.Round turns a
    // large finite size (W(float.MaxValue) at scale 2) into an infinite one. NaN bounds are kept too; the scene drops them.
    // A negative width or height (negative min sizes with negative padding) never misses either: Window.PaintShadows clamps
    // the shadow box to a size of 0 and blurs it around the box's origin, which the negative extent can leave outside.
    static bool Misses(Bounds b, float by, Bounds mask)
    {
        if (b.Width < 0 || b.Height < 0) return false;
        var widened = Widen(b, by);
        return IsFinite(widened) && IsFinite(mask) && !widened.Intersects(mask);
    }

    static bool IsFinite(Bounds b) =>
        float.IsFinite(b.Left) && float.IsFinite(b.Top) && float.IsFinite(b.Width) && float.IsFinite(b.Height)
        && float.IsFinite(b.Right) && float.IsFinite(b.Bottom);

    static Bounds Widen(Bounds b, float by)
    {
        by += 1e-5f * MathF.Max(MathF.Max(MathF.Abs(b.Left), MathF.Abs(b.Right)), MathF.Max(MathF.Abs(b.Top), MathF.Abs(b.Bottom)));
        return new Bounds(b.Left - by, b.Top - by, b.Width + 2 * by, b.Height + 2 * by);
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
                using var mask = w.PushContentMaskScope(style.OverflowMask(bounds));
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
        if (frame.CulledCount == 0)
        {
            foreach (var child in frame.LayoutChildren) child.Paint(window, cx);
            return;
        }
        var children = frame.LayoutChildren;
        int painted = 0;
        for (int index = 0; index < children.Count; index++)
        {
            if (frame.IsCulled(index)) continue;
            children[index].Paint(window, cx);
            painted++;
        }
        // Painted in full, this div's dispatch node would have two or more children (culling needs two). Bare nodes keep it so:
        // the key target when nothing is focused descends only through single children (DispatchTree.UnfocusedTarget).
        for (; painted < 2; painted++)
        {
            window.PushDispatchNode();
            window.PopDispatchNode();
        }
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

    /// <summary>Clip for children (Style.OverflowMask with the border inset), null when both axes are visible. Checks overflow
    /// first, so a bordered div that doesn't clip resolves no border widths.</summary>
    internal static Bounds? ClipMask(Style style, Bounds bounds, float remSize)
        => style.OverflowX == Overflow.Visible && style.OverflowY == Overflow.Visible ? null : style.OverflowMask(bounds, remSize);
}
