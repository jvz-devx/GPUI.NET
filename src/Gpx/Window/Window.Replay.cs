namespace Gpx;

internal sealed class PrepaintBuffer(int start)
{
    public readonly int Start = start;
    public Hitbox[] Hitboxes = [];
    public GlobalElementId?[] Owners = [];
}

internal readonly record struct PrepaintMark(PrepaintRecord Record, PrepaintRecord? Parent, int Deferred);

internal sealed class PaintInput
{
    public ulong Version { get; private set; }
    public void Invalidate() => Version++;
}

internal sealed class PrepaintRecord(PrepaintBuffer buffer, int start)
{
    public PrepaintBuffer Buffer = buffer;
    public int Start = start, Count;
    public bool Replayable;
    public bool UsesGroupHover;
    List<PrepaintRecord>? _children;

    public void AddChild(PrepaintRecord child)
    {
        (_children ??= new()).Add(child);
        UsesGroupHover |= child.UsesGroupHover;
    }

    public void Rebase(PrepaintBuffer buffer, int offset)
    {
        Buffer = buffer;
        Start += offset;
        if (_children is { } children)
            foreach (var child in children) child.Rebase(buffer, offset);
    }
}

internal readonly record struct PaintPosition(SceneMark Scene, int MouseListeners, int Cursors, int HoverWatches, int DispatchNodes, int TabStops,
    int Surfaces, int A11yNodes, int A11yActiveDescendantFor)
{
    public PaintPosition Translate(PaintPosition from, PaintPosition to) => new(Scene.Translate(from.Scene, to.Scene),
        MouseListeners - from.MouseListeners + to.MouseListeners, Cursors - from.Cursors + to.Cursors, HoverWatches - from.HoverWatches + to.HoverWatches,
        DispatchNodes - from.DispatchNodes + to.DispatchNodes, TabStops - from.TabStops + to.TabStops,
        Surfaces - from.Surfaces + to.Surfaces, A11yNodes - from.A11yNodes + to.A11yNodes,
        A11yActiveDescendantFor - from.A11yActiveDescendantFor + to.A11yActiveDescendantFor);
}

internal readonly record struct PaintMark(PaintRecord Record, PaintRecord? Parent, PlatformInputHandler? InputHandler, int A11yFocus, int A11yActiveDescendant,
    bool Reused = false);

internal sealed class PaintRecord(PaintBuffer buffer, PaintPosition start, bool accessibility)
{
    public PaintBuffer Buffer = buffer;
    public PaintPosition Start = start, End;
    public IPlatformAtlas? Atlas;
    public bool OwnsBuffer;
    public ulong LastPaintedFrame;
    public PaintInput? HoverInput;
    public PlatformInputHandler? InputHandler;
    public int A11yFocus = -1, A11yActiveDescendant = -1;
    public bool Accessibility = accessibility;
    /// <summary>Painted while the inspector or input-node collection was on (CanReplayRecord refuses it).</summary>
    public bool Inspected;
    public List<PaintRecord>? Children;
    /// <summary>Group pushes up to this order happened outside the record (Window.PushGroupHitbox).</summary>
    public ulong GroupFloor;
    /// <summary>Lowest push order a group style or listener in the record resolved to; 0 when a group name was not found.</summary>
    public ulong GroupBinding = ulong.MaxValue;
    /// <summary>The record painted with a group hitbox from outside it, whose id changes when the outside paints again.</summary>
    public bool BindsOuterGroup => GroupBinding <= GroupFloor;
    public bool Replayable => Start.Surfaces == End.Surfaces && Buffer.Scene is not null;

    public void AddChild(PaintRecord child) => (Children ??= new()).Add(child);

    /// <summary>Starts the record over at start for a new capture into its buffer. Only for a record that owns its buffer
    /// and has no children, so no other record or buffer refers to either.</summary>
    public void Restart(PaintPosition start, bool accessibility, ulong groupFloor)
    {
        Buffer.Restart(start);
        Start = start;
        End = default;
        Atlas = null;
        OwnsBuffer = false;
        LastPaintedFrame = 0;
        HoverInput = null;
        InputHandler = null;
        A11yFocus = A11yActiveDescendant = -1;
        Accessibility = accessibility;
        Inspected = false;
        GroupFloor = groupFloor;
        GroupBinding = ulong.MaxValue;
    }

    public void MarkPainted(ulong frame)
    {
        LastPaintedFrame = frame;
        if (Children is { } children)
            foreach (var child in children) child.MarkPainted(frame);
    }

    public void Rebase(PaintBuffer buffer, PaintPosition from, PaintPosition to)
    {
        Buffer = buffer;
        OwnsBuffer = false;
        Start = Start.Translate(from, to);
        End = End.Translate(from, to);
        if (Children is { } children)
            foreach (var child in children) child.Rebase(buffer, from, to);
    }
}

internal sealed class PaintBuffer(PaintPosition start)
{
    public PaintPosition Start = start;
    public PaintPosition End;
    public SceneRange Scene = null!;
    public MouseListener[] MouseListeners = [];
    public (HitboxId? Hitbox, CursorStyle Style)[] Cursors = [];
    public HoverWatch[] HoverWatches = [];
    public DispatchNode[] DispatchNodes = [];
    public (int[] Path, FocusHandle Handle)[] TabStops = [];
    public Dictionary<FocusId, GlobalElementId>? FocusOwners;
    public HashSet<FocusId>? SecureFocus;
    public AccessibilityNode[] A11yNodes = [];
    public Dictionary<(string, AccessibilityAction), Action<Window, App>>? A11yActions;
    public (int Index, FocusHandle Owner)[] A11yActiveDescendantFor = [];

    /// <summary>Starts a new capture at start. The scene and dispatch arrays stay as storage for the snapshot.</summary>
    public void Restart(PaintPosition start)
    {
        Start = start;
        End = default;
        MouseListeners = [];
        Cursors = [];
        HoverWatches = [];
        TabStops = [];
        FocusOwners?.Clear();
        SecureFocus?.Clear();
        A11yNodes = [];
        A11yActions?.Clear();
        A11yActiveDescendantFor = [];
    }
}

public sealed partial class Window
{
    static readonly AccessibilityAction[] ReplayActions = Enum.GetValues<AccessibilityAction>();
    bool _paintRequested, _paintRefreshFrame;
    bool _scrollPaintRequested, _scrollPaint;
    int _surfacePaints;
    PrepaintRecord? _activePrepaintRecord;
    PaintRecord? _activePaintRecord;

    /// <summary>
    /// Cached-view replay (default on): on a cache hit, a cached view copies the scene primitives, hitboxes, mouse listeners,
    /// cursors, dispatch nodes and tab stops its subtree registered when it was last painted, without layout, prepaint or paint
    /// of the subtree (GPUI: reuse_prepaint/reuse_paint). Off: a cache hit still skips Render but lays out and paints the kept
    /// element tree. Replay is skipped automatically while an inspector or input-node collection is on, and for subtrees that
    /// defer draws or paint surfaces. In a frame after an explicit RefreshPaint, only views whose subtree holds nothing but divs,
    /// text and empty elements replay (outside a drag): other elements may paint state the window does not track. Changes made
    /// directly to a replayed view's kept element objects show once the view renders again (notify it). With accessibility on,
    /// the subtree's accessibility nodes, actions and focus are replayed too.
    /// </summary>
    public bool CachedViewReplay { get => _cachedViewReplay; set { _core.CheckThread("Window.CachedViewReplay"); _cachedViewReplay = value; } }
    bool _cachedViewReplay = true;
    /// <summary>Cache hits that were replayed (no layout, prepaint or paint of the subtree).</summary>
    public int CachedViewReplays { get; private set; }

    internal bool CanReplayCachedViews => CachedViewReplay && Inspector is null && !_collectInputNodes;
    /// <summary>This frame absorbed an explicit RefreshPaint: replay only views whose paint reads tracked state alone.</summary>
    internal bool IsPaintRefreshFrame => _paintRefreshFrame;
    internal bool IsScrollPaint => IsPaintOnlyViewFrame && _scrollPaint;
    internal bool HasPrepaintCapture => _activePrepaintRecord is not null;
    internal bool HasPaintCapture => _activePaintRecord is not null;

    void ReplayBeginFrame()
    {
        _paintRefreshFrame = _paintRequested;
        _scrollPaint = _scrollPaintRequested;
        _paintRequested = _scrollPaintRequested = false;
    }

    internal void RefreshTrackedPaint(bool scroll = false)
    {
        _core.CheckThread("Window.RefreshTrackedPaint");
        if (IsClosed) return;
        _scrollPaintRequested |= scroll;
        NoteInvalidation();
        if (_reasons is not null) Invalidated(InvalidationKind.RefreshPaint);
        if (_dirty || _paintDirty) return;
        _paintDirty = true;
        PlatformWindow.RequestFrame();
    }

    internal void TrackGroupHover()
    {
        if (_activePrepaintRecord is { } record) record.UsesGroupHover = true;
    }

    internal void TrackGroupBinding(ulong order)
    {
        if (_activePaintRecord is { } record && order < record.GroupBinding) record.GroupBinding = order;
    }

    internal bool CanReplayPrepaint(PrepaintRecord record, PaintRecord paint)
    {
        bool watchesHover = paint.Start.HoverWatches != paint.End.HoverWatches;
        if (watchesHover && paint.LastPaintedFrame != _viewFrame - 1) return false;
        if (paint.BindsOuterGroup) return false;
        if (!_scrollPaint) return true;
        if (record.UsesGroupHover) return false;
        if (!watchesHover) return true;
        var buffer = record.Buffer;
        int start = record.Start - buffer.Start, end = start + record.Count;
        for (int index = start; index < end; index++)
            if (buffer.Hitboxes[index].VisibleBounds.Contains(_mousePosition)) return false;
        return true;
    }
    void ClearReplayCaptures() { _activePrepaintRecord = null; _activePaintRecord = null; }

    internal PrepaintMark MarkPrepaint()
    {
        int start = _nextInput.Hitboxes.Count;
        var parent = _activePrepaintRecord;
        var record = new PrepaintRecord(parent?.Buffer ?? new(start), start);
        _activePrepaintRecord = record;
        return new(record, parent, _deferred.Count);
    }

    internal PrepaintRecord CapturePrepaint(PrepaintMark mark)
    {
        var record = mark.Record;
        record.Count = _nextInput.Hitboxes.Count - record.Start;
        record.Replayable = _deferred.Count == mark.Deferred;
        if (mark.Parent is { } parent) parent.AddChild(record);
        else SnapshotPrepaint(record.Buffer);
        return record;
    }

    void SnapshotPrepaint(PrepaintBuffer buffer)
    {
        buffer.Hitboxes = Slice(_nextInput.Hitboxes, buffer.Start);
        if (buffer.Hitboxes.Length == 0) return;
        buffer.Owners = new GlobalElementId?[buffer.Hitboxes.Length];
        for (int index = 0; index < buffer.Hitboxes.Length; index++)
            if (_nextInput.HitboxOwners.TryGetValue(buffer.Hitboxes[index].Id, out var owner)) buffer.Owners[index] = owner;
    }

    internal void EndPrepaintCapture(PrepaintMark mark) => _activePrepaintRecord = mark.Parent;

    internal void ReplayPrepaint(PrepaintRecord record)
    {
        var buffer = record.Buffer;
        int target = _nextInput.Hitboxes.Count, start = record.Start - buffer.Start;
        for (int index = start; index < start + record.Count; index++)
        {
            var hitbox = buffer.Hitboxes[index];
            _nextInput.Hitboxes.Add(hitbox);
            if (buffer.Owners[index] is { } owner) _nextInput.HitboxOwners[hitbox.Id] = owner;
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
        _hitTestStale = true;
        CachedViewReplays++;
    }

    PaintPosition PaintPositionNow() => new(_scene.Mark(), _nextInput.MouseListeners.Count, _nextInput.Cursors.Count, _nextInput.HoverWatches.Count,
        _nextInput.Dispatch.MarkRange(), _nextInput.TabStops.LogCount, _surfacePaints, _a11yNext.Count, _a11yActiveDescForNext.Count);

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
            record.Restart(start, _accessibilityActive, _groupOrder);
        }
        else record = new PaintRecord(parent?.Buffer ?? new(start), start, _accessibilityActive) { GroupFloor = _groupOrder };
        record.Inspected = CollectInputNodes;
        _activePaintRecord = record;
        return new(record, parent, _nextInput.InputHandler, _a11yFocusNext, _a11yActiveDescNext, reused);
    }

    internal PaintRecord CapturePaint(PaintMark mark, PaintRecord? previous)
    {
        var record = mark.Record;
        record.LastPaintedFrame = _viewFrame;
        var start = record.Start;
        var end = record.End = PaintPositionNow();
        record.Atlas = start.Scene.MonochromeSprites != end.Scene.MonochromeSprites ||
            start.Scene.PolychromeSprites != end.Scene.PolychromeSprites ? PlatformWindow.SpriteAtlas : null;
        if (!ReferenceEquals(mark.InputHandler, _nextInput.InputHandler)) record.InputHandler = _nextInput.InputHandler;
        if (_a11yFocusNext >= start.A11yNodes && _a11yFocusNext != mark.A11yFocus)
            record.A11yFocus = _a11yFocusNext - start.A11yNodes;
        if (_a11yActiveDescNext >= start.A11yNodes && _a11yActiveDescNext != mark.A11yActiveDescendant)
            record.A11yActiveDescendant = _a11yActiveDescNext - start.A11yNodes;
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
        buffer.Scene = _scene.Capture(start.Scene, storage?.Scene);
        buffer.MouseListeners = Slice(_nextInput.MouseListeners, start.MouseListeners);
        buffer.Cursors = Slice(_nextInput.Cursors, start.Cursors);
        buffer.HoverWatches = Slice(_nextInput.HoverWatches, start.HoverWatches);
        buffer.DispatchNodes = _nextInput.Dispatch.CaptureRange(start.DispatchNodes, storage?.DispatchNodes);
        buffer.TabStops = _nextInput.TabStops.CaptureLog(start.TabStops);
        foreach (var node in buffer.DispatchNodes)
        {
            if (node.Focus is not { } focus) continue;
            if (_nextInput.FocusOwners.TryGetValue(focus.Id, out var owner)) (buffer.FocusOwners ??= new())[focus.Id] = owner;
            if (_nextInput.SecureFocus.Contains(focus.Id)) (buffer.SecureFocus ??= new()).Add(focus.Id);
        }
        if (_accessibilityActive)
        {
            buffer.A11yNodes = Slice(_a11yNext, start.A11yNodes);
            buffer.A11yActiveDescendantFor = Slice(_a11yActiveDescForNext, start.A11yActiveDescendantFor);
            foreach (var node in buffer.A11yNodes)
                foreach (var action in ReplayActions)
                    if (_a11yActionsNext.TryGetValue((node.Id, action), out var handler)) (buffer.A11yActions ??= new())[(node.Id, action)] = handler;
        }
    }

    internal void EndPaintCapture(PaintMark mark) => _activePaintRecord = mark.Parent;

    static T[] Slice<T>(List<T> list, int from) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list)[from..].ToArray();

    void ReplayAccessibility(PaintRecord record)
    {
        var buffer = record.Buffer;
        int from = record.Start.A11yNodes, end = record.End.A11yNodes;
        if (!_accessibilityActive || from == end) return;
        int offset = _a11yNext.Count - from, attach = _a11yStack.Count > 0 ? _a11yStack[^1] : -1;
        for (int index = from; index < end; index++)
        {
            var node = buffer.A11yNodes[index - buffer.Start.A11yNodes];
            _a11yNext.Add(node with { Index = index + offset, Parent = node.Parent < from ? attach : node.Parent + offset });
            foreach (var action in ReplayActions)
                if (buffer.A11yActions?.TryGetValue((node.Id, action), out var handler) == true) _a11yActionsNext[(node.Id, action)] = handler;
        }
        if (record.A11yFocus >= 0) _a11yFocusNext = from + offset + record.A11yFocus;
        if (record.A11yActiveDescendant >= 0) _a11yActiveDescNext = from + offset + record.A11yActiveDescendant;
        for (int index = record.Start.A11yActiveDescendantFor; index < record.End.A11yActiveDescendantFor; index++)
        {
            var entry = buffer.A11yActiveDescendantFor[index - buffer.Start.A11yActiveDescendantFor];
            if (entry.Index >= from) _a11yActiveDescForNext.Add((entry.Index + offset, entry.Owner));
        }
    }

    internal void ReplayPaint(PaintRecord record)
    {
        if (record.Start.HoverWatches != record.End.HoverWatches) record.MarkPainted(_viewFrame);
        var buffer = record.Buffer;
        var start = record.Start;
        var end = record.End;
        var parent = _activePaintRecord;
        bool detach = parent is null && (start != buffer.Start || end != buffer.End);
        var target = parent is not null || detach ? PaintPositionNow() : default;
        _scene.Replay(buffer.Scene, buffer.Start.Scene, start.Scene, end.Scene);
        for (int index = start.MouseListeners; index < end.MouseListeners; index++)
            _nextInput.MouseListeners.Add(buffer.MouseListeners[index - buffer.Start.MouseListeners]);
        for (int index = start.Cursors; index < end.Cursors; index++)
            _nextInput.Cursors.Add(buffer.Cursors[index - buffer.Start.Cursors]);
        for (int index = start.HoverWatches; index < end.HoverWatches; index++)
            _nextInput.HoverWatches.Add(buffer.HoverWatches[index - buffer.Start.HoverWatches]);
        ReplayDispatch(record);
        for (int index = start.TabStops; index < end.TabStops; index++)
        {
            var (path, handle) = buffer.TabStops[index - buffer.Start.TabStops];
            _nextInput.TabStops.InsertPath(path, handle);
        }
        if (record.InputHandler is { } handler) _nextInput.InputHandler = handler;
        ReplayAccessibility(record);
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
        var dispatch = _nextInput.Dispatch;
        var buffer = record.Buffer;
        int start = record.Start.DispatchNodes - buffer.Start.DispatchNodes;
        int end = record.End.DispatchNodes - buffer.Start.DispatchNodes;
        int attach = dispatch.ActiveId, offset = dispatch.Count - start;
        for (int index = start; index < end; index++)
        {
            var source = buffer.DispatchNodes[index];
            dispatch.PushActive(source.Parent < start ? attach : source.Parent + offset);
            dispatch.PushNode();
            var node = dispatch.Active;
            node.Context = source.Context;
            node.ElementId = source.ElementId;
            node.KeyListeners = source.KeyListeners;
            node.ActionListeners = source.ActionListeners;
            node.ModifiersListeners = source.ModifiersListeners;
            if (source.Focus is { } focus)
            {
                dispatch.SetFocus(focus);
                if (buffer.FocusOwners?.TryGetValue(focus.Id, out var owner) == true) _nextInput.FocusOwners[focus.Id] = owner;
                if (buffer.SecureFocus?.Contains(focus.Id) == true) _nextInput.SecureFocus.Add(focus.Id);
            }
            dispatch.PopNode();
            dispatch.PopActive();
        }
    }

    internal bool CanReplayRecord(PaintRecord record) => record.Replayable && record.Accessibility == _accessibilityActive && !record.Inspected &&
        (record.Atlas is null || ReferenceEquals(record.Atlas, PlatformWindow.SpriteAtlas));
}
