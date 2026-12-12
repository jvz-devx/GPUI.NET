// Cached views (GPUI: AnyView::cached in gpui/src/view.rs; dirty-view tracking from gpui/src/window.rs mark_view_dirty).
// Behavior mirrored, code written fresh.
namespace Gpx;

public sealed partial class Window
{
    readonly HashSet<EntityId> _pendingAnimations = new();
    readonly Dictionary<EntityId, ulong> _animatedViews = new();
    ulong _viewFrame;
    bool _refreshAll = true, _frameRefreshing = true;
    bool _trackingFrame, _retirementWake, _measuredEntity, _nextMeasuredEntity;
    bool _notifiedDuringDraw; // InvalidateDuringDraw ran since the last full frame: the next frame must render, not replay paint
    internal bool IsPaintOnlyViewFrame { get; private set; }
    ulong _trackedReads;
    HashSet<EntityId> _rootLayoutEntities = new(), _nextRootLayoutEntities = new();
    AccessScope _accessScope;
    [ThreadStatic] static AccessCapture? t_paintInputCapture;

    internal interface IViewCacheState;

    internal readonly record struct AccessScope(AccessCapture? Capture, AccessCapture? DeferredPaint,
        bool IsRestore = false, AccessCapture? PreviousPaintInputCapture = null);

    internal sealed class AccessCapture
    {
        public readonly List<(GlobalElementId, Type)> States = new();
        public Dictionary<EntityId, (ulong Notify, ulong Animation)>? Reads;
        public List<AccessCapture>? Children;
        List<ElementPath>? _paths;
        Dictionary<PaintInput, ulong>? _paintInputs;
        public LayoutEngine.RetainedLayout? Layout;
        /// <summary>A parent capture holds this one in its Children, so it is never emptied for reuse.</summary>
        public bool Attached;
        ulong _checkedFrame, _checkedRevision;
        bool _valid;

        /// <summary>Notes only entity reads and paint inputs, not element states and paths: no cached view holds it, so nothing
        /// ever retains them from it (a plain view's layout capture outside any cached view; see ViewElement).</summary>
        public bool ReadsOnly;

        public void AddPath(ElementPath path) { if (!ReadsOnly) (_paths ??= new()).Add(path); }

        /// <summary>Empties the capture so the state that owns it alone can fill it again.</summary>
        public void Reset()
        {
            States.Clear();
            Reads?.Clear();
            Children?.Clear();
            _paths?.Clear();
            _paintInputs?.Clear();
            Layout = null;
            _checkedFrame = _checkedRevision = 0;
            _valid = false;
        }

        public void TrackPaintInput(PaintInput input) => (_paintInputs ??= new()).TryAdd(input, input.Version);

        public bool PaintInputsAreCurrent()
        {
            if (_paintInputs is { } inputs)
                foreach (var (input, version) in inputs)
                    if (input.Version != version) return false;
            if (Children is { } children)
                foreach (var child in children)
                    if (!child.PaintInputsAreCurrent()) return false;
            return true;
        }

        public bool IsValid(Window window)
        {
            var revision = window._core.DependencyRevision;
            if (_checkedFrame == window._viewFrame && _checkedRevision == revision) return _valid;
            _checkedFrame = window._viewFrame;
            _checkedRevision = revision;
            _valid = false;
            if (Reads is { } reads)
                foreach (var (id, stamp) in reads)
                    if (!window._core.IsCurrentDependency(id, stamp.Notify) || window.AnimationStamp(id) != stamp.Animation)
                        return false;
            if (Children is { } children)
                foreach (var child in children)
                    if (!child.IsValid(window)) return false;
            return _valid = true;
        }

        public void Retain(Window window)
        {
            if (Layout is { } layout) window._layout.Retain(layout);
            if (_paths is { } paths)
                foreach (var path in paths) window.RetainElementPath(path);
            if (Reads is { } reads)
                foreach (var id in reads.Keys)
                {
                    window._nextRenderedEntities.Add(id);
                    if (!window._core.IsAlive(id)) window.OnEntityRetired(id);
                }
            window.RetainElementStates(States);
            if (Children is { } children)
                foreach (var child in children) child.Retain(window);
        }
    }

    /// <summary>Statistics for cached views (<see cref="AnyView.Cached(StyleRefinement)"/>).</summary>
    internal int CachedViewHits { get; private set; }
    /// <summary>Cached views that had to render (dirty, refreshed, or bounds/mask/text style/opacity changed).</summary>
    internal int CachedViewMisses { get; private set; }

    internal void MarkViewDirty(EntityId view) => _pendingAnimations.Add(view);

    ulong AnimationStamp(EntityId view) => _animatedViews.GetValueOrDefault(view);

    void ViewsBeginFrame(bool paintOnly)
    {
        IsPaintOnlyViewFrame = paintOnly;
        _viewFrame++;
        _divStyleStamp = Interlocked.Increment(ref s_divStyleFrames);
        _frameRefreshing = !paintOnly && _refreshAll;
        _trackingFrame = true;
        _retirementWake = false;
        _nextRenderedEntities.Clear();
        if (paintOnly)
        {
            _nextRenderedEntities.UnionWith(_rootLayoutEntities);
            foreach (var path in _rootLayoutPaths) RetainElementPath(path);
        }
        else
        {
            foreach (var id in _pendingAnimations) _animatedViews[id] = _viewFrame;
            _pendingAnimations.Clear();
            _refreshAll = false;
            _renderingAllViews = _renderAllViews || _globalRevision != _core.GlobalRevision;
            _renderAllViews = false;
            _globalRevision = _core.GlobalRevision;
            _layout.BlockTopReuse = _measuredEntity;
            _nextMeasuredEntity = false;
            _nextRootLayoutEntities.Clear();
        }
    }

    void CommitViewDependencies(bool paintOnly)
    {
        _nextRenderedEntities.RemoveWhere(id => !_core.IsAlive(id));
        (_renderedEntities, _nextRenderedEntities) = (_nextRenderedEntities, _renderedEntities);
        if (!paintOnly)
        {
            _nextRootLayoutEntities.RemoveWhere(id => !_core.IsAlive(id));
            (_rootLayoutEntities, _nextRootLayoutEntities) = (_nextRootLayoutEntities, _rootLayoutEntities);
            (_rootLayoutPaths, _nextRootLayoutPaths) = (_nextRootLayoutPaths, _rootLayoutPaths);
            _measuredEntity = _nextMeasuredEntity;
        }
        foreach (var (id, _) in _animatedViews)
            if (!_renderedEntities.Contains(id)) _animatedViews.Remove(id);
    }

    const int DivBaseStyleCapacity = 4096;
    readonly Dictionary<int, Style> _divBaseStyles = new();
    Style? _lastDivBaseStyle;

    internal Style ResolveDivBaseStyle(StyleRefinement refinement, Style? previous)
    {
        if (InspectorActive) return new Style().Refine(refinement);
        if (previous is not null && previous.MatchesBase(refinement)) return previous;
        if (_lastDivBaseStyle is { } style && style.MatchesBase(refinement)) return style;
        var hash = refinement.BaseStyleBucket();
        if (_divBaseStyles.TryGetValue(hash, out style) && style.MatchesBase(refinement)) return _lastDivBaseStyle = style;
        bool replacesBucket = style is not null;
        style = new Style().Refine(refinement);
        if (replacesBucket || _divBaseStyles.Count < DivBaseStyleCapacity) _divBaseStyles[hash] = style;
        return _lastDivBaseStyle = style;
    }

    // A div checks its base style against its refinement once per frame: layout resolves it (or a paint-only frame's prepaint
    // does), and the later phases of the same frame reuse it. Each frame of any window takes a stamp no other frame used;
    // between frames the stamp is 0 and nothing is reused, so a refinement changed between frames is always seen.
    static long s_divStyleFrames;
    long _divStyleStamp;

    internal Style ResolveFrameDivBaseStyle(StyleRefinement refinement, DivFrameState frame)
    {
        if (InspectorActive) return ResolveDivBaseStyle(refinement, null);
        long stamp = _divStyleStamp;
        if (stamp != 0 && frame.BaseStyleStamp == stamp && frame.BaseStyle is { } style)
        {
#if DEBUG
            WarnStaleDivStyle(style, refinement);
#endif
            return style;
        }
        style = ResolveDivBaseStyle(refinement, frame.BaseStyle);
        frame.BaseStyle = style;
        frame.BaseStyleStamp = stamp;
        return style;
    }

#if DEBUG
    static bool s_staleDivStyleWarned;

    // Debug builds only: says once per process that a div's Style changed after the div resolved it in this frame.
    static void WarnStaleDivStyle(Style style, StyleRefinement refinement)
    {
        if (s_staleDivStyleWarned || style.MatchesBase(refinement)) return;
        s_staleDivStyleWarned = true;
        Console.Error.WriteLine("[gpx] a div's Style changed after its layout in this frame; the change shows from the next frame. " +
            "Restyle a div before it lays out.");
    }
#endif

    void EndViewFrame(bool committed)
    {
        _trackingFrame = false;
        _divStyleStamp = 0;
        _lastDivBaseStyle = null;
        if (IsClosed) _divBaseStyles.Clear();
        _nextRenderedEntities.Clear();
        _nextRootLayoutPaths.Clear();
        _accessScope = default;
        _stateCapture = null;
        _elementPath = null;
        ClearReplayCaptures();
        TrimElementPaths();
        if (committed && !IsClosed)
        {
            foreach (var draw in _deferred) draw.Access = default;
            return;
        }
        _deferred.Clear();
        _rootLayoutPaths.Clear();
        _lastRoot = null;
        _refreshAll = true;
        _measuredEntity = true;
        if (!IsClosed)
            foreach (var (key, state) in _nextState.ToArray())
                if (state is not IViewCacheState && _renderedState.TryAdd(key, state)) _nextState.Remove(key);
        DropElementStates(_nextState);
    }

    internal void RecordEntityAccess(EntityId id, ulong revision)
    {
        if (!_trackingFrame || IsClosed) return;
        _trackedReads++;
        _nextRenderedEntities.Add(id);
        if (_accessScope.Capture is { } capture)
            (capture.Reads ??= new()).TryAdd(id, (revision, AnimationStamp(id)));
    }

    /// <summary>
    /// A notify made while this window renders, prepaints or paints (GPUI: invalidate_view with draw_phase != None): when this
    /// window displayed id on its last committed frame and no other window did, id's cached views are invalidated for the next
    /// full frame and true is returned, so no Notify effect is queued, no observer runs and no frame is requested. The change
    /// shows on the next frame something else asks for, which is then drawn in full. Entities first read during this frame, or
    /// also shown in another window, take the normal notify path (GPUI: only windows tracking the entity invalidate it).
    /// </summary>
    internal bool InvalidateDuringDraw(EntityId id, IReadOnlyList<Window> windows)
    {
        if (!_inFrame || _phase == FramePhase.Idle || !_renderedEntities.Contains(id)) return false;
        for (int i = 0; i < windows.Count; i++)
            if (!ReferenceEquals(windows[i], this) && windows[i]._renderedEntities.Contains(id)) return false;
        MarkViewDirty(id);
        _notifiedDuringDraw = true;
        return true;
    }

    internal void OnEntityNotified(EntityId id)
    {
        if (_renderedEntities.Contains(id) || (_trackingFrame && _nextRenderedEntities.Contains(id)))
            MarkDirty(InvalidationKind.EntityNotified, id, _reasons is null ? null : _core.EntityTypeOf(id)?.Name);
    }

    internal void OnEntitiesRetired(List<EntitySlot> retired)
    {
        EntityId? consumed = null;
        var readers = _trackingFrame ? _nextRenderedEntities : _renderedEntities;
        var rootId = !IsClosed && _root is { } root ? root.Entity.Id : (EntityId?)null;
        foreach (var slot in retired)
        {
            // Without its root view the window has nothing to render, and every frame would throw: close it, as opening a window
            // whose root is already released does. Deferred, so the close never runs inside the release.
            if (slot.Id == rootId)
            {
                rootId = null;
                _core.Defer(_ => { if (!IsClosed && _root is { } current && current.Entity.IsReleased) CloseInternal(fromPlatform: false); });
            }
            _animatedViews.Remove(slot.Id);
            _pendingAnimations.Remove(slot.Id);
            if (consumed is null && readers.Contains(slot.Id)) consumed = slot.Id;
        }
        if (consumed is { } id) OnEntityRetired(id);
    }

    void OnEntityRetired(EntityId id)
    {
        if (_trackingFrame)
        {
            if (_retirementWake) return;
            _retirementWake = true;
        }
        MarkDirty(InvalidationKind.EntityNotified, id);
    }

    internal bool IsViewCacheValid => !_frameRefreshing;
    internal void CountCachedView(bool hit) { if (hit) CachedViewHits++; else CachedViewMisses++; }

    internal AccessScope SetAccessScope(AccessScope scope)
    {
        var old = _accessScope with { IsRestore = true, PreviousPaintInputCapture = t_paintInputCapture };
        t_paintInputCapture = scope.IsRestore ? scope.PreviousPaintInputCapture : scope.Capture;
        _accessScope = new(scope.Capture, scope.DeferredPaint);
        _stateCapture = scope.Capture is { ReadsOnly: false } capture ? capture.States : null;
        return old;
    }

    internal void AttachAccess(AccessCapture capture)
    {
        if (_accessScope.Capture is not { } parent) return;
        (parent.Children ??= new()).Add(capture);
        capture.Attached = true;
    }

    internal static void TrackPaintInput(PaintInput input) => t_paintInputCapture?.TrackPaintInput(input);

    internal void RefreshInteractionLayout() => MarkDirty(InvalidationKind.EntityNotified);

    internal LayoutEngine.RetainedLayout LayoutCachedSubtree(AnyElement element, Size size, App cx)
    {
        var layout = new LayoutEngine { BlockTopReuse = true };
        using var scope = _layout.RequestInto(layout);
        element.LayoutAsRoot(AvailableSize.Definite(size), this, cx);
        var retained = layout.CaptureLayout();
        _layout.Retain(retained);
        return retained;
    }

    internal void RetainAccess(AccessCapture capture)
    {
        AttachAccess(capture);
        var states = _stateCapture;
        _stateCapture = null;
        try { capture.Retain(this); }
        finally { _stateCapture = states; }
    }

    internal LayoutEngine.RetainedReadScope ReadCachedLayout(AccessCapture capture) => _layout.ReadRetained(capture.Layout);
}

/// <summary>
/// A view drawn with a fixed outer style whose Render runs only when needed (GPUI: AnyView::cached). It renders again when the
/// view or an entity it depends on was notified, when its bounds, content mask, text style or opacity change, or after
/// Window.Refresh(), except that a paint-only scroll can move the kept tree without rendering. On a replay hit
/// (Window.CachedViewReplay), the hitboxes, listeners,
/// cursors, dispatch nodes, tab stops and scene primitives it registered when last painted are copied into this frame, and
/// its layout, prepaint and paint do not run. A scroll that moves a view of divs and empty elements by whole device pixels
/// replays it moved (see CanMove). Where replay is not possible (changed paint inputs, after RefreshPaint for a
/// subtree with elements other than divs, text and empty elements, inspector on, deferred draws or surfaces in the subtree) the
/// kept element tree is prepainted and painted again. Paint-only frames keep the previous layout unless its inputs changed.
/// </summary>
internal sealed class CachedViewElement<T>(Entity<T> entity, StyleRefinement style) : Element<bool, AnyElement?> where T : class
{
    internal sealed class CacheState : Window.IViewCacheState
    {
        /// <summary>Bounds and content mask the cached subtree was prepainted with.</summary>
        public Bounds Bounds, Mask;
        /// <summary>Text style the subtree was rendered with.</summary>
        public TextStyle? TextStyle;
        /// <summary>Opacity, scale factor and rem size the subtree was painted with.</summary>
        public float Opacity, Scale, Rem;
        /// <summary>The kept element tree.</summary>
        public AnyElement? Element;
        /// <summary>Whether Element paints only what the window tracks (see IsPaintPure); Unknown until first asked.</summary>
        public Purity Purity;
        /// <summary>The kept layout Extent was measured from (see CanMove).</summary>
        public LayoutEngine.RetainedLayout? Measured;
        public Extent Extent;
        /// <summary>The records hold something a move cannot carry (Window.IsMovableRecord); kept until the view renders again.</summary>
        public bool NoMove;
        /// <summary>Origin the quads in Paint are at. A moved replay moves the hitboxes in prepaint and the quads in paint; any replay
        /// needs both at Bounds, so a frame that stopped between the two cannot replay a half-moved view.</summary>
        public Point PaintOrigin;
        public required Window.AccessCapture RenderAccess, LayoutAccess;
        public Window.AccessCapture PrepaintAccess = new();
        public Window.AccessCapture PaintAccess = new();
        public bool MovedByScroll;
        /// <summary>Shaped text lines the subtree used (kept in the line cache while replaying).</summary>
        public TextSystem.LineCapture? RenderLines, LayoutLines, PrepaintLines, TextLines, PaintLines;
        /// <summary>What the subtree registered the last time it was prepainted / painted.</summary>
        public PrepaintRecord? Prepaint;
        public PaintRecord? Paint;
        /// <summary>The state this one replaced, kept for the next hit that prepaints again to refill (see NextState).</summary>
        public CacheState? Spare;
    }

    // Impure < Pure < Movable: Pure subtrees (divs, text, empty elements) replay after RefreshPaint, Movable ones (no text or
    // scroll containers) can also replay moved by a scroll.
    internal enum Purity : byte { Unknown, Impure, Pure, Movable }

    /// <summary>The laid-out boxes of the kept tree relative to its origin: their union per axis, and per axis whether every box
    /// edge and clipping border width is exact on the grid CanMove needs and no box paints a shadow.</summary>
    internal readonly record struct Extent(float Left, float Top, float Right, float Bottom, bool ExactX, bool ExactY);

    CacheState? _state;
    PaintRecord? _paintStorage;
    bool _replaying;

    /// <inheritdoc/>
    public override ElementId? ElementId => new Gpx.ElementId("view", (long)entity.Id.Value);

    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        window.CheckApp(cx);
        cx.Core.CheckOwner(entity.Slot);
        window.PushView(entity.Id);
        try
        {
            var root = new Style();
            root.Refine(style);
            return (window.RequestLayout(root, [], cx), true);
        }
        finally { window.PopView(); }
    }

    /// <inheritdoc/>
    public override AnyElement? Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        window.CheckApp(cx);
        cx.Core.CheckOwner(entity.Slot);
        window.PushView(entity.Id);
        try
        {
            return window.WithElementState<CacheState, (CachedViewElement<T> View, Bounds Bounds, App Cx), AnyElement?>(id!, (this, bounds, cx),
                static (st, w, args) => args.View.PrepaintCached(st, args.Bounds, w, args.Cx));
        }
        finally { window.PopView(); }
    }

    (AnyElement?, CacheState) PrepaintCached(CacheState? st, Bounds bounds, Window w, App cx)
    {
        var mask = w.ContentMask; var ts = w.TextStyle(); float op = w.ElementOpacity;
        _replaying = false;
        _paintStorage = null;
        if (w.IsViewCacheValid && st is { Element: { } kept }
            && (st.Bounds == bounds || w.IsScrollPaint && st.Bounds.Size == bounds.Size)
            && st.Mask == mask && Equals(st.TextStyle, ts)
            && BitConverter.SingleToInt32Bits(st.Opacity) == BitConverter.SingleToInt32Bits(op)
            && st.RenderAccess.IsValid(w) && st.RenderAccess.PaintInputsAreCurrent()
            && st.LayoutAccess.IsValid(w) && st.PrepaintAccess.IsValid(w) && st.PaintAccess.IsValid(w))
        {
            w.CountCachedView(hit: true);
            w.RetainAccess(st.RenderAccess);
            cx.Core.TextSystem.RetainLines(st.RenderLines);
            _state = st;
            bool reuseLayout = st.Scale == w.ScaleFactor && st.Rem == w.RemSize && st.LayoutAccess.PaintInputsAreCurrent();
            bool moved = st.Bounds != bounds;
            if (w.CanReplayCachedViews && reuseLayout
                && (!w.IsPaintRefreshFrame || IsPaintPure(st, kept, w))
                && st.Prepaint is { Replayable: true } pre && st.Paint is { } paintRec && st.PaintOrigin == st.Bounds.Origin
                && (!moved || CanMove(st, kept, paintRec, bounds, w))
                && w.CanReplayPrepaint(pre, paintRec) && w.CanReplayRecord(paintRec)
                && st.PrepaintAccess.PaintInputsAreCurrent() && st.PaintAccess.PaintInputsAreCurrent()
                && (!moved || w.CanReplayMoved(pre, paintRec, bounds.Origin - st.Bounds.Origin, st.Mask)))
            {
                // Replay: no layout, prepaint or paint of the subtree (GPUI reuse_prepaint); moved by a scroll, the records move with it.
                w.RetainAccess(st.LayoutAccess);
                w.RetainAccess(st.PrepaintAccess);
                cx.Core.TextSystem.RetainLines(st.TextLines);
                if (moved)
                {
                    w.ReplayPrepaint(pre, bounds.Origin - st.Bounds.Origin, st.Mask);
                    st.Bounds = bounds;   // Paint moves the quads after it (PaintOrigin)
                }
                else w.ReplayPrepaint(pre);
                _replaying = true;
                return (kept, st);
            }
            bool keepLayout = reuseLayout && w.IsPaintOnlyViewFrame;
            var previousPaint = st.Paint;
            // A view that could replay moved by this frame's delta keeps recording while it scrolls, so the next scroll frame can
            // move it; one that cannot (listeners, a fractional delta, an inexact layout) skips the records as before.
            bool recordMoved = moved && w.CanReplayCachedViews && IsExactMove(st, kept, bounds, w);
            var fresh = NextState(st, keepLayout ? st.LayoutAccess : new(), bounds, mask, ts, op, w);
            fresh.MovedByScroll = moved && !recordMoved;
            fresh.RenderLines = st.RenderLines;
            if (keepLayout) fresh.LayoutLines = st.LayoutLines;
            fresh.PrepaintLines = st.PrepaintLines;
            fresh.PaintLines = st.PaintLines;
            PrepaintSubtree(fresh, kept, bounds, w, cx);
            if (!fresh.MovedByScroll) _paintStorage = previousPaint;
            _state = fresh;
            return (kept, fresh);
        }
        w.CountCachedView(hit: false);
        st = NewState(st, new(), new(), bounds, mask, ts, op, w);
        _state = st;
        var element = Render(st, w, cx);
        PrepaintSubtree(st, element, bounds, w, cx);
        st.Element = element;
        return (element, st);
    }

    static CacheState NewState(CacheState? previous, Window.AccessCapture render, Window.AccessCapture layout, Bounds bounds, Bounds mask,
        TextStyle? ts, float op, Window w) => new()
    {
        RenderAccess = render, LayoutAccess = layout, Bounds = bounds, Mask = mask, TextStyle = ts, Opacity = op, Scale = w.ScaleFactor,
        Rem = w.RemSize, Element = previous?.Element,
    };

    // A frame after an explicit RefreshPaint may only replay a view whose paint depends on nothing the window does not track: the
    // repaint is how untracked state (a canvas closure's captured variables, a custom element's fields) reaches the screen.
    // Divs, text and empty elements paint from their kept style and text, element state and tracked inputs (hover, scroll,
    // interaction), which the replay checks already cover. Drag-over styles call user code, so nothing replays during a drag.
    static bool IsPaintPure(CacheState st, AnyElement kept, Window w) => w.ActiveDrag is null && Classify(st, kept) >= Purity.Pure;

    static Purity Classify(CacheState st, AnyElement kept)
    {
        if (st.Purity == Purity.Unknown) st.Purity = Classify(kept);
        return st.Purity;
    }

    static Purity Classify(AnyElement element)
    {
        switch (element.Inner)
        {
            case Div div:
                // A scroll container's prepaint writes its absolute bounds into its ScrollHandle even when it is hidden and so
                // registers no wheel listener (Window.IsMovableRecord); a moved replay would skip that prepaint.
                var purity = div.IsScrollContainer ? Purity.Pure : Purity.Movable;
                foreach (var child in div.ChildElements)
                {
                    var inner = Classify(child);
                    if (inner < purity) purity = inner;
                    if (purity == Purity.Impure) break;
                }
                return purity;
            case EmptyElement:
                return Purity.Movable;
            case StyledText:
                return Purity.Pure;
            default:
                return Purity.Impure;
        }
    }

    // Moved replay (Window.ReplayPrepaint/ReplayPaint with a delta). A paint-only scroll moved the view by delta; its records are
    // moved instead of painting the kept tree again, when that gives exactly what painting again gives:
    //  - the tree is divs and empty elements (no text: glyphs snap to device pixels from their absolute position; no scroll
    //    container: its prepaint writes its absolute bounds into its ScrollHandle) without shadows, at the top level (no
    //    parent capture), outside a drag; Window.IsMovableRecord and CanReplayMoved check the records;
    //  - on each axis the view moved along, the move is whole device pixels, and the old and new origin, the mask and every
    //    laid-out box edge (and the border widths that inset a clip) lie on a 1/64 px grid within ±4096 px, with a scale factor
    //    that is a multiple of 1/4 up to 4: every position painting computes is then an exact float sum, so moving the old
    //    values by delta equals computing them again;
    //  - the boxes are strictly inside the mask before and after the move (no clip edge meets the mask edge), or all of them are
    //    on the same side outside it both times (nothing becomes visible). Otherwise a mask edge could hide a clip edge or
    //    revealed content that was culled.
    bool CanMove(CacheState st, AnyElement kept, PaintRecord paint, Bounds bounds, Window w)
    {
        if (w.HasPrepaintCapture || !IsExactMove(st, kept, bounds, w)) return false;
        if (!Window.IsMovableRecord(paint))
        {
            st.NoMove = true;
            return false;
        }
        var extent = st.Extent;
        Point from = st.Bounds.Origin, to = bounds.Origin;
        var mask = st.Mask;
        return StaysClear(from.X, to.X, mask.Left, mask.Right, extent.Left, extent.Right)
            && StaysClear(from.Y, to.Y, mask.Top, mask.Bottom, extent.Top, extent.Bottom);
    }

    // The tree and the grid half of CanMove: a movable tree, and on each axis it moved along an exact layout, origins, mask and a
    // whole device pixel delta.
    bool IsExactMove(CacheState st, AnyElement kept, Bounds bounds, Window w)
    {
        if (st.NoMove || w.ActiveDrag is not null || Classify(st, kept) != Purity.Movable || st.LayoutAccess.Layout is not { } layout) return false;
        float scale = w.ScaleFactor;
        if (!(scale > 0 && scale <= 4 && scale * 4 == MathF.Round(scale * 4))) return false;
        if (!ReferenceEquals(st.Measured, layout))
        {
            st.Extent = Measure(layout, st.Rem);
            st.Measured = layout;
        }
        Point from = st.Bounds.Origin, to = bounds.Origin;
        var mask = st.Mask;
        return ExactAxis(from.X, to.X, mask.Left, mask.Size.Width, st.Extent.ExactX, scale)
            && ExactAxis(from.Y, to.Y, mask.Top, mask.Size.Height, st.Extent.ExactY, scale);
    }

    static bool ExactAxis(float from, float to, float maskStart, float maskSize, bool exact, float scale)
    {
        if (from == to) return true;
        float device = (to - from) * scale;
        return exact && OnGrid(from) && OnGrid(to) && OnGrid(maskStart) && OnGrid(maskSize) && maskSize > 0 && device == MathF.Round(device);
    }

    // Inside the mask before and after the move, or past the same edge of it both times.
    static bool StaysClear(float from, float to, float maskStart, float maskEnd, float low, float high) => from == to
        || (maskStart < from + low && from + high < maskEnd && maskStart < to + low && to + high < maskEnd)
        || (from + high <= maskStart && to + high <= maskStart)
        || (from + low >= maskEnd && to + low >= maskEnd);

    static bool OnGrid(float value) => MathF.Abs(value) <= 4096 && value * 64 == MathF.Round(value * 64);

    static Extent Measure(LayoutEngine.RetainedLayout layout, float rem)
    {
        float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
        bool exactX = true, exactY = true;
        for (int index = 0; index < layout.Bounds.Length; index++)
        {
            var box = layout.Bounds[index];
            var style = layout.Styles[index];
            if (style.BoxShadows is { Count: > 0 }) return default;
            left = MathF.Min(left, box.Left);
            top = MathF.Min(top, box.Top);
            right = MathF.Max(right, box.Right);
            bottom = MathF.Max(bottom, box.Bottom);
            exactX &= OnGrid(box.Left) && OnGrid(box.Size.Width) && (style.OverflowX == Overflow.Visible ||
                ClipBorderFits(style.BorderLeft.ResolveAbsolute(rem), style.BorderRight.ResolveAbsolute(rem), box.Size.Width));
            exactY &= OnGrid(box.Top) && OnGrid(box.Size.Height) && (style.OverflowY == Overflow.Visible ||
                ClipBorderFits(style.BorderTop.ResolveAbsolute(rem), style.BorderBottom.ResolveAbsolute(rem), box.Size.Height));
        }
        return new(left, top, right, bottom, exactX, exactY);

        // A clip inset by its border stays inside its box when the leading border fits in the box.
        static bool ClipBorderFits(float start, float end, float size) => OnGrid(start) && OnGrid(end) && start >= 0 && end >= 0 && start <= size;
    }

    // The state for a hit that prepaints again. st is retired by this frame, so it drops its records and becomes the spare of
    // the new state; the next such hit refills it instead of allocating, and a view that keeps prepainting (scrolling,
    // RefreshPaint) alternates between two states. Prepaint and paint captures a parent capture holds are never refilled.
    static CacheState NextState(CacheState st, Window.AccessCapture layout, Bounds bounds, Bounds mask, TextStyle? ts, float op, Window w)
    {
        var fresh = st.Spare;
        st.Spare = null;
        if (fresh is { PrepaintAccess.Attached: false, PaintAccess.Attached: false })
        {
            fresh.PrepaintAccess.Reset();
            fresh.PaintAccess.Reset();
            fresh.RenderAccess = st.RenderAccess;
            fresh.LayoutAccess = layout;
            fresh.Bounds = bounds;
            fresh.Mask = mask;
            fresh.TextStyle = ts;
            fresh.Opacity = op;
            fresh.Scale = w.ScaleFactor;
            fresh.Rem = w.RemSize;
            fresh.Element = st.Element;
            fresh.MovedByScroll = false;
            fresh.RenderLines = fresh.LayoutLines = fresh.PrepaintLines = fresh.TextLines = fresh.PaintLines = null;
            fresh.Prepaint = null;
            fresh.Paint = null;
        }
        else fresh = NewState(st, st.RenderAccess, layout, bounds, mask, ts, op, w);
        fresh.Purity = st.Purity;
        fresh.Measured = st.Measured;
        fresh.Extent = st.Extent;
        fresh.NoMove = st.NoMove;
        st.Prepaint = null;
        st.Paint = null;
        if (!st.PrepaintAccess.Attached && !st.PaintAccess.Attached) fresh.Spare = st;
        return fresh;
    }

    // Kept apart from PrepaintCached: the render callback captures the window, and that closure is only needed on a miss.
    AnyElement Render(CacheState st, Window w, App cx)
    {
        w.AttachAccess(st.RenderAccess);
        var outer = w.SetAccessScope(new(st.RenderAccess, null));
        var renderLines = cx.Core.TextSystem.BeginLineCapture();
        try
        {
            return entity.Update(cx, (v, c) => v is IRender<T> r
                ? r.Render(w, c).IntoElement()
                : throw new InvalidOperationException($"{typeof(T).Name} does not implement IRender<{typeof(T).Name}> and cannot be used as a cached view. Fix: implement IRender<{typeof(T).Name}> on it."));
        }
        finally
        {
            st.RenderLines = cx.Core.TextSystem.EndLineCapture(renderLines);
            w.SetAccessScope(outer);
        }
    }

    // Lays out and prepaints the kept subtree, recording what it registers (for replay on later hits).
    static void PrepaintSubtree(CacheState st, AnyElement element, Bounds bounds, Window w, App cx)
    {
        if (st.MovedByScroll && !w.HasPrepaintCapture)
        {
            LayoutAndPrepaint(st, element, bounds, w, cx);
            return;
        }
        var text = cx.Core.TextSystem;
        var outer = text.BeginLineCapture();
        try { LayoutAndPrepaint(st, element, bounds, w, cx); }
        finally { st.TextLines = text.EndLineCapture(outer); }
    }

    static void LayoutAndPrepaint(CacheState st, AnyElement element, Bounds bounds, Window w, App cx)
    {
        if (st.LayoutAccess.Layout is not null)
        {
            w.RetainAccess(st.LayoutAccess);
            cx.Core.TextSystem.RetainLines(st.LayoutLines);
        }
        else
        {
            w.AttachAccess(st.LayoutAccess);
            var layoutAccess = w.SetAccessScope(new(st.LayoutAccess, st.PaintAccess));
            var layoutLines = cx.Core.TextSystem.BeginLineCapture();
            try { st.LayoutAccess.Layout = w.LayoutCachedSubtree(element, bounds.Size, cx); }
            finally
            {
                st.LayoutLines = cx.Core.TextSystem.EndLineCapture(layoutLines);
                w.SetAccessScope(layoutAccess);
            }
        }
        w.AttachAccess(st.PrepaintAccess);
        var access = w.SetAccessScope(new(st.PrepaintAccess, st.PaintAccess));
        var lines = cx.Core.TextSystem.BeginLineCapture();
        PrepaintMark? mark = !st.MovedByScroll || w.HasPrepaintCapture ? w.MarkPrepaint() : null;
        try
        {
            using var retained = w.ReadCachedLayout(st.LayoutAccess);
            element.PrepaintAt(bounds.Origin, w, cx);
            if (mark is { } capture) st.Prepaint = w.CapturePrepaint(capture);
        }
        finally
        {
            if (mark is { } capture) w.EndPrepaintCapture(capture);
            st.PrepaintLines = cx.Core.TextSystem.EndLineCapture(lines, st.PrepaintLines);
            w.SetAccessScope(access);
        }
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref AnyElement? element, Window window, App cx)
    {
        window.CheckApp(cx);
        cx.Core.CheckOwner(entity.Slot);
        if (element is null) return;
        window.PushView(entity.Id);
        try
        {
            var st = _state!;
            if (_replaying)
            {
                window.RetainAccess(st.PaintAccess);
                cx.Core.TextSystem.RetainLines(st.PaintLines);
                if (st.PaintOrigin != st.Bounds.Origin)
                {
                    window.ReplayPaint(st.Paint!, st.Bounds.Origin - st.PaintOrigin, st.Mask);
                    st.PaintOrigin = st.Bounds.Origin;
                }
                else window.ReplayPaint(st.Paint!);
                return;
            }
            var storage = _paintStorage;
            _paintStorage = null;
            PaintMark? mark = !st.MovedByScroll || window.HasPaintCapture ? window.MarkPaint(storage) : null;
            window.AttachAccess(st.PaintAccess);
            var access = window.SetAccessScope(new(st.PaintAccess, null));
            var lines = cx.Core.TextSystem.BeginLineCapture();
            try
            {
                element.Paint(window, cx);
                if (mark is { } capture)
                {
                    st.Paint = window.CapturePaint(capture, null);
                    st.PaintOrigin = st.Bounds.Origin;
                }
            }
            finally
            {
                if (mark is { } capture) window.EndPaintCapture(capture);
                st.PaintLines = cx.Core.TextSystem.EndLineCapture(lines, st.PaintLines);
                window.SetAccessScope(access);
            }
        }
        finally { window.PopView(); }
    }
}
