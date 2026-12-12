namespace Gpx;

// A listener pairs an immutable handler with the state from this paint. Replaying a
// frame copies just these two references, never a new closure or hitbox wrapper.
internal readonly record struct MouseListener(object State, MouseHandler Handler)
{
    internal void Invoke(PlatformInput input, DispatchPhase phase, Window window, App app) =>
        Handler.Invoke(State, input, phase, window, app);
}

internal abstract class MouseHandler(Type eventType)
{
    internal readonly Type EventType = eventType;
    internal bool Moves => EventType == typeof(MouseMoveEvent) || EventType == typeof(PlatformInput);
    internal abstract void Invoke(object state, PlatformInput input, DispatchPhase phase, Window window, App app);
}

internal sealed class MouseHandler<TEvent, TState>(Action<TState, TEvent, DispatchPhase, Window, App> handle)
    : MouseHandler(typeof(TEvent))
    where TEvent : PlatformInput
{
    internal override void Invoke(object state, PlatformInput input, DispatchPhase phase, Window window, App app)
    {
        if (input is TEvent e) handle((TState)state, e, phase, window, app);
    }
}

internal sealed class MouseListenerList : List<MouseListener>
{
    public readonly List<MouseListener> Moves = [];
    public int Dispatches;
    public bool Detached;

    public new void Add(MouseListener listener)
    {
        base.Add(listener);
        if (listener.Handler.Moves) Moves.Add(listener);
    }

    public new void Clear()
    {
        base.Clear();
        Moves.Clear();
    }
}

internal readonly record struct HoverWatch(HitboxId Id, bool Hovered, bool IgnoreKeyboard, PaintInput? Input,
    InteractiveElementState? State = null, bool Group = false, bool AffectsLayout = false);

internal readonly record struct VisibleHitbox(HitboxId Id, HitboxBehavior Behavior, Bounds Bounds);

/// <summary>Per-frame input registrations (GPUI: the input-related parts of Frame).</summary>
internal sealed class InputFrame
{
    public readonly List<Hitbox> Hitboxes = [];
    public MouseListenerList MouseListeners = new();
    public readonly DispatchTree Dispatch = new();
    public readonly TabStopMap TabStops = new();
    public readonly List<InputNodeInfo> Nodes = [];
    public readonly Dictionary<HitboxId, GlobalElementId> HitboxOwners = [];
    public readonly Dictionary<FocusId, GlobalElementId> FocusOwners = [];
    /// <summary>Focus handles tracked by an element marked .AriaSecure() (password fields) in this frame.</summary>
    public readonly HashSet<FocusId> SecureFocus = [];
    public readonly List<(HitboxId? Hitbox, CursorStyle Style)> Cursors = [];
    public readonly List<HoverWatch> HoverWatches = [];
    public PlatformInputHandler? InputHandler;
    public FocusHandle? Focus;   // the focused handle if it was painted in this frame
    public bool WindowActive;

    internal int Target(FocusHandle? focus) =>
        focus is not null && Dispatch.FocusableNode(focus.Id) is { } node ? node : Dispatch.UnfocusedTarget();

    public void Clear()
    {
        Hitboxes.Clear(); MouseListeners.Clear(); Dispatch.Clear(); TabStops.Clear(); Cursors.Clear(); HoverWatches.Clear(); Nodes.Clear(); HitboxOwners.Clear(); FocusOwners.Clear(); SecureFocus.Clear();
        InputHandler = null; Focus = null;
    }
}
