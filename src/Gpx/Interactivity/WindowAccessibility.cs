namespace Gpx;

/// <summary>Owns the published accessibility tree, the next frame and the native bridge for one window.</summary>
internal sealed class WindowAccessibility(Window _window, AppCore _core) : IPlatformAccessibility
{
    bool IPlatformAccessibility.Active { get => _accessibilityActive; set => _core.Batch(() => SetActive(value)); }
    public AccessibilityTree Tree => _a11yTree;
    public event Action<AccessibilityTree>? TreeChanged;
    public bool Perform(string nodeId, AccessibilityAction action) =>
        _core.Batch(() => !_window.IsClosed && PerformAccessibilityAction(nodeId, action, _core.Root));

    bool _accessibilityActive;
    readonly List<AccessibilityNode> _a11yNext = [];
    readonly List<int> _a11yStack = [];
    // Swapped at the end of each frame: _a11yActions serves PerformAccessibilityAction, _a11yActionsNext collects the next frame.
    Dictionary<(string, AccessibilityAction), Action<Window, App>> _a11yActionsNext = [], _a11yActions = [];
    int _a11yFocusNext = -1, _a11yActiveDescNext = -1;
    readonly List<(int Index, FocusHandle Owner)> _a11yActiveDescForNext = [];
    AccessibilityTree _a11yTree = new([], -1);
    // The published tree's nodes (_a11yTree.Nodes) and, per node index, what the frame that made them recorded: the element id
    // path and the built-in handlers. Nodes replayed from a cached view leave their slot empty. The next frame reads them to
    // reuse unchanged nodes, keys and handlers; _a11ySlotsNext collects the frame being drawn.
    AccessibilityNode[] _a11yNodes = [];
    AccessibilitySlot[] _a11ySlots = [], _a11ySlotsNext = [];
    int _a11ySlotsUsed, _a11ySlotsNextUsed, _a11ySmallFrames;
    // Last frame's node index by id path, built on the first id this frame finds at another index (nodes inserted or removed).
    readonly Dictionary<GlobalElementId, int> _a11yPreviousIndex = [];
    bool _a11yPreviousIndexBuilt;
    internal bool Attached { get; private set; }

    readonly struct AccessibilitySlot(GlobalElementId id, AccessibilityClickAction? click, AccessibilityFocusAction? focus)
    {
        public readonly GlobalElementId? Id = id;
        public readonly AccessibilityClickAction? Click = click;
        public readonly AccessibilityFocusAction? Focus = focus;
    }

    internal bool AccessibilityActive => _accessibilityActive;
    internal void SetActive(bool value)
    {
        _core.CheckThread("Window.AccessibilityActive");
        if (_window.IsClosed || _accessibilityActive == value) return;
        _accessibilityActive = value;
        _window.InvalidateAnimPatch();
        if (!value) ClearAccessibilityActions();
        _window.Refresh();
    }

    readonly HashSet<string> _a11yWarned = [];
    readonly List<string> _a11yWarnings = [];
    internal IReadOnlyList<string> AccessibilityWarnings => _a11yWarnings;
    internal void WarnAccessibility(string message)
    {
        if (!_a11yWarned.Add(message)) return;
        _a11yWarnings.Add(message);
        Console.Error.WriteLine("[gpx] a11y: " + message);
    }

    internal event Action<Window, AccessibilityTree>? Changed;

    /// <summary>The index of last frame's node for <paramref name="id"/>, or -1. Checks the index the next node gets first.</summary>
    internal int PreviousAccessibilityIndex(GlobalElementId id)
    {
        int index = _a11yNext.Count, count = Math.Min(_a11yNodes.Length, _a11ySlotsUsed);
        if (index < count && _a11ySlots[index].Id is { } same && (ReferenceEquals(same, id) || same.Equals(id))) return index;
        if (count == 0) return -1;
        if (!_a11yPreviousIndexBuilt)
        {
            _a11yPreviousIndexBuilt = true;
            for (int i = 0; i < count; i++) if (_a11ySlots[i].Id is { } previous) _a11yPreviousIndex.TryAdd(previous, i);
        }
        return _a11yPreviousIndex.TryGetValue(id, out int found) ? found : -1;
    }

    /// <summary>Reuse the encoded path only for the same structured id. Its encoding is independent of the frame's culture.</summary>
    internal string AccessibilityKey(GlobalElementId id, int previous) => previous >= 0 ? _a11yNodes[previous].Id : id.ToString();

    internal AccessibilityClickAction AccessibilityClickFor(int previous, List<Action<ClickEvent, Window, App>> listeners, Bounds bounds) =>
        previous >= 0 && _a11ySlots[previous].Click is { } last && last.Matches(listeners, bounds) ? last : new(listeners, bounds);

    internal AccessibilityFocusAction AccessibilityFocusFor(int previous, FocusHandle focus) =>
        previous >= 0 && _a11ySlots[previous].Focus is { } last && ReferenceEquals(last.Focus, focus) ? last : new(focus);

    internal int AddAccessibilityNode(GlobalElementId id, string key, AccessibilityRole role, AriaProperties a, Bounds bounds, bool focused,
        AccessibilityActions actions, AccessibilityClickAction? click, AccessibilityFocusAction? focus)
    {
        int index = _a11yNext.Count;
        int parent = _a11yStack.Count > 0 ? _a11yStack[^1] : -1;
        var values = new AccessibilityValues(index, parent, key, role, a, bounds, focused, actions);
        // Last frame's node at this index is reused only when every value matches, focus included: cached-view capture copies
        // _a11yNext during paint, so it must hold exactly the node a new one would be.
        _a11yNext.Add(index < _a11yNodes.Length && values.Matches(_a11yNodes[index]) ? _a11yNodes[index] : values.ToNode());
        if (index >= _a11ySlotsNext.Length) Array.Resize(ref _a11ySlotsNext, Math.Max(16, index * 2));
        _a11ySlotsNext[index] = new(id, click, focus);
        _a11ySlotsNextUsed = index + 1;
        if (focused) _a11yFocusNext = index;
        if (a.ActiveDescendant) _a11yActiveDescNext = index;
        if (a.ActiveDescendantFor is { } owner) _a11yActiveDescForNext.Add((index, owner));
        return index;
    }

    // Plain text (StyledText) becomes a StaticText node named by its text, unless the nearest node already speaks for its
    // content: a control, an item, a cell or a text node (a button's caption is its name, not a child). One scratch property
    // set serves every text node; AccessibilityValues copies what it reads.
    readonly AriaProperties _textAria = new() { Role = AccessibilityRole.StaticText };

    internal void AddTextNode(string text, Bounds bounds)
    {
        if (!_accessibilityActive || string.IsNullOrWhiteSpace(text)) return;
        if (_a11yStack.Count > 0 && !HoldsText(_a11yNext[_a11yStack[^1]].Role)) return;
        var id = _window.NextTextAccessibilityId();
        int previous = PreviousAccessibilityIndex(id);
        _textAria.Label = text;
        AddAccessibilityNode(id, AccessibilityKey(id, previous), AccessibilityRole.StaticText, _textAria, bounds, false,
            AccessibilityActions.None, null, null);
        _textAria.Label = null;
    }

    /// <summary>Roles whose plain-text descendants are separate StaticText nodes: containers without a name from content.</summary>
    internal static bool HoldsText(AccessibilityRole role) => role is AccessibilityRole.Group or AccessibilityRole.List
        or AccessibilityRole.Grid or AccessibilityRole.Row or AccessibilityRole.Table or AccessibilityRole.Menu or AccessibilityRole.MenuBar
        or AccessibilityRole.Dialog or AccessibilityRole.AlertDialog or AccessibilityRole.TabList or AccessibilityRole.TabPanel
        or AccessibilityRole.ScrollArea or AccessibilityRole.Toolbar or AccessibilityRole.Canvas;

    internal void PushAccessibilityParent(int index) => _a11yStack.Add(index);
    internal void PopAccessibilityParent() { if (_a11yStack.Count > 0) _a11yStack.RemoveAt(_a11yStack.Count - 1); }
    internal void OnAccessibilityAction(string id, AccessibilityAction action, Action<Window, App> handler)
    {
        if (_accessibilityActive && !_window.IsClosed) _a11yActionsNext[(id, action)] = handler;
    }

    void ClearAccessibilityActions()
    {
        _a11yActions.Clear();
        _a11yActionsNext.Clear();
        Array.Clear(_a11ySlots, 0, _a11ySlotsUsed);
        Array.Clear(_a11ySlotsNext, 0, _a11ySlotsNextUsed);
        _a11ySlotsUsed = _a11ySlotsNextUsed = 0;
        if (_a11yPreviousIndexBuilt) { _a11yPreviousIndex.Clear(); _a11yPreviousIndexBuilt = false; }
    }

    // Collection is off or the window closed: give back the storage the largest tree grew.
    void ReleaseAccessibilityStorage()
    {
        _a11ySlots = []; _a11ySlotsNext = [];
        _a11ySmallFrames = 0;
        _a11yNext.Clear(); _a11yNext.TrimExcess();
        _a11yStack.Clear();
        _a11yActiveDescForNext.Clear();
        _a11yActions.TrimExcess(); _a11yActionsNext.TrimExcess(); _a11yPreviousIndex.TrimExcess();
    }

    internal void Close()
    {
        _accessibilityActive = false;
        ClearAccessibilityActions();
        ReleaseAccessibilityStorage();
        _a11yNodes = [];
        _a11yTree = new(_a11yNodes, -1);
        Changed = null;
        TreeChanged = null;
    }

    internal void BeginFrame()
    {
        if (!Attached)
        {
            // Headless clients still need the adapter even without an OS bridge.
            Changed += (_, tree) => TreeChanged?.Invoke(tree);
            if (_window.PlatformWindow is IWindowAccessibility host) host.Accessibility = this;
            Attached = true;
        }
        _a11yNext.Clear(); _a11yStack.Clear(); _a11yActionsNext.Clear();
        _a11yFocusNext = -1; _a11yActiveDescNext = -1; _a11yActiveDescForNext.Clear();
        // A frame that never reached EndFrame leaves its slots and index behind.
        if (_a11ySlotsNextUsed > 0) { Array.Clear(_a11ySlotsNext, 0, _a11ySlotsNextUsed); _a11ySlotsNextUsed = 0; }
        if (_a11yPreviousIndexBuilt) { _a11yPreviousIndex.Clear(); _a11yPreviousIndexBuilt = false; }
    }

    internal void EndFrame()
    {
        if (!_accessibilityActive)
        {
            ClearAccessibilityActions();
            if (_a11ySlots.Length > 0 || _a11ySlotsNext.Length > 0) ReleaseAccessibilityStorage();
            // Switching collection off empties the tree; tell the platform bridges so they disconnect the old nodes
            // (UIA providers, NSAccessibility elements, AT-SPI objects) instead of serving stale ones.
            if (_a11yTree.Nodes.Count > 0) { _a11yNodes = []; _a11yTree = new(_a11yNodes, -1); Changed?.Invoke(_window, _a11yTree); }
            return;
        }
        int focused = _a11yFocusNext;
        // aria-activedescendant: honored only while a focused node is one of its ancestors (GPUI parity).
        if (_a11yActiveDescNext >= 0 && focused >= 0)
            for (int p = _a11yNext[_a11yActiveDescNext].Parent; p >= 0; p = _a11yNext[p].Parent)
                if (p == focused) { focused = _a11yActiveDescNext; break; }
        // AriaActiveDescendantFor(owner): honored while owner holds keyboard focus, wherever owner's element is (last claim wins).
        for (int i = _a11yActiveDescForNext.Count - 1; i >= 0; i--)
            if (_a11yActiveDescForNext[i].Owner.IsFocused(_window)) { focused = _a11yActiveDescForNext[i].Index; break; }
        // Settle each node's focus (rewritten for all nodes only when an active descendant moved it), then put last frame's node
        // back wherever this frame's is identical to it. A frame with no change keeps last frame's tree and allocates nothing.
        // Paint is over: cached-view captures already copied _a11yNext, so these writes reach only the published tree.
        bool rewriteFocus = focused != _a11yFocusNext;
        var previous = _a11yNodes;
        var nodes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_a11yNext);
        bool same = nodes.Length == previous.Length && focused == _a11yTree.Focused;
        bool changed = !same;   // AccessibilityTree.SameAs: same focus and record-equal nodes
        for (int i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            bool nodeFocused = rewriteFocus ? i == focused : node.Focused;
            var last = i < previous.Length ? previous[i] : null;
            if (ReferenceEquals(node, last) && node.Focused == nodeFocused) continue;
            if (last is not null && new AccessibilityValues(node, nodeFocused).Matches(last)) { nodes[i] = last; continue; }
            if (node.Focused != nodeFocused) nodes[i] = node = node with { Focused = nodeFocused };
            same = false;
            if (!changed && !node.Equals(last)) changed = true;
        }
        if (!same)
        {
            _a11yNodes = _a11yNext.ToArray();
            _a11yTree = new AccessibilityTree(_a11yNodes, focused);
        }
        (_a11yActions, _a11yActionsNext) = (_a11yActionsNext, _a11yActions);
        _a11yActionsNext.Clear();
        _a11yActiveDescForNext.Clear();
        // This frame's slots become the ones the next frame reads; the frame before's are dropped with what they hold.
        (_a11ySlots, _a11ySlotsNext) = (_a11ySlotsNext, _a11ySlots);
        Array.Clear(_a11ySlotsNext, 0, _a11ySlotsUsed);
        _a11ySlotsUsed = _a11ySlotsNextUsed;
        _a11ySlotsNextUsed = 0;
        if (_a11yPreviousIndexBuilt) { _a11yPreviousIndex.Clear(); _a11yPreviousIndexBuilt = false; }
        ShedAccessibilityStorage();
        if (changed) Changed?.Invoke(_window, _a11yTree);
    }

    // After eight frames in a row that used a quarter of the node storage or less, shed it to twice that use (at least 256 nodes),
    // so a tree that shrank for good stops holding its largest frame's arrays and tables.
    void ShedAccessibilityStorage()
    {
        int used = _a11yNext.Count, capacity = _a11yNext.Capacity;
        if (capacity <= 256 || used > capacity / 4) { _a11ySmallFrames = 0; return; }
        if (++_a11ySmallFrames < 8) return;
        _a11ySmallFrames = 0;
        int keep = Math.Max(256, used * 2);
        _a11yNext.Capacity = keep;
        if (_a11ySlots.Length > keep) Array.Resize(ref _a11ySlots, keep);
        if (_a11ySlotsNext.Length > keep) _a11ySlotsNext = new AccessibilitySlot[keep];
        _a11yActions.TrimExcess(Math.Max(keep, _a11yActions.Count));
        _a11yActionsNext.TrimExcess(keep);
        _a11yPreviousIndex.TrimExcess(keep);
    }

    internal bool PerformAccessibilityAction(string id, AccessibilityAction action, App cx)
    {
        _core.CheckThread("Window.PerformAccessibilityAction");
        _window.CheckApp(cx);
        if (_window.IsClosed || !_accessibilityActive || !_a11yActions.TryGetValue((id, action), out var h)) return false;
        h(_window, cx);
        _window.Refresh();
        return true;
    }

    // Replay sees only offsets and snapshots, never the mutable frame collections.
    static readonly AccessibilityAction[] ReplayActions = Enum.GetValues<AccessibilityAction>();
    internal int NodeCount => _a11yNext.Count;
    internal int ActionCount => _a11yActionsNext.Count;
    internal int OwnerCount => _a11yActiveDescForNext.Count;
    internal int FocusIndex => _a11yFocusNext;
    internal int ActiveDescendantIndex => _a11yActiveDescNext;

    internal void CaptureFocus(PaintMark mark)
    {
        var record = mark.Record;
        var start = record.Start;
        if (_a11yFocusNext >= start.A11yNodes && _a11yFocusNext != mark.A11yFocus)
            record.A11yFocus = _a11yFocusNext - start.A11yNodes;
        if (_a11yActiveDescNext >= start.A11yNodes && _a11yActiveDescNext != mark.A11yActiveDescendant)
            record.A11yActiveDescendant = _a11yActiveDescNext - start.A11yNodes;
    }

    internal void Capture(PaintBuffer buffer)
    {
        var start = buffer.Start;
        if (_accessibilityActive)
        {
            buffer.A11yNodes = WindowViewReplay.Slice(_a11yNext, start.A11yNodes);
            buffer.A11yActiveDescendantFor = WindowViewReplay.Slice(_a11yActiveDescForNext, start.A11yActiveDescendantFor);
            foreach (var node in buffer.A11yNodes)
                foreach (var action in ReplayActions)
                    if (_a11yActionsNext.TryGetValue((node.Id, action), out var handler)) (buffer.A11yActions ??= new())[(node.Id, action)] = handler;
        }
    }

    internal void Replay(PaintRecord record)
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
}
