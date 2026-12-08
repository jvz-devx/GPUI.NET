// Deferred draws (GPUI: Window::defer_draw, prepaint_deferred_draws, paint_deferred_draws in gpui/src/window.rs).
// A deferred element keeps its layout in the normal tree but is prepainted and painted after the whole root, so it
// draws on top of everything (and its hitboxes are on top). Higher priority draws later (on top); equal priorities keep
// the order they were deferred in. Deferred elements may defer again (nested popovers), up to 10 rounds.
namespace Gpx;

public sealed partial class Window
{
    sealed class DeferredDraw
    {
        /// <summary>The deferred element.</summary>
        public required AnyElement Element;
        /// <summary>Element offset at the point of deferral.</summary>
        public Point Offset;
        /// <summary>Paint priority (higher paints later).</summary>
        public int Priority;
        /// <summary>Element id stack at the point of deferral.</summary>
        public ElementPath? IdPath;
        /// <summary>Text style stack at the point of deferral.</summary>
        public required TextStyleRefinement[] TextStyles;
        /// <summary>View stack at the point of deferral.</summary>
        public required EntityId[] Views;
        /// <summary>Rem size at the point of deferral.</summary>
        public float Rem;
        /// <summary>Content mask at the point of deferral.</summary>
        public Bounds? Mask;
        /// <summary>Hitbox dispatch parent at the point of deferral.</summary>
        public int DispatchParent;
        public AccessScope Access;
    }

    enum FramePhase { Idle, Layout, Prepaint, Paint }
    FramePhase _phase;
    readonly List<DeferredDraw> _deferred = new();

    /// <summary>
    /// Defers prepaint and paint of element until the rest of the window was drawn (GPUI: window.defer_draw). Call it only
    /// from prepaint. absoluteOffset is the element offset to prepaint with (normally <see cref="ElementOffset"/> at the
    /// call site); contentMask, when given, clips the deferred element (otherwise it is not clipped by its ancestors).
    /// </summary>
    public void DeferDraw(AnyElement element, Point absoluteOffset, int priority, Bounds? contentMask = null)
    {
        _core.CheckThread("Window.DeferDraw");
        DeferDrawTracked(element, absoluteOffset, priority, contentMask);
    }

    /// <summary>DeferDraw that returns the entry so the deferring element can record its dispatch node during paint.</summary>
    internal object DeferDrawTracked(AnyElement element, Point absoluteOffset, int priority, Bounds? contentMask = null)
    {
        if (_phase != FramePhase.Prepaint)
            throw new InvalidOperationException($"Window.DeferDraw was called during {_phase}. Fix: call it from an element's Prepaint (use Ui.Deferred(child) for the common case).");
        _deferred.Add(new DeferredDraw
        {
            Element = element,
            Offset = absoluteOffset,
            Priority = priority,
            IdPath = _elementPath,
            TextStyles = _textStyleStack.ToArray(),
            Views = _viewStack.ToArray(),
            Rem = RemSize,
            Mask = contentMask,
            DispatchParent = CurrentDispatchNodeForDefer(),
            Access = _accessScope,
        });
        return _deferred[^1];
    }

    /// <summary>Called from the deferring element's Paint: the dispatch node active there becomes the deferred content's
    /// parent for key contexts and action bubbling (dispatch nodes only exist during paint).</summary>
    internal void RecordDeferredDispatchParent(object entry)
    {
        if (entry is DeferredDraw d) d.DispatchParent = CurrentDispatchNodeForDefer();
    }

    /// <summary>Number of deferred draws in the last prepaint (tests, inspector).</summary>
    public int DeferredDrawCount => _deferred.Count;

    int[] DeferredOrder(int start, int end)
    {
        var order = new int[end - start];
        for (int i = 0; i < order.Length; i++) order[i] = start + i;
        // Stable sort by priority (Array.Sort is not stable; break ties by index).
        Array.Sort(order, (a, b) => _deferred[a].Priority != _deferred[b].Priority ? _deferred[a].Priority.CompareTo(_deferred[b].Priority) : a.CompareTo(b));
        return order;
    }

    void RestoreStacks(DeferredDraw d)
    {
        _elementPath = d.IdPath;
        _textStyleStack.Clear(); _textStyleStack.AddRange(d.TextStyles);
        _viewStack.Clear(); _viewStack.AddRange(d.Views);
        _maskStack.Clear(); _offsetStack.Clear(); _opacityStack.Clear();
    }

    void ClearStacks() { _elementPath = null; _textStyleStack.Clear(); _viewStack.Clear(); _maskStack.Clear(); _offsetStack.Clear(); _opacityStack.Clear(); }

    void PrepaintDeferredDraws(App cx)
    {
        int start = 0, depth = 0;
        while (start < _deferred.Count)
        {
            if (++depth > 10)
                throw new InvalidOperationException("Deferred draws nested more than 10 levels deep. Fix: a deferred element is deferring itself every prepaint (e.g. Ui.Deferred inside its own content); defer only the overlay root.");
            int end = _deferred.Count;
            foreach (var i in DeferredOrder(start, end))
            {
                var d = _deferred[i];
                RestoreStacks(d);
                var previous = SetAccessScope(d.Access);
                float rem = RemSize; RemSize = d.Rem;
                try { WithContentMask(d.Mask, () => WithAbsoluteElementOffset(d.Offset, () => d.Element.Prepaint(this, cx))); }
                finally { SetAccessScope(previous); RemSize = rem; }
            }
            start = end;
        }
        ClearStacks();
    }

    void PaintDeferredDraws(App cx)
    {
        if (_deferred.Count == 0) return;
        foreach (var i in DeferredOrder(0, _deferred.Count))
        {
            var d = _deferred[i];
            RestoreStacks(d);
            var previous = SetAccessScope(new(d.Access.DeferredPaint, null));
            float rem = RemSize; RemSize = d.Rem;
            EnterDeferredDispatchParent(d.DispatchParent);
            try { WithContentMask(d.Mask, () => d.Element.Paint(this, cx)); }
            finally { ExitDeferredDispatchParent(); SetAccessScope(previous); RemSize = rem; }
        }
        ClearStacks();
    }

    /// <summary>The input dispatch node active at the call site (agent C's dispatch tree); -1 when unknown.</summary>
    int CurrentDispatchNodeForDefer()
    {
        int id = -1;
        GetActiveDispatchNode(ref id);
        return id;
    }

    // Implemented by agent C (Window.Input.cs) so a deferred element's key contexts and action listeners chain to the
    // node that deferred it (GPUI: DeferredDraw.parent_node + dispatch_tree.set_active_node). No-ops until then:
    // deferred content then dispatches as a child of the root node.
    partial void GetActiveDispatchNode(ref int nodeId);
    partial void EnterDeferredDispatchParent(int nodeId);
    partial void ExitDeferredDispatchParent();
}
