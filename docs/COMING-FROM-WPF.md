# Coming from WPF

Start with the value a control displays and the action that changes it. In Gpx, a view is a C#
object that lives across frames. Its `Render` method describes the controls for the current state.
Keep the state on the object, not in a local variable inside `Render`.

## A two-way binding

For a checkbox bound to `ShowDetails`, pass the current value to a switch and handle its change:

```csharp
using Gpx;
using Gpx.ComponentKit;

public sealed class Preferences : IRender<Preferences>
{
    readonly State<bool> showDetails = new(false, "ShowDetails");

    public IIntoElement Render(Window window, Context<Preferences> cx)
    {
        var panel = Ui.Div().Flex().FlexCol().Gap(8)
            .Child(Kit.Switch("details", showDetails.Value).Label("Show details")
                .OnChange(cx.Listener<bool>((self, on, _, _) => self.showDetails.Value = on)));
        if (showDetails.Value) panel.Child("Details are visible.");
        return Kit.Root(panel);
    }
}
```

The read in `Render` registers the dependency. The handler writes the new value and Gpx schedules
a frame. For derived text, read `.Value` in a getter. You don't need a second notification for the getter.
For a shared setting, put the cell on a model and pass the same `Entity<T>` to both windows. See
[NotesSettings](../examples/Notes/NotesSettings.cs) and its [settings window](../examples/Notes/SettingsView.cs).

## Where familiar patterns fit

| WPF | Gpx |
|---|---|
| `DataContext` | Pass the model handle to the view constructor. Use `model.Read(cx)` in the view and `model.Update(cx, ...)` to change it. |
| `INotifyPropertyChanged` | Assign [`State<T>.Value`](API-GUIDE.md#simple-state) to redraw readers. For plain fields or work in `Observe` callbacks, call `cx.Notify()` on the changed entity. |
| `DependencyProperty` | Use a typed control option for input and a field for persistent state. A cell has no property precedence or inherited metadata. |
| `ICommand` | Use a listener, or share an [action and key binding](API-GUIDE.md#actions-keys-and-focus) between a button and a shortcut. |
| `Grid` and `StackPanel` | Use `Ui.Div().Grid().GridCols("Auto, *")` for two columns or `Ui.Div().Flex().FlexCol()` to stack children. |
| `DataTemplate` | Write a row builder or an `IRenderOnce` component. Keep selection and scroll state outside the builder. |
| `ObservableCollection<T>` | Assign a new collection snapshot. Copying an array costs O(n) per edit. For frequent edits, change a plain collection and notify the model. Update [list](API-GUIDE.md#lists) counts and measurements separately. |
| `Dispatcher.Invoke` | Start work with `cx.Spawn`, await background work, then apply the result on the UI thread in `weak.TryUpdate`. It skips a view that closed. |

If a change appears only after resize, check whether you replaced the value or edited an object
inside it. The latter needs an explicit notification. The [stale-view check](PERFORMANCE.md#stale-views)
can help find a missing one.
