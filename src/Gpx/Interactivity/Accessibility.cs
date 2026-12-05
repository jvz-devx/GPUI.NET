// Owner: agent C. Accessibility semantics on elements (PARITY-PLAN 3.4, C part). The builder shape follows upstream GPUI
// (gpui/src/elements/div.rs StatefulInteractiveElement::role/aria_*, on_a11y_action; gpui/src/_accessibility.rs): only elements
// with an id AND a role are reported; ids are stable across frames, so assistive technology sees the same node. Upstream uses
// AccessKit; Gpx exports its own tree (AccessibilityTree) that the platform layer (agent A: NSAccessibility) mirrors, and routes
// actions back through Window.PerformAccessibilityAction. Clean-room implementation.
namespace Gpx;

/// <summary>What kind of control an accessibility node is (subset of the common AX/UIA/ARIA roles).</summary>
public enum AccessibilityRole
{
    /// <summary>Push button.</summary>
    Button, CheckBox, Switch, RadioButton, TextInput, Label, StaticText, Heading, Link, Image, Group, List, ListItem,
    Grid, Row, Cell, ColumnHeader, Table, Menu, MenuBar, MenuItem, Dialog, AlertDialog, Tab, TabList, TabPanel, Slider,
    ProgressIndicator, ScrollArea, Toolbar, Tooltip, ComboBox, Canvas,
}

/// <summary>Tri-state toggle value (checkbox, switch).</summary>
public enum AccessibilityToggled { False, True, Mixed }

/// <summary>Actions an assistive technology can request.</summary>
public enum AccessibilityAction { Click, Focus, Increment, Decrement, ScrollIntoView, Expand, Collapse, ShowMenu }

/// <summary>Set of supported actions on a node.</summary>
[Flags]
public enum AccessibilityActions
{
    /// <summary>No actions.</summary>
    None = 0, Click = 1, Focus = 2, Increment = 4, Decrement = 8, ScrollIntoView = 16, Expand = 32, Collapse = 64, ShowMenu = 128,
}

/// <summary>Accessibility properties set with the <c>.Role(...)</c>/<c>.Aria*(...)</c> builders.</summary>
public sealed class AriaProperties
{
#pragma warning disable CS1591
    public AccessibilityRole? Role;
    public string? Label, Description, Value, Placeholder, KeyShortcuts, AuthorId;
    public AccessibilityToggled? Toggled;
    public bool? Selected, Expanded;
    public bool Disabled, ActiveDescendant;
    public double? NumericValue, MinValue, MaxValue, Step;
    public int? Level, PositionInSet, SizeOfSet, RowIndex, ColumnIndex, RowCount, ColumnCount;
#pragma warning restore CS1591
}

/// <summary>One node of the exported accessibility tree (window logical px bounds). Records compare by value, so two trees
/// can be diffed node by node.</summary>
public sealed record AccessibilityNode(
    int Index, int Parent, string Id, string? AuthorId, AccessibilityRole Role, string? Label, string? Description, string? Value,
    string? Placeholder, string? KeyShortcuts, AccessibilityToggled? Toggled, bool? Selected, bool? Expanded, bool Disabled,
    double? NumericValue, double? MinValue, double? MaxValue, double? Step, int? Level, int? PositionInSet, int? SizeOfSet,
    int? RowIndex, int? ColumnIndex, int? RowCount, int? ColumnCount, Bounds Bounds, bool Focused, AccessibilityActions Actions);

/// <summary>The accessibility tree of the last frame: nodes in paint order (parents before children; Parent = -1 at the top)
/// and the index of the focused node (-1: none).</summary>
public sealed record AccessibilityTree(IReadOnlyList<AccessibilityNode> Nodes, int Focused)
{
    /// <summary>The node with the GlobalElementId path, or null.</summary>
    public AccessibilityNode? Find(string id) { foreach (var n in Nodes) if (n.Id == id) return n; return null; }
    /// <summary>Children of a node in order.</summary>
    public IEnumerable<AccessibilityNode> ChildrenOf(int index) => Nodes.Where(n => n.Parent == index);
    /// <summary>True when both trees have equal nodes and focus.</summary>
    public bool SameAs(AccessibilityTree? other) => other is not null && Focused == other.Focused && Nodes.SequenceEqual(other.Nodes);
}

/// <summary>Accessibility builders (GPUI: role, aria_label, aria_*, on_a11y_action). The element also needs <c>.Id(...)</c>.</summary>
public static class AccessibilityExtensions
{
    static AriaProperties A(IInteractiveElement e) => e.Interactivity.Aria ??= new AriaProperties();
#pragma warning disable CS1591
    /// <summary>Sets the role. Elements without a role (or without an id) are not in the accessibility tree.</summary>
    public static T Role<T>(this T e, AccessibilityRole role) where T : IInteractiveElement { A(e).Role = role; return e; }
    /// <summary>The name read by screen readers ("Save").</summary>
    public static T AriaLabel<T>(this T e, string label) where T : IInteractiveElement { A(e).Label = label; return e; }
    /// <summary>Extra information read after the name, role and value.</summary>
    public static T AriaDescription<T>(this T e, string description) where T : IInteractiveElement { A(e).Description = description; return e; }
    /// <summary>String value (a text field's content).</summary>
    public static T AriaValue<T>(this T e, string value) where T : IInteractiveElement { A(e).Value = value; return e; }
    public static T AriaPlaceholder<T>(this T e, string placeholder) where T : IInteractiveElement { A(e).Placeholder = placeholder; return e; }
    /// <summary>Announced shortcut text ("cmd-s"); does not bind keys.</summary>
    public static T AriaKeyShortcuts<T>(this T e, string keys) where T : IInteractiveElement { A(e).KeyShortcuts = keys; return e; }
    /// <summary>Stable identifier visible to automation (AXIdentifier).</summary>
    public static T AccessibilityId<T>(this T e, string id) where T : IInteractiveElement { A(e).AuthorId = id; return e; }
    public static T AriaToggled<T>(this T e, AccessibilityToggled toggled) where T : IInteractiveElement { A(e).Toggled = toggled; return e; }
    public static T AriaToggled<T>(this T e, bool on) where T : IInteractiveElement { A(e).Toggled = on ? AccessibilityToggled.True : AccessibilityToggled.False; return e; }
    public static T AriaSelected<T>(this T e, bool selected) where T : IInteractiveElement { A(e).Selected = selected; return e; }
    public static T AriaExpanded<T>(this T e, bool expanded) where T : IInteractiveElement { A(e).Expanded = expanded; return e; }
    public static T AriaDisabled<T>(this T e, bool disabled = true) where T : IInteractiveElement { A(e).Disabled = disabled; return e; }
    /// <summary>Numeric value with optional range and step (sliders, steppers).</summary>
    public static T AriaNumericValue<T>(this T e, double value, double? min = null, double? max = null, double? step = null) where T : IInteractiveElement
    { var a = A(e); a.NumericValue = value; a.MinValue = min; a.MaxValue = max; a.Step = step; return e; }
    public static T AriaLevel<T>(this T e, int level) where T : IInteractiveElement { A(e).Level = level; return e; }
    public static T AriaPositionInSet<T>(this T e, int position, int size) where T : IInteractiveElement { var a = A(e); a.PositionInSet = position; a.SizeOfSet = size; return e; }
    public static T AriaGridPosition<T>(this T e, int? row = null, int? column = null) where T : IInteractiveElement { var a = A(e); a.RowIndex = row; a.ColumnIndex = column; return e; }
    public static T AriaGridSize<T>(this T e, int rows, int columns) where T : IInteractiveElement { var a = A(e); a.RowCount = rows; a.ColumnCount = columns; return e; }
    /// <summary>Report this element as focused while an ancestor holds keyboard focus (aria-activedescendant on the child).</summary>
    public static T AriaActiveDescendant<T>(this T e, bool active = true) where T : IInteractiveElement { A(e).ActiveDescendant = active; return e; }
    /// <summary>Handles an assistive-technology action (Increment on a slider, Expand on a disclosure...). Click and Focus work
    /// without this when the element has click listeners or a tracked focus handle.</summary>
    public static T OnAccessibilityAction<T>(this T e, AccessibilityAction action, Action<Window, App> handler) where T : IInteractiveElement
    { e.Interactivity.AccessibilityActionListeners.Add((action, handler)); return e; }
#pragma warning restore CS1591
}

public sealed partial class Interactivity
{
    /// <summary>Accessibility properties (null until a <c>.Role</c>/<c>.Aria*</c> builder is used).</summary>
    public AriaProperties? Aria;
    internal readonly List<(AccessibilityAction Action, Action<Window, App> Handler)> AccessibilityActionListeners = [];

    int RecordAccessibility(GlobalElementId? id, Bounds bounds, InteractiveElementState? state, Window window, App cx)
    {
        if (!window.AccessibilityActive || id is null || Aria is not { Role: { } role } a) return -1;
        var actions = AccessibilityActions.None;
        var key = id.ToString();
        if (ClickListeners.Count > 0 && !a.Disabled)
        {
            actions |= AccessibilityActions.Click;
            var clicks = ClickListeners.ToArray();
            window.OnAccessibilityAction(key, AccessibilityAction.Click, (w, app) =>
            {
                var e = new ClickEvent { Bounds = bounds, IsAccessibility = true };
                foreach (var l in clicks) l(e, w, app);
            });
        }
        var focusHandle = TrackedFocusHandle ?? state?.FocusHandle;
        if (focusHandle is { } fh)
        {
            actions |= AccessibilityActions.Focus;
            window.OnAccessibilityAction(key, AccessibilityAction.Focus, (w, app) => fh.Focus(w));
        }
        foreach (var (act, h) in AccessibilityActionListeners)
        {
            actions |= (AccessibilityActions)(1 << (int)act);
            window.OnAccessibilityAction(key, act, h);
        }
        bool focused = focusHandle?.IsFocused(window) ?? false;
        return window.AddAccessibilityNode(new AccessibilityNode(
            Index: 0, Parent: -1, Id: key, AuthorId: a.AuthorId, Role: role, Label: a.Label, Description: a.Description, Value: a.Value,
            Placeholder: a.Placeholder, KeyShortcuts: a.KeyShortcuts, Toggled: a.Toggled, Selected: a.Selected, Expanded: a.Expanded,
            Disabled: a.Disabled, NumericValue: a.NumericValue, MinValue: a.MinValue, MaxValue: a.MaxValue, Step: a.Step, Level: a.Level,
            PositionInSet: a.PositionInSet, SizeOfSet: a.SizeOfSet, RowIndex: a.RowIndex, ColumnIndex: a.ColumnIndex,
            RowCount: a.RowCount, ColumnCount: a.ColumnCount, Bounds: bounds, Focused: focused, Actions: actions),
            activeDescendant: a.ActiveDescendant);
    }
}

public sealed partial class Window
{
    bool _accessibilityActive;
    readonly List<AccessibilityNode> _a11yNext = [];
    readonly List<int> _a11yStack = [];
    readonly Dictionary<(string, AccessibilityAction), Action<Window, App>> _a11yActionsNext = [], _a11yActions = [];
    int _a11yFocusNext = -1, _a11yActiveDescNext = -1;
    AccessibilityTree _a11yTree = new([], -1);

    /// <summary>
    /// Turns accessibility tree collection on (the platform layer sets it when an assistive technology asks, tests set it
    /// directly). Off by default: no cost. The tree of each frame is in <see cref="AccessibilityTree"/>.
    /// </summary>
    public bool AccessibilityActive { get => _accessibilityActive; set { if (_accessibilityActive != value) { _accessibilityActive = value; Refresh(); } } }

    /// <summary>The accessibility tree of the last drawn frame (empty while <see cref="AccessibilityActive"/> is off).</summary>
    public AccessibilityTree AccessibilityTree => _a11yTree;

    /// <summary>Raised after a frame whose accessibility tree differs from the previous one (platform layer: post AX
    /// notifications).</summary>
    public event Action<Window, AccessibilityTree>? AccessibilityTreeChanged;

    internal int AddAccessibilityNode(AccessibilityNode node, bool activeDescendant)
    {
        int index = _a11yNext.Count;
        int parent = _a11yStack.Count > 0 ? _a11yStack[^1] : -1;
        _a11yNext.Add(node with { Index = index, Parent = parent });
        if (node.Focused) _a11yFocusNext = index;
        if (activeDescendant) _a11yActiveDescNext = index;
        return index;
    }

    internal void PushAccessibilityParent(int index) => _a11yStack.Add(index);
    internal void PopAccessibilityParent() { if (_a11yStack.Count > 0) _a11yStack.RemoveAt(_a11yStack.Count - 1); }
    internal void OnAccessibilityAction(string id, AccessibilityAction action, Action<Window, App> handler) => _a11yActionsNext[(id, action)] = handler;

    void AccessibilityBeginFrame()
    {
        _a11yNext.Clear(); _a11yStack.Clear(); _a11yActionsNext.Clear();
        _a11yFocusNext = -1; _a11yActiveDescNext = -1;
    }

    void AccessibilityEndFrame()
    {
        if (!_accessibilityActive) { if (_a11yTree.Nodes.Count > 0) _a11yTree = new([], -1); return; }
        int focused = _a11yFocusNext;
        // aria-activedescendant: honored only while a focused node is one of its ancestors (GPUI parity).
        if (_a11yActiveDescNext >= 0 && focused >= 0)
            for (int p = _a11yNext[_a11yActiveDescNext].Parent; p >= 0; p = _a11yNext[p].Parent)
                if (p == focused) { focused = _a11yActiveDescNext; break; }
        if (focused != _a11yFocusNext)
            for (int i = 0; i < _a11yNext.Count; i++) _a11yNext[i] = _a11yNext[i] with { Focused = i == focused };
        var tree = new AccessibilityTree(_a11yNext.ToArray(), focused);
        _a11yActions.Clear();
        foreach (var kv in _a11yActionsNext) _a11yActions[kv.Key] = kv.Value;
        bool changed = !tree.SameAs(_a11yTree);
        _a11yTree = tree;
        if (changed) AccessibilityTreeChanged?.Invoke(this, tree);
    }

    /// <summary>
    /// Performs an assistive-technology action on the node with this id (GlobalElementId path from <see cref="AccessibilityTree"/>).
    /// Click calls the element's click listeners (ClickEvent.IsAccessibility), Focus focuses its tracked handle, other actions
    /// call handlers from <c>.OnAccessibilityAction</c>. Returns false when the node or action does not exist.
    /// </summary>
    public bool PerformAccessibilityAction(string id, AccessibilityAction action, App cx)
    {
        if (!_a11yActions.TryGetValue((id, action), out var h)) return false;
        h(this, cx);
        Refresh();
        return true;
    }
}
