// Per-frame dispatch tree (behavior mirrors gpui/src/key_dispatch.rs DispatchTree: one node per painted
// element, carrying key context, focus id, key/action/modifier listeners). Clean-room implementation.
namespace Gpx;

internal sealed class DispatchNode
{
    public const int NoChild = -1, MultipleChildren = -2;
    public int Parent = -1;
    public int OnlyChild = NoChild;
    public KeyContext? Context;
    public GlobalElementId? ElementId;
    public FocusHandle? Focus;
    public List<Action<PlatformInput, DispatchPhase, Window, App>>? KeyListeners;
    public List<(Type Type, Action<IAction, DispatchPhase, Window, App> Listener)>? ActionListeners;
    public List<Action<ModifiersChangedEvent, Window, App>>? ModifiersListeners;
}

internal sealed class DispatchTree
{
    readonly List<DispatchNode> _nodes = [];
    readonly List<int> _stack = [];
    readonly Dictionary<FocusId, int> _focusable = [];
    int _unfocusedTarget = -1;

    public int Count => _nodes.Count;
    public DispatchNode Node(int id) => _nodes[id];

    public void Clear() { _nodes.Clear(); _stack.Clear(); _focusable.Clear(); _unfocusedTarget = -1; }

    /// <summary>The root node exists implicitly so window-level listeners have a home.</summary>
    void EnsureRoot()
    {
        if (_nodes.Count == 0) { _nodes.Add(new DispatchNode()); _stack.Add(0); }
    }

    public int PushNode()
    {
        EnsureRoot();
        int id = AddNode(new DispatchNode { Parent = _stack[^1] });
        _stack.Add(id);
        return id;
    }

    int AddNode(DispatchNode node)
    {
        int id = _nodes.Count;
        var parent = _nodes[node.Parent];
        parent.OnlyChild = parent.OnlyChild == DispatchNode.NoChild ? id : DispatchNode.MultipleChildren;
        _nodes.Add(node);
        _unfocusedTarget = -1;
        return id;
    }

    /// <summary>Makes an existing node the active parent (deferred draws chain to the node that deferred them).</summary>
    public void PushActive(int id) { EnsureRoot(); _stack.Add(id >= 0 && id < _nodes.Count ? id : 0); }
    /// <summary>Undoes <see cref="PushActive"/>.</summary>
    public void PopActive() { if (_stack.Count > 1) _stack.RemoveAt(_stack.Count - 1); }

    public void PopNode()
    {
        if (_stack.Count > 1) _stack.RemoveAt(_stack.Count - 1);
    }

    public DispatchNode Active { get { EnsureRoot(); return _nodes[_stack[^1]]; } }
    public int ActiveId { get { EnsureRoot(); return _stack[^1]; } }

    public void SetKeyContext(KeyContext ctx)
    {
        var n = Active;
        if (n.Context is null) n.Context = ctx;
        else { var merged = new KeyContext(); merged.Extend(n.Context); merged.Extend(ctx); n.Context = merged; }
    }

    public void SetFocus(FocusHandle handle)
    {
        Active.Focus = handle;
        _focusable[handle.Id] = ActiveId;
    }

    public void OnKeyEvent(Action<PlatformInput, DispatchPhase, Window, App> l) => (Active.KeyListeners ??= []).Add(l);
    public void OnAction(Type t, Action<IAction, DispatchPhase, Window, App> l) => (Active.ActionListeners ??= []).Add((t, l));
    public void OnModifiersChanged(Action<ModifiersChangedEvent, Window, App> l) => (Active.ModifiersListeners ??= []).Add(l);

    public int RootId { get { EnsureRoot(); return 0; } }

    // Cached-view replay (GPUI: DispatchTree::reuse_subtree).

    /// <summary>Start of a node range (the root node always exists before it).</summary>
    public int MarkRange() { EnsureRoot(); return _nodes.Count; }

    /// <summary>Copies the nodes added since from. Parents inside the range become range-relative; -1 = the node the range hung under.</summary>
    public DispatchNode[] CaptureRange(int from, DispatchNode[]? ownedStorage = null)
    {
        int count = _nodes.Count - from;
        var list = ownedStorage?.Length == count ? ownedStorage : new DispatchNode[count];
        for (int i = 0; i < list.Length; i++)
        {
            var n = _nodes[from + i];
            var node = list[i] ??= new DispatchNode();
            node.Parent = n.Parent >= from ? n.Parent - from : -1;
            node.Context = n.Context;
            node.ElementId = n.ElementId;
            node.Focus = n.Focus;
            node.KeyListeners = n.KeyListeners;
            node.ActionListeners = n.ActionListeners;
            node.ModifiersListeners = n.ModifiersListeners;
        }
        return list;
    }

    /// <summary>Appends captured nodes under the active node (listeners shared; focusable map updated).</summary>
    public void ReplayRange(DispatchNode[] range)
    {
        EnsureRoot();
        int start = _nodes.Count, attach = _stack[^1];
        foreach (var n in range)
        {
            int id = AddNode(new DispatchNode
            {
                Parent = n.Parent < 0 ? attach : start + n.Parent, Context = n.Context, ElementId = n.ElementId, Focus = n.Focus,
                KeyListeners = n.KeyListeners, ActionListeners = n.ActionListeners, ModifiersListeners = n.ModifiersListeners,
            });
            if (n.Focus is { } f) _focusable[f.Id] = id;
        }
    }

    /// <summary>
    /// Dispatch target when nothing is focused: the root, descended while a node has exactly one child, so the root view's
    /// top element (where apps put window-wide .OnAction/.KeyContext) is on the path. Gpx deviation: GPUI uses the bare root
    /// node, which misses listeners on the root view's element until something is focused.
    /// </summary>
    public int UnfocusedTarget()
    {
        if (_unfocusedTarget >= 0) return _unfocusedTarget;
        EnsureRoot();
        int target = 0;
        while (_nodes[target].OnlyChild >= 0) target = _nodes[target].OnlyChild;
        return _unfocusedTarget = target;
    }

    public int? FocusableNode(FocusId id) => _focusable.TryGetValue(id, out var n) ? n : null;

    /// <summary>Node ids from the root to target (inclusive).</summary>
    public List<int> DispatchPath(int target)
    {
        var path = new List<int>();
        if (_nodes.Count == 0) return path;
        for (int n = target; n >= 0; n = _nodes[n].Parent) path.Add(n);
        path.Reverse();
        return path;
    }

    public List<KeyContext> ContextStack(List<int> path)
    {
        var list = new List<KeyContext>();
        foreach (var n in path) if (_nodes[n].Context is { } c) list.Add(c);
        return list;
    }

    /// <summary>Focus handles from the root to the focused element (inclusive).</summary>
    public List<FocusHandle> FocusPath(FocusId id)
    {
        var list = new List<FocusHandle>();
        if (FocusableNode(id) is not { } node) return list;
        foreach (var n in DispatchPath(node)) if (_nodes[n].Focus is { } f) list.Add(f);
        return list;
    }

    /// <summary>True when child's node is parent's node or below it.</summary>
    public bool FocusContains(FocusId parent, FocusId child)
    {
        if (parent == child) return true;
        if (FocusableNode(parent) is not { } p || FocusableNode(child) is not { } c) return false;
        for (int n = c; n >= 0; n = _nodes[n].Parent) if (n == p) return true;
        return false;
    }

    /// <summary>Action types that have a listener on the path from target to the root.</summary>
    public HashSet<Type> AvailableActionTypes(int target)
    {
        var set = new HashSet<Type>();
        foreach (var n in DispatchPath(target))
            if (_nodes[n].ActionListeners is { } ls) foreach (var (t, _) in ls) set.Add(t);
        return set;
    }
}
