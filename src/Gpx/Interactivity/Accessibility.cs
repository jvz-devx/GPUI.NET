// Accessibility semantics on elements (PARITY-PLAN 3.4, C part). The builder shape follows upstream GPUI
// (gpui/src/elements/div.rs StatefulInteractiveElement::role/aria_*, on_a11y_action; gpui/src/_accessibility.rs): only elements
// with an id AND a role are reported; ids are stable across frames, so assistive technology sees the same node. Upstream uses
// AccessKit; Gpx exports its own tree (AccessibilityTree) that the platform layer mirrors, and routes
// actions back through Window.PerformAccessibilityAction.
namespace Gpx;

/// <summary>What kind of control an accessibility node is (subset of the common AX/UIA/ARIA roles).</summary>
public enum AccessibilityRole
{
    /// <summary>Push button.</summary>
    Button,
    /// <summary>Check box.</summary>
    CheckBox,
    /// <summary>On/off switch.</summary>
    Switch,
    /// <summary>Radio button.</summary>
    RadioButton,
    /// <summary>Editable text field.</summary>
    TextInput,
    /// <summary>Label for another control.</summary>
    Label,
    /// <summary>Read-only text.</summary>
    StaticText,
    /// <summary>Section heading (see AriaLevel).</summary>
    Heading,
    /// <summary>Hyperlink.</summary>
    Link,
    /// <summary>Image.</summary>
    Image,
    /// <summary>Generic group with a label.</summary>
    Group,
    /// <summary>List.</summary>
    List,
    /// <summary>Item of a List.</summary>
    ListItem,
    /// <summary>Interactive grid (data grid).</summary>
    Grid,
    /// <summary>Row of a Grid or Table.</summary>
    Row,
    /// <summary>Cell of a Row.</summary>
    Cell,
    /// <summary>Column header cell.</summary>
    ColumnHeader,
    /// <summary>Read-only table.</summary>
    Table,
    /// <summary>Menu.</summary>
    Menu,
    /// <summary>Menu bar.</summary>
    MenuBar,
    /// <summary>Menu item.</summary>
    MenuItem,
    /// <summary>Dialog.</summary>
    Dialog,
    /// <summary>Alert dialog.</summary>
    AlertDialog,
    /// <summary>Tab.</summary>
    Tab,
    /// <summary>Tab strip.</summary>
    TabList,
    /// <summary>Content of a tab.</summary>
    TabPanel,
    /// <summary>Slider (see AriaNumericValue).</summary>
    Slider,
    /// <summary>Progress indicator.</summary>
    ProgressIndicator,
    /// <summary>Scrollable region.</summary>
    ScrollArea,
    /// <summary>Toolbar.</summary>
    Toolbar,
    /// <summary>Tooltip.</summary>
    Tooltip,
    /// <summary>Combo box.</summary>
    ComboBox,
    /// <summary>Custom-drawn surface.</summary>
    Canvas,
}

/// <summary>Tri-state toggle value (checkbox, switch).</summary>
public enum AccessibilityToggled { /** <summary>Off.</summary> */ False, /** <summary>On.</summary> */ True, /** <summary>Partly on.</summary> */ Mixed }

/// <summary>Controls when assistive technology announces a live region's updates.</summary>
public enum AccessibilityLive
{
    /// <summary>Suppress live announcements for this region.</summary>
    Off,
    /// <summary>Announce updates when the reader is idle.</summary>
    Polite,
    /// <summary>Announce updates immediately.</summary>
    Assertive,
}

// A record compares its backing fields. Freeze caller-owned lists and compare their contents in order.
internal sealed class ControlIds : System.Collections.ObjectModel.ReadOnlyCollection<string>
{
    private ControlIds(IReadOnlyList<string> ids) : base(ids.ToArray()) { }
    internal static ControlIds? Freeze(IReadOnlyList<string>? ids) =>
        ids is null ? null : ids as ControlIds ?? new ControlIds(ids);

    public override bool Equals(object? obj) => obj is ControlIds ids && this.SequenceEqual(ids, StringComparer.Ordinal);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var id in this) hash.Add(id, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

/// <summary>Actions an assistive technology can request.</summary>
public enum AccessibilityAction
{
    /** <summary>Press/activate.</summary> */ Click, /** <summary>Move keyboard focus here.</summary> */ Focus,
    /** <summary>Increase the value.</summary> */ Increment, /** <summary>Decrease the value.</summary> */ Decrement,
    /** <summary>Scroll the element into view.</summary> */ ScrollIntoView, /** <summary>Expand.</summary> */ Expand,
    /** <summary>Collapse.</summary> */ Collapse, /** <summary>Open the context menu.</summary> */ ShowMenu,
}

/// <summary>Set of supported actions on a node.</summary>
[Flags]
public enum AccessibilityActions
{
    /** <summary>No actions.</summary> */ None = 0, /** <summary>Press.</summary> */ Click = 1, /** <summary>Focus.</summary> */ Focus = 2,
    /** <summary>Increase.</summary> */ Increment = 4, /** <summary>Decrease.</summary> */ Decrement = 8, /** <summary>Scroll into view.</summary> */ ScrollIntoView = 16,
    /** <summary>Expand.</summary> */ Expand = 32, /** <summary>Collapse.</summary> */ Collapse = 64, /** <summary>Context menu.</summary> */ ShowMenu = 128,
}

/// <summary>Accessibility properties set with the <c>.Role(...)</c>/<c>.Aria*(...)</c> builders.</summary>
public sealed class AriaProperties
{
    /// <summary>Role (null: not a node).</summary>
    public AccessibilityRole? Role;
    /// <summary>Name read by screen readers.</summary>
    public string? Label;
    /// <summary>Extra description.</summary>
    public string? Description;
    /// <summary>String value.</summary>
    public string? Value;
    /// <summary>Placeholder text of an empty field.</summary>
    public string? Placeholder;
    /// <summary>Announced shortcut text.</summary>
    public string? KeyShortcuts;
    /// <summary>Automation identifier (AXIdentifier).</summary>
    public string? AuthorId;
    /// <summary>Destination URI of the node's hyperlink.</summary>
    public string? Url;
    /// <summary>Ordered controlled target identifiers. Each matches an author ID first, then an element ID.</summary>
    public IReadOnlyList<string>? Controls;
    /// <summary>Live announcement priority. Null inherits the nearest ancestor's priority.</summary>
    public AccessibilityLive? Live;
    /// <summary>Toggle state (checkbox, switch).</summary>
    public AccessibilityToggled? Toggled;
    /// <summary>Selected state (list items, cells, tabs).</summary>
    public bool? Selected;
    /// <summary>Expanded state (disclosures, menus).</summary>
    public bool? Expanded;
    /// <summary>Not interactive.</summary>
    public bool Disabled;
    /// <summary>Reported as focused while an ancestor has keyboard focus.</summary>
    public bool ActiveDescendant;
    /// <summary>Reported as focused while this handle has keyboard focus, wherever the handle's element is (combobox / command
    /// palette: the query field keeps focus, the highlighted option is the active descendant). Set with
    /// <see cref="AccessibilityExtensions.AriaActiveDescendantFor{T}(T, FocusHandle, bool)"/>.</summary>
    public FocusHandle? ActiveDescendantFor;
    /// <summary>Numeric value.</summary>
    public double? NumericValue;
    /// <summary>Minimum of NumericValue.</summary>
    public double? MinValue;
    /// <summary>Maximum of NumericValue.</summary>
    public double? MaxValue;
    /// <summary>Step of NumericValue.</summary>
    public double? Step;
    /// <summary>Heading or tree level (1-based).</summary>
    public int? Level;
    /// <summary>1-based position in a set.</summary>
    public int? PositionInSet;
    /// <summary>Number of items in the set.</summary>
    public int? SizeOfSet;
    /// <summary>0-based row in a grid/table.</summary>
    public int? RowIndex;
    /// <summary>0-based column in a grid/table.</summary>
    public int? ColumnIndex;
    /// <summary>Rows in a grid/table.</summary>
    public int? RowCount;
    /// <summary>Columns in a grid/table.</summary>
    public int? ColumnCount;
    /// <summary>Secure (password) field: the exported node never carries <see cref="Value"/>; it reports
    /// <see cref="AccessibilityNode.IsSecure"/> and the value's length in graphemes (<see cref="AccessibilityNode.ValueLength"/>) instead.
    /// Set with <see cref="AccessibilityExtensions.AriaSecure{T}(T, bool)"/>.</summary>
    public bool Secure;
}

/// <summary>One node of the exported accessibility tree (window logical px bounds). Records compare by value, so two trees
/// can be diffed node by node.</summary>
public sealed record AccessibilityNode(
    int Index, int Parent, string Id, string? AuthorId, AccessibilityRole Role, string? Label, string? Description, string? Value,
    string? Placeholder, string? KeyShortcuts, AccessibilityToggled? Toggled, bool? Selected, bool? Expanded, bool Disabled,
    double? NumericValue, double? MinValue, double? MaxValue, double? Step, int? Level, int? PositionInSet, int? SizeOfSet,
    int? RowIndex, int? ColumnIndex, int? RowCount, int? ColumnCount, Bounds Bounds, bool Focused, AccessibilityActions Actions)
{
    /// <summary>Destination URI of the hyperlink, or null when unspecified.</summary>
    public string? Url { get; init; }
    readonly ControlIds? _controls;
    /// <summary>Ordered identifiers of controlled nodes. Each resolves by <see cref="AuthorId"/> first, then by <see cref="Id"/>.</summary>
    public IReadOnlyList<string>? Controls { get => _controls; init => _controls = ControlIds.Freeze(value); }
    /// <summary>Live announcement priority. Null inherits the nearest explicit ancestor setting, defaulting to off.</summary>
    public AccessibilityLive? Live { get; init; }
    /// <summary>Secure (password) field, set with <c>.AriaSecure()</c>: <see cref="Value"/> is always null and
    /// <see cref="ValueLength"/> gives the number of characters (graphemes). Platform bridges map it to the OS password role
    /// (NSSecureTextField, UIA IsPassword, AT-SPI password text); test tools redact by it.</summary>
    public bool IsSecure { get; init; }
    /// <summary>Length of a secure field's value in graphemes (one masked bullet each); null when the node is not secure or has no value.</summary>
    public int? ValueLength { get; init; }
}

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
    /// <summary>Sets the role. Elements without a role (or without an id) are not in the accessibility tree.</summary>
    public static T Role<T>(this T e, AccessibilityRole role) where T : IInteractiveElement { A(e).Role = role; return e; }
    /// <summary>The name read by screen readers ("Save").</summary>
    public static T AriaLabel<T>(this T e, string label) where T : IInteractiveElement { A(e).Label = label; return e; }
    /// <summary>Extra information read after the name, role and value.</summary>
    public static T AriaDescription<T>(this T e, string description) where T : IInteractiveElement { A(e).Description = description; return e; }
    /// <summary>String value (a text field's content). On a node marked <see cref="AriaSecure{T}(T, bool)"/> the value is never exported:
    /// only its length is.</summary>
    public static T AriaValue<T>(this T e, string value) where T : IInteractiveElement { A(e).Value = value; return e; }
    /// <summary>
    /// Marks the node as a secure (password) field. Its value never leaves the element: the exported <see cref="AccessibilityNode"/> has
    /// <c>Value = null</c>, <see cref="AccessibilityNode.IsSecure"/> = true and <see cref="AccessibilityNode.ValueLength"/> = the value's
    /// grapheme count. Kit/Components' <c>TextInput.Secure</c> sets it. (Upstream GPUI at the pinned revision has no accessibility
    /// tree; the name follows the other Aria* builders.)
    /// </summary>
    public static T AriaSecure<T>(this T e, bool secure = true) where T : IInteractiveElement { A(e).Secure = secure; return e; }
    /// <summary>Placeholder text announced for an empty field.</summary>
    public static T AriaPlaceholder<T>(this T e, string placeholder) where T : IInteractiveElement { A(e).Placeholder = placeholder; return e; }
    /// <summary>Announced shortcut text ("cmd-s"); does not bind keys.</summary>
    public static T AriaKeyShortcuts<T>(this T e, string keys) where T : IInteractiveElement { A(e).KeyShortcuts = keys; return e; }
    /// <summary>Stable identifier visible to automation (AXIdentifier).</summary>
    public static T AccessibilityId<T>(this T e, string id) where T : IInteractiveElement { A(e).AuthorId = id; return e; }
    /// <summary>Sets the destination URI exposed to assistive technology.</summary>
    public static T AriaUrl<T>(this T e, string url) where T : IInteractiveElement { A(e).Url = url; return e; }
    /// <summary>Sets the ordered targets controlled by this element. Each identifier matches a node's
    /// <see cref="AccessibilityNode.AuthorId"/> first, then its <see cref="AccessibilityNode.Id"/>.</summary>
    public static T AriaControls<T>(this T e, params string[] targetIds) where T : IInteractiveElement
    { A(e).Controls = ControlIds.Freeze(targetIds); return e; }
    /// <summary>Sets live announcement priority for this element and descendants that inherit it.</summary>
    public static T AriaLive<T>(this T e, AccessibilityLive live) where T : IInteractiveElement { A(e).Live = live; return e; }
    /// <summary>Toggle state (False/True/Mixed).</summary>
    public static T AriaToggled<T>(this T e, AccessibilityToggled toggled) where T : IInteractiveElement { A(e).Toggled = toggled; return e; }
    /// <summary>Toggle state on/off.</summary>
    public static T AriaToggled<T>(this T e, bool on) where T : IInteractiveElement { A(e).Toggled = on ? AccessibilityToggled.True : AccessibilityToggled.False; return e; }
    /// <summary>Selected state (list item, cell, tab).</summary>
    public static T AriaSelected<T>(this T e, bool selected) where T : IInteractiveElement { A(e).Selected = selected; return e; }
    /// <summary>Expanded state (disclosure, menu button, tree item).</summary>
    public static T AriaExpanded<T>(this T e, bool expanded) where T : IInteractiveElement { A(e).Expanded = expanded; return e; }
    /// <summary>Marks the element as disabled (AXEnabled = false); also removes the Click action.</summary>
    public static T AriaDisabled<T>(this T e, bool disabled = true) where T : IInteractiveElement { A(e).Disabled = disabled; return e; }
    /// <summary>Numeric value with optional range and step (sliders, steppers).</summary>
    public static T AriaNumericValue<T>(this T e, double value, double? min = null, double? max = null, double? step = null) where T : IInteractiveElement
    { var a = A(e); a.NumericValue = value; a.MinValue = min; a.MaxValue = max; a.Step = step; return e; }
    /// <summary>Heading or tree level (1-based).</summary>
    public static T AriaLevel<T>(this T e, int level) where T : IInteractiveElement { A(e).Level = level; return e; }
    /// <summary>1-based position and set size (list items, tabs, menu items).</summary>
    public static T AriaPositionInSet<T>(this T e, int position, int size) where T : IInteractiveElement { var a = A(e); a.PositionInSet = position; a.SizeOfSet = size; return e; }
    /// <summary>0-based row/column of a row or cell in a grid or table.</summary>
    public static T AriaGridPosition<T>(this T e, int? row = null, int? column = null) where T : IInteractiveElement { var a = A(e); a.RowIndex = row; a.ColumnIndex = column; return e; }
    /// <summary>Total rows and columns of a grid or table (including virtualized rows).</summary>
    public static T AriaGridSize<T>(this T e, int rows, int columns) where T : IInteractiveElement { var a = A(e); a.RowCount = rows; a.ColumnCount = columns; return e; }
    /// <summary>Report this element as focused while an ancestor holds keyboard focus (aria-activedescendant on the child).</summary>
    public static T AriaActiveDescendant<T>(this T e, bool active = true) where T : IInteractiveElement { A(e).ActiveDescendant = active; return e; }
    /// <summary>
    /// Report this element as focused while <paramref name="owner"/> has keyboard focus, even when the owner's element is not an
    /// ancestor (aria-activedescendant on a combobox input pointing at an option in a sibling list). With
    /// <paramref name="active"/> false the call clears it. When several elements claim the same frame, the last one painted wins.
    /// <code>row.Role(AccessibilityRole.ListItem).AriaSelected(i == highlight).AriaActiveDescendantFor(query.FocusHandle, i == highlight)</code>
    /// </summary>
    public static T AriaActiveDescendantFor<T>(this T e, FocusHandle owner, bool active = true) where T : IInteractiveElement
    { A(e).ActiveDescendantFor = active ? owner : null; return e; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnAccessibilityAction<T>(this T e, AccessibilityAction action, Func<Window, App, ValueTask> handler) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Handles an assistive-technology action (Increment on a slider, Expand on a disclosure...). Click and Focus work
    /// without this when the element has click listeners or a tracked focus handle.</summary>
    public static T OnAccessibilityAction<T>(this T e, AccessibilityAction action, Action<Window, App> handler) where T : IInteractiveElement
    { e.Interactivity.AccessibilityActionListeners.Add((action, handler)); return e; }
}

public sealed partial class Interactivity
{
    /// <summary>Accessibility properties (null until a <c>.Role</c>/<c>.Aria*</c> builder is used).</summary>
    public AriaProperties? Aria;
    internal readonly List<(AccessibilityAction Action, Action<Window, App> Handler)> AccessibilityActionListeners = [];

    int RecordAccessibility(GlobalElementId? id, Bounds bounds, InteractiveElementState? state, Window window, App cx)
    {
        if (!window.AccessibilityActive || Aria is not { Role: { } role } a) return -1;
        if (id is null)
        {
            window.WarnAccessibility($"{role} node{(a.Label is { } l ? $" \"{l}\"" : "")} dropped: the element has no id. Add .Id(\"some-name\") next to .Role(..) " +
                "(accessibility nodes need a stable id across frames).");
            return -1;
        }
        var actions = AccessibilityActions.None;
        var key = id.ToString();
        if (ClickListeners.Count > 0 && !a.Disabled)
        {
            actions |= AccessibilityActions.Click;
            window.OnAccessibilityAction(key, AccessibilityAction.Click, AccessibilityClick(ClickListeners.ToArray(), bounds));
        }
        var focusHandle = TrackedFocusHandle ?? state?.FocusHandle;
        if (focusHandle is { } fh)
        {
            actions |= AccessibilityActions.Focus;
            window.OnAccessibilityAction(key, AccessibilityAction.Focus, AccessibilityFocus(fh));
        }
        foreach (var (act, h) in AccessibilityActionListeners)
        {
            actions |= (AccessibilityActions)(1 << (int)act);
            window.OnAccessibilityAction(key, act, h);
        }
        bool focused = focusHandle?.IsFocused(window) ?? false;
        // Secure fields: the value stays inside the element; only its grapheme count is exported.
        string? value = a.Secure ? null : a.Value;
        int? valueLength = a.Secure ? (a.Value is { } sv ? System.Globalization.StringInfo.ParseCombiningCharacters(sv).Length : 0) : null;
        return window.AddAccessibilityNode(new AccessibilityNode(
            Index: 0, Parent: -1, Id: key, AuthorId: a.AuthorId, Role: role, Label: a.Label, Description: a.Description, Value: value,
            Placeholder: a.Placeholder, KeyShortcuts: a.KeyShortcuts, Toggled: a.Toggled, Selected: a.Selected, Expanded: a.Expanded,
            Disabled: a.Disabled, NumericValue: a.NumericValue, MinValue: a.MinValue, MaxValue: a.MaxValue, Step: a.Step, Level: a.Level,
            PositionInSet: a.PositionInSet, SizeOfSet: a.SizeOfSet, RowIndex: a.RowIndex, ColumnIndex: a.ColumnIndex,
            RowCount: a.RowCount, ColumnCount: a.ColumnCount, Bounds: bounds, Focused: focused, Actions: actions)
            { IsSecure = a.Secure, ValueLength = valueLength, Url = a.Url, Controls = a.Controls, Live = a.Live },
            activeDescendant: a.ActiveDescendant, activeDescendantFor: a.ActiveDescendantFor);
    }

    // The action closures are made here rather than in RecordAccessibility, which would otherwise allocate their captures on
    // every call, accessibility on or off.
    static Action<Window, App> AccessibilityClick(Action<ClickEvent, Window, App>[] clicks, Bounds bounds) => (w, app) =>
    {
        var e = new ClickEvent { Bounds = bounds, IsAccessibility = true };
        foreach (var l in clicks) l(e, w, app);
    };

    static Action<Window, App> AccessibilityFocus(FocusHandle focus) => (w, app) => focus.Focus(w);
}

public sealed partial class Window
{
    bool _accessibilityActive;
    readonly List<AccessibilityNode> _a11yNext = [];
    readonly List<int> _a11yStack = [];
    readonly Dictionary<(string, AccessibilityAction), Action<Window, App>> _a11yActionsNext = [], _a11yActions = [];
    int _a11yFocusNext = -1, _a11yActiveDescNext = -1;
    readonly List<(int Index, FocusHandle Owner)> _a11yActiveDescForNext = [];
    AccessibilityTree _a11yTree = new([], -1);
    IPlatformAccessibility? _platformA11y;
    /// <summary>The adapter handed to IPlatformWindow.Accessibility (set on the first frame).</summary>
    internal IPlatformAccessibility? PlatformAccessibility => _platformA11y;

    /// <summary>
    /// Turns accessibility tree collection on (the platform layer sets it when an assistive technology asks, tests set it
    /// directly). Off by default: no cost. The tree of each frame is in <see cref="AccessibilityTree"/>.
    /// </summary>
    public bool AccessibilityActive
    {
        get => _accessibilityActive;
        set
        {
            _core.CheckThread("Window.AccessibilityActive");
            if (IsClosed || _accessibilityActive == value) return;
            _accessibilityActive = value;
            if (!value) ClearAccessibilityActions();
            Refresh();
        }
    }

    readonly HashSet<string> _a11yWarned = [];
    readonly List<string> _a11yWarnings = [];
    /// <summary>
    /// Problems found while collecting the tree (for example a <c>.Role(..)</c> on an element without <c>.Id(..)</c>, which produces no
    /// node). Each distinct message is listed once per window and also written once to stderr as <c>[gpx] a11y: ...</c>.
    /// Only filled while <see cref="AccessibilityActive"/> is on.
    /// </summary>
    public IReadOnlyList<string> AccessibilityWarnings => _a11yWarnings;
    internal void WarnAccessibility(string message)
    {
        if (!_a11yWarned.Add(message)) return;
        _a11yWarnings.Add(message);
        Console.Error.WriteLine("[gpx] a11y: " + message);
    }

    /// <summary>The accessibility tree of the last drawn frame (empty while <see cref="AccessibilityActive"/> is off).</summary>
    public AccessibilityTree AccessibilityTree => _a11yTree;

    /// <summary>Raised after a frame whose accessibility tree differs from the previous one (platform layer: post AX
    /// notifications).</summary>
    public event Action<Window, AccessibilityTree>? AccessibilityTreeChanged
    {
        add { _core.CheckThread("Window.AccessibilityTreeChanged"); _accessibilityTreeChanged += value; }
        remove { _core.CheckThread("Window.AccessibilityTreeChanged"); _accessibilityTreeChanged -= value; }
    }

    Action<Window, AccessibilityTree>? _accessibilityTreeChanged;

    internal int AddAccessibilityNode(AccessibilityNode node, bool activeDescendant, FocusHandle? activeDescendantFor = null)
    {
        int index = _a11yNext.Count;
        int parent = _a11yStack.Count > 0 ? _a11yStack[^1] : -1;
        _a11yNext.Add(node with { Index = index, Parent = parent });
        if (node.Focused) _a11yFocusNext = index;
        if (activeDescendant) _a11yActiveDescNext = index;
        if (activeDescendantFor is not null) _a11yActiveDescForNext.Add((index, activeDescendantFor));
        return index;
    }

    internal void PushAccessibilityParent(int index) => _a11yStack.Add(index);
    internal void PopAccessibilityParent() { if (_a11yStack.Count > 0) _a11yStack.RemoveAt(_a11yStack.Count - 1); }
    internal void OnAccessibilityAction(string id, AccessibilityAction action, Action<Window, App> handler)
    {
        if (_accessibilityActive && !IsClosed) _a11yActionsNext[(id, action)] = handler;
    }

    void ClearAccessibilityActions()
    {
        _a11yActions.Clear();
        _a11yActionsNext.Clear();
    }

    void AccessibilityClose()
    {
        _accessibilityActive = false;
        ClearAccessibilityActions();
        _a11yNext.Clear();
        _a11yActiveDescForNext.Clear();
        _a11yTree = new([], -1);
        _accessibilityTreeChanged = null;
    }

    void AccessibilityBeginFrame()
    {
        _platformA11y ??= PlatformWindow.Accessibility = new WindowAccessibility(this, _core);
        _a11yNext.Clear(); _a11yStack.Clear(); _a11yActionsNext.Clear();
        _a11yFocusNext = -1; _a11yActiveDescNext = -1; _a11yActiveDescForNext.Clear();
    }

    void AccessibilityEndFrame()
    {
        if (!_accessibilityActive)
        {
            ClearAccessibilityActions();
            // Switching collection off empties the tree; tell the platform bridges so they disconnect the old nodes
            // (UIA providers, NSAccessibility elements, AT-SPI objects) instead of serving stale ones.
            if (_a11yTree.Nodes.Count > 0) { _a11yTree = new([], -1); _accessibilityTreeChanged?.Invoke(this, _a11yTree); }
            return;
        }
        int focused = _a11yFocusNext;
        // aria-activedescendant: honored only while a focused node is one of its ancestors (GPUI parity).
        if (_a11yActiveDescNext >= 0 && focused >= 0)
            for (int p = _a11yNext[_a11yActiveDescNext].Parent; p >= 0; p = _a11yNext[p].Parent)
                if (p == focused) { focused = _a11yActiveDescNext; break; }
        // AriaActiveDescendantFor(owner): honored while owner holds keyboard focus, wherever owner's element is (last claim wins).
        for (int i = _a11yActiveDescForNext.Count - 1; i >= 0; i--)
            if (_a11yActiveDescForNext[i].Owner.IsFocused(this)) { focused = _a11yActiveDescForNext[i].Index; break; }
        if (focused != _a11yFocusNext)
            for (int i = 0; i < _a11yNext.Count; i++) _a11yNext[i] = _a11yNext[i] with { Focused = i == focused };
        var tree = new AccessibilityTree(_a11yNext.ToArray(), focused);
        _a11yActions.Clear();
        foreach (var kv in _a11yActionsNext) _a11yActions[kv.Key] = kv.Value;
        bool changed = !tree.SameAs(_a11yTree);
        _a11yTree = tree;
        if (changed) _accessibilityTreeChanged?.Invoke(this, tree);
    }

    /// <summary>
    /// Performs an assistive-technology action on the node with this id (GlobalElementId path from <see cref="AccessibilityTree"/>).
    /// Click calls the element's click listeners (ClickEvent.IsAccessibility), Focus focuses its tracked handle, other actions
    /// call handlers from <c>.OnAccessibilityAction</c>. Returns false when the node or action does not exist.
    /// </summary>
    public bool PerformAccessibilityAction(string id, AccessibilityAction action, App cx)
    {
        _core.CheckThread("Window.PerformAccessibilityAction");
        CheckApp(cx);
        if (IsClosed || !_accessibilityActive || !_a11yActions.TryGetValue((id, action), out var h)) return false;
        h(this, cx);
        Refresh();
        return true;
    }
}

/// <summary>Adapter that hands a window's accessibility tree to the platform layer (<see cref="IPlatformWindow.Accessibility"/>).</summary>
internal sealed class WindowAccessibility : IPlatformAccessibility
{
    readonly Window _window;
    readonly AppCore _core;
    internal WindowAccessibility(Window window, AppCore core)
    {
        _window = window; _core = core;
        window.AccessibilityTreeChanged += (_, tree) => TreeChanged?.Invoke(tree);
    }
    public bool Active { get => _window.AccessibilityActive; set => _core.Batch(() => { _window.AccessibilityActive = value; }); }
    public AccessibilityTree Tree => _window.AccessibilityTree;
    public event Action<AccessibilityTree>? TreeChanged;
    public bool Perform(string nodeId, AccessibilityAction action) =>
        _core.Batch(() => !_window.IsClosed && _window.PerformAccessibilityAction(nodeId, action, _core.Root));
}
