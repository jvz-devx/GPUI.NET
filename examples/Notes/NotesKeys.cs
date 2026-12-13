// Actions and key bindings. "secondary-" is cmd on macOS and ctrl on Windows and Linux.
using Gpx;
using Gpx.Components;

namespace NotesExample;

public sealed record SaveNote : IAction;
public sealed record SaveNoteAs : IAction;
public sealed record OpenFile : IAction;
public sealed record NewNote : IAction;
public sealed record FocusSearch : IAction;
public sealed record FocusList : IAction;
public sealed record ClearSearch : IAction;
public sealed record OpenSettings : IAction;
public sealed record CloseWindow : IAction;

public static class NotesKeys
{
    public const string MainContext = "Notes";
    public const string SearchContext = "NotesSearch";
    public const string SettingsContext = "NotesSettings";

    /// <summary>Binds Notes' keys and the text input defaults. Call once at startup (the tests call it too).</summary>
    public static void Bind(App cx)
    {
        TextInputActions.EnsureBindings(cx);
        cx.BindKeys(
            new KeyBinding("secondary-s", new SaveNote(), MainContext),
            new KeyBinding("secondary-shift-s", new SaveNoteAs(), MainContext),
            new KeyBinding("secondary-o", new OpenFile(), MainContext),
            new KeyBinding("secondary-n", new NewNote(), MainContext),
            new KeyBinding("secondary-f", new FocusSearch(), MainContext),
            new KeyBinding("secondary-,", new OpenSettings(), MainContext),
            new KeyBinding("secondary-w", new CloseWindow(), MainContext),
            // In the search field, Enter and Down move to the results and Escape clears the query. The field's own TextInput
            // bindings sit deeper in the tree, so these name the field: "NotesSearch > TextInput".
            new KeyBinding("enter", new FocusList(), SearchContext + " > TextInput"),
            new KeyBinding("down", new FocusList(), SearchContext + " > TextInput"),
            new KeyBinding("escape", new ClearSearch(), SearchContext + " > TextInput"),
            new KeyBinding("escape", new CloseWindow(), SettingsContext),
            new KeyBinding("secondary-w", new CloseWindow(), SettingsContext));
    }
}
