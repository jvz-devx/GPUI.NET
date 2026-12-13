// Reuse of plain child views (an Entity<T> used as an element) across frames. GPUI renders such views again on every frame
// and caches only AnyView::cached ones; here a plain view keeps what it rendered while nothing it read was notified, and a
// view whose laid-out boxes and reads are all unchanged replays what it registered when last painted.
namespace Gpx;

/// <summary>Renders an entity that implements IRender&lt;T&gt; as an element (GPUI: Entity&lt;V&gt; as IntoElement / AnyView). With
/// <see cref="Window.ViewReuse"/> on, it keeps its element tree and records across frames (see there).</summary>
internal sealed class ViewElement<T>(Entity<T> entity) : Element<AnyElement, bool> where T : class
{
    internal sealed class ReuseState : Window.IViewCacheState
    {
        /// <summary>The kept element tree, what Render read and the text style it rendered under.</summary>
        public AnyElement? Element;
        public WindowViewCache.AccessCapture RenderAccess = new();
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
        public WindowViewCache.AccessCapture? LayoutAccess, PrepaintAccess, PaintAccess;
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
    WindowViewCache.AccessCapture? _layoutAccess;  // what this frame's layout of the subtree read
    int _nodeStart = -1, _nodeEnd = -1;   // the subtree's layout nodes in this frame's layout
    ulong _renderedFrame;                 // the view frame that last ran Render: in that frame the tree is new (no record,
                                          // no replay); later paint-only frames keep the tree and may record and replay
    Mode _mode;
    bool _animating;

#if DEBUG
    // Sample by rendering normally instead of keeping the tree. Never build two live trees:
    // layout, listeners, element state and render effects must run only once in the frame.
    sealed record Sample(PaintRecord Paint, Bounds Bounds, Bounds Mask, float Opacity);
    Sample? _sample;

    bool SampleReuse(ReuseState st, Window w)
    {
        int interval = w.Diagnostics.CheckViewReuse;
        if (interval <= 0 || w.ViewCache.ViewFrame % (ulong)interval != 0 ||
            !w.Replay.CanReplayCachedViews || st.Prepaint is not { Replayable: true } pre ||
            st.Paint is not { } paint || !ReplayInputsCurrent(st, pre, paint, w)) return false;
        _sample = new(paint, st.Bounds, st.Mask, st.Opacity);
        return true;
    }

    void ComparePaint(Window w, SceneMark start)
    {
        if (_sample is not { } sample) return;
        _sample = null;
        var old = sample.Paint;
        var replay = new Scene();
        replay.Replay(old.Buffer.Scene, old.Buffer.Start.Scene, old.Start.Scene, old.End.Scene);
        var fresh = SceneComparison.Rows(w.Scene, start, sameAtlas: true);
        var kept = SceneComparison.Rows(replay, sameAtlas: true);
        if (SceneComparison.Difference(fresh, kept, compact: true) is not { } difference) return;
        string warning = $"{typeof(T).Name} (entity {entity.Id.Value}): likely missing Notify() or Observe. {difference}";
        w.Diagnostics.StaleViewWarning = warning;
        Console.Error.WriteLine($"[gpx] stale view: {warning}");
    }
#endif

    /// <inheritdoc/>
    public override ElementId? ElementId => new Gpx.ElementId("view", (long)entity.Id.Value);

    /// <inheritdoc/>
    public override (LayoutId, AnyElement) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        window.PushView(entity.Id);
        try
        {
            if (!window.ViewCache.CanReuseViews || id is null)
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
        if (st.UsedFrame == w.ViewCache.ViewFrame)
        {
            // The same path twice in one frame: the kept tree belongs to the first; render this one without keeping anything.
            child = Render(w, cx);
            return (child.RequestLayout(w, cx), child);
        }
        st.UsedFrame = w.ViewCache.ViewFrame;
        _state = st;
        if (w.ViewCache.CanKeepViews && st.Element is { } kept && Equals(st.RenderTextStyle, ts)
            && st.RenderAccess.IsValid(w.ViewCache) && st.RenderAccess.PaintInputsAreCurrent()
#if DEBUG
            && !SampleReuse(st, w)
#endif
            )
        {
            // Nothing Render read changed: keep the tree, and keep what Render read and shaped tracked for this frame.
            w.ViewCache.RetainAccess(st.RenderAccess);
            cx.Core.TextSystem.RetainLines(st.RenderLines);
            w.ViewCache.CountViewReuse(replay: false);
            child = kept;
            _renderedFrame = 0;
        }
        else
        {
            st.RenderAccess = new();
            st.DropRecording();
            var outer = w.ViewCache.BeginAccess(st.RenderAccess);
            var lines = cx.Core.TextSystem.BeginLineCapture();
            var render = FrameProfiler.Begin();
            FrameProfiler.Count(FrameCounter.Views);
            try { child = Render(w, cx); }
            finally
            {
                FrameProfiler.End(FrameProfilePhase.Render, render);
                st.RenderLines = cx.Core.TextSystem.EndLineCapture(lines);
                w.ViewCache.SetAccessScope(outer);
            }
            st.Element = child;
            st.RenderTextStyle = ts;
            _renderedFrame = w.ViewCache.ViewFrame;
        }
        // Lay the tree out in place, noting what the layout read and which layout nodes are the subtree's.
        // Layout runs on every full frame, so it keeps its element states and paths itself; only a cached view or a recording
        // view around this one replays without laying it out and needs them in the capture.
        var layoutAccess = _layoutAccess = new() { ReadsOnly = w.ViewCache.OutsideRetainingCapture };
        var scope = w.ViewCache.BeginAccess(layoutAccess);
        int start = w.ViewCache.ViewLayoutMark;
        LayoutId layoutId;
        try { layoutId = child.RequestLayout(w, cx); }
        finally { w.ViewCache.SetAccessScope(scope); }
        int end = w.ViewCache.ViewLayoutMark;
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
#if DEBUG
            // Record even the initial render so the first reuse can be checked. Ignore output
            // differences when the parent changed the geometry, clip or inherited opacity.
            if (_sample is { } sample && (sample.Bounds != bounds || sample.Mask != window.ContentMask || sample.Opacity != window.ElementOpacity))
                _sample = null;
            bool fresh = _renderedFrame == window.ViewCache.ViewFrame && window.Diagnostics.CheckViewReuse <= 0;
#else
            bool fresh = _renderedFrame == window.ViewCache.ViewFrame;
#endif
            if (_state is not { } st || fresh || !ReferenceEquals(st.Element, child) || !window.Replay.CanReplayCachedViews || _nodeStart < 0)
            {
                child.Prepaint(window, cx);
                return true;
            }
            var mask = window.ContentMask; float op = window.ElementOpacity;
            bool hadRecords = st.Prepaint is not null;
            if (CanReplay(st, bounds, mask, op, window))
            {
                window.ViewCache.RetainAccess(st.PrepaintAccess!);
                cx.Core.TextSystem.RetainLines(st.PrepaintLines);
                window.Replay.ReplayPrepaint(st.Prepaint!);
                window.ViewCache.CountViewReuse(replay: true);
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
                st.NextRecord = st.Misses == 1 ? 0 : window.ViewCache.ViewFrame + (1UL << (st.Misses - 1));
                st.Prepaint = null;
                if (st.Paint is not { OwnsBuffer: true, Children: null }) st.Paint = null;   // a lone buffer stays as storage
            }
            // A scroll moves what the records hold, and a RefreshPaint frame never replays, so recording on either is wasted.
            if ((_animating && window.ViewCache.IsPaintOnlyViewFrame) || window.Replay.IsScrollPaint ||
                window.Replay.IsPaintRefreshFrame || window.ViewCache.ViewFrame < st.NextRecord)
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
        st.Prepaint is { Replayable: true } pre && st.Paint is { } paint
        && st.Bounds == bounds && st.Mask == mask
        && BitConverter.SingleToInt32Bits(st.Opacity) == BitConverter.SingleToInt32Bits(op)
        && st.NodeStart == _nodeStart && st.NodeEnd == _nodeEnd && w.ViewCache.SameLayoutBounds(_nodeStart, _nodeEnd, st.Nodes)
        && ReplayInputsCurrent(st, pre, paint, w);

    static bool ReplayInputsCurrent(ReuseState st, PrepaintRecord pre, PaintRecord paint, Window w) =>
        !w.Replay.IsPaintRefreshFrame
        && st.Scale == w.ScaleFactor && st.Rem == w.RemSize && st.Globals == w.ViewCache.GlobalRevision
        && st.LayoutAccess!.IsValid(w.ViewCache) && st.LayoutAccess.PaintInputsAreCurrent()
        && st.PrepaintAccess!.IsValid(w.ViewCache) && st.PrepaintAccess.PaintInputsAreCurrent()
        && st.PaintAccess!.IsValid(w.ViewCache) && st.PaintAccess.PaintInputsAreCurrent()
        && w.Replay.CanReplay(pre, paint);

    // Prepaints the kept tree, recording what it registers for later replay; Paint records the rest.
    void Record(ReuseState st, AnyElement child, Bounds bounds, Bounds mask, float op, Window w, App cx)
    {
        st.Bounds = bounds; st.Mask = mask; st.Opacity = op;
        st.Scale = w.ScaleFactor; st.Rem = w.RemSize; st.Globals = w.ViewCache.GlobalRevision;
        st.NodeStart = _nodeStart; st.NodeEnd = _nodeEnd;
        w.ViewCache.CopyLayoutBounds(_nodeStart, _nodeEnd, ref st.Nodes);
        st.LayoutAccess = _layoutAccess!;
        st.PrepaintAccess = new();
        st.PaintAccess = new();
        st.Prepaint = null;
        var access = w.ViewCache.BeginAccess(st.PrepaintAccess, st.PaintAccess);
        var lines = cx.Core.TextSystem.BeginLineCapture();
        var mark = w.Replay.MarkPrepaint();
        try
        {
            child.Prepaint(w, cx);
            st.Prepaint = w.Replay.CapturePrepaint(mark);
        }
        finally
        {
            w.Replay.EndPrepaintCapture(mark);
            st.PrepaintLines = cx.Core.TextSystem.EndLineCapture(lines);
            w.ViewCache.SetAccessScope(access);
        }
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool p, Window window, App cx)
    {
        ulong before = window.AnimationPaintVersion;
        window.PushView(entity.Id);
        try
        {
            var st = _state;
            switch (_mode)
            {
                case Mode.Replay:
                    window.ViewCache.RetainAccess(st!.PaintAccess!);
                    cx.Core.TextSystem.RetainLines(st.PaintLines);
                    window.Replay.ReplayPaint(st.Paint!);
                    return;
                case Mode.Record:
                    var storage = st!.Paint;
                    st.Paint = null;
                    var mark = window.Replay.MarkPaint(storage);
                    var access = window.ViewCache.BeginAccess(st.PaintAccess!);
                    var lines = cx.Core.TextSystem.BeginLineCapture();
                    try
                    {
#if DEBUG
                        string? priorWarning = window.Diagnostics.LastStaleViewWarning;
#endif
                        child.Paint(window, cx);
                        st.Paint = window.Replay.CapturePaint(mark, null);
#if DEBUG
                        // The parent's scene includes the child. Keep the more specific warning.
                        if (ReferenceEquals(priorWarning, window.Diagnostics.LastStaleViewWarning))
                            ComparePaint(window, mark.Record.Start.Scene);
                        else _sample = null;
#endif
                    }
                    finally
                    {
                        window.Replay.EndPaintCapture(mark);
                        st.PaintLines = cx.Core.TextSystem.EndLineCapture(lines);
                        window.ViewCache.SetAccessScope(access);
                    }
                    return;
                default:
                    child.Paint(window, cx);
                    return;
            }
        }
        finally
        {
            // Recording this subtree would copy all of its children into an already stale parent.
            _animating = before != window.AnimationPaintVersion;
            window.PopView();
        }
    }
}
