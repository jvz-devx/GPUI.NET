// UI Automation export of a Gpx window's accessibility tree (PARITY-PLAN 3.4 Windows side, acceptance case W7 in
// docs/WINDOWS-BACKEND.md). Upstream GPUI gets this from AccessKit's Windows adapter (accesskit_windows): the HWND answers
// WM_GETOBJECT(UiaRootObjectId) with a fragment root, every node is a fragment, patterns follow the node's actions and state,
// and tree diffs raise focus/property/structure events. This is a clean-room implementation over C's AccessibilityTree
// (src/Gpx/Interactivity/Accessibility.cs) with hand-built COM objects (UiaCom).
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Interop.UiaIds;

namespace Gpx.Platform.Windows.Accessibility;

/// <summary>
/// Serves UI Automation for one window. Core hands the window's tree to the platform window through
/// <see cref="IPlatformWindow.Accessibility"/> (agent A's contract, set on the first frame); <see cref="WindowsWindow"/> then creates
/// one of these. From then on WM_GETOBJECT is answered with the fragment root, the first request turns
/// <see cref="IPlatformAccessibility.Active"/> on, and tree changes raise UIA events while a client listens (Narrator,
/// Accessibility Insights, inspect.exe).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class WindowsAccessibility : IDisposable
{
    readonly WindowsWindow _native;
    readonly IPlatformAccessibility _source;
    readonly object _lock = new();
    AccessibilityTree _tree = new([], -1);
    Dictionary<string, int> _index = new();
    List<int>[] _children = [];
    List<int> _top = [];
    readonly Dictionary<string, UiaElement> _elements = new();
    readonly Dictionary<string, int> _runtimeKeys = new();
    int _nextKey = 1;
    bool _disposed;

    internal UiaElement RootElement { get; }
    internal WindowsWindow Native => _native;

    /// <summary>WM_GETOBJECT(UiaRootObjectId) requests answered.</summary>
    public int RootRequests { get; private set; }
    /// <summary>UIA events raised (focus, property, structure, invoked) since attach.</summary>
    public int EventsRaised { get; private set; }
    /// <summary>Elements disconnected because their node left the tree (UiaDisconnectProvider), since attach.</summary>
    public int ElementsDisconnected { get; private set; }
    /// <summary>Elements currently handed out for nodes of the tree. Not a leak counter on a live desktop: OS-side UIA clients
    /// (WM_GETOBJECT from ctfmon, explorer, …) may register elements for live nodes at any time; tests use
    /// <see cref="IsRegistered"/> and <see cref="RegisteredOutsideTree"/> instead.</summary>
    internal int LiveElementCount { get { lock (_lock) return _elements.Count; } }

    /// <summary>True when <paramref name="element"/> is the element registered for its node id (a removed element never is).</summary>
    internal bool IsRegistered(UiaElement element)
    {
        lock (_lock) return element.Id is { } id && _elements.TryGetValue(id, out var e) && ReferenceEquals(e, element);
    }

    /// <summary>Ids of registered elements whose node is not in the served tree. Always empty unless a registration leaked.</summary>
    internal List<string> RegisteredOutsideTree()
    {
        lock (_lock) return [.. _elements.Keys.Where(id => !_index.ContainsKey(id))];
    }

    internal WindowsAccessibility(WindowsWindow native, IPlatformAccessibility source)
    {
        _native = native; _source = source;
        RootElement = new UiaElement(this, null, 0);
        Update(source.Tree);
        source.TreeChanged += OnTreeChanged;
    }

    /// <summary>The tree UIA currently serves.</summary>
    public AccessibilityTree Tree { get { lock (_lock) return _tree; } }

    // ---- WM_GETOBJECT / teardown ---------------------------------------------------------------------------------------------
    internal nint OnGetObject(nuint wParam, nint lParam)
    {
        try
        {
            RootRequests++;
            if (!_source.Active) _source.Active = true; // the first assistive request turns collection on
            var root = RootElement.Borrow(UiaCom.Simple);
            return root == null ? 0 : UiaCore.UiaReturnRawElementProvider(_native.Hwnd, wParam, lParam, root);
        }
        catch (Exception ex) { UiaBoundary.Swallow(nameof(OnGetObject), ex); return 0; } // 0: not handled, the client gets no provider
    }

    /// <summary>Disconnects every provider (clients get ELEMENTNOTAVAILABLE) and stops listening to the window.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _source.TreeChanged -= OnTreeChanged;
        if (_native.UiAutomation == this) _native.UiAutomation = null;
        UiaElement[] all;
        lock (_lock) { all = [.. _elements.Values]; _elements.Clear(); }
        foreach (var e in all) e.Disconnect();
        RootElement.Disconnect();
        if (_native.Hwnd != 0) UiaCore.UiaReturnRawElementProvider(_native.Hwnd, 0, 0, null); // releases UIA's references for the HWND
    }

    // ---- tree --------------------------------------------------------------------------------------------------------------
    void Update(AccessibilityTree tree)
    {
        var index = new Dictionary<string, int>(tree.Nodes.Count);
        var children = new List<int>[tree.Nodes.Count];
        var top = new List<int>();
        for (int i = 0; i < tree.Nodes.Count; i++)
        {
            var n = tree.Nodes[i];
            index[n.Id] = i;
            children[i] = [];
            if (n.Parent < 0) top.Add(i); else children[n.Parent].Add(i);
        }
        _tree = tree; _index = index; _children = children; _top = top;
    }

    void OnTreeChanged(AccessibilityTree tree)
    {
        try { ApplyTree(tree); }
        catch (Exception ex) { UiaBoundary.Swallow(nameof(OnTreeChanged), ex); } // accessibility must never break the app's frame
    }

    /// <summary>
    /// UI thread, after every frame: serve the tree core currently has even when no TreeChanged arrived. Core empties its tree
    /// without raising TreeChanged when collection is switched off (Window.AccessibilityEndFrame), and a missed event must not
    /// leave removed nodes connected.
    /// </summary>
    internal void SyncTree()
    {
        if (_disposed) return;
        try
        {
            var current = _source.Tree;
            bool stale;
            lock (_lock) stale = !ReferenceEquals(current, _tree);
            if (stale) ApplyTree(current);
        }
        catch (Exception ex) { UiaBoundary.Swallow(nameof(SyncTree), ex); }
    }

    void ApplyTree(AccessibilityTree tree)
    {
        if (_disposed) return;
        AccessibilityTree old;
        var removed = new List<UiaElement>();
        lock (_lock)
        {
            if (ReferenceEquals(tree, _tree)) return;
            old = _tree;
            Update(tree);
            foreach (var (id, el) in _elements.ToArray())
                if (!_index.ContainsKey(id)) { removed.Add(el); _elements.Remove(id); _runtimeKeys.Remove(id); }
        }
        foreach (var el in removed) el.Disconnect();
        ElementsDisconnected += removed.Count;
        if (UiaCore.UiaClientsAreListening() == 0) return;

        if (!SameShape(old, tree))
        {
            int* rid = stackalloc int[2] { UiaAppendRuntimeId, 0 };
            UiaCore.UiaRaiseStructureChangedEvent(RootElement.Borrow(UiaCom.Simple), StructureChangeType_ChildrenInvalidated, rid, 2);
            EventsRaised++;
        }
        foreach (var n in tree.Nodes)
        {
            var o = old.Find(n.Id);
            // Only a node with a property change gets an element here: registering one for every unchanged node would hand out
            // (and keep) providers no client asked for (lane W3: the console-session lifecycle failure on a Windows test VM).
            if (o is null || !RaisesPropertyChange(o, n)) continue;
            var el = Element(n.Id);
            if (o.Label != n.Label) RaiseString(el, UIA_NamePropertyId, o.Label, n.Label);
            if (o.Value != n.Value || o.IsSecure != n.IsSecure || o.ValueLength != n.ValueLength)
                RaiseString(el, UIA_ValueValuePropertyId, UiaElement.ExposedValue(o), UiaElement.ExposedValue(n)); // secure: bullets only
            if (o.Toggled != n.Toggled && n.Toggled is { } t) RaiseInt(el, UIA_ToggleToggleStatePropertyId, ToggleState(o.Toggled), ToggleState(t));
            if (o.Disabled != n.Disabled) RaiseBool(el, UIA_IsEnabledPropertyId, !o.Disabled, !n.Disabled);
            if (o.NumericValue != n.NumericValue && n.NumericValue is { } nv) RaiseDouble(el, UIA_RangeValueValuePropertyId, o.NumericValue ?? 0, nv);
            if (o.Expanded != n.Expanded && n.Expanded is { } ex)
                RaiseInt(el, UIA_ExpandCollapseExpandCollapseStatePropertyId, o.Expanded == true ? ExpandCollapseState_Expanded : ExpandCollapseState_Collapsed, ex ? ExpandCollapseState_Expanded : ExpandCollapseState_Collapsed);
            if (o.Selected != n.Selected && n.Selected is { } sel)
            {
                RaiseBool(el, UIA_SelectionItemIsSelectedPropertyId, o.Selected == true, sel);
                if (sel) { UiaCore.UiaRaiseAutomationEvent(el.Borrow(UiaCom.Simple), UIA_SelectionItem_ElementSelectedEventId); EventsRaised++; }
            }
        }
        string? oldFocus = old.Focused >= 0 ? old.Nodes[old.Focused].Id : null;
        string? newFocus = tree.Focused >= 0 ? tree.Nodes[tree.Focused].Id : null;
        if (newFocus is not null && newFocus != oldFocus)
        {
            UiaCore.UiaRaiseAutomationEvent(Element(newFocus).Borrow(UiaCom.Simple), UIA_AutomationFocusChangedEventId);
            EventsRaised++;
        }
    }

    /// <summary>True when ApplyTree raises at least one property-changed event for the node (the conditions below must match).</summary>
    static bool RaisesPropertyChange(AccessibilityNode o, AccessibilityNode n) =>
        o.Label != n.Label || o.Value != n.Value || o.IsSecure != n.IsSecure || o.ValueLength != n.ValueLength
        || (o.Toggled != n.Toggled && n.Toggled is not null) || o.Disabled != n.Disabled
        || (o.NumericValue != n.NumericValue && n.NumericValue is not null) || (o.Expanded != n.Expanded && n.Expanded is not null)
        || (o.Selected != n.Selected && n.Selected is not null);

    static bool SameShape(AccessibilityTree a, AccessibilityTree b)
    {
        if (a.Nodes.Count != b.Nodes.Count) return false;
        for (int i = 0; i < a.Nodes.Count; i++)
            if (a.Nodes[i].Id != b.Nodes[i].Id || a.Nodes[i].Parent != b.Nodes[i].Parent) return false;
        return true;
    }

    void RaiseString(UiaElement el, int prop, string? before, string? after)
    {
        var o = new VARIANT { vt = VARIANT.VT_BSTR, ptr = OleAut32.Bstr(before ?? "") };
        var n = new VARIANT { vt = VARIANT.VT_BSTR, ptr = OleAut32.Bstr(after ?? "") };
        UiaCore.UiaRaiseAutomationPropertyChangedEvent(el.Borrow(UiaCom.Simple), prop, o, n);
        OleAut32.VariantClear(&o); OleAut32.VariantClear(&n);
        EventsRaised++;
    }

    void RaiseInt(UiaElement el, int prop, int before, int after)
    {
        UiaCore.UiaRaiseAutomationPropertyChangedEvent(el.Borrow(UiaCom.Simple), prop, new VARIANT { vt = VARIANT.VT_I4, lVal = before }, new VARIANT { vt = VARIANT.VT_I4, lVal = after });
        EventsRaised++;
    }

    void RaiseDouble(UiaElement el, int prop, double before, double after)
    {
        UiaCore.UiaRaiseAutomationPropertyChangedEvent(el.Borrow(UiaCom.Simple), prop, new VARIANT { vt = VARIANT.VT_R8, dblVal = before }, new VARIANT { vt = VARIANT.VT_R8, dblVal = after });
        EventsRaised++;
    }

    void RaiseBool(UiaElement el, int prop, bool before, bool after)
    {
        UiaCore.UiaRaiseAutomationPropertyChangedEvent(el.Borrow(UiaCom.Simple), prop,
            new VARIANT { vt = VARIANT.VT_BOOL, boolVal = (short)(before ? -1 : 0) }, new VARIANT { vt = VARIANT.VT_BOOL, boolVal = (short)(after ? -1 : 0) });
        EventsRaised++;
    }

    internal static int ToggleState(AccessibilityToggled? t) => t switch
    {
        AccessibilityToggled.True => ToggleState_On, AccessibilityToggled.Mixed => ToggleState_Indeterminate, _ => ToggleState_Off,
    };

    // ---- lookups for UiaElement (any thread; the tree snapshot is immutable) ------------------------------------------------
    /// <summary>The element for a node id. A node that is not in the served tree (removed between a lookup and this call, or a
    /// stale id) gets a disconnected element that is not registered, so it can never linger connected.</summary>
    internal UiaElement Element(string id)
    {
        lock (_lock)
        {
            if (_elements.TryGetValue(id, out var e)) return e;
            if (_disposed || !_index.ContainsKey(id)) return new UiaElement(this, id, 0) { Alive = false };
            if (!_runtimeKeys.TryGetValue(id, out var key)) _runtimeKeys[id] = key = _nextKey++;
            e = new UiaElement(this, id, key);
            _elements[id] = e;
            return e;
        }
    }

    internal AccessibilityNode? Node(string id) { lock (_lock) return _index.TryGetValue(id, out var i) ? _tree.Nodes[i] : null; }

    internal UiaElement? Navigate(UiaElement from, int direction)
    {
        string? target = null;
        lock (_lock)
        {
            if (from.IsRoot)
            {
                if (direction == NavigateDirection_FirstChild && _top.Count > 0) target = _tree.Nodes[_top[0]].Id;
                else if (direction == NavigateDirection_LastChild && _top.Count > 0) target = _tree.Nodes[_top[^1]].Id;
            }
            else if (_index.TryGetValue(from.Id!, out var i))
            {
                var node = _tree.Nodes[i];
                var siblings = node.Parent < 0 ? _top : _children[node.Parent];
                int pos = siblings.IndexOf(i);
                switch (direction)
                {
                    case NavigateDirection_Parent: if (node.Parent < 0) return RootElement; target = _tree.Nodes[node.Parent].Id; break;
                    case NavigateDirection_NextSibling: if (pos >= 0 && pos + 1 < siblings.Count) target = _tree.Nodes[siblings[pos + 1]].Id; break;
                    case NavigateDirection_PreviousSibling: if (pos > 0) target = _tree.Nodes[siblings[pos - 1]].Id; break;
                    case NavigateDirection_FirstChild: if (_children[i].Count > 0) target = _tree.Nodes[_children[i][0]].Id; break;
                    case NavigateDirection_LastChild: if (_children[i].Count > 0) target = _tree.Nodes[_children[i][^1]].Id; break;
                }
            }
        }
        return target is null ? null : Element(target);
    }

    /// <summary>Topmost (last painted) node whose bounds contain the window-logical point.</summary>
    internal UiaElement? HitTest(Point logical)
    {
        string? hit = null;
        lock (_lock)
            for (int i = _tree.Nodes.Count - 1; i >= 0 && hit is null; i--)
                if (_tree.Nodes[i].Bounds.Contains(logical)) hit = _tree.Nodes[i].Id;
        return hit is null ? null : Element(hit);
    }

    /// <summary>Nearest ancestor that is a selection container (list, tab list, grid, table, menu, combo box).</summary>
    internal UiaElement? SelectionContainerOf(string id)
    {
        string? found = null;
        lock (_lock)
        {
            if (!_index.TryGetValue(id, out var i)) return null;
            int c = ContainerIndex(i);
            if (c >= 0) found = _tree.Nodes[c].Id;
        }
        return found is null ? null : Element(found);
    }

    static bool IsSelectionContainer(AccessibilityRole r) => r is AccessibilityRole.List or AccessibilityRole.TabList or AccessibilityRole.Grid
        or AccessibilityRole.Table or AccessibilityRole.Menu or AccessibilityRole.MenuBar or AccessibilityRole.ComboBox;

    /// <summary>Index of the nearest selection-container ancestor of node <paramref name="i"/>, or -1. Caller holds _lock.</summary>
    int ContainerIndex(int i)
    {
        for (int p = _tree.Nodes[i].Parent; p >= 0; p = _tree.Nodes[p].Parent)
            if (IsSelectionContainer(_tree.Nodes[p].Role)) return p;
        return -1;
    }

    /// <summary>True when some node with a Selected state belongs to this container (it is its nearest selection container).</summary>
    internal bool HasSelectableItems(string containerId)
    {
        lock (_lock)
        {
            if (!_index.TryGetValue(containerId, out var c) || !IsSelectionContainer(_tree.Nodes[c].Role)) return false;
            for (int i = 0; i < _tree.Nodes.Count; i++)
                if (_tree.Nodes[i].Selected is not null && ContainerIndex(i) == c) return true;
            return false;
        }
    }

    /// <summary>The selected items of a selection container, in tree order.</summary>
    internal List<UiaElement> SelectedItemsOf(string containerId)
    {
        var ids = new List<string>();
        lock (_lock)
        {
            if (!_index.TryGetValue(containerId, out var c)) return [];
            for (int i = 0; i < _tree.Nodes.Count; i++)
                if (_tree.Nodes[i].Selected == true && ContainerIndex(i) == c) ids.Add(_tree.Nodes[i].Id);
        }
        return ids.ConvertAll(Element);
    }

    /// <summary>Grid position of a cell: column from the node, row from the node or its nearest Row ancestor, grid = the nearest
    /// Grid/Table ancestor. Null when the node is not a cell of a grid.</summary>
    internal (string GridId, int Row, int Column)? GridPosition(string id)
    {
        lock (_lock) return _index.TryGetValue(id, out var i) ? GridPositionAt(i) : null;
    }

    (string GridId, int Row, int Column)? GridPositionAt(int i)
    {
        var n = _tree.Nodes[i];
        if (n.ColumnIndex is not { } column || n.Role is AccessibilityRole.Row or AccessibilityRole.Grid or AccessibilityRole.Table) return null;
        int? row = n.RowIndex;
        for (int p = n.Parent; p >= 0; p = _tree.Nodes[p].Parent)
        {
            var a = _tree.Nodes[p];
            if (a.Role == AccessibilityRole.Row) row ??= a.RowIndex;
            else if (a.Role is AccessibilityRole.Grid or AccessibilityRole.Table) return row is { } r ? (a.Id, r, column) : null;
        }
        return null;
    }

    /// <summary>Rows and columns of a grid: its declared size, else one past the highest cell index found.</summary>
    internal (int Rows, int Columns) GridSize(string gridId)
    {
        lock (_lock)
        {
            if (!_index.TryGetValue(gridId, out var g)) return (0, 0);
            var node = _tree.Nodes[g];
            int rows = 0, columns = 0;
            if (node.RowCount is null || node.ColumnCount is null)
                for (int i = 0; i < _tree.Nodes.Count; i++)
                    if (GridPositionAt(i) is { } p && p.GridId == gridId) { rows = Math.Max(rows, p.Row + 1); columns = Math.Max(columns, p.Column + 1); }
            return (node.RowCount ?? rows, node.ColumnCount ?? columns);
        }
    }

    /// <summary>ColumnHeader nodes of a grid/table (all, or those of one column), in tree order. A header's column comes from its
    /// ColumnIndex, else from its position among the grid's headers.</summary>
    internal List<UiaElement> ColumnHeaders(string gridId, int? column)
    {
        var ids = new List<string>();
        lock (_lock)
        {
            if (!_index.TryGetValue(gridId, out var g)) return [];
            int ordinal = 0;
            for (int i = 0; i < _tree.Nodes.Count; i++)
            {
                var n = _tree.Nodes[i];
                if (n.Role != AccessibilityRole.ColumnHeader || NearestGrid(i) != g) continue;
                int col = n.ColumnIndex ?? ordinal;
                ordinal++;
                if (column is null || col == column) ids.Add(n.Id);
            }
        }
        return ids.ConvertAll(Element);
    }

    int NearestGrid(int i)
    {
        for (int p = _tree.Nodes[i].Parent; p >= 0; p = _tree.Nodes[p].Parent)
            if (_tree.Nodes[p].Role is AccessibilityRole.Grid or AccessibilityRole.Table) return p;
        return -1;
    }

    /// <summary>The materialized cell at (row, column) of the grid, or null (virtualized or absent).</summary>
    internal UiaElement? GridCell(string gridId, int row, int column)
    {
        string? found = null;
        lock (_lock)
            for (int i = 0; i < _tree.Nodes.Count && found is null; i++)
                if (GridPositionAt(i) is { } p && p.GridId == gridId && p.Row == row && p.Column == column) found = _tree.Nodes[i].Id;
        return found is null ? null : Element(found);
    }

    // ---- text snapshot of the focused TextInput (TextPattern) -------------------------------------------------------------------
    sealed record TextSnapshot(string NodeId, string Text, int SelStart, int SelEnd, UiaRect? SelectionRect);
    volatile TextSnapshot? _text;

    /// <summary>Text events raised (TextSelectionChanged + TextChanged), for tests.</summary>
    internal int TextEventsRaised { get; private set; }

    /// <summary>UI thread, after each frame: snapshot the focused TextInput's text and selection from the window's input handler and
    /// raise TextSelectionChanged/TextChanged when they changed.</summary>
    internal void RefreshText(IPlatformInputHandler? handler)
    {
        if (_disposed) return;
        SyncTree();
        try { RefreshTextCore(handler); }
        catch (Exception ex) { UiaBoundary.Swallow(nameof(RefreshText), ex); }
    }

    void RefreshTextCore(IPlatformInputHandler? handler)
    {
        AccessibilityNode? node;
        lock (_lock) node = _tree.Focused >= 0 && _tree.Focused < _tree.Nodes.Count ? _tree.Nodes[_tree.Focused] : null;
        TextSnapshot? next = null;
        if (node is { Role: AccessibilityRole.TextInput } && handler is not null)
        {
            string text = node.Value ?? "";
            if (node.IsSecure)
            {
                // Secure field: the snapshot holds only mask characters, one per UTF-16 unit of the field (the unit the input handler's
                // selection and bounds use), never the handler's text: TextInput.Secure returns an IME's own marked text unmasked.
                int length;
                try { length = handler.TextForRange(new Utf16Range(0, int.MaxValue), out _)?.Length ?? 0; } catch (Exception) { length = 0; }
                text = new string(UiaElement.SecureMask, length);
            }
            else if (node.Value is null)
                try { text = handler.TextForRange(new Utf16Range(0, int.MaxValue), out _) ?? ""; } catch (Exception) { text = ""; }
            var sel = handler.SelectedTextRange(false);
            int s = Math.Clamp(sel?.Range.Start ?? text.Length, 0, text.Length), e = Math.Clamp(sel?.Range.End ?? s, s, text.Length);
            UiaRect? rect = handler.BoundsForRange(new Utf16Range(s, e)) is { } b ? ToScreen(b) : null;
            next = new TextSnapshot(node.Id, text, s, e, rect);
        }
        var prev = _text;
        _text = next;
        if (next is null || UiaCore.UiaClientsAreListening() == 0) return;
        var el = Element(next.NodeId).Borrow(UiaCom.Simple);
        bool sameNode = prev?.NodeId == next.NodeId;
        if (sameNode && prev!.Text != next.Text) { UiaCore.UiaRaiseAutomationEvent(el, UIA_Text_TextChangedEventId); TextEventsRaised++; }
        if (!sameNode || prev!.SelStart != next.SelStart || prev.SelEnd != next.SelEnd)
        { UiaCore.UiaRaiseAutomationEvent(el, UIA_Text_TextSelectionChangedEventId); TextEventsRaised++; }
    }

    UiaRect ToScreen(Bounds b)
    {
        var (ox, oy) = _native.ClientOriginOnScreen();
        float s = _native.ScaleFactor;
        return new UiaRect { left = ox + b.Left * s, top = oy + b.Top * s, width = b.Width * s, height = b.Height * s };
    }

    internal string TextOf(string id) => _text is { } t && t.NodeId == id ? t.Text : Node(id) is { } n ? UiaElement.ExposedValue(n) : "";

    internal (int Start, int End)? TextSelectionOf(string id) => _text is { } t && t.NodeId == id ? (t.SelStart, t.SelEnd) : null;

    /// <summary>Bounds of a text range in screen device pixels. On the UI thread the focused field's input handler measures any
    /// range; from other threads only the snapshot's selection/caret rectangle is known. Otherwise empty (bounds unknown).</summary>
    internal List<UiaRect> TextBounds(string id, int start, int end)
    {
        if (_text is not { } t || t.NodeId != id) return [];
        if (_native.PlatformDispatcher.IsMainThread && _native.InputHandler is { } h)
            return h.BoundsForRange(new Utf16Range(start, end)) is { } b ? [ToScreen(b)] : [];
        return start == t.SelStart && end == t.SelEnd && t.SelectionRect is { } r ? [r] : [];
    }

    /// <summary>UTF-16 index under a screen point, measured by the focused field's input handler (UI thread only), else null.</summary>
    internal int? TextIndexAtScreenPoint(string id, double x, double y)
    {
        if (_text is not { } t || t.NodeId != id || !_native.PlatformDispatcher.IsMainThread || _native.InputHandler is not { } h) return null;
        var (ox, oy) = _native.ClientOriginOnScreen();
        float s = _native.ScaleFactor;
        return h.CharacterIndexForPoint(new Point((float)((x - ox) / s), (float)((y - oy) / s)));
    }

    internal UiaElement? Focused()
    {
        string? id;
        lock (_lock) id = _tree.Focused >= 0 ? _tree.Nodes[_tree.Focused].Id : null;
        return id is null ? null : Element(id);
    }

    // ---- actions (always run on the UI thread; UIA may call from its own threads) --------------------------------------------
    internal void RunOnUi(Action action)
    {
        var d = _native.PlatformDispatcher;
        if (d.IsMainThread) action(); else d.DispatchOnMainThread(action);
    }

    internal void Perform(string id, AccessibilityAction action) => RunOnUi(() => _source.Perform(id, action));

    internal void RaiseInvoked(UiaElement el)
    {
        if (UiaCore.UiaClientsAreListening() == 0) return;
        UiaCore.UiaRaiseAutomationEvent(el.Borrow(UiaCom.Simple), UIA_Invoke_InvokedEventId);
        EventsRaised++;
    }

    /// <summary>Replaces a text input's content (ValuePattern.SetValue): focus it, draw so its input handler is installed, then
    /// replace the whole text through the same IME bridge typing uses. <paramref name="currentLength"/> null (a secure field, whose value the tree does not carry): the field's own length from its
    /// input handler.</summary>
    internal void ReplaceText(string id, int? currentLength, string value) => RunOnUi(() =>
    {
        _source.Perform(id, AccessibilityAction.Focus);
        _native.DrawNow();
        var h = _native.InputHandler;
        if (h is not { AcceptsTextInput: true }) return;
        int length = currentLength ?? (h.TextForRange(new Utf16Range(0, int.MaxValue), out _)?.Length ?? 0);
        h.ReplaceTextInRange(new Utf16Range(0, length), value);
        _native.RequestFrame();
    });
}
