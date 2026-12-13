namespace Gpx;

/// <summary>Records nested view output and replays it into this frame's scene, input and accessibility trees.</summary>
internal sealed class WindowViewReplay(Window window)
{
    InputFrame Input => window.ReplayInput;

    bool _paintRequested, _paintRefreshFrame;
    bool _scrollPaintRequested, _scrollPaint;
    int _surfacePaints;
    PrepaintRecord? _activePrepaintRecord;
    PaintRecord? _activePaintRecord;
    internal bool Enabled { get; private set; } = true;
    internal void SetEnabled(bool enabled) => Enabled = enabled;
    /// <summary>Cache hits that were replayed (no layout, prepaint or paint of the subtree).</summary>
    internal int CachedViewReplays { get; private set; }
    internal int SceneReplays { get; private set; }

    internal bool CanReplayCachedViews => Enabled && !window.CollectInputNodes;
    /// <summary>This frame absorbed an explicit RefreshPaint: replay only views whose paint reads tracked state alone.</summary>
    internal bool IsPaintRefreshFrame => _paintRefreshFrame;
    internal bool IsScrollPaint => window.ViewCache.IsPaintOnlyViewFrame && _scrollPaint;
    internal bool HasPrepaintCapture => _activePrepaintRecord is not null;
    internal bool HasPaintCapture => _activePaintRecord is not null;

    internal void ResetAnimationPatchCounters(int cachedReplays)
    {
        SceneReplays = 0;
        CachedViewReplays += cachedReplays;
    }

    internal void BeginFrame()
    {
        SceneReplays = 0;
        _paintRefreshFrame = _paintRequested;
        _scrollPaint = _scrollPaintRequested;
        _paintRequested = _scrollPaintRequested = false;
    }

    internal void RequestPaint() => _paintRequested = true;
    internal void RequestScroll() => _scrollPaintRequested = true;
    internal void SurfacePainted() => _surfacePaints++;

    internal PaintInput? TrackHover()
    {
        if (_activePaintRecord is not { } record) return null;
        var input = record.HoverInput ??= new PaintInput();
        WindowViewCache.TrackPaintInput(input);
        return input;
    }

    internal void TrackGroupHover()
    {
        if (_activePrepaintRecord is { } record) record.UsesGroupHover = true;
    }

    internal void TrackGroupBinding(ulong order)
    {
        if (_activePaintRecord is { } record && order < record.GroupBinding) record.GroupBinding = order;
    }

    internal bool CanReplay(PrepaintRecord prepaint, PaintRecord paint) =>
        CanReplayPrepaint(prepaint, paint) && CanReplayRecord(paint);

    bool CanReplayPrepaint(PrepaintRecord record, PaintRecord paint)
    {
        bool watchesHover = paint.Start.HoverWatches != paint.End.HoverWatches;
        if (watchesHover && paint.LastPaintedFrame != window.ViewCache.ViewFrame - 1) return false;
        if (paint.BindsOuterGroup) return false;
        if (!_scrollPaint) return true;
        if (record.UsesGroupHover) return false;
        if (!watchesHover) return true;
        var buffer = record.Buffer;
        int start = record.Start - buffer.Start, end = start + record.Count;
        for (int index = start; index < end; index++)
            if (buffer.Hitboxes[index].VisibleBounds.Contains(window.MousePosition)) return false;
        return true;
    }

    internal void EndFrame() { _activePrepaintRecord = null; _activePaintRecord = null; }

    internal PrepaintMark MarkPrepaint()
    {
        int start = Input.Hitboxes.Count;
        var parent = _activePrepaintRecord;
        var record = new PrepaintRecord(parent?.Buffer ?? new(start), start);
        _activePrepaintRecord = record;
        return new(record, parent, window.DeferredDrawCount);
    }

    internal PrepaintRecord CapturePrepaint(PrepaintMark mark)
    {
        var record = mark.Record;
        record.Count = Input.Hitboxes.Count - record.Start;
        record.Replayable = window.DeferredDrawCount == mark.Deferred;
        if (mark.Parent is { } parent) parent.AddChild(record);
        else SnapshotPrepaint(record.Buffer);
        return record;
    }

    void SnapshotPrepaint(PrepaintBuffer buffer)
    {
        buffer.Hitboxes = Slice(Input.Hitboxes, buffer.Start);
        if (buffer.Hitboxes.Length == 0) return;
        buffer.Owners = new GlobalElementId?[buffer.Hitboxes.Length];
        for (int index = 0; index < buffer.Hitboxes.Length; index++)
            if (Input.HitboxOwners.TryGetValue(buffer.Hitboxes[index].Id, out var owner)) buffer.Owners[index] = owner;
    }

    internal void EndPrepaintCapture(PrepaintMark mark) => _activePrepaintRecord = mark.Parent;

    internal void ReplayPrepaint(PrepaintRecord record)
    {
        var buffer = record.Buffer;
        int target = Input.Hitboxes.Count, start = record.Start - buffer.Start;
        for (int index = start; index < start + record.Count; index++)
        {
            var hitbox = buffer.Hitboxes[index];
            Input.Hitboxes.Add(hitbox);
            if (buffer.Owners[index] is { } owner) Input.HitboxOwners[hitbox.Id] = owner;
        }
        if (_activePrepaintRecord is { } parent)
        {
            record.Rebase(parent.Buffer, target - record.Start);
            parent.AddChild(record);
        }
        else if (start != 0 || record.Count != buffer.Hitboxes.Length)
        {
            var detached = new PrepaintBuffer(target);
            SnapshotPrepaint(detached);
            record.Rebase(detached, target - record.Start);
        }
        window.InvalidateHitTest();
        CachedViewReplays++;
    }

    PaintPosition PaintPositionNow() => new(window.Scene.Mark(), Input.MouseListeners.Count, Input.Cursors.Count, Input.HoverWatches.Count,
        Input.Dispatch.MarkRange(), Input.TabStops.LogCount, _surfacePaints, window.Accessibility.NodeCount, window.Accessibility.OwnerCount);

    /// <summary>Starts recording what is painted next. At the top level, previous is reused when it owns its buffer and has
    /// no children: the record and buffer are refilled and the snapshot reuses the buffer's storage.</summary>
    internal PaintMark MarkPaint(PaintRecord? previous = null)
    {
        var start = PaintPositionNow();
        var parent = _activePaintRecord;
        PaintRecord record;
        bool reused = parent is null && previous is { OwnsBuffer: true, Children: null };
        if (reused)
        {
            record = previous!;
            record.Restart(start, window.AccessibilityActive, window.GroupOrder);
        }
        else record = new PaintRecord(parent?.Buffer ?? new(start), start, window.AccessibilityActive) { GroupFloor = window.GroupOrder };
        record.Inspected = window.CollectInputNodes;
        _activePaintRecord = record;
        return new(record, parent, Input.InputHandler, window.Accessibility.FocusIndex, window.Accessibility.ActiveDescendantIndex, reused);
    }

    internal PaintRecord CapturePaint(PaintMark mark, PaintRecord? previous)
    {
        var record = mark.Record;
        record.LastPaintedFrame = window.ViewCache.ViewFrame;
        var start = record.Start;
        var end = record.End = PaintPositionNow();
        record.Atlas = start.Scene.MonochromeSprites != end.Scene.MonochromeSprites ||
            start.Scene.PolychromeSprites != end.Scene.PolychromeSprites ? window.PlatformWindow.SpriteAtlas : null;
        if (!ReferenceEquals(mark.InputHandler, Input.InputHandler)) record.InputHandler = Input.InputHandler;
        window.Accessibility.CaptureFocus(mark);
        if (mark.Parent is { } parent)
        {
            parent.AddChild(record);
            // A replayed child keeps its old binding, which was inside it, so only bindings painted this frame carry upward.
            if (record.GroupBinding < parent.GroupBinding) parent.GroupBinding = record.GroupBinding;
        }
        else
        {
            PaintBuffer? storage = null;
            if (mark.Reused) storage = record.Buffer;
            else if (previous is { OwnsBuffer: true, Children: null })
            {
                storage = previous.Buffer;
                previous.OwnsBuffer = false;
                previous.Buffer = new PaintBuffer(previous.Start);
            }
            SnapshotPaint(record.Buffer, end, storage);
            record.OwnsBuffer = record.Children is null;
        }
        return record;
    }

    void SnapshotPaint(PaintBuffer buffer, PaintPosition end, PaintBuffer? storage = null)
    {
        var start = buffer.Start;
        buffer.End = end;
        buffer.Scene = window.Scene.Capture(start.Scene, storage?.Scene);
        buffer.MouseListeners = Slice(Input.MouseListeners, start.MouseListeners);
        buffer.Cursors = Slice(Input.Cursors, start.Cursors);
        buffer.HoverWatches = Slice(Input.HoverWatches, start.HoverWatches);
        buffer.DispatchNodes = Input.Dispatch.CaptureRange(start.DispatchNodes, storage?.DispatchNodes);
        buffer.TabStops = Input.TabStops.CaptureLog(start.TabStops);
        foreach (var node in buffer.DispatchNodes)
        {
            if (node.Focus is not { } focus) continue;
            if (Input.FocusOwners.TryGetValue(focus.Id, out var owner)) (buffer.FocusOwners ??= new())[focus.Id] = owner;
            if (Input.SecureFocus.Contains(focus.Id)) (buffer.SecureFocus ??= new()).Add(focus.Id);
        }
        window.Accessibility.Capture(buffer);
    }

    internal void EndPaintCapture(PaintMark mark) => _activePaintRecord = mark.Parent;

    internal static T[] Slice<T>(List<T> list, int from) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list)[from..].ToArray();

    internal void ReplayPaint(PaintRecord record)
    {
        if (record.Start.HoverWatches != record.End.HoverWatches) record.MarkPainted(window.ViewCache.ViewFrame);
        var buffer = record.Buffer;
        var start = record.Start;
        var end = record.End;
        var parent = _activePaintRecord;
        bool detach = parent is null && (start != buffer.Start || end != buffer.End);
        var target = parent is not null || detach ? PaintPositionNow() : default;
        var scene = window.Scene;
        var position = scene.Mark();
        if (record.SceneFrame + 1 != window.ViewCache.ViewFrame || !scene.Keep(record.SceneStart, start.Scene, end.Scene))
        {
            SceneReplays++;
            scene.Replay(buffer.Scene, buffer.Start.Scene, start.Scene, end.Scene);
        }
        record.SceneStart = position;
        record.SceneFrame = scene.Animation ? window.ViewCache.ViewFrame : 0;
        for (int index = start.MouseListeners; index < end.MouseListeners; index++)
            Input.MouseListeners.Add(buffer.MouseListeners[index - buffer.Start.MouseListeners]);
        for (int index = start.Cursors; index < end.Cursors; index++)
            Input.Cursors.Add(buffer.Cursors[index - buffer.Start.Cursors]);
        for (int index = start.HoverWatches; index < end.HoverWatches; index++)
            Input.HoverWatches.Add(buffer.HoverWatches[index - buffer.Start.HoverWatches]);
        ReplayDispatch(record);
        for (int index = start.TabStops; index < end.TabStops; index++)
        {
            var (path, handle) = buffer.TabStops[index - buffer.Start.TabStops];
            Input.TabStops.InsertPath(path, handle);
        }
        if (record.InputHandler is { } handler) Input.InputHandler = handler;
        window.Accessibility.Replay(record);
        if (parent is not null)
        {
            record.Rebase(parent.Buffer, start, target);
            parent.AddChild(record);
        }
        else if (detach)
        {
            var detached = new PaintBuffer(target);
            SnapshotPaint(detached, PaintPositionNow());
            record.Rebase(detached, start, target);
        }
    }

    void ReplayDispatch(PaintRecord record)
    {
        var dispatch = Input.Dispatch;
        var buffer = record.Buffer;
        int start = record.Start.DispatchNodes - buffer.Start.DispatchNodes;
        int end = record.End.DispatchNodes - buffer.Start.DispatchNodes;
        int attach = dispatch.ActiveId, offset = dispatch.Count - start;
        for (int index = start; index < end; index++)
        {
            var source = buffer.DispatchNodes[index];
            dispatch.AppendCaptured(source, source.Parent < start ? attach : source.Parent + offset);
            if (source.Focus is { } focus)
            {
                if (buffer.FocusOwners?.TryGetValue(focus.Id, out var owner) == true) Input.FocusOwners[focus.Id] = owner;
                if (buffer.SecureFocus?.Contains(focus.Id) == true) Input.SecureFocus.Add(focus.Id);
            }
        }
    }

    bool CanReplayRecord(PaintRecord record) => record.Replayable && record.Accessibility == window.AccessibilityActive && !record.Inspected &&
        (record.Atlas is null || ReferenceEquals(record.Atlas, window.PlatformWindow.SpriteAtlas));

    // ---------------- moved replay: a cached view a scroll moved by whole device pixels (CachedViewElement.CanMove) ----------------

    /// <summary>Cache hits replayed moved by a scroll (counted in <see cref="CachedViewReplays"/> too).</summary>
    internal int CachedViewTranslations { get; private set; }

    /// <summary>
    /// Whether what a paint record holds can be replayed moved (CachedViewElement.CanMove checks the geometry): quads only, no mouse
    /// listeners (they may keep the bounds they were painted at), no key, action or focus registrations, tab stops, accessibility
    /// nodes, input handler or nested records.
    /// </summary>
    internal static bool IsMovableRecord(PaintRecord paint)
    {
        if (paint.Children is not null || paint.InputHandler is not null) return false;
        var start = paint.Start;
        var end = paint.End;
        if (start.MouseListeners != end.MouseListeners || start.TabStops != end.TabStops || start.A11yNodes != end.A11yNodes ||
            start.A11yActiveDescendantFor != end.A11yActiveDescendantFor) return false;
        SceneMark from = start.Scene, to = end.Scene;
        if (from.Shadows != to.Shadows || from.InsetShadows != to.InsetShadows || from.Underlines != to.Underlines || from.Paths != to.Paths ||
            from.MonochromeSprites != to.MonochromeSprites || from.PolychromeSprites != to.PolychromeSprites || from.Surfaces != to.Surfaces)
            return false;
        var buffer = paint.Buffer;
        for (int index = start.DispatchNodes; index < end.DispatchNodes; index++)
        {
            var node = buffer.DispatchNodes[index - buffer.Start.DispatchNodes];
            if (node.Focus is not null || node.KeyListeners is { Count: > 0 } || node.ActionListeners is { Count: > 0 } ||
                node.ModifiersListeners is { Count: > 0 }) return false;
        }
        return true;
    }

    /// <summary>Whether a movable record (IsMovableRecord) can be replayed moved by delta (logical px) inside mask, the cached view's
    /// content mask, in this frame: at the top level, outside a drag, and, when the record watches hover, with the mouse over none of
    /// the moved hitboxes (CanReplayPrepaint checked the old ones).</summary>
    internal bool CanReplayMoved(PrepaintRecord prepaint, PaintRecord paint, Point delta, Bounds mask)
    {
        if (_activePrepaintRecord is not null || window.HasActiveDrag) return false;
        if (paint.Start.HoverWatches == paint.End.HoverWatches) return true;
        var hitboxes = prepaint.Buffer;
        int first = prepaint.Start - hitboxes.Start;
        for (int index = first; index < first + prepaint.Count; index++)
        {
            var hitbox = hitboxes.Hitboxes[index];
            if (hitbox.Bounds.Offset(delta).Intersect(MoveMask(hitbox.ContentMask, mask, delta)).Contains(window.MousePosition)) return false;
        }
        return true;
    }

    /// <summary>ReplayPrepaint with every hitbox moved by delta; the record keeps the moved hitboxes, so later frames replay or move
    /// them from the new position.</summary>
    internal void ReplayPrepaint(PrepaintRecord record, Point delta, Bounds mask)
    {
        int target = Input.Hitboxes.Count;
        ReplayPrepaint(record);
        bool nested = _activePrepaintRecord is not null;
        var buffer = record.Buffer;
        int first = record.Start - buffer.Start;
        for (int index = 0; index < record.Count; index++)
        {
            var hitbox = Input.Hitboxes[target + index];
            var moved = hitbox with { Bounds = hitbox.Bounds.Offset(delta), ContentMask = MoveMask(hitbox.ContentMask, mask, delta) };
            Input.Hitboxes[target + index] = moved;
            // A record rebased into a parent capture lives in the parent's buffer, which snapshots the moved hitboxes itself.
            if (!nested) buffer.Hitboxes[first + index] = moved;
        }
        CachedViewTranslations++;
    }

    /// <summary>ReplayPaint with every quad moved by delta (logical px, a whole number of device pixels); the record keeps the moved
    /// quads. Only quads: IsMovableRecord refuses records with other primitives.</summary>
    internal void ReplayPaint(PaintRecord record, Point delta, Bounds mask)
    {
        int target = window.Scene.Quads.Count, count = record.End.Scene.Quads - record.Start.Scene.Quads;
        bool nested = _activePaintRecord is not null;
        ReplayPaint(record);
        var device = new Point(delta.X * window.ScaleFactor, delta.Y * window.ScaleFactor);
        var outer = mask.Scale(window.ScaleFactor);
        for (int index = 0; index < count; index++)
        {
            ref var quad = ref window.Scene.Quads.ItemRef(target + index);
            quad.Bounds = quad.Bounds.Offset(device);
            quad.ContentMask = MoveMask(quad.ContentMask, outer, device);
        }
        if (nested) return;
        var range = record.Buffer.Scene;
        int first = record.Start.Scene.Quads - record.Buffer.Start.Scene.Quads;
        for (int index = 0; index < count; index++)
        {
            ref var kept = ref range.Quads[first + index];
            var moved = window.Scene.Quads[target + index];
            kept.Bounds = moved.Bounds;
            kept.ContentMask = moved.ContentMask;
        }
    }

    /// <summary>
    /// A content mask painted inside outer (the cached view's mask, which a scroll does not move), as painting it again after the
    /// view moved by delta gives: each edge the view's own clipping set moves along (clamped to outer), an edge that was outer's
    /// stays, and an empty mask stays empty. Exact only for the geometry CachedViewElement.CanMove admits: every clip edge strictly
    /// inside outer before and after the move, or the whole view on one side of outer both times.
    /// </summary>
    internal static Bounds MoveMask(Bounds mask, Bounds outer, Point delta)
    {
        var (x, width) = MoveEdges(mask.Left, mask.Size.Width, outer.Left, outer.Right, delta.X);
        var (y, height) = MoveEdges(mask.Top, mask.Size.Height, outer.Top, outer.Bottom, delta.Y);
        return new Bounds(x, y, width, height);
    }

    static (float Start, float Size) MoveEdges(float start, float size, float outerStart, float outerEnd, float delta)
    {
        if (delta == 0) return (start, size);
        float from = start == outerStart ? outerStart : MathF.Max(outerStart, start + delta);
        if (size <= 0) return (from, size);
        float end = start + size;
        float to = end == outerEnd ? outerEnd : MathF.Min(outerEnd, end + delta);
        return (from, MathF.Max(0, to - from));
    }
}
