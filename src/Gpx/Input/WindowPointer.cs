namespace Gpx;

/// <summary>Pointer capture, hit testing and mouse delivery. The rendered index stays usable while a new frame
/// collects hitboxes. Nested dispatch keeps its listener list until the last reader returns.</summary>
internal sealed class WindowPointer
{
    HitTest _mouseHitTest = new();
    HitTest _mouseHitTestScratch = new();
    readonly List<VisibleHitbox> _visibleHitboxes = [];
    readonly Dictionary<HitboxId, int> _hoverWatchHeads = [];
    readonly List<int> _hoverWatchLinks = [];
    HashSet<HitboxId> _activeHoverWatches = [], _nextActiveHoverWatches = [];
    readonly Stack<MouseListenerList> _recycledMouseListeners = new();
    bool _hitTestStale;
    bool _mouseExited;
    CursorStyle? _lastCursor;

    internal Point Position { get; private set; }
    internal HitboxId? Captured { get; private set; }
    internal void Capture(HitboxId? target) => Captured = target;
    internal CursorStyle Cursor => _lastCursor ?? CursorStyle.Arrow;

    internal void InvalidateHitTest() => _hitTestStale = true;

    internal void CommitFrame(InputFrame rendered, InputFrame retired)
    {
        if (retired.MouseListeners.Dispatches > 0)
        {
            retired.MouseListeners.Detached = true;
            retired.MouseListeners = _recycledMouseListeners.TryPop(out var replacement) ? replacement : new();
        }
        IndexMouseInput(rendered);
        UpdateRenderedMouseHitTest(_mouseHitTest);
        _hitTestStale = false;
    }

    internal void Close()
    {
        _recycledMouseListeners.Clear();
        Captured = null;
    }

    internal HitTest CurrentHitTest(InputFrame? building)
    {
        if (building is not null && _hitTestStale) { UpdateMouseHitTest(_mouseHitTest, building.Hitboxes); _hitTestStale = false; }
        return _mouseHitTest;
    }

    void UpdateMouseHitTest(HitTest result, List<Hitbox> hitboxes)
    {
        if (!_mouseExited) result.Update(hitboxes, Position);
        else { result.Ids.Clear(); result.HoverCount = 0; }
    }

    void IndexMouseInput(InputFrame frame)
    {
        _visibleHitboxes.Clear();
        foreach (var hitbox in frame.Hitboxes)
            _visibleHitboxes.Add(new(hitbox.Id, hitbox.Behavior, hitbox.VisibleBounds));

        _hoverWatchHeads.Clear();
        _hoverWatchLinks.Clear();
        _activeHoverWatches.Clear();
        var watches = frame.HoverWatches;
        for (int index = 0; index < watches.Count; index++) _hoverWatchLinks.Add(-1);
        for (int index = watches.Count - 1; index >= 0; index--)
        {
            var watch = watches[index];
            if (_hoverWatchHeads.TryGetValue(watch.Id, out int head)) _hoverWatchLinks[index] = head;
            _hoverWatchHeads[watch.Id] = index;
            if (watch.Hovered || watch.State is { } state && (watch.Group ? state.GroupHovered : state.Hovered))
                _activeHoverWatches.Add(watch.Id);
        }
    }

    void UpdateRenderedMouseHitTest(HitTest result)
    {
        var ids = result.Ids;
        ids.Clear();
        int hoverCount = -1;
        if (!_mouseExited)
        {
            var hitboxes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_visibleHitboxes);
            for (int index = hitboxes.Length - 1; index >= 0; index--)
            {
                ref readonly var hitbox = ref hitboxes[index];
                if (!hitbox.Bounds.Contains(Position)) continue;
                ids.Add(hitbox.Id);
                if (hoverCount < 0 && hitbox.Behavior == HitboxBehavior.BlockMouseExceptScroll) hoverCount = ids.Count;
                if (hitbox.Behavior == HitboxBehavior.BlockMouse) break;
            }
        }
        result.HoverCount = hoverCount < 0 ? ids.Count : hoverCount;
    }

    internal void ResetCursorStyle(Window window, InputFrame frame, App cx)
    {
        CursorStyle style = CursorStyle.Arrow;
        var cursors = frame.Cursors;
        for (int i = cursors.Count - 1; i >= 0; i--)
        {
            var (hb, s) = cursors[i];
            if (hb is null) { style = s; break; }
            if (window.IsHitboxHovered(hb.Value, ignoreKeyboardModality: true)) { style = s; break; }
        }
        if (_lastCursor != style && window.FocusActive)
        {
            _lastCursor = style;
            cx.Backend.SetCursorStyle(style);
        }
    }

    // Exit and pressure events deliberately keep the last position.
    internal void DispatchAt(Point position, Window window, InputFrame frame, PlatformInput e, App cx)
    {
        Position = position;
        Dispatch(window, frame, e, cx);
    }

    internal void Dispatch(Window window, InputFrame frame, PlatformInput e, App cx)
    {
        _mouseExited = e is MouseExitEvent;
        UpdateRenderedMouseHitTest(_mouseHitTestScratch);
        (_mouseHitTest, _mouseHitTestScratch) = (_mouseHitTestScratch, _mouseHitTest);
        _hitTestStale = false;
        UpdateHoverWatches(window, frame);

        var listeners = frame.MouseListeners;
        List<MouseListener> matching = e is MouseMoveEvent ? listeners.Moves : listeners;
        listeners.Dispatches++;
        try
        {
            // Capture: back to front (paint order).
            for (int index = 0; index < matching.Count; index++)
            {
                matching[index].Invoke(e, DispatchPhase.Capture, window, cx);
                if (window.IsClosed || !cx.PropagateEvent) break;
            }
            // Bubble: front to back.
            if (!window.IsClosed && cx.PropagateEvent)
                for (int index = matching.Count - 1; index >= 0; index--)
                {
                    matching[index].Invoke(e, DispatchPhase.Bubble, window, cx);
                    if (window.IsClosed || !cx.PropagateEvent) break;
                }
        }
        finally
        {
            if (--listeners.Dispatches == 0 && listeners.Detached)
            {
                listeners.Clear();
                listeners.Detached = false;
                _recycledMouseListeners.Push(listeners);
            }
        }
        if (window.IsClosed) return;
        if (window.ActiveDrag is not null)
        {
            if (e is MouseMoveEvent) window.Refresh(); // preview follows the mouse
            else if (e is MouseUpEvent) window.EndActiveDrag();
        }
        if (e is MouseUpEvent && Captured is not null)
        {
            Captured = null;
            UpdateHoverWatches(window, frame);
        }
        ResetCursorStyle(window, frame, cx);
    }

    void UpdateHoverWatches(Window window, InputFrame frame)
    {
        var watches = frame.HoverWatches;
        bool repaint = false, layout = false;
        var hitTest = _mouseHitTest;
        _nextActiveHoverWatches.Clear();
        foreach (var id in _activeHoverWatches) Update(id);
        for (int index = 0; index < hitTest.HoverCount; index++)
        {
            var id = hitTest.Ids[index];
            if (!_activeHoverWatches.Contains(id)) Update(id);
        }
        if (Captured is { } captured && !_activeHoverWatches.Contains(captured) && !hitTest.Hovers(captured))
            Update(captured);
        (_activeHoverWatches, _nextActiveHoverWatches) = (_nextActiveHoverWatches, _activeHoverWatches);
        if (layout || repaint && window.InspectorActive) window.RefreshInteractionLayout();
        else if (repaint) window.RefreshTrackedPaint();

        void Update(HitboxId id)
        {
            if (!_hoverWatchHeads.TryGetValue(id, out int index)) return;
            bool hit = hitTest.Hovers(id), captured = Captured == id;
            for (; index >= 0; index = _hoverWatchLinks[index])
            {
                var watch = watches[index];
                bool hovered = captured || hit && (watch.IgnoreKeyboard || !window.LastInputWasKeyboard);
                if (hovered) _nextActiveHoverWatches.Add(id);
                bool changed = watch.Hovered != hovered;
                if (watch.State is { } state)
                {
                    ref bool previous = ref (watch.Group ? ref state.GroupHovered : ref state.Hovered);
                    changed |= previous != hovered;
                    previous = hovered;
                }
                if (!changed) continue;
                watches[index] = watch with { Hovered = hovered };
                watch.Input?.Invalidate();
                repaint = true;
                layout |= watch.AffectsLayout;
            }
        }
    }
}
