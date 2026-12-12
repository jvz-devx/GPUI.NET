// Reuse of plain child views (an Entity<T> used as an element) across frames. GPUI renders such views again on every frame
// and caches only AnyView::cached ones; here a plain view keeps what it rendered while nothing it read was notified, and a
// view whose laid-out boxes and reads are all unchanged replays what it registered when last painted.
namespace Gpx;

public sealed partial class Window
{
    static readonly bool s_viewReuseDefault = Environment.GetEnvironmentVariable("GPX_VIEW_REUSE") != "0";
    bool _viewReuse = s_viewReuseDefault;

    /// <summary>
    /// Plain view reuse (default on; GPX_VIEW_REUSE=0 turns it off for new windows). On: a view used as an element renders
    /// again only when it, or an entity it read while rendering, was notified or animated, its inherited text style changed, a
    /// global changed, or the window was refreshed (<see cref="Refresh()"/>); otherwise its last element tree is laid out again in place. When that
    /// layout puts every box of the view where it was, and nothing its layout, prepaint or paint read changed, the hitboxes,
    /// listeners, dispatch nodes, tab stops and scene primitives it registered when last painted are replayed instead of
    /// prepainting and painting it (the same records and checks as <see cref="AnyView.Cached(StyleRefinement)"/>). A view
    /// records on a frame that did not render it (not on scroll-paint frames), so a view that renders every frame never records.
    /// Off: every frame renders every view, as GPUI does.
    /// </summary>
    internal bool ViewReuse { get => _viewReuse; set { _core.CheckThread("Window.ViewReuse"); _viewReuse = value; } }
    /// <summary>Plain views whose Render was skipped (their last element tree was kept).</summary>
    internal int ViewReuseHits { get; private set; }
    /// <summary>Plain views that replayed their prepaint and paint records.</summary>
    internal int ViewReuseReplays { get; private set; }

    // Window.Draw (the forced full draw test contexts use), a frame the OS forces and RequestAnimationFrame from outside any view
    // render every plain view, as a frame without reuse does.
    bool _renderAllViews, _renderingAllViews;
    // The app's GlobalRevision at the last full frame: a global changed since renders every plain view (global reads are untracked).
    ulong _globalRevision;

    internal bool CanReuseViews => _viewReuse && !InspectorActive;
    /// <summary>This frame may keep plain views' element trees (not refreshed, not a forced full draw).</summary>
    internal bool CanKeepViews => IsViewCacheValid && !_renderingAllViews;
    internal ulong ViewFrame => _viewFrame;
    internal ulong GlobalRevision => _core.GlobalRevision;
    /// <summary>No capture that keeps element states and paths is open (no cached view's, no recording view's).</summary>
    internal bool OutsideRetainingCapture => _accessScope.Capture is null or { ReadsOnly: true };
    internal void CountViewReuse(bool replay) { if (replay) ViewReuseReplays++; else ViewReuseHits++; }

    /// <summary>The index the next layout node of this window's own layout gets, or -1 when nodes go elsewhere (a cached
    /// view's separate layout) or bounds are read from a retained layout.</summary>
    internal int ViewLayoutMark => _layout.IsRedirected ? -1 : _layout.NodeCount;

    /// <summary>Copies the bounds of layout nodes [start, end) into into (resized as needed).</summary>
    internal void CopyLayoutBounds(int start, int end, ref Bounds[] into)
    {
        int count = end - start;
        if (into.Length != count) into = new Bounds[count];
        for (int index = 0; index < count; index++) into[index] = _layout.NodeBounds(start + index);
    }

    /// <summary>Whether layout nodes [start, end) still exist and have exactly the bounds recorded.</summary>
    internal bool SameLayoutBounds(int start, int end, Bounds[] recorded)
    {
        if (start < 0 || _layout.IsRedirected || end > _layout.NodeCount || end - start != recorded.Length) return false;
        for (int index = 0; index < recorded.Length; index++)
            if (_layout.NodeBounds(start + index) != recorded[index]) return false;
        return true;
    }
}

/// <summary>Renders an entity that implements IRender&lt;T&gt; as an element (GPUI: Entity&lt;V&gt; as IntoElement / AnyView). With
/// <see cref="Window.ViewReuse"/> on, it keeps its element tree and records across frames (see there).</summary>
internal sealed class ViewElement<T>(Entity<T> entity) : Element<AnyElement, bool> where T : class
{
    internal sealed class ReuseState : Window.IViewCacheState
    {
        /// <summary>The kept element tree, what Render read and the text style it rendered under.</summary>
        public AnyElement? Element;
        public Window.AccessCapture RenderAccess = new();
        public TextSystem.LineCapture? RenderLines;
        public TextStyle? RenderTextStyle;
        /// <summary>The frame this state was last used in: a second element at the same path in one frame renders fresh.</summary>
        public ulong UsedFrame;
        /// <summary>What the records below (made from Element; a render drops them) were made with.</summary>
        public Bounds Bounds, Mask;
        public float Opacity, Scale, Rem;
        /// <summary>The app's GlobalRevision: a paint callback may read a global, which records nothing.</summary>
        public ulong Globals;
        public int NodeStart = -1, NodeEnd = -1;
        public Bounds[] Nodes = [];
        public Window.AccessCapture? LayoutAccess, PrepaintAccess, PaintAccess;
        public TextSystem.LineCapture? PrepaintLines, PaintLines;
        public PrepaintRecord? Prepaint;
        public PaintRecord? Paint;
        /// <summary>Records in a row that could not be replayed, and the first frame that may record again (see Prepaint).</summary>
        public int Misses;
        public ulong NextRecord;

        public void DropRecording()
        {
            // A parent record can share these buffers and captures. Drop our references without
            // mutating them: a view that keeps rendering may never record over the old callbacks.
            Prepaint = null;
            Paint = null;
            LayoutAccess = PrepaintAccess = PaintAccess = null;
            PrepaintLines = PaintLines = null;
        }
    }

    enum Mode : byte { Plain, Replay, Record }

    ReuseState? _state;
    Window.AccessCapture? _layoutAccess;  // what this frame's layout of the subtree read
    int _nodeStart = -1, _nodeEnd = -1;   // the subtree's layout nodes in this frame's layout
    bool _rendered;                       // this frame ran Render (so the tree is new: no record, no replay)
    Mode _mode;

    /// <inheritdoc/>
    public override ElementId? ElementId => new Gpx.ElementId("view", (long)entity.Id.Value);

    /// <inheritdoc/>
    public override (LayoutId, AnyElement) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        window.PushView(entity.Id);
        try
        {
            if (!window.CanReuseViews || id is null)
            {
                _state = null;
                var child = Render(window, cx);
                return (child.RequestLayout(window, cx), child);
            }
            var st = window.WithElementState<ReuseState, ReuseState>(id, static (st, w) => { var s = st ?? new(); return (s, s); });
            return RequestReused(st, window, cx);
        }
        finally { window.PopView(); }
    }

    (LayoutId, AnyElement) RequestReused(ReuseState st, Window w, App cx)
    {
        _state = null;
        var ts = w.TextStyle();
        AnyElement child;
        if (st.UsedFrame == w.ViewFrame)
        {
            // The same path twice in one frame: the kept tree belongs to the first; render this one without keeping anything.
            child = Render(w, cx);
            return (child.RequestLayout(w, cx), child);
        }
        st.UsedFrame = w.ViewFrame;
        _state = st;
        if (w.CanKeepViews && st.Element is { } kept && Equals(st.RenderTextStyle, ts)
            && st.RenderAccess.IsValid(w) && st.RenderAccess.PaintInputsAreCurrent())
        {
            // Nothing Render read changed: keep the tree, and keep what Render read and shaped tracked for this frame.
            w.RetainAccess(st.RenderAccess);
            cx.Core.TextSystem.RetainLines(st.RenderLines);
            w.CountViewReuse(replay: false);
            child = kept;
            _rendered = false;
        }
        else
        {
            st.RenderAccess = new();
            st.DropRecording();
            w.AttachAccess(st.RenderAccess);
            var outer = w.SetAccessScope(new(st.RenderAccess, null));
            var lines = cx.Core.TextSystem.BeginLineCapture();
            try { child = Render(w, cx); }
            finally
            {
                st.RenderLines = cx.Core.TextSystem.EndLineCapture(lines);
                w.SetAccessScope(outer);
            }
            st.Element = child;
            st.RenderTextStyle = ts;
            _rendered = true;
        }
        // Lay the tree out in place, noting what the layout read and which layout nodes are the subtree's.
        // Layout runs on every full frame, so it keeps its element states and paths itself; only a cached view or a recording
        // view around this one replays without laying it out and needs them in the capture.
        var layoutAccess = _layoutAccess = new() { ReadsOnly = w.OutsideRetainingCapture };
        w.AttachAccess(layoutAccess);
        var scope = w.SetAccessScope(new(layoutAccess, null));
        int start = w.ViewLayoutMark;
        LayoutId layoutId;
        try { layoutId = child.RequestLayout(w, cx); }
        finally { w.SetAccessScope(scope); }
        int end = w.ViewLayoutMark;
        (_nodeStart, _nodeEnd) = start >= 0 && end >= start ? (start, end) : (-1, -1);
        return (layoutId, child);
    }

    AnyElement Render(Window window, App cx) => entity.Update(cx, (v, c) => v is IRender<T> r
        ? r.Render(window, c).IntoElement()
        : throw new InvalidOperationException($"{typeof(T).Name} does not implement IRender<{typeof(T).Name}> and cannot be used as an element"));

    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx)
    {
        window.PushView(entity.Id);
        try
        {
            _mode = Mode.Plain;
            if (_state is not { } st || _rendered || !ReferenceEquals(st.Element, child) || !window.CanReplayCachedViews || _nodeStart < 0)
            {
                child.Prepaint(window, cx);
                return true;
            }
            var mask = window.ContentMask; float op = window.ElementOpacity;
            bool hadRecords = st.Prepaint is not null;
            if (CanReplay(st, bounds, mask, op, window))
            {
                window.RetainAccess(st.PrepaintAccess!);
                cx.Core.TextSystem.RetainLines(st.PrepaintLines);
                window.ReplayPrepaint(st.Prepaint!);
                window.CountViewReuse(replay: true);
                st.Misses = 0;
                _mode = Mode.Replay;
                return true;
            }
            if (hadRecords)
            {
                // Records that could not be replayed are dropped, so they hold no old buffers. A view whose records keep failing
                // (a child that changes every frame) records again at once, then after 2, 4, ... 64 frames, so it does not
                // snapshot every frame.
                st.Misses = Math.Min(st.Misses + 1, 7);
                st.NextRecord = st.Misses == 1 ? 0 : window.ViewFrame + (1UL << (st.Misses - 1));
                st.Prepaint = null;
                if (st.Paint is not { OwnsBuffer: true, Children: null }) st.Paint = null;   // a lone buffer stays as storage
            }
            // A scroll moves what the records hold, so recording on a scroll frame is wasted.
            if (window.IsScrollPaint || window.ViewFrame < st.NextRecord)
            {
                child.Prepaint(window, cx);
                return true;
            }
            Record(st, child, bounds, mask, op, window, cx);
            _mode = Mode.Record;
            return true;
        }
        finally { window.PopView(); }
    }

    bool CanReplay(ReuseState st, Bounds bounds, Bounds mask, float op, Window w) =>
        !w.IsPaintRefreshFrame
        && st.Prepaint is { Replayable: true } pre && st.Paint is { } paint
        && st.Bounds == bounds && st.Mask == mask
        && BitConverter.SingleToInt32Bits(st.Opacity) == BitConverter.SingleToInt32Bits(op)
        && st.Scale == w.ScaleFactor && st.Rem == w.RemSize && st.Globals == w.GlobalRevision
        && st.NodeStart == _nodeStart && st.NodeEnd == _nodeEnd && w.SameLayoutBounds(_nodeStart, _nodeEnd, st.Nodes)
        && st.LayoutAccess!.IsValid(w) && st.LayoutAccess.PaintInputsAreCurrent()
        && st.PrepaintAccess!.IsValid(w) && st.PrepaintAccess.PaintInputsAreCurrent()
        && st.PaintAccess!.IsValid(w) && st.PaintAccess.PaintInputsAreCurrent()
        && w.CanReplayPrepaint(pre, paint) && w.CanReplayRecord(paint);

    // Prepaints the kept tree, recording what it registers for later replay; Paint records the rest.
    void Record(ReuseState st, AnyElement child, Bounds bounds, Bounds mask, float op, Window w, App cx)
    {
        st.Bounds = bounds; st.Mask = mask; st.Opacity = op;
        st.Scale = w.ScaleFactor; st.Rem = w.RemSize; st.Globals = w.GlobalRevision;
        st.NodeStart = _nodeStart; st.NodeEnd = _nodeEnd;
        w.CopyLayoutBounds(_nodeStart, _nodeEnd, ref st.Nodes);
        st.LayoutAccess = _layoutAccess!;
        st.PrepaintAccess = new();
        st.PaintAccess = new();
        st.Prepaint = null;
        w.AttachAccess(st.PrepaintAccess);
        var access = w.SetAccessScope(new(st.PrepaintAccess, st.PaintAccess));
        var lines = cx.Core.TextSystem.BeginLineCapture();
        var mark = w.MarkPrepaint();
        try
        {
            child.Prepaint(w, cx);
            st.Prepaint = w.CapturePrepaint(mark);
        }
        finally
        {
            w.EndPrepaintCapture(mark);
            st.PrepaintLines = cx.Core.TextSystem.EndLineCapture(lines);
            w.SetAccessScope(access);
        }
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool p, Window window, App cx)
    {
        window.PushView(entity.Id);
        try
        {
            var st = _state;
            switch (_mode)
            {
                case Mode.Replay:
                    window.RetainAccess(st!.PaintAccess!);
                    cx.Core.TextSystem.RetainLines(st.PaintLines);
                    window.ReplayPaint(st.Paint!);
                    return;
                case Mode.Record:
                    var storage = st!.Paint;
                    st.Paint = null;
                    var mark = window.MarkPaint(storage);
                    window.AttachAccess(st.PaintAccess!);
                    var access = window.SetAccessScope(new(st.PaintAccess, null));
                    var lines = cx.Core.TextSystem.BeginLineCapture();
                    try
                    {
                        child.Paint(window, cx);
                        st.Paint = window.CapturePaint(mark, null);
                    }
                    finally
                    {
                        window.EndPaintCapture(mark);
                        st.PaintLines = cx.Core.TextSystem.EndLineCapture(lines);
                        window.SetAccessScope(access);
                    }
                    return;
                default:
                    child.Paint(window, cx);
                    return;
            }
        }
        finally { window.PopView(); }
    }
}
