using Gpx;
using Gpx.ComponentKit;

namespace WorkbenchExample;

/// <summary>
/// Workbench's key bindings, written once with GPUI's "secondary-" modifier (cmd on macOS, ctrl on Windows and Linux; resolved by
/// <see cref="Keystroke.Parse(string)"/> when the binding is created). Labels are read back from the keymap with
/// <see cref="KeyDisplay.ForAction(App, IAction)"/>, so the UI never hard-codes a modifier glyph.
/// </summary>
public static class WorkbenchKeys
{
    /// <summary>The bindings for the "Workbench" key context.</summary>
    public static KeyBinding[] Bindings() =>
    [
        Bind("secondary-k", new OpenPalette()),
        Bind("secondary-1", new ShowOrders()),
        Bind("secondary-2", new ShowSurface()),
        Bind("secondary-b", new ToggleSidebar()),
        Bind("secondary-]", new WidenSidebar()),
        Bind("secondary-[", new NarrowSidebar()),
        Bind("secondary-f", new FocusFilter()),
    ];

    static KeyBinding Bind(string keys, IAction action) => new(keys, action, "Workbench");

    /// <summary>The display text of action's first binding, or "" when it has none.</summary>
    public static string Label(App cx, IAction action) => KeyDisplay.ForAction(cx, action) ?? "";

    /// <summary>The header button's text (also its accessible name): "Commands  ⌘K" on macOS, "Commands  Ctrl+K" on Windows.</summary>
    public static string PaletteButton(App cx) => KeyDisplay.ForAction(cx, new OpenPalette()) is { } k ? "Commands  " + k : "Commands";
}
