// Entry point of Gpx.Kit: one discoverable static class for every component.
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
    /// <param name="content">The window's content.</param>
    /// <returns>A new <see cref="KitRoot"/>, the same as <c>new KitRoot(content)</c>.</returns>
    /// <example>
    /// A view whose button opens a confirmation dialog. The dialog renders into the overlay layer that Root hosts.
    /// <code>
    /// public IIntoElement Render(Window window, Context&lt;DeleteFileView&gt; cx) =&gt;
    ///     Kit.Root(Ui.Div().P4()
    ///         .Child(Kit.Button("Delete").Destructive()
    ///             .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Confirming = true; cx.Notify(); })))
    ///         .Child(Kit.Dialog("confirm-delete", Confirming)
    ///             .Title("Delete file?")
    ///             .Description("This cannot be undone.")
    ///             .OnOpenChange(cx.Listener&lt;bool&gt;((self, open, _, cx) =&gt; { self.Confirming = open; cx.Notify(); }))
    ///             .Footer(
    ///                 Kit.Button("Cancel").Outline()
    ///                     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Confirming = false; cx.Notify(); })),
    ///                 Kit.Button("Delete file").Destructive()
    ///                     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Deleted++; self.Confirming = false; cx.Notify(); })))));
    /// </code>
    /// </example>
    public static KitRoot Root(IIntoElement content) => new(content);

    /// <summary>A push button (id defaults to "button:" + label).</summary>
    /// <param name="label">The visible text, also the default accessible name.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Button"/>, the same as <c>new Button(label)</c>.</returns>
    /// <example>
    /// Buttons that open, cancel and confirm a dialog:
    /// <code>
    /// public IIntoElement Render(Window window, Context&lt;DeleteFileView&gt; cx) =&gt;
    ///     Kit.Root(Ui.Div().P4()
    ///         .Child(Kit.Button("Delete").Destructive()
    ///             .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Confirming = true; cx.Notify(); })))
    ///         .Child(Kit.Dialog("confirm-delete", Confirming)
    ///             .Title("Delete file?")
    ///             .Description("This cannot be undone.")
    ///             .OnOpenChange(cx.Listener&lt;bool&gt;((self, open, _, cx) =&gt; { self.Confirming = open; cx.Notify(); }))
    ///             .Footer(
    ///                 Kit.Button("Cancel").Outline()
    ///                     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Confirming = false; cx.Notify(); })),
    ///                 Kit.Button("Delete file").Destructive()
    ///                     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Deleted++; self.Confirming = false; cx.Notify(); })))));
    /// </code>
    /// </example>
    public static Button Button(string label) => new(label);

    /// <summary>A checkbox with an app-owned value.</summary>
    /// <param name="id">The checkbox id, unique among the Kit controls of the rendering view.</param>
    /// <param name="isChecked">The current value.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Checkbox"/>, the same as <c>new Checkbox(id, isChecked)</c>.</returns>
    public static Checkbox Checkbox(ElementId id, bool isChecked) => new(id, isChecked);

    /// <summary>An on/off switch with an app-owned value.</summary>
    /// <param name="id">The switch id, unique among the Kit controls of the rendering view.</param>
    /// <param name="on">The current value.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Switch"/>, the same as <c>new Switch(id, on)</c>.</returns>
    public static Switch Switch(ElementId id, bool on) => new(id, on);

    /// <summary>A group of radio buttons with an app-owned value (null = none checked).</summary>
    /// <param name="id">The group id, unique among the Kit controls of the rendering view.</param>
    /// <param name="value">The checked option's value, or null when none is checked.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.RadioGroup"/>, the same as <c>new RadioGroup(id, value)</c>.</returns>
    public static RadioGroup RadioGroup(ElementId id, string? value) => new(id, value);

    /// <summary>A slider with an app-owned value (default range 0 to 100, step 1).</summary>
    /// <param name="id">The slider id, unique among the Kit controls of the rendering view.</param>
    /// <param name="value">The current value.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Slider"/>, the same as <c>new Slider(id, value)</c>.</returns>
    public static Slider Slider(ElementId id, double value) => new(id, value);

    /// <summary>A progress bar (default range 0 to 100); a null value shows an indeterminate bar.</summary>
    /// <param name="id">The bar id, unique within the rendering view.</param>
    /// <param name="value">The progress, or null when the amount of work is unknown.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.ProgressBar"/>, the same as <c>new ProgressBar(id, value)</c>.</returns>
    public static ProgressBar ProgressBar(ElementId id, double? value) => new(id, value);

    /// <summary>A collapsible section with a header that shows and hides its content.</summary>
    /// <param name="id">The section id, unique within the rendering view.</param>
    /// <param name="title">The header text and accessible name.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Expander"/>, the same as <c>new Expander(id, title)</c>.</returns>
    public static Expander Expander(ElementId id, string title) => new(id, title);

    /// <summary>Two resizable panes with a handle between them; nest splitters for more panes.</summary>
    /// <param name="id">The handle id, unique within the rendering view.</param>
    /// <param name="first">The left pane (top when vertical, right when right-to-left).</param>
    /// <param name="second">The other pane.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Splitter"/>, the same as <c>new Splitter(id, first, second)</c>.</returns>
    public static Splitter Splitter(ElementId id, IIntoElement first, IIntoElement second) => new(id, first, second);

    /// <summary>A number field with − and + buttons and an app-owned value.</summary>
    /// <param name="id">The field id, unique within the rendering view.</param>
    /// <param name="value">The current value.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.NumericUpDown"/>, the same as <c>new NumericUpDown(id, value)</c>.</returns>
    public static NumericUpDown NumericUpDown(ElementId id, double value) => new(id, value);

    /// <summary>A month grid for choosing a day, with an app-owned value.</summary>
    /// <param name="id">The calendar id, unique within the rendering view.</param>
    /// <param name="value">The chosen day, or null for none.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Calendar"/>, the same as <c>new Calendar(id, value)</c>.</returns>
    public static Calendar Calendar(ElementId id, DateOnly? value) => new(id, value);

    /// <summary>A trigger button that opens a <see cref="Gpx.ComponentKit.Calendar"/> in a popover, with an app-owned value.</summary>
    /// <param name="id">The picker id, unique within the rendering view.</param>
    /// <param name="value">The chosen day, or null for none.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.DatePicker"/>, the same as <c>new DatePicker(id, value)</c>.</returns>
    public static DatePicker DatePicker(ElementId id, DateOnly? value) => new(id, value);

    /// <summary>A labeled text field around your <see cref="TextInput"/> entity.</summary>
    /// <param name="input">The text input entity the field wraps.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.TextField"/>, the same as <c>new TextField(input)</c>.</returns>
    public static TextField TextField(Entity<TextInput> input) => new(input);

    /// <summary>A labeled, scrolling multi-line text box around your multi-line <see cref="TextInput"/> entity.</summary>
    /// <param name="input">The text input entity the text area wraps (create it with <see cref="TextInput.NewMultiLine"/>).</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.TextArea"/>, the same as <c>new TextArea(input)</c>.</returns>
    public static TextArea TextArea(Entity<TextInput> input) => new(input);

    /// <summary>A tab list with app-owned selection.</summary>
    /// <param name="id">The tab list id, unique among the Kit controls of the rendering view.</param>
    /// <param name="selected">The value of the selected tab.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Tabs"/>, the same as <c>new Tabs(id, selected)</c>.</returns>
    public static Tabs Tabs(ElementId id, string selected) => new(id, selected);

    /// <summary>A menu command entry.</summary>
    /// <param name="label">The item text, also its accessible name.</param>
    /// <returns>A new <see cref="MenuItemKind.Item"/> entry.</returns>
    public static MenuItem MenuItem(string label) => new(MenuItemKind.Item, label);

    /// <summary>A menu separator.</summary>
    /// <returns>A new <see cref="MenuItemKind.Separator"/> entry.</returns>
    public static MenuItem MenuSeparator() => new(MenuItemKind.Separator, "");

    /// <summary>A non-interactive menu section label.</summary>
    /// <param name="text">The section heading text.</param>
    /// <returns>A new <see cref="MenuItemKind.Label"/> entry.</returns>
    public static MenuItem MenuLabel(string text) => new(MenuItemKind.Label, text);

    /// <summary>A button that opens a menu.</summary>
    /// <param name="id">The menu id, unique among the Kit controls of the rendering view.</param>
    /// <param name="label">The trigger button's text.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.DropdownMenu"/>, the same as <c>new DropdownMenu(id, label)</c>.</returns>
    public static DropdownMenu DropdownMenu(ElementId id, string label) => new(id, label);

    /// <summary>A right-click menu over content.</summary>
    /// <param name="id">The menu id, unique among the Kit controls of the rendering view.</param>
    /// <param name="content">The element that opens the menu when right-clicked.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.ContextMenu"/>, the same as <c>new ContextMenu(id, content)</c>.</returns>
    public static ContextMenu ContextMenu(ElementId id, IIntoElement content) => new(id, content);

    /// <summary>A modal dialog with app-owned open state.</summary>
    /// <param name="id">The dialog id, unique among the Kit controls of the rendering view.</param>
    /// <param name="open">Whether the dialog is shown.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Dialog"/>, the same as <c>new Dialog(id, open)</c>.</returns>
    /// <example>
    /// The view owns the open state: a button sets it, and OnOpenChange clears it on Escape or a scrim click.
    /// <code>
    /// public IIntoElement Render(Window window, Context&lt;DeleteFileView&gt; cx) =&gt;
    ///     Kit.Root(Ui.Div().P4()
    ///         .Child(Kit.Button("Delete").Destructive()
    ///             .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Confirming = true; cx.Notify(); })))
    ///         .Child(Kit.Dialog("confirm-delete", Confirming)
    ///             .Title("Delete file?")
    ///             .Description("This cannot be undone.")
    ///             .OnOpenChange(cx.Listener&lt;bool&gt;((self, open, _, cx) =&gt; { self.Confirming = open; cx.Notify(); }))
    ///             .Footer(
    ///                 Kit.Button("Cancel").Outline()
    ///                     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Confirming = false; cx.Notify(); })),
    ///                 Kit.Button("Delete file").Destructive()
    ///                     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, _, _, cx) =&gt; { self.Deleted++; self.Confirming = false; cx.Notify(); })))));
    /// </code>
    /// </example>
    public static Dialog Dialog(ElementId id, bool open) => new(id, open);

    /// <summary>A non-modal popover attached to a trigger button.</summary>
    /// <param name="id">The popover id, unique among the Kit controls of the rendering view.</param>
    /// <param name="triggerLabel">The trigger button's text.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Popover"/>, the same as <c>new Popover(id, triggerLabel)</c>.</returns>
    public static Popover Popover(ElementId id, string triggerLabel) => new(id, triggerLabel);

    /// <summary>A hover hint around content.</summary>
    /// <param name="id">The tooltip id, unique among the Kit controls of the rendering view.</param>
    /// <param name="content">The element the hint describes.</param>
    /// <param name="text">The hint text.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Tooltip"/>, the same as <c>new Tooltip(id, content, text)</c>.</returns>
    public static Tooltip Tooltip(ElementId id, IIntoElement content, string text) => new(id, content, text);

    /// <summary>
    /// A virtualized data grid over rows identified by key (<see cref="GridRows.From{TKey}(IReadOnlyList{TKey})"/>). Keep a
    /// <see cref="DataGridState{TKey}"/> per grid in your view.
    /// </summary>
    /// <typeparam name="TKey">The row key type; keys identify rows across sorting and filtering.</typeparam>
    /// <param name="id">The grid id, unique among the Kit controls of the rendering view.</param>
    /// <param name="state">The grid's state, kept by the app across renders.</param>
    /// <param name="rows">The rows to show.</param>
    /// <returns>A new <see cref="DataGrid{TKey}"/>, the same as <c>new DataGrid&lt;TKey&gt;(id, state, rows)</c>.</returns>
    public static DataGrid<TKey> DataGrid<TKey>(ElementId id, DataGridState<TKey> state, IGridRows<TKey> rows) where TKey : notnull => new(id, state, rows);

    /// <summary>A virtualized tree view; children(node) gives a node's children, label(node) its text.</summary>
    /// <typeparam name="TKey">The node type; nodes are compared with the default equality comparer.</typeparam>
    /// <param name="id">The tree id, unique among the Kit controls of the rendering view.</param>
    /// <param name="state">Expanded nodes, selection and scroll position, kept by the app across renders.</param>
    /// <param name="roots">The top-level nodes.</param>
    /// <param name="children">A node's children, or an empty list for a leaf.</param>
    /// <param name="label">A node's text.</param>
    /// <returns>A new <see cref="Tree{TKey}"/>, the same as <c>new Tree&lt;TKey&gt;(id, state, roots, children, label)</c>.</returns>
    public static Tree<TKey> Tree<TKey>(ElementId id, TreeState<TKey> state, IReadOnlyList<TKey> roots, Func<TKey, IReadOnlyList<TKey>> children, Func<TKey, string> label) where TKey : notnull
        => new(id, state, roots, children, label);

    /// <summary>A virtualized list box with single or multiple selection; label(item) is its text.</summary>
    /// <typeparam name="TKey">The item key type; keys are compared with the default equality comparer and must be unique.</typeparam>
    /// <param name="id">The list box id, unique among the Kit controls of the rendering view.</param>
    /// <param name="state">Selection, cursor and scroll position, kept by the app across renders.</param>
    /// <param name="items">The item keys in display order.</param>
    /// <param name="label">An item's text.</param>
    /// <returns>A new <see cref="ListBox{TKey}"/>, the same as <c>new ListBox&lt;TKey&gt;(id, state, items, label)</c>.</returns>
    public static ListBox<TKey> ListBox<TKey>(ElementId id, ListBoxState<TKey> state, IReadOnlyList<TKey> items, Func<TKey, string> label) where TKey : notnull
        => new(id, state, items, label);

    /// <summary>A command palette with app-owned open state.</summary>
    /// <param name="id">The palette id, unique among the Kit controls of the rendering view.</param>
    /// <param name="open">Whether the palette is shown.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.CommandPalette"/>, the same as <c>new CommandPalette(id, open)</c>.</returns>
    public static CommandPalette CommandPalette(ElementId id, bool open) => new(id, open);

    /// <summary>A command for <see cref="CommandPalette"/>.</summary>
    /// <param name="title">The command's text, matched against the query.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Command"/>, the same as <c>new Command(title)</c>.</returns>
    public static Command Command(string title) => new(title);

    /// <summary>A single-choice dropdown with an app-owned value (null = nothing selected).</summary>
    /// <param name="id">The select id, unique among the Kit controls of the rendering view.</param>
    /// <param name="value">The selected option's value, or null to show the placeholder.</param>
    /// <returns>A new <see cref="Gpx.ComponentKit.Select"/>, the same as <c>new Select(id, value)</c>.</returns>
    public static Select Select(ElementId id, string? value) => new(id, value);
}
