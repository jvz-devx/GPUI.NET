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
    public ulong SceneFrame;
    public SceneMark SceneStart;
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
        SceneFrame = 0;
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
