// Accessibility semantics on elements. The builder shape follows upstream GPUI
// (gpui/src/elements/div.rs StatefulInteractiveElement::role/aria_*, on_a11y_action; gpui/src/_accessibility.rs): only elements
// with an id AND a role are reported; ids are stable across frames, so assistive technology sees the same node. Upstream uses
// AccessKit; Gpx exports its own tree (AccessibilityTree) that the platform layer mirrors, and routes
// actions back through Window.PerformAccessibilityAction.
namespace Gpx;

/// <summary>What kind of control an accessibility node is (subset of the common AX/UIA/ARIA roles).</summary>
public enum AccessibilityRole
{
    /** <summary>Push button.</summary> */ Button,
    /** <summary>Check box.</summary> */ CheckBox,
    /** <summary>On/off switch.</summary> */ Switch,
    /** <summary>Radio button.</summary> */ RadioButton,
    /** <summary>Editable text field.</summary> */ TextInput,
    /** <summary>Label for another control.</summary> */ Label,
    /** <summary>Read-only text.</summary> */ StaticText,
    /** <summary>Section heading (see AriaLevel).</summary> */ Heading,
    /** <summary>Hyperlink.</summary> */ Link,
    /** <summary>Image.</summary> */ Image,
    /** <summary>Generic group with a label.</summary> */ Group,
    /** <summary>List.</summary> */ List,
    /** <summary>Item of a List.</summary> */ ListItem,
    /** <summary>Interactive grid (data grid).</summary> */ Grid,
    /** <summary>Row of a Grid or Table.</summary> */ Row,
    /** <summary>Cell of a Row.</summary> */ Cell,
    /** <summary>Column header cell.</summary> */ ColumnHeader,
    /** <summary>Read-only table.</summary> */ Table,
    /** <summary>Menu.</summary> */ Menu,
    /** <summary>Menu bar.</summary> */ MenuBar,
    /** <summary>Menu item.</summary> */ MenuItem,
    /** <summary>Dialog.</summary> */ Dialog,
    /** <summary>Alert dialog.</summary> */ AlertDialog,
    /** <summary>Tab.</summary> */ Tab,
    /** <summary>Tab strip.</summary> */ TabList,
    /** <summary>Content of a tab.</summary> */ TabPanel,
    /** <summary>Slider (see AriaNumericValue).</summary> */ Slider,
    /** <summary>Progress indicator.</summary> */ ProgressIndicator,
    /** <summary>Scrollable region.</summary> */ ScrollArea,
    /** <summary>Toolbar.</summary> */ Toolbar,
    /** <summary>Tooltip.</summary> */ Tooltip,
    /** <summary>Combo box.</summary> */ ComboBox,
    /** <summary>Custom-drawn surface.</summary> */ Canvas,
    /** <summary>Number field with step up and down (WAI-ARIA spinbutton; see AriaNumericValue).</summary> */ SpinButton,
    /** <summary>Divider between sections; a splitter handle when focusable with a value (WAI-ARIA separator).</summary> */ Separator,
}

/// <summary>Which way a slider, scroll bar, separator or toolbar runs (aria-orientation).</summary>
public enum AccessibilityOrientation
{
    /** <summary>Left to right.</summary> */ Horizontal,
    /** <summary>Top to bottom.</summary> */ Vertical,
}

/// <summary>Tri-state toggle value (checkbox, switch).</summary>
public enum AccessibilityToggled { /** <summary>Off.</summary> */ False, /** <summary>On.</summary> */ True, /** <summary>Partly on.</summary> */ Mixed }

/// <summary>Controls when assistive technology announces a live region's updates.</summary>
public enum AccessibilityLive
{
    /** <summary>Suppress live announcements for this region.</summary> */ Off,
    /** <summary>Announce updates when the reader is idle.</summary> */ Polite,
    /** <summary>Announce updates immediately.</summary> */ Assertive,
}

// A record compares its backing fields. Freeze caller-owned lists and compare their contents in order.
internal sealed class ControlIds : System.Collections.ObjectModel.ReadOnlyCollection<string>
{
    readonly string[] _ids;
    private ControlIds(string[] ids) : base(ids) => _ids = ids;
    internal static ControlIds? Freeze(IReadOnlyList<string>? ids) =>
        ids is null ? null : ids as ControlIds ?? new ControlIds(ids.ToArray());

    /// <summary>True when <paramref name="ids"/> holds the same strings in the same order (ordinal), without allocating.</summary>
    internal bool SameIds(IReadOnlyList<string> ids)
    {
        if (ReferenceEquals(ids, this)) return true;
        if (ids.Count != _ids.Length) return false;
        for (int i = 0; i < _ids.Length; i++) if (!string.Equals(_ids[i], ids[i])) return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is ControlIds ids && SameIds(ids);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var id in _ids) hash.Add(id, StringComparer.Ordinal);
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

// Accessibility properties set with the .Role(...)/.Aria*(...) builders; AccessibilityNode documents each field.
// The fields list cells, rows and buttons set every frame stay inline; the rest live in a side object created on first set,
// since a grid builds a few hundred of these per frame.
internal sealed class AriaProperties
{
    public AccessibilityRole? Role;   // null: not a node
    public string? Label, Value;
    public bool? Selected;
    public bool Disabled, ActiveDescendant;
    public int? RowIndex, ColumnIndex;
    // Grid cells and list items usually have just one explicit action. Keep its handler
    // inline instead of allocating a list and a backing array for every visible cell.
    public Action<Window, App>? Click;
    public List<(AccessibilityAction Action, Action<Window, App> Handler)>? OtherActions;

    sealed class RareFields
    {
        public string? Description;
        public string? Placeholder;
        public string? KeyShortcuts;
        public string? AuthorId;
        public string? Url;
        public IReadOnlyList<string>? Controls;
        public AccessibilityLive? Live;
        public AccessibilityOrientation? Orientation;
        public AccessibilityToggled? Toggled;
        public bool? Expanded;
        public FocusHandle? ActiveDescendantFor;
        public double? NumericValue;
        public double? MinValue;
        public double? MaxValue;
        public double? Step;
        public int? Level;
        public int? PositionInSet;
        public int? SizeOfSet;
        public int? RowCount;
        public int? ColumnCount;
        public bool Secure;
        public bool MultiSelectable;
    }
    RareFields? _rare;
    RareFields Rare => _rare ??= new();

    // ActiveDescendantFor: reported as focused while this handle has keyboard focus, wherever its element is
    // (AriaActiveDescendantFor). Secure (password) field: the exported node never carries Value, only IsSecure and the
    // value's grapheme count.
    public string? Description { get => _rare?.Description; set { if (value is not null || _rare is not null) Rare.Description = value; } }
    public string? Placeholder { get => _rare?.Placeholder; set { if (value is not null || _rare is not null) Rare.Placeholder = value; } }
    public string? KeyShortcuts { get => _rare?.KeyShortcuts; set { if (value is not null || _rare is not null) Rare.KeyShortcuts = value; } }
    public string? AuthorId { get => _rare?.AuthorId; set { if (value is not null || _rare is not null) Rare.AuthorId = value; } }
    public string? Url { get => _rare?.Url; set { if (value is not null || _rare is not null) Rare.Url = value; } }
    public IReadOnlyList<string>? Controls { get => _rare?.Controls; set { if (value is not null || _rare is not null) Rare.Controls = value; } }
    public AccessibilityLive? Live { get => _rare?.Live; set { if (value is not null || _rare is not null) Rare.Live = value; } }
    public AccessibilityOrientation? Orientation { get => _rare?.Orientation; set { if (value is not null || _rare is not null) Rare.Orientation = value; } }
    public AccessibilityToggled? Toggled { get => _rare?.Toggled; set { if (value is not null || _rare is not null) Rare.Toggled = value; } }
    public bool? Expanded { get => _rare?.Expanded; set { if (value is not null || _rare is not null) Rare.Expanded = value; } }
    public FocusHandle? ActiveDescendantFor { get => _rare?.ActiveDescendantFor; set { if (value is not null || _rare is not null) Rare.ActiveDescendantFor = value; } }
    public double? NumericValue { get => _rare?.NumericValue; set { if (value is not null || _rare is not null) Rare.NumericValue = value; } }
    public double? MinValue { get => _rare?.MinValue; set { if (value is not null || _rare is not null) Rare.MinValue = value; } }
    public double? MaxValue { get => _rare?.MaxValue; set { if (value is not null || _rare is not null) Rare.MaxValue = value; } }
    public double? Step { get => _rare?.Step; set { if (value is not null || _rare is not null) Rare.Step = value; } }
    public int? Level { get => _rare?.Level; set { if (value is not null || _rare is not null) Rare.Level = value; } }
    public int? PositionInSet { get => _rare?.PositionInSet; set { if (value is not null || _rare is not null) Rare.PositionInSet = value; } }
    public int? SizeOfSet { get => _rare?.SizeOfSet; set { if (value is not null || _rare is not null) Rare.SizeOfSet = value; } }
    public int? RowCount { get => _rare?.RowCount; set { if (value is not null || _rare is not null) Rare.RowCount = value; } }
    public int? ColumnCount { get => _rare?.ColumnCount; set { if (value is not null || _rare is not null) Rare.ColumnCount = value; } }
    public bool Secure { get => _rare?.Secure ?? false; set { if (value || _rare is not null) Rare.Secure = value; } }
    public bool MultiSelectable { get => _rare?.MultiSelectable ?? false; set { if (value || _rare is not null) Rare.MultiSelectable = value; } }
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
    /// <summary>Which way the element runs, set with <c>.AriaOrientation(..)</c>; null when unset. Platform bridges report a
    /// Slider, ProgressIndicator or Separator without one as horizontal.</summary>
    public AccessibilityOrientation? Orientation { get; init; }
    /// <summary>A container whose items can be selected together, set with <c>.AriaMultiSelectable()</c> (aria-multiselectable):
    /// UIA CanSelectMultiple, the AT-SPI multiselectable state.</summary>
    public bool MultiSelectable { get; init; }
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
    public bool SameAs(AccessibilityTree? other) =>
        other is not null && Focused == other.Focused && (ReferenceEquals(Nodes, other.Nodes) || Nodes.SequenceEqual(other.Nodes));
}

/// <summary>Accessibility builders (GPUI: role, aria_label, aria_*, on_a11y_action). The element also needs <c>.Id(...)</c>.</summary>
public static class AccessibilityExtensions
{
    static AriaProperties A(IInteractiveElement e) => e.Interactivity.Aria ??= new AriaProperties();
    /// <summary>Sets the role. Elements without a role (or without an id) are not in the accessibility tree.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="role">The role assistive technology reports (button, list item, text field...).</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    /// <remarks>The accessibility tree is built only while the window's accessibility is active (an assistive technology or a
    /// test asked for it). A node with a role but no element id is dropped with a warning.</remarks>
    public static T Role<T>(this T e, AccessibilityRole role) where T : IInteractiveElement { A(e).Role = role; return e; }
    /// <summary>The name read by screen readers ("Save").</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="label">The accessible name; replaces one set earlier.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaLabel<T>(this T e, string label) where T : IInteractiveElement { A(e).Label = label; return e; }
    /// <summary>Extra information read after the name, role and value.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="description">The description; replaces one set earlier.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaDescription<T>(this T e, string description) where T : IInteractiveElement { A(e).Description = description; return e; }
    /// <summary>String value (a text field's content). On a node marked <see cref="AriaSecure{T}(T, bool)"/> the value is never exported:
    /// only its length is.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="value">The value as text.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaValue<T>(this T e, string value) where T : IInteractiveElement { A(e).Value = value; return e; }
    /// <summary>
    /// Marks the node as a secure (password) field. Its value never leaves the element: the exported <see cref="AccessibilityNode"/> has
    /// <c>Value = null</c>, <see cref="AccessibilityNode.IsSecure"/> = true and <see cref="AccessibilityNode.ValueLength"/> = the value's
    /// grapheme count. Kit/Components' <c>TextInput.Secure</c> sets it. (Upstream GPUI at the pinned revision has no accessibility
    /// tree; the name follows the other Aria* builders.)
    /// </summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="secure">True to mark the field secure; false clears it.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaSecure<T>(this T e, bool secure = true) where T : IInteractiveElement { A(e).Secure = secure; return e; }
    /// <summary>Placeholder text announced for an empty field.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="placeholder">The placeholder text.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaPlaceholder<T>(this T e, string placeholder) where T : IInteractiveElement { A(e).Placeholder = placeholder; return e; }
    /// <summary>Announced shortcut text ("cmd-s"); does not bind keys.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="keys">The shortcut as announced text, for example "cmd-s".</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaKeyShortcuts<T>(this T e, string keys) where T : IInteractiveElement { A(e).KeyShortcuts = keys; return e; }
    /// <summary>Stable identifier visible to automation (AXIdentifier).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="id">The identifier; also what <see cref="AriaControls{T}(T, string[])"/> targets match first.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AccessibilityId<T>(this T e, string id) where T : IInteractiveElement { A(e).AuthorId = id; return e; }
    /// <summary>Sets the destination URI exposed to assistive technology.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="url">The destination URI as text.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaUrl<T>(this T e, string url) where T : IInteractiveElement { A(e).Url = url; return e; }
    /// <summary>Sets the ordered targets controlled by this element. Each identifier matches a node's
    /// <see cref="AccessibilityNode.AuthorId"/> first, then its <see cref="AccessibilityNode.Id"/>.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="targetIds">The controlled nodes' identifiers, in order; the array is copied.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaControls<T>(this T e, params string[] targetIds) where T : IInteractiveElement
    { A(e).Controls = ControlIds.Freeze(targetIds); return e; }
    /// <summary>Sets live announcement priority for this element and descendants that inherit it.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="live">The announcement priority for changes inside this element.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaLive<T>(this T e, AccessibilityLive live) where T : IInteractiveElement { A(e).Live = live; return e; }
    /// <summary>Toggle state (False/True/Mixed).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="toggled">The toggle state.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaToggled<T>(this T e, AccessibilityToggled toggled) where T : IInteractiveElement { A(e).Toggled = toggled; return e; }
    /// <summary>Toggle state on/off.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="on">True reports <see cref="AccessibilityToggled.True"/>, false <see cref="AccessibilityToggled.False"/>.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaToggled<T>(this T e, bool on) where T : IInteractiveElement { A(e).Toggled = on ? AccessibilityToggled.True : AccessibilityToggled.False; return e; }
    /// <summary>Selected state (list item, cell, tab).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="selected">Whether the element is selected.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaSelected<T>(this T e, bool selected) where T : IInteractiveElement { A(e).Selected = selected; return e; }
    /// <summary>Expanded state (disclosure, menu button, tree item).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="expanded">Whether the element is expanded.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaExpanded<T>(this T e, bool expanded) where T : IInteractiveElement { A(e).Expanded = expanded; return e; }
    /// <summary>Which way the element runs (a vertical slider, a splitter handle between stacked panes).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="orientation">The orientation; replaces one set earlier.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaOrientation<T>(this T e, AccessibilityOrientation orientation) where T : IInteractiveElement { A(e).Orientation = orientation; return e; }
    /// <summary>Marks a list, grid or other selection container whose items can be selected together.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="multiSelectable">True when several items can be selected at once; false clears it.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaMultiSelectable<T>(this T e, bool multiSelectable = true) where T : IInteractiveElement { A(e).MultiSelectable = multiSelectable; return e; }
    /// <summary>Marks the element as disabled (AXEnabled = false); also removes the Click action.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="disabled">True to report the element disabled and drop its Click action; false clears it.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaDisabled<T>(this T e, bool disabled = true) where T : IInteractiveElement { A(e).Disabled = disabled; return e; }
    /// <summary>Numeric value with optional range and step (sliders, steppers).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="value">The current value.</param>
    /// <param name="min">The minimum, or null for none.</param>
    /// <param name="max">The maximum, or null for none.</param>
    /// <param name="step">The increment step, or null for none.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaNumericValue<T>(this T e, double value, double? min = null, double? max = null, double? step = null) where T : IInteractiveElement
    { var a = A(e); a.NumericValue = value; a.MinValue = min; a.MaxValue = max; a.Step = step; return e; }
    /// <summary>Heading or tree level (1-based).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="level">The 1-based level.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaLevel<T>(this T e, int level) where T : IInteractiveElement { A(e).Level = level; return e; }
    /// <summary>1-based position and set size (list items, tabs, menu items).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="position">The 1-based position in the set.</param>
    /// <param name="size">The number of items in the set.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaPositionInSet<T>(this T e, int position, int size) where T : IInteractiveElement { var a = A(e); a.PositionInSet = position; a.SizeOfSet = size; return e; }
    /// <summary>0-based row/column of a row or cell in a grid or table.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="row">The 0-based row index, or null when not a row or cell.</param>
    /// <param name="column">The 0-based column index, or null when not a cell.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaGridPosition<T>(this T e, int? row = null, int? column = null) where T : IInteractiveElement { var a = A(e); a.RowIndex = row; a.ColumnIndex = column; return e; }
    /// <summary>Total rows and columns of a grid or table (including virtualized rows).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="rows">The total row count.</param>
    /// <param name="columns">The total column count.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaGridSize<T>(this T e, int rows, int columns) where T : IInteractiveElement { var a = A(e); a.RowCount = rows; a.ColumnCount = columns; return e; }
    /// <summary>Report this element as focused while an ancestor holds keyboard focus (aria-activedescendant on the child).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="active">True to report this element focused while an ancestor has focus; false clears it.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaActiveDescendant<T>(this T e, bool active = true) where T : IInteractiveElement { A(e).ActiveDescendant = active; return e; }
    /// <summary>
    /// Report this element as focused while <paramref name="owner"/> has keyboard focus, even when the owner's element is not an
    /// ancestor (aria-activedescendant on a combobox input pointing at an option in a sibling list). With
    /// <paramref name="active"/> false the call clears it. When several elements claim the same frame, the last one painted wins.
    /// <code>row.Role(AccessibilityRole.ListItem).AriaSelected(i == highlight).AriaActiveDescendantFor(query.FocusHandle, i == highlight)</code>
    /// </summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="owner">The focus handle whose focus this element reports as its own.</param>
    /// <param name="active">True to claim it; false clears the claim.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T AriaActiveDescendantFor<T>(this T e, FocusHandle owner, bool active = true) where T : IInteractiveElement
    { A(e).ActiveDescendantFor = active ? owner : null; return e; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never), Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public static T OnAccessibilityAction<T>(this T e, AccessibilityAction action, Func<Window, App, ValueTask> handler) where T : IInteractiveElement => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Handles an assistive-technology action (Increment on a slider, Expand on a disclosure...). Click and Focus work
    /// without this when the element has click listeners or a tracked focus handle.</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="action">The action to handle; the node then advertises it.</param>
    /// <param name="handler">Called on the UI thread when assistive technology performs the action on this element's node.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T OnAccessibilityAction<T>(this T e, AccessibilityAction action, Action<Window, App> handler) where T : IInteractiveElement
    {
        var a = A(e);
        if (action == AccessibilityAction.Click) a.Click = handler;
        else (a.OtherActions ??= new(1)).Add((action, handler));
        return e;
    }
}

public sealed partial class Interactivity
{
    /// <summary>Accessibility properties and explicit actions, allocated on first use.</summary>
    internal AriaProperties? Aria;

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
        // Last frame's node for the same id path hands back its key string and built-in handlers, so neither is rebuilt.
        int previous = window.PreviousAccessibilityIndex(id);
        var key = window.AccessibilityKey(id, previous);
        AccessibilityClickAction? click = null;
        if (a.Click is { } customClick)
        {
            actions |= AccessibilityActions.Click;
            window.OnAccessibilityAction(key, AccessibilityAction.Click, customClick);
        }
        else if (_clickListeners is { Count: > 0 } clicks && !a.Disabled)
        {
            actions |= AccessibilityActions.Click;
            click = window.AccessibilityClickFor(previous, clicks, bounds);
            window.OnAccessibilityAction(key, AccessibilityAction.Click, click.Handler);
        }
        var focusHandle = TrackedFocusHandle ?? state?.FocusHandle;
        AccessibilityFocusAction? focus = null;
        if (focusHandle is { } fh)
        {
            actions |= AccessibilityActions.Focus;
            focus = window.AccessibilityFocusFor(previous, fh);
            window.OnAccessibilityAction(key, AccessibilityAction.Focus, focus.Handler);
        }
        foreach (var (act, h) in OrEmpty(a.OtherActions))
        {
            actions |= (AccessibilityActions)(1 << (int)act);
            window.OnAccessibilityAction(key, act, h);
        }
        bool focused = focusHandle?.IsFocused(window) ?? false;
        return window.AddAccessibilityNode(id, key, role, a, bounds, focused, actions, click, focus);
    }
}

// The built-in Click and Focus handlers of an accessibility node. Paint buffers keep handlers for cached-view replay, so a
// handler never changes after it is made; a frame whose inputs match last frame's reuses the object and its delegate.
internal sealed class AccessibilityClickAction
{
    readonly Action<ClickEvent, Window, App>[] _listeners;
    readonly Bounds _bounds;
    internal readonly Action<Window, App> Handler;

    internal AccessibilityClickAction(List<Action<ClickEvent, Window, App>> listeners, Bounds bounds)
    {
        _listeners = listeners.ToArray();
        _bounds = bounds;
        Handler = Invoke;
    }

    /// <summary>The same listener objects in the same order and bit-identical bounds: both handlers do the same thing.</summary>
    internal bool Matches(List<Action<ClickEvent, Window, App>> listeners, Bounds bounds)
    {
        if (listeners.Count != _listeners.Length || !AccessibilityValues.SameBits(_bounds, bounds)) return false;
        for (int i = 0; i < _listeners.Length; i++) if (!ReferenceEquals(_listeners[i], listeners[i])) return false;
        return true;
    }

    void Invoke(Window w, App app)
    {
        var e = new ClickEvent { Bounds = _bounds, IsAccessibility = true };
        foreach (var l in _listeners) l(e, w, app);
    }
}

internal sealed class AccessibilityFocusAction
{
    internal readonly FocusHandle Focus;
    internal readonly Action<Window, App> Handler;

    internal AccessibilityFocusAction(FocusHandle focus)
    {
        Focus = focus;
        Handler = Invoke;
    }

    void Invoke(Window w, App app) => Focus.Focus(w);
}

// Every backing field of an AccessibilityNode, so this frame's values can be checked against last frame's node before any node
// is allocated. Strings compare ordinally, floating-point values by their bits and Controls by content: a match is the same
// node in every observable way, which record equality alone does not promise (it treats -0 and 0 as equal).
internal readonly struct AccessibilityValues
{
    readonly int Index, Parent;
    readonly string Id;
    readonly string? AuthorId, Label, Description, Value, Placeholder, KeyShortcuts, Url;
    readonly AccessibilityRole Role;
    readonly AccessibilityToggled? Toggled;
    readonly bool? Selected, Expanded;
    readonly bool Disabled, Focused, IsSecure, MultiSelectable;
    readonly double? NumericValue, MinValue, MaxValue, Step;
    readonly int? Level, PositionInSet, SizeOfSet, RowIndex, ColumnIndex, RowCount, ColumnCount, ValueLength;
    readonly Bounds Bounds;
    readonly AccessibilityActions Actions;
    readonly IReadOnlyList<string>? Controls;
    readonly AccessibilityLive? Live;
    readonly AccessibilityOrientation? Orientation;

    internal AccessibilityValues(int index, int parent, string id, AccessibilityRole role, AriaProperties a, Bounds bounds, bool focused,
        AccessibilityActions actions)
    {
        Index = index; Parent = parent; Id = id; AuthorId = a.AuthorId; Role = role; Label = a.Label; Description = a.Description;
        // Secure fields: the value stays inside the element; only its grapheme count is exported.
        Value = a.Secure ? null : a.Value;
        Placeholder = a.Placeholder; KeyShortcuts = a.KeyShortcuts; Toggled = a.Toggled; Selected = a.Selected; Expanded = a.Expanded;
        Disabled = a.Disabled; NumericValue = a.NumericValue; MinValue = a.MinValue; MaxValue = a.MaxValue; Step = a.Step;
        Level = a.Level; PositionInSet = a.PositionInSet; SizeOfSet = a.SizeOfSet; RowIndex = a.RowIndex; ColumnIndex = a.ColumnIndex;
        RowCount = a.RowCount; ColumnCount = a.ColumnCount; Bounds = bounds; Focused = focused; Actions = actions;
        Url = a.Url; Controls = a.Controls; Live = a.Live; IsSecure = a.Secure; Orientation = a.Orientation; MultiSelectable = a.MultiSelectable;
        ValueLength = a.Secure ? (a.Value is { } sv ? GraphemeCount(sv) : 0) : null;
    }

    /// <summary>The values of <paramref name="n"/> with <paramref name="focused"/> as its focus.</summary>
    internal AccessibilityValues(AccessibilityNode n, bool focused)
    {
        Index = n.Index; Parent = n.Parent; Id = n.Id; AuthorId = n.AuthorId; Role = n.Role; Label = n.Label; Description = n.Description;
        Value = n.Value; Placeholder = n.Placeholder; KeyShortcuts = n.KeyShortcuts; Toggled = n.Toggled; Selected = n.Selected;
        Expanded = n.Expanded; Disabled = n.Disabled; NumericValue = n.NumericValue; MinValue = n.MinValue; MaxValue = n.MaxValue;
        Step = n.Step; Level = n.Level; PositionInSet = n.PositionInSet; SizeOfSet = n.SizeOfSet; RowIndex = n.RowIndex;
        ColumnIndex = n.ColumnIndex; RowCount = n.RowCount; ColumnCount = n.ColumnCount; Bounds = n.Bounds; Focused = focused;
        Actions = n.Actions; Url = n.Url; Controls = n.Controls; Live = n.Live; IsSecure = n.IsSecure; ValueLength = n.ValueLength;
        Orientation = n.Orientation; MultiSelectable = n.MultiSelectable;
    }

    /// <summary>True when <paramref name="p"/> carries exactly these values, so it can stand in for a new node.</summary>
    internal bool Matches(AccessibilityNode p) =>
        p.Index == Index && p.Parent == Parent && p.Role == Role && p.Focused == Focused && p.Actions == Actions
        && p.Disabled == Disabled && p.IsSecure == IsSecure && p.ValueLength == ValueLength && SameBits(p.Bounds, Bounds)
        && p.Toggled == Toggled && p.Selected == Selected && p.Expanded == Expanded && p.Live == Live
        && p.Orientation == Orientation && p.MultiSelectable == MultiSelectable
        && p.Level == Level && p.PositionInSet == PositionInSet && p.SizeOfSet == SizeOfSet && p.RowIndex == RowIndex
        && p.ColumnIndex == ColumnIndex && p.RowCount == RowCount && p.ColumnCount == ColumnCount
        && SameBits(p.NumericValue, NumericValue) && SameBits(p.MinValue, MinValue) && SameBits(p.MaxValue, MaxValue) && SameBits(p.Step, Step)
        && string.Equals(p.Id, Id) && string.Equals(p.AuthorId, AuthorId) && string.Equals(p.Label, Label)
        && string.Equals(p.Description, Description) && string.Equals(p.Value, Value) && string.Equals(p.Placeholder, Placeholder)
        && string.Equals(p.KeyShortcuts, KeyShortcuts) && string.Equals(p.Url, Url) && SameControls(p.Controls, Controls);

    internal AccessibilityNode ToNode() => new(
        Index: Index, Parent: Parent, Id: Id, AuthorId: AuthorId, Role: Role, Label: Label, Description: Description, Value: Value,
        Placeholder: Placeholder, KeyShortcuts: KeyShortcuts, Toggled: Toggled, Selected: Selected, Expanded: Expanded,
        Disabled: Disabled, NumericValue: NumericValue, MinValue: MinValue, MaxValue: MaxValue, Step: Step, Level: Level,
        PositionInSet: PositionInSet, SizeOfSet: SizeOfSet, RowIndex: RowIndex, ColumnIndex: ColumnIndex,
        RowCount: RowCount, ColumnCount: ColumnCount, Bounds: Bounds, Focused: Focused, Actions: Actions)
        { IsSecure = IsSecure, ValueLength = ValueLength, Url = Url, Controls = Controls, Live = Live, Orientation = Orientation,
          MultiSelectable = MultiSelectable };

    /// <summary>StringInfo.ParseCombiningCharacters(s).Length (extended grapheme clusters) without allocating the index array.</summary>
    internal static int GraphemeCount(string s)
    {
        int count = 0;
        for (var rest = s.AsSpan(); !rest.IsEmpty; rest = rest[System.Globalization.StringInfo.GetNextTextElementLength(rest)..]) count++;
        return count;
    }

    internal static bool SameBits(Bounds a, Bounds b) =>
        BitConverter.SingleToInt32Bits(a.Origin.X) == BitConverter.SingleToInt32Bits(b.Origin.X)
        && BitConverter.SingleToInt32Bits(a.Origin.Y) == BitConverter.SingleToInt32Bits(b.Origin.Y)
        && BitConverter.SingleToInt32Bits(a.Size.Width) == BitConverter.SingleToInt32Bits(b.Size.Width)
        && BitConverter.SingleToInt32Bits(a.Size.Height) == BitConverter.SingleToInt32Bits(b.Size.Height);

    static bool SameBits(double? a, double? b) =>
        a.HasValue == b.HasValue && BitConverter.DoubleToInt64Bits(a.GetValueOrDefault()) == BitConverter.DoubleToInt64Bits(b.GetValueOrDefault());

    // A node's Controls is always a frozen ControlIds; the other side may be a caller-owned list, compared by content each time.
    static bool SameControls(IReadOnlyList<string>? frozen, IReadOnlyList<string>? ids) =>
        frozen is null ? ids is null : ids is not null && ((ControlIds)frozen).SameIds(ids);
}

public sealed partial class Window
{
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
    IPlatformAccessibility? _platformA11y;
    /// <summary>The adapter handed to IWindowAccessibility.Accessibility (set on the first frame).</summary>
    internal IPlatformAccessibility? PlatformAccessibility => _platformA11y;

    readonly struct AccessibilitySlot(GlobalElementId id, AccessibilityClickAction? click, AccessibilityFocusAction? focus)
    {
        public readonly GlobalElementId? Id = id;
        public readonly AccessibilityClickAction? Click = click;
        public readonly AccessibilityFocusAction? Focus = focus;
    }

    /// <summary>
    /// Turns accessibility tree collection on (the platform layer sets it when an assistive technology asks, tests set it
    /// directly). Off by default: no cost. The tree of each frame is in <see cref="AccessibilityTree"/>.
    /// </summary>
    /// <value>True while trees are collected. Setting it on a closed window, or to its current value, does nothing; otherwise the
    /// window redraws, and turning it off drops the action handlers.</value>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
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

    /// <summary>The accessibility tree of the last drawn frame (empty while <see cref="AccessibilityActive"/> is off). A frame whose
    /// nodes and focus are all unchanged keeps the same instance.</summary>
    public AccessibilityTree AccessibilityTree => _a11yTree;

    /// <summary>Raised after a frame whose accessibility tree differs from the previous one (platform layer: post AX
    /// notifications).</summary>
    /// <exception cref="InvalidOperationException">A handler is added or removed off the UI thread.</exception>
    /// <remarks>Handlers run on the UI thread at the end of a drawn frame. The first frame after <see cref="AccessibilityActive"/>
    /// is turned off raises it once with an empty tree when the previous tree had nodes.</remarks>
    public event Action<Window, AccessibilityTree>? AccessibilityTreeChanged
    {
        add { _core.CheckThread("Window.AccessibilityTreeChanged"); _accessibilityTreeChanged += value; }
        remove { _core.CheckThread("Window.AccessibilityTreeChanged"); _accessibilityTreeChanged -= value; }
    }

    Action<Window, AccessibilityTree>? _accessibilityTreeChanged;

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

    void AccessibilityClose()
    {
        _accessibilityActive = false;
        ClearAccessibilityActions();
        ReleaseAccessibilityStorage();
        _a11yNodes = [];
        _a11yTree = new(_a11yNodes, -1);
        _accessibilityTreeChanged = null;
    }

    void AccessibilityBeginFrame()
    {
        if (_platformA11y is null)
        {
            // Headless clients still need the adapter even without an OS bridge.
            var adapter = new WindowAccessibility(this, _core);
            if (PlatformWindow is IWindowAccessibility host) host.Accessibility = adapter;
            _platformA11y = adapter;
        }
        _a11yNext.Clear(); _a11yStack.Clear(); _a11yActionsNext.Clear();
        _a11yFocusNext = -1; _a11yActiveDescNext = -1; _a11yActiveDescForNext.Clear();
        // A frame that never reached AccessibilityEndFrame leaves its slots and index behind.
        if (_a11ySlotsNextUsed > 0) { Array.Clear(_a11ySlotsNext, 0, _a11ySlotsNextUsed); _a11ySlotsNextUsed = 0; }
        if (_a11yPreviousIndexBuilt) { _a11yPreviousIndex.Clear(); _a11yPreviousIndexBuilt = false; }
    }

    void AccessibilityEndFrame()
    {
        if (!_accessibilityActive)
        {
            ClearAccessibilityActions();
            if (_a11ySlots.Length > 0 || _a11ySlotsNext.Length > 0) ReleaseAccessibilityStorage();
            // Switching collection off empties the tree; tell the platform bridges so they disconnect the old nodes
            // (UIA providers, NSAccessibility elements, AT-SPI objects) instead of serving stale ones.
            if (_a11yTree.Nodes.Count > 0) { _a11yNodes = []; _a11yTree = new(_a11yNodes, -1); _accessibilityTreeChanged?.Invoke(this, _a11yTree); }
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
        if (changed) _accessibilityTreeChanged?.Invoke(this, _a11yTree);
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

    /// <summary>
    /// Performs an assistive-technology action on the node with this id (GlobalElementId path from <see cref="AccessibilityTree"/>).
    /// Click calls the element's click listeners (ClickEvent.IsAccessibility), Focus focuses its tracked handle, other actions
    /// call handlers from <c>.OnAccessibilityAction</c>. Returns false when the node or action does not exist.
    /// </summary>
    /// <param name="id">The node's GlobalElementId path, as in <see cref="AccessibilityTree"/> of the last drawn frame.</param>
    /// <param name="action">The action to perform.</param>
    /// <param name="cx">The application that opened this window.</param>
    /// <returns>True when a handler ran; false when the window is closed, <see cref="AccessibilityActive"/> is off, or the last
    /// frame has no such node or action.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    /// <remarks>The handler runs synchronously and its exceptions propagate; the window redraws after it returns.</remarks>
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

/// <summary>Adapter that hands a window's accessibility tree to the platform layer (<see cref="IWindowAccessibility.Accessibility"/>).</summary>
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
