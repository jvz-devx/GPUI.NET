// Cached views (GPUI: AnyView::cached in gpui/src/view.rs; dirty-view tracking from gpui/src/window.rs mark_view_dirty).
// Behavior mirrored, code written fresh.
namespace Gpx;

public sealed partial class Window
{
    // View tree of the last frames (child view → parent view), used to mark ancestors dirty.
    readonly Dictionary<EntityId, EntityId> _viewParents = new();
    // Views notified since the current frame began (applies to the next frame) / snapshot used by the current frame.
    HashSet<EntityId> _dirtyViews = new(), _frameDirtyViews = new();
    bool _refreshAll = true, _frameRefreshing = true;
    List<EntityId>? _accessCapture;

    /// <summary>Statistics for cached views (<see cref="AnyView.Cached(StyleRefinement)"/>).</summary>
    public int CachedViewHits { get; private set; }
    /// <summary>Cached views that had to render (dirty, refreshed, or bounds/mask/text style/opacity changed).</summary>
    public int CachedViewMisses { get; private set; }

    /// <summary>Marks view and its ancestor views dirty: cached views among them render again in the next frame.</summary>
    internal void MarkViewDirty(EntityId view)
    {
        var id = view;
        for (int guard = 0; guard < 4096 && _dirtyViews.Add(id); guard++)
            if (!_viewParents.TryGetValue(id, out id)) break;
    }

    void ViewsBeginFrame()
    {
        (_frameDirtyViews, _dirtyViews) = (_dirtyViews, _frameDirtyViews);
        _dirtyViews.Clear();
        _frameRefreshing = _refreshAll;
        _refreshAll = false;
        FullFrameIndex++;
        if (_viewParents.Count > 4096) _viewParents.Clear(); // rebuilt by this frame's PushView calls
    }

    internal long FullFrameIndex;
    internal bool IsViewCacheValid(EntityId view) => !_frameRefreshing && !_frameDirtyViews.Contains(view);
    internal void CountCachedView(bool hit) { if (hit) CachedViewHits++; else CachedViewMisses++; }

    internal List<EntityId>? BeginAccessCapture() { var prev = _accessCapture; _accessCapture = new(); return prev; }
    internal List<EntityId> EndAccessCapture(List<EntityId>? prev)
    {
        var mine = _accessCapture!;
        _accessCapture = prev;
        prev?.AddRange(mine);
        return mine;
    }
    internal void ReplayEntityAccess(List<EntityId> ids) { foreach (var id in ids) RecordEntityAccess(id); }
}

/// <summary>
/// A view drawn with a fixed outer style whose Render runs only when needed (GPUI: AnyView::cached). It renders again when the
/// view or a view inside it was notified, when its bounds, content mask, text style or opacity change, or after
/// Window.Refresh(). Otherwise the element tree from its last render is laid out and painted again without calling Render.
/// Gpx note: layout/prepaint/paint of the subtree still run each frame (GPUI also replays scene and input ranges).
/// </summary>
internal sealed class CachedViewElement<T>(Entity<T> entity, StyleRefinement style) : Element<bool, AnyElement?> where T : class
{
    sealed class CacheState
    {
        /// <summary>Bounds and content mask the cached subtree was prepainted with.</summary>
        public Bounds Bounds, Mask;
        /// <summary>Text style the subtree was rendered with.</summary>
        public TextStyle? TextStyle;
        /// <summary>Opacity the subtree was rendered with.</summary>
        public float Opacity;
        /// <summary>The kept element tree.</summary>
        public AnyElement? Element;
        /// <summary>Entities read while rendering the subtree.</summary>
        public List<EntityId> Accessed = new();
        /// <summary>Full frame in which the subtree was rendered.</summary>
        public long RenderedInFullFrame = -1;
        /// <summary>Element states touched by Render (use_state); kept alive while Render is skipped.</summary>
        public List<(GlobalElementId, Type)> RenderStates = new();
    }

    /// <inheritdoc/>
    public override ElementId? ElementId => new Gpx.ElementId("view", (long)entity.Id.Value);

    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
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
        window.PushView(entity.Id);
        try
        {
            return window.WithElementState<CacheState, AnyElement?>(id!, (st, w) =>
            {
                var mask = w.ContentMask; var ts = w.TextStyle(); float op = w.ElementOpacity;
                AnyElement element;
                if (st is { Element: { } kept } && st.Bounds == bounds && st.Mask == mask && Equals(st.TextStyle, ts)
                    && BitConverter.SingleToInt32Bits(st.Opacity) == BitConverter.SingleToInt32Bits(op)
                    && (w.IsViewCacheValid(entity.Id) || st.RenderedInFullFrame == w.FullFrameIndex)) // paint-only frames after a render reuse it
                {
                    w.CountCachedView(hit: true);
                    w.ReplayEntityAccess(st.Accessed);
                    w.RetainElementStates(st.RenderStates);
                    element = kept;
                    var prev = w.BeginAccessCapture();
                    element.LayoutAsRoot(AvailableSize.Definite(bounds.Size), w, cx);
                    element.PrepaintAt(bounds.Origin, w, cx);
                    w.EndAccessCapture(prev);
                    return (element, st);
                }
                w.CountCachedView(hit: false);
                st ??= new CacheState();
                var outer = w.BeginAccessCapture();
                var outerStates = w.BeginStateCapture();
                try
                {
                element = entity.Update(cx, (v, c) => v is IRender<T> r
                    ? r.Render(w, c).IntoElement()
                    : throw new InvalidOperationException($"{typeof(T).Name} does not implement IRender<{typeof(T).Name}> and cannot be used as a cached view. Fix: implement IRender<{typeof(T).Name}> on it."));
                }
                finally { st.RenderStates = w.EndStateCapture(outerStates); }
                element.LayoutAsRoot(AvailableSize.Definite(bounds.Size), w, cx);
                element.PrepaintAt(bounds.Origin, w, cx);
                st.Accessed = w.EndAccessCapture(outer);
                st.Bounds = bounds; st.Mask = mask; st.TextStyle = ts; st.Opacity = op; st.Element = element;
                st.RenderedInFullFrame = w.FullFrameIndex;
                return (element, st);
            });
        }
        finally { window.PopView(); }
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref AnyElement? element, Window window, App cx)
    {
        if (element is null) return;
        window.PushView(entity.Id);
        try { element.Paint(window, cx); } finally { window.PopView(); }
    }
}
