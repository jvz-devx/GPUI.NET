// AT-SPI2 protocol constants and the Gpx → AT-SPI mapping. Names, numbers and signatures come from the AT-SPI2 D-Bus
// interface descriptions (at-spi2-core xml/*.xml: Accessible, Component, Action, Text, Value, Selection, Table, TableCell, Socket,
// Application, Event) and the role/state enumerations (atspi-constants: AtspiRole, AtspiStateType). It uses no code from
// at-spi2-core, at-spi2-atk or AccessKit. Pure managed code, runs on every OS (tested on macOS against a fake bus).
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux.Accessibility;

/// <summary>Well-known names, paths, interfaces and error names of AT-SPI2.</summary>
internal static class Atspi
{
    // Session bus: the accessibility bus launcher (at-spi-bus-launcher).
    public const string BusName = "org.a11y.Bus", BusPath = "/org/a11y/bus", BusInterface = "org.a11y.Bus", StatusInterface = "org.a11y.Status";
    // Accessibility bus: the registry (at-spi2-registryd) and our objects.
    public const string Registry = "org.a11y.atspi.Registry";
    public const string AccessiblePrefix = "/org/a11y/atspi/accessible";
    public const string CachePath = "/org/a11y/atspi/cache", ICache = "org.a11y.atspi.Cache";
    public const string CacheItem = "((so)(so)(so)iiassusau)";
    public const string IHyperlink = "org.a11y.atspi.Hyperlink";
    public const uint ControllerFor = 3;
    public const string IEditableText = "org.a11y.atspi.EditableText";
    public const string RootPath = "/org/a11y/atspi/accessible/root";
    public const string NullPath = "/org/a11y/atspi/null";
    public const string IAccessible = "org.a11y.atspi.Accessible", IApplication = "org.a11y.atspi.Application", IComponent = "org.a11y.atspi.Component",
        IAction = "org.a11y.atspi.Action", IText = "org.a11y.atspi.Text", IValue = "org.a11y.atspi.Value", ISelection = "org.a11y.atspi.Selection",
        ITable = "org.a11y.atspi.Table", ITableCell = "org.a11y.atspi.TableCell", ISocket = "org.a11y.atspi.Socket";
    public const string EventObject = "org.a11y.atspi.Event.Object", EventWindow = "org.a11y.atspi.Event.Window", EventFocus = "org.a11y.atspi.Event.Focus";
    public const string Properties = "org.freedesktop.DBus.Properties", Introspectable = "org.freedesktop.DBus.Introspectable";
    /// <summary>Body of every AT-SPI event signal: detail, detail1, detail2, any_data, properties.</summary>
    public const string EventSignature = "siiva{sv}";
    public const string ErrorInvalidArgs = "org.freedesktop.DBus.Error.InvalidArgs", ErrorUnknownProperty = "org.freedesktop.DBus.Error.UnknownProperty",
        ErrorUnknownInterface = "org.freedesktop.DBus.Error.UnknownInterface", ErrorPropertyReadOnly = "org.freedesktop.DBus.Error.PropertyReadOnly";
    /// <summary>AtspiVersion reported by org.a11y.atspi.Application (the protocol revision at-spi2-atk and AccessKit report).</summary>
    public const string ProtocolVersion = "2.1";

    /// <summary>An object reference (so): bus name + path.</summary>
    public static object[] Ref(string bus, string path) => [bus, new ObjectPath(path)];
    /// <summary>The null reference: empty bus name, /org/a11y/atspi/null.</summary>
    public static object[] Null => ["", new ObjectPath(NullPath)];

    /// <summary>A reply whose body is one value. CreateReply takes params object[], so a lone struct or array value (object[], string[])
    /// would otherwise be spread into several body values.</summary>
    internal static DBusMessage Reply(DBusMessage call, string signature, object value) => call.CreateReply(signature, new object[] { value });
}

/// <summary>AtspiRole values (atspi-constants.h order; only the ones Gpx uses are named).</summary>
internal enum AtspiRole : uint
{
    Invalid = 0, Alert = 2, Canvas = 6, CheckBox = 7, CheckMenuItem = 8, ColumnHeader = 10, ComboBox = 11, Dialog = 16, Frame = 23, Image = 27,
    Label = 29, List = 31, ListItem = 32, Menu = 33, MenuBar = 34, MenuItem = 35, PageTab = 37, PageTabList = 38, Panel = 39, ProgressBar = 42,
    PushButton = 43, RadioButton = 44, ScrollPane = 49, Separator = 50, Slider = 51, SpinButton = 52, Table = 55, TableCell = 56, ToggleButton = 62, ToolBar = 63, ToolTip = 64,
    PasswordText = 40, Application = 75, Entry = 79, Heading = 83, Link = 88, TableRow = 90,
}

/// <summary>AtspiStateType bit numbers (state sets travel as two uint32 words: bits 0-31, then 32-63).</summary>
internal enum AtspiState
{
    Invalid = 0, Active = 1, Armed = 2, Busy = 3, Checked = 4, Collapsed = 5, Defunct = 6, Editable = 7, Enabled = 8, Expandable = 9, Expanded = 10,
    Focusable = 11, Focused = 12, HasTooltip = 13, Horizontal = 14, Iconified = 15, Modal = 16, MultiLine = 17, Multiselectable = 18, Opaque = 19,
    Pressed = 20, Resizable = 21, Selectable = 22, Selected = 23, Sensitive = 24, Showing = 25, SingleLine = 26, Stale = 27, Transient = 28,
    Vertical = 29, Visible = 30, ManagesDescendants = 31, Indeterminate = 32, Required = 33, Truncated = 34, Animated = 35, InvalidEntry = 36,
    SupportsAutocompletion = 37, SelectableText = 38, IsDefault = 39, Visited = 40, Checkable = 41, HasPopup = 42, ReadOnly = 43,
}

/// <summary>AtspiCoordType.</summary>
internal enum AtspiCoord : uint { Screen = 0, Window = 1, Parent = 2 }

/// <summary>A set of AtspiState bits.</summary>
internal readonly record struct AtspiStateSet(ulong Bits)
{
    public bool Has(AtspiState s) => (Bits & (1UL << (int)s)) != 0;
    public AtspiStateSet With(AtspiState s) => new(Bits | (1UL << (int)s));
    /// <summary>The wire form 'au': [bits 0-31, bits 32-63].</summary>
    public uint[] ToWire() => [(uint)(Bits & 0xffffffff), (uint)(Bits >> 32)];
    public static AtspiStateSet Of(params ReadOnlySpan<AtspiState> states)
    {
        var set = new AtspiStateSet();
        foreach (var state in states) set = set.With(state);
        return set;
    }
    public IEnumerable<AtspiState> States() { for (int i = 1; i < 64; i++) if ((Bits & (1UL << i)) != 0) yield return (AtspiState)i; }
}

/// <summary>Gpx accessibility model → AT-SPI roles, role names, states, action names and attributes.</summary>
internal static class AtspiMap
{
    /// <summary>AT-SPI role of a node (Switch and toggled buttons are toggle buttons, toggled menu items check menu items).</summary>
    public static AtspiRole Role(AccessibilityNode n) => n.Role switch
    {
        AccessibilityRole.Button => n.Toggled is null ? AtspiRole.PushButton : AtspiRole.ToggleButton,
        AccessibilityRole.CheckBox => AtspiRole.CheckBox,
        AccessibilityRole.Switch => AtspiRole.ToggleButton,
        AccessibilityRole.RadioButton => AtspiRole.RadioButton,
        AccessibilityRole.TextInput => n.IsSecure ? AtspiRole.PasswordText : AtspiRole.Entry,
        AccessibilityRole.Label or AccessibilityRole.StaticText => AtspiRole.Label,
        AccessibilityRole.Heading => AtspiRole.Heading,
        AccessibilityRole.Link => AtspiRole.Link,
        AccessibilityRole.Image => AtspiRole.Image,
        AccessibilityRole.Group => AtspiRole.Panel,
        AccessibilityRole.List => AtspiRole.List,
        AccessibilityRole.ListItem => AtspiRole.ListItem,
        AccessibilityRole.Grid or AccessibilityRole.Table => AtspiRole.Table,
        AccessibilityRole.Row => AtspiRole.TableRow,
        AccessibilityRole.Cell => AtspiRole.TableCell,
        AccessibilityRole.ColumnHeader => AtspiRole.ColumnHeader,
        AccessibilityRole.Menu => AtspiRole.Menu,
        AccessibilityRole.MenuBar => AtspiRole.MenuBar,
        AccessibilityRole.MenuItem => n.Toggled is null ? AtspiRole.MenuItem : AtspiRole.CheckMenuItem,
        AccessibilityRole.Dialog => AtspiRole.Dialog,
        AccessibilityRole.AlertDialog => AtspiRole.Alert,
        AccessibilityRole.Tab => AtspiRole.PageTab,
        AccessibilityRole.TabList => AtspiRole.PageTabList,
        AccessibilityRole.TabPanel => AtspiRole.Panel,
        AccessibilityRole.Slider => AtspiRole.Slider,
        AccessibilityRole.ProgressIndicator => AtspiRole.ProgressBar,
        AccessibilityRole.ScrollArea => AtspiRole.ScrollPane,
        AccessibilityRole.Toolbar => AtspiRole.ToolBar,
        AccessibilityRole.Tooltip => AtspiRole.ToolTip,
        AccessibilityRole.ComboBox => AtspiRole.ComboBox,
        AccessibilityRole.Canvas => AtspiRole.Canvas,
        AccessibilityRole.SpinButton => AtspiRole.SpinButton,
        AccessibilityRole.Separator => AtspiRole.Separator,
        _ => AtspiRole.Panel,
    };

    /// <summary>Role name as at-spi2-core spells it (GetRoleName).</summary>
    public static string RoleName(AtspiRole r) => r switch
    {
        AtspiRole.Alert => "alert", AtspiRole.Canvas => "canvas", AtspiRole.CheckBox => "check box", AtspiRole.CheckMenuItem => "check menu item",
        AtspiRole.ColumnHeader => "column header", AtspiRole.ComboBox => "combo box", AtspiRole.Dialog => "dialog", AtspiRole.Frame => "frame",
        AtspiRole.Image => "image", AtspiRole.Label => "label", AtspiRole.List => "list", AtspiRole.ListItem => "list item", AtspiRole.Menu => "menu",
        AtspiRole.MenuBar => "menu bar", AtspiRole.MenuItem => "menu item", AtspiRole.PageTab => "page tab", AtspiRole.PageTabList => "page tab list",
        AtspiRole.Panel => "panel", AtspiRole.ProgressBar => "progress bar", AtspiRole.PushButton => "push button", AtspiRole.RadioButton => "radio button",
        AtspiRole.ScrollPane => "scroll pane", AtspiRole.Separator => "separator", AtspiRole.Slider => "slider", AtspiRole.SpinButton => "spin button", AtspiRole.Table => "table", AtspiRole.TableCell => "table cell",
        AtspiRole.ToggleButton => "toggle button", AtspiRole.ToolBar => "tool bar", AtspiRole.ToolTip => "tool tip", AtspiRole.Application => "application",
        AtspiRole.Entry => "entry", AtspiRole.PasswordText => "password text", AtspiRole.Heading => "heading", AtspiRole.Link => "link", AtspiRole.TableRow => "table row",
        _ => "invalid",
    };

    /// <summary>State name used as the detail of Object:StateChanged ("focused", "multi-line"...).</summary>
    public static string StateName(AtspiState s) => s switch
    {
        AtspiState.HasTooltip => "has-tooltip", AtspiState.MultiLine => "multi-line", AtspiState.SingleLine => "single-line",
        AtspiState.ManagesDescendants => "manages-descendants", AtspiState.InvalidEntry => "invalid-entry",
        AtspiState.SupportsAutocompletion => "supports-autocompletion", AtspiState.SelectableText => "selectable-text",
        AtspiState.IsDefault => "is-default", AtspiState.HasPopup => "has-popup", AtspiState.ReadOnly => "read-only",
        _ => s.ToString().ToLowerInvariant(),
    };

    /// <summary>States of a node in a live tree (Defunct is added by the bridge for removed objects).</summary>
    public static AtspiStateSet States(AccessibilityNode n)
    {
        var s = AtspiStateSet.Of(AtspiState.Visible, AtspiState.Showing);
        if (!n.Disabled) s = s.With(AtspiState.Enabled).With(AtspiState.Sensitive);
        if ((n.Actions & AccessibilityActions.Focus) != 0 || n.Focused) s = s.With(AtspiState.Focusable);
        if (n.Focused) s = s.With(AtspiState.Focused);
        if (n.Toggled is { } t)
        {
            s = s.With(AtspiState.Checkable);
            if (t == AccessibilityToggled.True) s = s.With(n.Role == AccessibilityRole.Button ? AtspiState.Pressed : AtspiState.Checked);
            else if (t == AccessibilityToggled.Mixed) s = s.With(AtspiState.Indeterminate);
        }
        if (n.Expanded is { } e) s = s.With(AtspiState.Expandable).With(e ? AtspiState.Expanded : AtspiState.Collapsed);
        if (n.Selected is { } sel) { s = s.With(AtspiState.Selectable); if (sel) s = s.With(AtspiState.Selected); }
        if (n.Role == AccessibilityRole.TextInput)
        {
            s = s.With(AtspiState.SingleLine).With(AtspiState.SelectableText);
            if (!n.Disabled) s = s.With(AtspiState.Editable);
        }
        if (n.Role is AccessibilityRole.Label or AccessibilityRole.StaticText or AccessibilityRole.Heading) s = s.With(AtspiState.SelectableText);
        if (n.Role is AccessibilityRole.Grid or AccessibilityRole.Table && n.RowCount is { } rc && rc > 0) s = s.With(AtspiState.ManagesDescendants);
        if (Orientation(n) is { } o) s = s.With(o == AccessibilityOrientation.Vertical ? AtspiState.Vertical : AtspiState.Horizontal);
        if (n.MultiSelectable) s = s.With(AtspiState.Multiselectable);
        if (n.Role is AccessibilityRole.Dialog or AccessibilityRole.AlertDialog) s = s.With(AtspiState.Modal);
        if (n.Role == AccessibilityRole.ComboBox) s = s.With(AtspiState.HasPopup);
        return s;
    }

    /// <summary>The orientation a node reports: its own, else horizontal for a slider, progress bar or separator (as ARIA's
    /// defaults for slider and separator); null for any other node without one.</summary>
    public static AccessibilityOrientation? Orientation(AccessibilityNode n) => n.Orientation
        ?? (n.Role is AccessibilityRole.Slider or AccessibilityRole.ProgressIndicator or AccessibilityRole.Separator ? AccessibilityOrientation.Horizontal : null);

    /// <summary>Actions exposed through org.a11y.atspi.Action, in a fixed order, with their AT-SPI names.</summary>
    public static readonly (AccessibilityAction Action, AccessibilityActions Flag, string Name, string Description)[] ActionTable =
    [
        (AccessibilityAction.Click, AccessibilityActions.Click, "click", "Activates the element"),
        (AccessibilityAction.Focus, AccessibilityActions.Focus, "focus", "Moves keyboard focus to the element"),
        (AccessibilityAction.Increment, AccessibilityActions.Increment, "increment", "Increases the value"),
        (AccessibilityAction.Decrement, AccessibilityActions.Decrement, "decrement", "Decreases the value"),
        (AccessibilityAction.Expand, AccessibilityActions.Expand, "expand", "Expands the element"),
        (AccessibilityAction.Collapse, AccessibilityActions.Collapse, "collapse", "Collapses the element"),
        (AccessibilityAction.ScrollIntoView, AccessibilityActions.ScrollIntoView, "scroll-into-view", "Scrolls the element into view"),
        (AccessibilityAction.ShowMenu, AccessibilityActions.ShowMenu, "show-menu", "Opens the context menu"),
    ];

    static readonly AccessibilityActions SupportedActions = ActionTable.Aggregate(AccessibilityActions.None, (mask, a) => mask | a.Flag);
    public static int ActionCount(AccessibilityNode n) => System.Numerics.BitOperations.PopCount((uint)(n.Actions & SupportedActions));

    /// <summary>The node's actions in ActionTable order.</summary>
    public static List<(AccessibilityAction Action, string Name, string Description)> Actions(AccessibilityNode n)
    {
        var list = new List<(AccessibilityAction, string, string)>();
        foreach (var a in ActionTable) if ((n.Actions & a.Flag) != 0) list.Add((a.Action, a.Name, a.Description));
        return list;
    }

    /// <summary>Object attributes (GetAttributes): ARIA-style level/posinset/setsize, placeholder, shortcuts, 1-based grid indices.</summary>
    public static Dictionary<string, string> Attributes(AccessibilityNode n, int? rowIndex, int? columnIndex)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var d = new Dictionary<string, string>();
        if (n.Level is { } l) d["level"] = l.ToString(inv);
        if (n.PositionInSet is { } p) d["posinset"] = p.ToString(inv);
        if (n.SizeOfSet is { } z) d["setsize"] = z.ToString(inv);
        if (n.Placeholder is { Length: > 0 } ph) d["placeholder-text"] = ph;
        if (n.KeyShortcuts is { Length: > 0 } ks) d["keyshortcuts"] = ks;
        if (rowIndex is { } r) d["rowindex"] = (r + 1).ToString(inv);
        if (columnIndex is { } c) d["colindex"] = (c + 1).ToString(inv);
        if (n.RowCount is { } rc) d["rowcount"] = rc.ToString(inv);
        if (n.ColumnCount is { } cc) d["colcount"] = cc.ToString(inv);
        if (n.Toggled is not null && n.Role is AccessibilityRole.Switch) d["switch"] = "true";
        return d;
    }

    /// <summary>The node's Text-interface content: the value of a text input, the label of static text; null when the node has no
    /// Text interface.</summary>
    public static bool HasText(AccessibilityNode n) =>
        n.Role is AccessibilityRole.TextInput or AccessibilityRole.StaticText or AccessibilityRole.Label or AccessibilityRole.Heading;

    /// <summary>Text a text input exposes: a secure input (IsSecure; core never exports its value) shows ValueLength bullets (U+2022, one
    /// per grapheme), any other input its value; null when the value is unknown (read from the input handler while focused).</summary>
    public static string? ExposedText(AccessibilityNode n) => n.IsSecure ? new string('\u2022', Math.Max(0, n.ValueLength ?? 0)) : n.Value;

    // D-Bus strings cannot hold NUL (U+0000), so one NUL in app text would make every message carrying it fail to encode: lost
    // events, a failing GetItems. Each NUL goes out as U+FFFD, which keeps UTF-16 and code-point offsets unchanged.
    /// <summary>The string with every NUL replaced by U+FFFD (the same instance when it has none).</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(s))]
    public static string? Clean(string? s) => s is not null && s.Contains('\0') ? s.Replace('\0', '�') : s;

    /// <summary>The tree with NUL replaced in every string the bridge sends (the same instance when there is none). Id and Controls are
    /// only looked up, never sent, and stay as they are so actions still reach the node.</summary>
    public static AccessibilityTree Clean(AccessibilityTree tree)
    {
        List<AccessibilityNode>? copy = null;
        for (int i = 0; i < tree.Nodes.Count; i++)
        {
            var n = tree.Nodes[i];
            if (!(HasNul(n.AuthorId) || HasNul(n.Label) || HasNul(n.Description) || HasNul(n.Value) || HasNul(n.Placeholder)
                || HasNul(n.KeyShortcuts) || HasNul(n.Url))) continue;
            copy ??= [.. tree.Nodes];
            copy[i] = n with { AuthorId = Clean(n.AuthorId), Label = Clean(n.Label), Description = Clean(n.Description), Value = Clean(n.Value),
                Placeholder = Clean(n.Placeholder), KeyShortcuts = Clean(n.KeyShortcuts), Url = Clean(n.Url) };
        }
        return copy is null ? tree : new AccessibilityTree(copy, tree.Focused);
        static bool HasNul(string? s) => s is not null && s.Contains('\0');
    }

    /// <summary>Accessible name: the label; static text and cells fall back to their value.</summary>
    public static string Name(AccessibilityNode n) => OptionalName(n) ?? "";
    internal static string? OptionalName(AccessibilityNode n) => n.Label ?? (n.Role == AccessibilityRole.TextInput || n.IsSecure ? null : n.Value);

    /// <summary>Roles whose direct children are selectable items (org.a11y.atspi.Selection).</summary>
    public static bool IsSelectionContainer(AccessibilityRole r) => r is AccessibilityRole.List or AccessibilityRole.TabList or AccessibilityRole.Grid
        or AccessibilityRole.Table or AccessibilityRole.Menu or AccessibilityRole.MenuBar or AccessibilityRole.ComboBox;
}
