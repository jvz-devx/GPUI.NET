namespace Gpx;

internal sealed class PrepaintBuffer(int start)
{
    public readonly int Start = start;
    public Hitbox[] Hitboxes = [];
    public GlobalElementId?[] Owners = [];
}

internal readonly record struct PrepaintMark(PrepaintBuffer Buffer, int Hitboxes, int Deferred, bool Outermost);
internal readonly record struct PrepaintRecord(PrepaintBuffer Buffer, int Start, int Count, bool Replayable);

internal readonly record struct PaintPosition(SceneMark Scene, int MouseListeners, int Cursors, int DispatchNodes, int TabStops,
    int Surfaces, int A11yNodes, int A11yActiveDescendantFor)
{
    public PaintPosition Translate(PaintPosition from, PaintPosition to) => new(Scene.Translate(from.Scene, to.Scene),
        MouseListeners - from.MouseListeners + to.MouseListeners, Cursors - from.Cursors + to.Cursors,
        DispatchNodes - from.DispatchNodes + to.DispatchNodes, TabStops - from.TabStops + to.TabStops,
        Surfaces - from.Surfaces + to.Surfaces, A11yNodes - from.A11yNodes + to.A11yNodes,
        A11yActiveDescendantFor - from.A11yActiveDescendantFor + to.A11yActiveDescendantFor);
}

internal readonly record struct PaintMark(PaintRecord Record, PaintRecord? Parent, PlatformInputHandler? InputHandler, int A11yFocus, int A11yActiveDescendant);

internal sealed class PaintRecord(PaintBuffer buffer, PaintPosition start, bool accessibility)
{
    public PaintBuffer Buffer = buffer;
    public PaintPosition Start = start, End;
    public IPlatformAtlas? Atlas;
    public PlatformInputHandler? InputHandler;
    public int A11yFocus = -1, A11yActiveDescendant = -1;
    public readonly bool Accessibility = accessibility;
    public List<PaintRecord>? Children;
    public bool Replayable => Start.Surfaces == End.Surfaces && Buffer.Scene is not null;

    public void AddChild(PaintRecord child) => (Children ??= new()).Add(child);

    public void Rebase(PaintBuffer buffer, PaintPosition from, PaintPosition to)
    {
        Buffer = buffer;
        Start = Start.Translate(from, to);
        End = End.Translate(from, to);
        if (Children is { } children)
            foreach (var child in children) child.Rebase(buffer, from, to);
    }
}

internal sealed class PaintBuffer(PaintPosition start)
{
    public readonly PaintPosition Start = start;
    public SceneRange Scene = null!;
    public Action<PlatformInput, DispatchPhase, Window, App>[] MouseListeners = [];
    public (HitboxId? Hitbox, CursorStyle Style)[] Cursors = [];
    public DispatchNode[] DispatchNodes = [];
    public (int[] Path, FocusHandle Handle)[] TabStops = [];
    public Dictionary<FocusId, GlobalElementId> FocusOwners = new();
    public HashSet<FocusId> SecureFocus = new();
    public AccessibilityNode[] A11yNodes = [];
    public Dictionary<(string, AccessibilityAction), Action<Window, App>> A11yActions = new();
    public (int Index, FocusHandle Owner)[] A11yActiveDescendantFor = [];
}

public sealed partial class Window
{
    static readonly AccessibilityAction[] ReplayActions = Enum.GetValues<AccessibilityAction>();
    bool _paintRequested, _replayAllowed;
    int _surfacePaints;
    PrepaintBuffer? _prepaintBuffer;
    PaintRecord? _activePaintRecord;

    /// <summary>
    /// Cached-view replay (default on): on a cache hit, a cached view copies the scene primitives, hitboxes, mouse listeners,
    /// cursors, dispatch nodes and tab stops its subtree registered when it was last painted, without layout, prepaint or paint
    /// of the subtree (GPUI: reuse_prepaint/reuse_paint). Off: a cache hit still skips Render but lays out and paints the kept
    /// element tree. Replay is skipped automatically in paint-only frames, after RefreshPaint, while an inspector or input-node
    /// collection is on, and for subtrees that defer draws or paint surfaces. With accessibility on, the subtree's accessibility
    /// nodes, actions and focus are replayed too.
    /// </summary>
    public bool CachedViewReplay { get; set; } = true;
    /// <summary>Cache hits that were replayed (no layout, prepaint or paint of the subtree).</summary>
    public int CachedViewReplays { get; private set; }

    internal bool CanReplayCachedViews => CachedViewReplay && _replayAllowed && Inspector is null && !_collectInputNodes;

    void ReplayBeginFullFrame() { _replayAllowed = !_paintRequested; _paintRequested = false; }
    void ReplayBeginPaintOnlyFrame() { _replayAllowed = false; _paintRequested = false; }
    void ClearReplayCaptures() { _prepaintBuffer = null; _activePaintRecord = null; }

    internal PrepaintMark MarkPrepaint()
    {
        int start = _nextInput.Hitboxes.Count;
        bool outermost = _prepaintBuffer is null;
        return new(_prepaintBuffer ??= new(start), start, _deferred.Count, outermost);
    }

    internal PrepaintRecord CapturePrepaint(PrepaintMark mark)
    {
        var buffer = mark.Buffer;
        int count = _nextInput.Hitboxes.Count - mark.Hitboxes;
        if (mark.Outermost)
        {
            _prepaintBuffer = null;
            buffer.Hitboxes = Slice(_nextInput.Hitboxes, mark.Hitboxes);
            buffer.Owners = new GlobalElementId?[count];
            for (int index = 0; index < count; index++)
                if (_nextInput.HitboxOwners.TryGetValue(buffer.Hitboxes[index].Id, out var owner)) buffer.Owners[index] = owner;
        }
        return new(buffer, mark.Hitboxes - buffer.Start, count, _deferred.Count == mark.Deferred);
    }

    internal void EndPrepaintCapture(PrepaintMark mark)
    {
        if (mark.Outermost) _prepaintBuffer = null;
    }

    internal void ReplayPrepaint(PrepaintRecord record)
    {
        for (int index = record.Start; index < record.Start + record.Count; index++)
        {
            var hitbox = record.Buffer.Hitboxes[index];
            _nextInput.Hitboxes.Add(hitbox);
            if (record.Buffer.Owners[index] is { } owner) _nextInput.HitboxOwners[hitbox.Id] = owner;
        }
        _hitTestStale = true;
        CachedViewReplays++;
    }

    PaintPosition PaintPositionNow() => new(_scene.Mark(), _nextInput.MouseListeners.Count, _nextInput.Cursors.Count,
        _nextInput.Dispatch.MarkRange(), _nextInput.TabStops.LogCount, _surfacePaints, _a11yNext.Count, _a11yActiveDescForNext.Count);

    internal PaintMark MarkPaint()
    {
        var start = PaintPositionNow();
        var parent = _activePaintRecord;
        var record = new PaintRecord(parent?.Buffer ?? new(start), start, _accessibilityActive);
        _activePaintRecord = record;
        return new(record, parent, _nextInput.InputHandler, _a11yFocusNext, _a11yActiveDescNext);
    }

    internal PaintRecord CapturePaint(PaintMark mark)
    {
        var record = mark.Record;
        var start = record.Start;
        var end = record.End = PaintPositionNow();
        record.Atlas = start.Scene.MonochromeSprites != end.Scene.MonochromeSprites ||
            start.Scene.PolychromeSprites != end.Scene.PolychromeSprites ? PlatformWindow.SpriteAtlas : null;
        if (!ReferenceEquals(mark.InputHandler, _nextInput.InputHandler)) record.InputHandler = _nextInput.InputHandler;
        if (_a11yFocusNext >= start.A11yNodes && _a11yFocusNext != mark.A11yFocus)
            record.A11yFocus = _a11yFocusNext - start.A11yNodes;
        if (_a11yActiveDescNext >= start.A11yNodes && _a11yActiveDescNext != mark.A11yActiveDescendant)
            record.A11yActiveDescendant = _a11yActiveDescNext - start.A11yNodes;
        var buffer = record.Buffer;
        if (mark.Parent is { } parent) parent.AddChild(record);
        else
        {
            buffer.Scene = _scene.Capture(start.Scene);
            buffer.MouseListeners = Slice(_nextInput.MouseListeners, start.MouseListeners);
            buffer.Cursors = Slice(_nextInput.Cursors, start.Cursors);
            buffer.DispatchNodes = _nextInput.Dispatch.CaptureRange(start.DispatchNodes);
            buffer.TabStops = _nextInput.TabStops.CaptureLog(start.TabStops);
            foreach (var node in buffer.DispatchNodes)
            {
                if (node.Focus is not { } focus) continue;
                if (_nextInput.FocusOwners.TryGetValue(focus.Id, out var owner)) buffer.FocusOwners[focus.Id] = owner;
                if (_nextInput.SecureFocus.Contains(focus.Id)) buffer.SecureFocus.Add(focus.Id);
            }
            if (_accessibilityActive)
            {
                buffer.A11yNodes = Slice(_a11yNext, start.A11yNodes);
                buffer.A11yActiveDescendantFor = Slice(_a11yActiveDescForNext, start.A11yActiveDescendantFor);
                foreach (var node in buffer.A11yNodes)
                    foreach (var action in ReplayActions)
                        if (_a11yActionsNext.TryGetValue((node.Id, action), out var handler)) buffer.A11yActions[(node.Id, action)] = handler;
            }
        }
        return record;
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
                if (buffer.A11yActions.TryGetValue((node.Id, action), out var handler)) _a11yActionsNext[(node.Id, action)] = handler;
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
        var buffer = record.Buffer;
        var start = record.Start;
        var end = record.End;
        var target = _activePaintRecord is null ? default : PaintPositionNow();
        _scene.Replay(buffer.Scene, buffer.Start.Scene, start.Scene, end.Scene);
        for (int index = start.MouseListeners; index < end.MouseListeners; index++)
            _nextInput.MouseListeners.Add(buffer.MouseListeners[index - buffer.Start.MouseListeners]);
        for (int index = start.Cursors; index < end.Cursors; index++)
            _nextInput.Cursors.Add(buffer.Cursors[index - buffer.Start.Cursors]);
        ReplayDispatch(record);
        for (int index = start.TabStops; index < end.TabStops; index++)
        {
            var (path, handle) = buffer.TabStops[index - buffer.Start.TabStops];
            _nextInput.TabStops.InsertPath(path, handle);
        }
        if (record.InputHandler is { } handler) _nextInput.InputHandler = handler;
        ReplayAccessibility(record);
        if (_activePaintRecord is { } parent)
        {
            record.Rebase(parent.Buffer, start, target);
            parent.AddChild(record);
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
                if (buffer.FocusOwners.TryGetValue(focus.Id, out var owner)) _nextInput.FocusOwners[focus.Id] = owner;
                if (buffer.SecureFocus.Contains(focus.Id)) _nextInput.SecureFocus.Add(focus.Id);
            }
            dispatch.PopNode();
            dispatch.PopActive();
        }
    }

    internal bool CanReplayRecord(PaintRecord record) => record.Replayable && record.Accessibility == _accessibilityActive &&
        (record.Atlas is null || ReferenceEquals(record.Atlas, PlatformWindow.SpriteAtlas));
}
