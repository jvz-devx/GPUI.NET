// Owner: agent K. Entry point of Gpx.Kit: one discoverable static class for every component.
using Gpx.ComponentKit.Base;
using Gpx.Components;

namespace Gpx.ComponentKit;

/// <summary>
/// Gpx.Kit components (a starter kit inspired by GPUI Kit's Base/Component split; not all of GPUI Kit). Every factory returns a
/// fluent builder you place in your element tree. Values (checked, selected, open, text) are app-owned: keep them in your view,
/// pass them in, and update them in the change handlers. Wrap the root view's element in <see cref="Root"/>.
/// <code>
/// public IIntoElement Render(Window window, Context&lt;MyView&gt; cx) =&gt;
///     Kit.Root(Ui.Div().P4().Child(Kit.Button("Save").Primary().OnClick((e, w, app) =&gt; Save(app))));
/// </code>
/// </summary>
public static class Kit
{
    /// <summary>The window root: applies the Kit theme surface and hosts overlays (dialogs, menus, popovers, tooltips, toasts).</summary>
    public static KitRoot Root(IIntoElement content) => new(content);

    /// <summary>A push button (id defaults to "button:" + label).</summary>
    public static Button Button(string label) => new(label);

    /// <summary>A checkbox with an app-owned value.</summary>
    public static Checkbox Checkbox(ElementId id, bool isChecked) => new(id, isChecked);

    /// <summary>An on/off switch with an app-owned value.</summary>
    public static Switch Switch(ElementId id, bool on) => new(id, on);

    /// <summary>A labeled text field around your <see cref="TextInput"/> entity.</summary>
    public static TextField TextField(Entity<TextInput> input) => new(input);

    /// <summary>A tab list with app-owned selection.</summary>
    public static Tabs Tabs(ElementId id, string selected) => new(id, selected);

    /// <summary>A menu command entry.</summary>
    public static MenuItem MenuItem(string label) => new(MenuItemKind.Item, label);

    /// <summary>A menu separator.</summary>
    public static MenuItem MenuSeparator() => new(MenuItemKind.Separator, "");

    /// <summary>A non-interactive menu section label.</summary>
    public static MenuItem MenuLabel(string text) => new(MenuItemKind.Label, text);

    /// <summary>A button that opens a menu.</summary>
    public static DropdownMenu DropdownMenu(ElementId id, string label) => new(id, label);

    /// <summary>A right-click menu over content.</summary>
    public static ContextMenu ContextMenu(ElementId id, IIntoElement content) => new(id, content);

    /// <summary>A modal dialog with app-owned open state.</summary>
    public static Dialog Dialog(ElementId id, bool open) => new(id, open);

    /// <summary>A non-modal popover attached to a trigger button.</summary>
    public static Popover Popover(ElementId id, string triggerLabel) => new(id, triggerLabel);

    /// <summary>A hover hint around content.</summary>
    public static Tooltip Tooltip(ElementId id, IIntoElement content, string text) => new(id, content, text);

    /// <summary>
    /// A virtualized data grid over rows identified by key (<see cref="GridRows.From{TKey}(IReadOnlyList{TKey})"/>). Keep a
    /// <see cref="DataGridState{TKey}"/> per grid in your view.
    /// </summary>
    public static DataGrid<TKey> DataGrid<TKey>(ElementId id, DataGridState<TKey> state, IGridRows<TKey> rows) where TKey : notnull => new(id, state, rows);

    /// <summary>A virtualized tree view; children(node) gives a node's children, label(node) its text.</summary>
    public static Tree<TKey> Tree<TKey>(ElementId id, TreeState<TKey> state, IReadOnlyList<TKey> roots, Func<TKey, IReadOnlyList<TKey>> children, Func<TKey, string> label) where TKey : notnull
        => new(id, state, roots, children, label);

    /// <summary>A command palette with app-owned open state.</summary>
    public static CommandPalette CommandPalette(ElementId id, bool open) => new(id, open);

    /// <summary>A command for <see cref="CommandPalette"/>.</summary>
    public static Command Command(string title) => new(title);

    /// <summary>A single-choice dropdown with an app-owned value (null = nothing selected).</summary>
    public static Select Select(ElementId id, string? value) => new(id, value);
}
