using Gpx;
using Gpx.ComponentKit;

namespace WorkbenchExample;

/// <summary>"secondary-" is cmd on macOS, ctrl elsewhere; labels are read back from the keymap, so the UI never hard-codes a modifier glyph.</summary>
public static class WorkbenchKeys
{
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

    public static string Label(App cx, IAction action) => KeyDisplay.ForAction(cx, action) ?? "";

    /// <summary>Also the accessible name.</summary>
    public static string PaletteButton(App cx) => KeyDisplay.ForAction(cx, new OpenPalette()) is { } k ? "Commands  " + k : "Commands";
}
