# Views and input

Share the handler between the button and shortcut. Call `Tally.Bind(app)` once in the launcher before opening
the window. Construct the view with `app.New<Tally>(cx => new Tally(window, cx))`.

```csharp
using Gpx;
using Gpx.ComponentKit;

public sealed record Increment : IAction;

public sealed class Tally : IRender<Tally>
{
    readonly FocusHandle focus;
    readonly State<int> count = new(0, "Count");

    public static void Bind(App app) => app.BindKeys(new KeyBinding("up", new Increment(), "Tally"));

    public Tally(Window window, Context<Tally> cx)
    {
        focus = cx.FocusHandle().TabStop(true);
        window.Focus(focus);
    }

    void Add() => count.Value++;

    public IIntoElement Render(Window window, Context<Tally> cx)
    {
        var colors = cx.KitTheme().Colors;
        return Kit.Root(Ui.Div().SizeFull().Flex().FlexCol().P4().Gap2()
            .Bg(colors.Background).TextColor(colors.Foreground)
            .Id("tally").TrackFocus(focus).KeyContext("Tally")
            .OnAction(cx.Listener<Increment>((self, _, _, _) => self.Add()))
            .Child(Kit.Button($"Count: {count.Value}").Id("increment")
                .OnClick(cx.Listener<ClickEvent>((self, _, _, _) => self.Add()))));
    }
}
```

Attach a persistent focus handle to the element in the key context. Keys follow the focused path, or start at
the root without focus. A handle needs `.TabStop(true)` to enter tab order. On a div, `.TabIndex(0)` suffices.
Use `.FocusVisible(...)` for the keyboard ring. Restore focus before removing a panel that contains it.
`GPX_DEBUG_INPUT=1` logs unmatched contexts and dispatch paths.

## Kit and layout

- Wrap the window's content in `Kit.Root` so dialogs, menus and toasts have a host. Store open and checked flags
  as `State<bool>` in the view. Pass `.Value` into `Kit.Dialog` or `Kit.Switch` and assign it in the change callback.
  For a text field, create one `TextInput.New(cx)` entity from `Gpx.Components` and pass it to `Kit.TextField`.
- Give repeated controls and changing labels stable, distinct IDs. Kit buttons default to a label-derived ID.
  Prefer the built-in controls for keyboard and accessibility behavior.
- Read semantic colors during render. In a handler, switch with `cx.SetKitAppearance(ThemeAppearance.Dark)`
  using `Gpx.Styling`. Use `SetKitThemeOverride` to derive brand tokens while preserving appearance changes.
- Use `.Flex().FlexCol()` to stack children, `.Grid().GridCols("Auto, *")` for label and field.
  `.P4()` means one rem, `.P(4)` means four pixels. Give scrolling content a constrained height.
  Use `.Flex1().MinH0()` on the flexible parent so the child can shrink. A scrolling div needs an ID or a
  tracked scroll handle. A string works inside `.Child(...)`, not as the return value of `Render`.

## Long lists and grids

Use `Ui.UniformList` for equal heights and build only its requested range. Set a common row height and
`.WFull()`. For mixed heights, retain a `ListState`, render with `Ui.List`, and call `Splice` when inserting or
removing items. Keep scroll handles and selection state out of `Render`.

For a table, retain `DataGridState` and use record keys, not positions. Replace the row mapping after a sort,
filter or reload so selection follows the same records. Columns map a key to text. Add `.Editable(...)` to
the column configuration for edits, update the model on commit and notify.

```csharp
using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;

public sealed class DirectoryView : IRender<DirectoryView>
{
    readonly DataGridState<int> grid = new();
    readonly IGridRows<int> rows = GridRows.From(new[] { 57, 12, 49 });

    public IIntoElement Render(Window window, Context<DirectoryView> cx) =>
        Kit.Root(Ui.Div().SizeFull().Flex().FlexCol()
            .Child(Kit.DataGrid("people", grid, rows).AriaLabel("People")
                .Column("Employee", id => $"Employee {id}", col => col.Width(220)).Fill()));
}
```
