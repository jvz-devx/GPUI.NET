// Cached views (GPUI: AnyView::cached in gpui/src/view.rs; dirty-view tracking from gpui/src/window.rs mark_view_dirty).
// Behavior mirrored, code written fresh.
namespace Gpx;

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
        /// <summary>The records hold something a move cannot carry (WindowViewReplay.IsMovableRecord); kept until the view renders again.</summary>
        public bool NoMove;
        /// <summary>Origin the quads in Paint are at. A moved replay moves the hitboxes in prepaint and the quads in paint; any replay
        /// needs both at Bounds, so a frame that stopped between the two cannot replay a half-moved view.</summary>
        public Point PaintOrigin;
        public required WindowViewCache.AccessCapture RenderAccess, LayoutAccess;
        public WindowViewCache.AccessCapture PrepaintAccess = new();
        public WindowViewCache.AccessCapture PaintAccess = new();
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
        if (w.ViewCache.IsViewCacheValid && st is { Element: { } kept }
            && (st.Bounds == bounds || w.Replay.IsScrollPaint && st.Bounds.Size == bounds.Size)
            && st.Mask == mask && Equals(st.TextStyle, ts)
            && BitConverter.SingleToInt32Bits(st.Opacity) == BitConverter.SingleToInt32Bits(op)
            && st.RenderAccess.IsValid(w.ViewCache) && st.RenderAccess.PaintInputsAreCurrent()
            && st.LayoutAccess.IsValid(w.ViewCache) && st.PrepaintAccess.IsValid(w.ViewCache) && st.PaintAccess.IsValid(w.ViewCache))
        {
            w.ViewCache.CountCachedView(hit: true);
            w.ViewCache.RetainAccess(st.RenderAccess);
            cx.Core.TextSystem.RetainLines(st.RenderLines);
            _state = st;
            bool reuseLayout = st.Scale == w.ScaleFactor && st.Rem == w.RemSize && st.LayoutAccess.PaintInputsAreCurrent();
            bool moved = st.Bounds != bounds;
            if (w.Replay.CanReplayCachedViews && reuseLayout
                && (!w.Replay.IsPaintRefreshFrame || IsPaintPure(st, kept, w))
                && st.Prepaint is { Replayable: true } pre && st.Paint is { } paintRec && st.PaintOrigin == st.Bounds.Origin
                && (!moved || CanMove(st, kept, paintRec, bounds, w))
                && w.Replay.CanReplay(pre, paintRec)
                && st.PrepaintAccess.PaintInputsAreCurrent() && st.PaintAccess.PaintInputsAreCurrent()
                && (!moved || w.Replay.CanReplayMoved(pre, paintRec, bounds.Origin - st.Bounds.Origin, st.Mask)))
            {
                // Replay: no layout, prepaint or paint of the subtree (GPUI reuse_prepaint); moved by a scroll, the records move with it.
                w.ViewCache.RetainAccess(st.LayoutAccess);
                w.ViewCache.RetainAccess(st.PrepaintAccess);
                cx.Core.TextSystem.RetainLines(st.TextLines);
                if (moved)
                {
                    w.Replay.ReplayPrepaint(pre, bounds.Origin - st.Bounds.Origin, st.Mask);
                    st.Bounds = bounds;   // Paint moves the quads after it (PaintOrigin)
                }
                else w.Replay.ReplayPrepaint(pre);
                _replaying = true;
                return (kept, st);
            }
            bool keepLayout = reuseLayout && w.ViewCache.IsPaintOnlyViewFrame;
            var previousPaint = st.Paint;
            // A view that could replay moved by this frame's delta keeps recording while it scrolls, so the next scroll frame can
            // move it; one that cannot (listeners, a fractional delta, an inexact layout) skips the records as before.
            bool recordMoved = moved && w.Replay.CanReplayCachedViews && IsExactMove(st, kept, bounds, w);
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
        w.ViewCache.CountCachedView(hit: false);
        st = NewState(st, new(), new(), bounds, mask, ts, op, w);
        _state = st;
        var element = Render(st, w, cx);
        PrepaintSubtree(st, element, bounds, w, cx);
        st.Element = element;
        return (element, st);
    }

    static CacheState NewState(CacheState? previous, WindowViewCache.AccessCapture render, WindowViewCache.AccessCapture layout, Bounds bounds, Bounds mask,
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
                // registers no wheel listener (WindowViewReplay.IsMovableRecord); a moved replay would skip that prepaint.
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

    // Moved replay (WindowViewReplay.ReplayPrepaint/ReplayPaint with a delta). A paint-only scroll moved the view by delta; its records are
    // moved instead of painting the kept tree again, when that gives exactly what painting again gives:
    //  - the tree is divs and empty elements (no text: glyphs snap to device pixels from their absolute position; no scroll
    //    container: its prepaint writes its absolute bounds into its ScrollHandle) without shadows, at the top level (no
    //    parent capture), outside a drag; WindowViewReplay.IsMovableRecord and CanReplayMoved check the records;
    //  - on each axis the view moved along, the move is whole device pixels, and the old and new origin, the mask and every
    //    laid-out box edge (and the border widths that inset a clip) lie on a 1/64 px grid within ±4096 px, with a scale factor
    //    that is a multiple of 1/4 up to 4: every position painting computes is then an exact float sum, so moving the old
    //    values by delta equals computing them again;
    //  - the boxes are strictly inside the mask before and after the move (no clip edge meets the mask edge), or all of them are
    //    on the same side outside it both times (nothing becomes visible). Otherwise a mask edge could hide a clip edge or
    //    revealed content that was culled.
    bool CanMove(CacheState st, AnyElement kept, PaintRecord paint, Bounds bounds, Window w)
    {
        if (w.Replay.HasPrepaintCapture || !IsExactMove(st, kept, bounds, w)) return false;
        if (!WindowViewReplay.IsMovableRecord(paint))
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
    static CacheState NextState(CacheState st, WindowViewCache.AccessCapture layout, Bounds bounds, Bounds mask, TextStyle? ts, float op, Window w)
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
        var outer = w.ViewCache.BeginAccess(st.RenderAccess);
        var renderLines = cx.Core.TextSystem.BeginLineCapture();
        var render = FrameProfiler.Begin();
        FrameProfiler.Count(FrameCounter.Views);
        try
        {
            return entity.Update(cx, (v, c) => v is IRender<T> r
                ? r.Render(w, c).IntoElement()
                : throw new InvalidOperationException($"{typeof(T).Name} does not implement IRender<{typeof(T).Name}> and cannot be used as a cached view. Fix: implement IRender<{typeof(T).Name}> on it."));
        }
        finally
        {
            FrameProfiler.End(FrameProfilePhase.Render, render);
            st.RenderLines = cx.Core.TextSystem.EndLineCapture(renderLines);
            w.ViewCache.SetAccessScope(outer);
        }
    }

    // Lays out and prepaints the kept subtree, recording what it registers (for replay on later hits).
    static void PrepaintSubtree(CacheState st, AnyElement element, Bounds bounds, Window w, App cx)
    {
        if (st.MovedByScroll && !w.Replay.HasPrepaintCapture)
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
            w.ViewCache.RetainAccess(st.LayoutAccess);
            cx.Core.TextSystem.RetainLines(st.LayoutLines);
        }
        else
        {
            var layoutAccess = w.ViewCache.BeginAccess(st.LayoutAccess, st.PaintAccess);
            var layoutLines = cx.Core.TextSystem.BeginLineCapture();
            try { st.LayoutAccess.Layout = w.ViewCache.LayoutCachedSubtree(element, bounds.Size, cx); }
            finally
            {
                st.LayoutLines = cx.Core.TextSystem.EndLineCapture(layoutLines);
                w.ViewCache.SetAccessScope(layoutAccess);
            }
        }
        var access = w.ViewCache.BeginAccess(st.PrepaintAccess, st.PaintAccess);
        var lines = cx.Core.TextSystem.BeginLineCapture();
        PrepaintMark? mark = !st.MovedByScroll || w.Replay.HasPrepaintCapture ? w.Replay.MarkPrepaint() : null;
        try
        {
            using var retained = w.ViewCache.ReadCachedLayout(st.LayoutAccess);
            element.PrepaintAt(bounds.Origin, w, cx);
            if (mark is { } capture) st.Prepaint = w.Replay.CapturePrepaint(capture);
        }
        finally
        {
            if (mark is { } capture) w.Replay.EndPrepaintCapture(capture);
            st.PrepaintLines = cx.Core.TextSystem.EndLineCapture(lines, st.PrepaintLines);
            w.ViewCache.SetAccessScope(access);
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
                window.ViewCache.RetainAccess(st.PaintAccess);
                cx.Core.TextSystem.RetainLines(st.PaintLines);
                if (st.PaintOrigin != st.Bounds.Origin)
                {
                    window.Replay.ReplayPaint(st.Paint!, st.Bounds.Origin - st.PaintOrigin, st.Mask);
                    st.PaintOrigin = st.Bounds.Origin;
                }
                else window.Replay.ReplayPaint(st.Paint!);
                return;
            }
            var storage = _paintStorage;
            _paintStorage = null;
            PaintMark? mark = !st.MovedByScroll || window.Replay.HasPaintCapture ? window.Replay.MarkPaint(storage) : null;
            var access = window.ViewCache.BeginAccess(st.PaintAccess);
            var lines = cx.Core.TextSystem.BeginLineCapture();
            try
            {
                element.Paint(window, cx);
                if (mark is { } capture)
                {
                    st.Paint = window.Replay.CapturePaint(capture, null);
                    st.PaintOrigin = st.Bounds.Origin;
                }
            }
            finally
            {
                if (mark is { } capture) window.Replay.EndPaintCapture(capture);
                st.PaintLines = cx.Core.TextSystem.EndLineCapture(lines, st.PaintLines);
                window.ViewCache.SetAccessScope(access);
            }
        }
        finally { window.PopView(); }
    }
}
