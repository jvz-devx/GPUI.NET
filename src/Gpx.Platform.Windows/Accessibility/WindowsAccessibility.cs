// UI Automation export of one window's accessibility tree (docs/WINDOWS-BACKEND.md), the behavior upstream gets from AccessKit's
// Windows adapter: WM_GETOBJECT(UiaRootObjectId) answers a fragment root, every node is a fragment, patterns follow the node's
// actions and state, and tree diffs raise focus/property/structure events. Core hands the tree over through
// IWindowAccessibility.Accessibility on the first frame; the first WM_GETOBJECT turns IPlatformAccessibility.Active on.
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Interop.UiaIds;

namespace Gpx.Platform.Windows.Accessibility;

[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsAccessibility : IDisposable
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
    public int RootRequests { get; private set; }
    /// <summary>Elements disconnected because their node left the tree, since attach.</summary>
    public int ElementsDisconnected { get; private set; }
    /// <summary>Elements handed out for live nodes. Not a leak counter on a live desktop (OS-side UIA clients such as ctfmon may
    /// register elements at any time); tests use <see cref="IsRegistered"/> and <see cref="RegisteredOutsideTree"/>.</summary>
    internal int LiveElementCount { get { lock (_lock) return _elements.Count; } }
    internal bool IsRegistered(UiaElement element)
    {
        lock (_lock) return element.Id is { } id && _elements.TryGetValue(id, out var e) && ReferenceEquals(e, element);
    }
    /// <summary>Ids of registered elements whose node is not in the served tree (empty unless a registration leaked).</summary>
    internal List<string> RegisteredOutsideTree() { lock (_lock) return [.. _elements.Keys.Where(id => !_index.ContainsKey(id))]; }

    internal WindowsAccessibility(WindowsWindow native, IPlatformAccessibility source)
    {
        _native = native; _source = source;
        RootElement = new UiaElement(this, null, 0);
        Update(source.Tree);
        source.TreeChanged += OnTreeChanged;
    }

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

    /// <summary>UI thread, after every frame: serve core's current tree even without a TreeChanged. Core empties its tree silently
    /// when collection is switched off (Window.AccessibilityEndFrame), and a missed event must not leave removed nodes connected.</summary>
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
            // TextPattern can re-enter while UIA notifications are sent, before the next
            // RefreshText. Never serve a previous field's selection or its unmasked text.
            if (_text is { } snapshot && (tree.Focused < 0 || tree.Nodes[tree.Focused] is not { Role: AccessibilityRole.TextInput } field
                || field.Id != snapshot.NodeId || field.IsSecure != snapshot.Secure))
                _text = null;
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
        }
        foreach (var n in tree.Nodes)
        {
            var o = old.Find(n.Id);
            // Only a node with a property change gets an element: one per unchanged node would hand out providers nobody asked for.
            if (o is null || !RaisesPropertyChange(o, n)) continue;
            var el = Element(n.Id);
            if (o.Label != n.Label) RaiseString(el, UIA_NamePropertyId, o.Label, n.Label);
            if (o.IsSecure != n.IsSecure)
                Raise(el, UIA_IsPasswordPropertyId, Bool(o.IsSecure), Bool(n.IsSecure));
            if (o.Value != n.Value || o.IsSecure != n.IsSecure || o.ValueLength != n.ValueLength)
                RaiseString(el, UIA_ValueValuePropertyId, n.IsSecure && !o.IsSecure ? null : UiaElement.ExposedValue(o), UiaElement.ExposedValue(n));
            if (o.Toggled != n.Toggled && UiaElement.HasToggle(n)) Raise(el, UIA_ToggleToggleStatePropertyId, I4(ToggleState(o.Toggled)), I4(ToggleState(n.Toggled)));
            if (o.Disabled != n.Disabled) Raise(el, UIA_IsEnabledPropertyId, Bool(!o.Disabled), Bool(!n.Disabled));
            if (o.NumericValue != n.NumericValue && n.NumericValue is { } nv) Raise(el, UIA_RangeValueValuePropertyId, R8(o.NumericValue ?? 0), R8(nv));
            if (o.Expanded != n.Expanded && n.Expanded is { } ex)
                Raise(el, UIA_ExpandCollapseExpandCollapseStatePropertyId, I4(ExpandState(o.Expanded == true)), I4(ExpandState(ex)));
            if (UiaElement.OrientationType(o) != UiaElement.OrientationType(n))
                Raise(el, UIA_OrientationPropertyId, I4(UiaElement.OrientationType(o)), I4(UiaElement.OrientationType(n)));
            if (o.MultiSelectable != n.MultiSelectable)
                Raise(el, UIA_SelectionCanSelectMultiplePropertyId, Bool(o.MultiSelectable), Bool(n.MultiSelectable));
            if (UiaElement.SelectedState(o) != UiaElement.SelectedState(n) && UiaElement.SelectedState(n) is { } sel)
            {
                Raise(el, UIA_SelectionItemIsSelectedPropertyId, Bool(UiaElement.SelectedState(o) == true), Bool(sel));
                if (sel) UiaCore.UiaRaiseAutomationEvent(el.Borrow(UiaCom.Simple), UIA_SelectionItem_ElementSelectedEventId);
            }
        }
        string? oldFocus = old.Focused >= 0 ? old.Nodes[old.Focused].Id : null;
        string? newFocus = tree.Focused >= 0 ? tree.Nodes[tree.Focused].Id : null;
        if (newFocus is not null && newFocus != oldFocus)
            UiaCore.UiaRaiseAutomationEvent(Element(newFocus).Borrow(UiaCom.Simple), UIA_AutomationFocusChangedEventId);
    }

    /// <summary>True when ApplyTree raises at least one property-changed event for the node (the conditions above must match).</summary>
    internal static bool RaisesPropertyChange(AccessibilityNode o, AccessibilityNode n) =>
        o.Label != n.Label || o.Value != n.Value || o.IsSecure != n.IsSecure || o.ValueLength != n.ValueLength
        || (o.Toggled != n.Toggled && UiaElement.HasToggle(n)) || o.Disabled != n.Disabled
        || (o.NumericValue != n.NumericValue && n.NumericValue is not null) || (o.Expanded != n.Expanded && n.Expanded is not null)
        || UiaElement.OrientationType(o) != UiaElement.OrientationType(n)
        || o.MultiSelectable != n.MultiSelectable
        || (UiaElement.SelectedState(o) != UiaElement.SelectedState(n) && UiaElement.SelectedState(n) is not null);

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
        Raise(el, prop, o, n);
        OleAut32.VariantClear(&o); OleAut32.VariantClear(&n);
    }

    static void Raise(UiaElement el, int prop, VARIANT before, VARIANT after) =>
        UiaCore.UiaRaiseAutomationPropertyChangedEvent(el.Borrow(UiaCom.Simple), prop, before, after);
    static VARIANT I4(int x) => new() { vt = VARIANT.VT_I4, lVal = x };
    static VARIANT R8(double x) => new() { vt = VARIANT.VT_R8, dblVal = x };
    static VARIANT Bool(bool b) => new() { vt = VARIANT.VT_BOOL, boolVal = (short)(b ? -1 : 0) };
    static int ExpandState(bool expanded) => expanded ? ExpandCollapseState_Expanded : ExpandCollapseState_Collapsed;

    internal static int ToggleState(AccessibilityToggled? t) => t switch
    {
        AccessibilityToggled.True => ToggleState_On, AccessibilityToggled.Mixed => ToggleState_Indeterminate, _ => ToggleState_Off,
    };

    // ---- lookups for UiaElement (any thread; the tree snapshot is immutable) ------------------------------------------------
    /// <summary>The element for a node id. A node not in the served tree (removed meanwhile, or a stale id) gets a disconnected,
    /// unregistered element, so it can never linger connected.</summary>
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

    UiaElement? ElementOrNull(string? id) => id is null ? null : Element(id);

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
        return ElementOrNull(target);
    }

    /// <summary>Topmost (last painted) node whose bounds contain the window-logical point.</summary>
    internal UiaElement? HitTest(Point logical)
    {
        string? hit = null;
        lock (_lock)
            for (int i = _tree.Nodes.Count - 1; i >= 0 && hit is null; i--)
                if (_tree.Nodes[i].Bounds.Contains(logical)) hit = _tree.Nodes[i].Id;
        return ElementOrNull(hit);
    }

    /// <summary>Nearest ancestor that is a selection container (list, tab list, grid, table, menu, combo box).</summary>
    internal UiaElement? SelectionContainerOf(string id)
    {
        string? found = null;
        lock (_lock)
        {
            if (!_index.TryGetValue(id, out var i)) return null;
            if (ContainerIndex(i) is var c and >= 0) found = _tree.Nodes[c].Id;
        }
        return ElementOrNull(found);
    }

    static bool IsSelectionContainer(AccessibilityRole r) => r is AccessibilityRole.List or AccessibilityRole.TabList or AccessibilityRole.Grid
        or AccessibilityRole.Table or AccessibilityRole.Menu or AccessibilityRole.MenuBar or AccessibilityRole.ComboBox;

    /// <summary>Index of the nearest ancestor of node i matching the role test, or -1. Caller holds _lock.</summary>
    int Ancestor(int i, Func<AccessibilityRole, bool> role)
    {
        for (int p = _tree.Nodes[i].Parent; p >= 0; p = _tree.Nodes[p].Parent)
            if (role(_tree.Nodes[p].Role)) return p;
        return -1;
    }

    // Kit radios live under a Group. A plain Group must not hide a list or grid from its selectable descendants.
    int ContainerIndex(int i) => _tree.Nodes[i].Role == AccessibilityRole.RadioButton
        ? Ancestor(i, r => r == AccessibilityRole.Group || IsSelectionContainer(r))
        : Ancestor(i, IsSelectionContainer);
    int NearestGrid(int i) => Ancestor(i, r => r is AccessibilityRole.Grid or AccessibilityRole.Table);

    /// <summary>True when some node with a Selected state has this container as its nearest selection container.</summary>
    internal bool HasSelectableItems(string containerId)
    {
        lock (_lock)
        {
            if (!_index.TryGetValue(containerId, out var c)) return false;
            var role = _tree.Nodes[c].Role;
            if (role != AccessibilityRole.Group && !IsSelectionContainer(role)) return false;
            for (int i = 0; i < _tree.Nodes.Count; i++)
                if (UiaElement.SelectedState(_tree.Nodes[i]) is not null && ContainerIndex(i) == c) return true;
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
                if (UiaElement.SelectedState(_tree.Nodes[i]) == true && ContainerIndex(i) == c) ids.Add(_tree.Nodes[i].Id);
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

    /// <summary>The materialized cell at (row, column) of the grid, or null (virtualized or absent).</summary>
    internal UiaElement? GridCell(string gridId, int row, int column)
    {
        string? found = null;
        lock (_lock)
            for (int i = 0; i < _tree.Nodes.Count && found is null; i++)
                if (GridPositionAt(i) is { } p && p.GridId == gridId && p.Row == row && p.Column == column) found = _tree.Nodes[i].Id;
        return ElementOrNull(found);
    }

    // ---- text snapshot of the focused TextInput (TextPattern) -------------------------------------------------------------------
    sealed record TextSnapshot(string NodeId, string Text, int SelStart, int SelEnd, Bounds? SelectionBounds, bool Secure);
    volatile TextSnapshot? _text;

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
            // A secure field's snapshot holds one mask character per UTF-16 unit (the unit of the handler's selection and bounds),
            // never the handler's text: TextInput.Secure returns an IME's own marked text unmasked.
            bool secure = node.IsSecure || handler.IsSecure;
            if (secure) text = new string(UiaElement.SecureMask, HandlerText(handler)?.Length ?? 0);
            else if (node.Value is null) text = HandlerText(handler) ?? "";
            var sel = handler.SelectedTextRange(false);
            int s = Math.Clamp(sel?.Range.Start ?? text.Length, 0, text.Length), e = Math.Clamp(sel?.Range.End ?? s, s, text.Length);
            next = new TextSnapshot(node.Id, text, s, e, handler.BoundsForRange(new Utf16Range(s, e)), secure);
        }
        var prev = _text;
        _text = next;
        if (next is null || UiaCore.UiaClientsAreListening() == 0) return;
        var el = Element(next.NodeId).Borrow(UiaCom.Simple);
        bool sameNode = prev?.NodeId == next.NodeId;
        if (sameNode && prev!.Text != next.Text) UiaCore.UiaRaiseAutomationEvent(el, UIA_Text_TextChangedEventId);
        if (!sameNode || prev!.SelStart != next.SelStart || prev.SelEnd != next.SelEnd)
            UiaCore.UiaRaiseAutomationEvent(el, UIA_Text_TextSelectionChangedEventId);
    }

    static string? HandlerText(IPlatformInputHandler h)
    {
        try { return h.TextForRange(new Utf16Range(0, int.MaxValue), out _); } catch (Exception) { return null; }
    }

    /// <summary>Window-logical bounds to screen device pixels, and a screen point back to window-logical.</summary>
    internal UiaRect ToScreen(Bounds b)
    {
        var (ox, oy) = _native.ClientOriginOnScreen();
        float s = _native.ScaleFactor;
        return new UiaRect { left = ox + b.Left * s, top = oy + b.Top * s, width = b.Width * s, height = b.Height * s };
    }

    internal Point ToLogical(double x, double y)
    {
        var (ox, oy) = _native.ClientOriginOnScreen();
        float s = _native.ScaleFactor;
        return new Point((float)((x - ox) / s), (float)((y - oy) / s));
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
        // A move need not draw a frame. Use the current origin and DPI, just as fragment bounds do.
        return start == t.SelStart && end == t.SelEnd && t.SelectionBounds is { } bounds ? [ToScreen(bounds)] : [];
    }

    /// <summary>UTF-16 index under a screen point, measured by the focused field's input handler (UI thread only), else null.</summary>
    internal int? TextIndexAtScreenPoint(string id, double x, double y)
    {
        if (_text is not { } t || t.NodeId != id || !_native.PlatformDispatcher.IsMainThread || _native.InputHandler is not { } h) return null;
        return h.CharacterIndexForPoint(ToLogical(x, y));
    }

    internal UiaElement? Focused()
    {
        string? id;
        lock (_lock) id = _tree.Focused >= 0 ? _tree.Nodes[_tree.Focused].Id : null;
        return ElementOrNull(id);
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
        if (UiaCore.UiaClientsAreListening() != 0) UiaCore.UiaRaiseAutomationEvent(el.Borrow(UiaCom.Simple), UIA_Invoke_InvokedEventId);
    }

    /// <summary>ValuePattern.SetValue: focus the field, draw so its input handler is installed, then replace the whole text through
    /// the IME bridge typing uses. A null <paramref name="currentLength"/> (secure field) takes the length from the handler.</summary>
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
