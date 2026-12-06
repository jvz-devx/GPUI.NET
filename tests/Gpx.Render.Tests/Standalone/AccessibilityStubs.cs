// Standalone harness only: the public accessibility record/enum shapes from agent C's src/Gpx/Interactivity/Accessibility.cs,
// which can't be compiled here (it extends Window/Interactivity). Keep in step with that file; the real project uses C's types.
namespace Gpx;

public enum AccessibilityRole
{
    Button, CheckBox, Switch, RadioButton, TextInput, Label, StaticText, Heading, Link, Image, Group, List, ListItem,
    Grid, Row, Cell, ColumnHeader, Table, Menu, MenuBar, MenuItem, Dialog, AlertDialog, Tab, TabList, TabPanel, Slider,
    ProgressIndicator, ScrollArea, Toolbar, Tooltip, ComboBox, Canvas,
}
public enum AccessibilityToggled { False, True, Mixed }
public enum AccessibilityAction { Click, Focus, Increment, Decrement, ScrollIntoView, Expand, Collapse, ShowMenu }
[Flags]
public enum AccessibilityActions { None = 0, Click = 1, Focus = 2, Increment = 4, Decrement = 8, ScrollIntoView = 16, Expand = 32, Collapse = 64, ShowMenu = 128 }
public sealed record AccessibilityNode(
    int Index, int Parent, string Id, string? AuthorId, AccessibilityRole Role, string? Label, string? Description, string? Value,
    string? Placeholder, string? KeyShortcuts, AccessibilityToggled? Toggled, bool? Selected, bool? Expanded, bool Disabled,
    double? NumericValue, double? MinValue, double? MaxValue, double? Step, int? Level, int? PositionInSet, int? SizeOfSet,
    int? RowIndex, int? ColumnIndex, int? RowCount, int? ColumnCount, Bounds Bounds, bool Focused, AccessibilityActions Actions);
public sealed record AccessibilityTree(IReadOnlyList<AccessibilityNode> Nodes, int Focused);
