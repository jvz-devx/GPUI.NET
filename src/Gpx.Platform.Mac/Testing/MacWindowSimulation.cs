namespace Gpx.Platform.Mac.Testing;

/// <summary>Injects synthetic input into a window opened by <see cref="MacPlatform"/> and reads its native accessibility tree, for tests
/// and diagnostics. Every method throws <see cref="ArgumentException"/> for a window another platform opened.</summary>
public static class MacWindowSimulation
{
    static MacWindow Mac(Gpx.Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return Mac(window.PlatformWindow);
    }
    static MacWindow Mac(IPlatformWindow window) =>
        window as MacWindow ?? throw new ArgumentException("The window was not opened by MacPlatform.", nameof(window));

    /// <summary>Text dump of the window's accessibility subtree as an assistive client reads it through NSAccessibility (role[/subrole],
    /// label, value, identifier, enabled, focused, frame in view coordinates, allowed actions). The first call counts as an assistive
    /// client asking: it activates the tree.</summary>
    public static string AccessibilityDump(this Gpx.Window window) => Mac(window).AccessibilityDump();

    /// <summary>Performs an action on the element with this label through NSAccessibility (accessibilityPerformPress etc.).
    /// Returns 1 handled, 0 refused by the app, -1 action not allowed on that element, -2 no such element.</summary>
    public static int AccessibilityPerform(this Gpx.Window window, string label, AccessibilityAction action) =>
        Mac(window).AccessibilityPerform(label, action);

    /// <summary>True once an assistive client (or <see cref="AccessibilityDump"/>) asked AppKit for this window's elements.</summary>
    public static bool IsAccessibilityRequested(this Gpx.Window window) => Mac(window).AccessibilityRequested;

    /// <summary>Sends a sequence of synthetic keystrokes.</summary>
    public static void SimulateKeystrokes(this Gpx.Window window, string keystrokes) =>
        Mac(window).SimulateKeystrokes(keystrokes);

    /// <summary>Inserts synthetic text.</summary>
    public static void SimulateText(this Gpx.Window window, string text) =>
        Mac(window).SimulateText(text);

    /// <summary>Sends a synthetic key-down or key-up event.</summary>
    public static void SimulateKey(this Gpx.Window window, Keystroke k, bool down, bool isRepeat = false) =>
        Mac(window).SimulateKey(k, down, isRepeat);

    /// <summary>Sends a synthetic mouse click.</summary>
    public static void SimulateClick(this Gpx.Window window, Point position, MouseButton button = MouseButton.Left, Modifiers modifiers = default, int clickCount = 1) =>
        Mac(window).SimulateClick(position, button, modifiers, clickCount);

    /// <summary>Sends a synthetic mouse-down event.</summary>
    public static void SimulateMouseDown(this Gpx.Window window, Point p, MouseButton button = MouseButton.Left, Modifiers m = default, int clickCount = 1) =>
        Mac(window).SimulateMouseDown(p, button, m, clickCount);

    /// <summary>Sends a synthetic mouse-up event.</summary>
    public static void SimulateMouseUp(this Gpx.Window window, Point p, MouseButton button = MouseButton.Left, Modifiers m = default, int clickCount = 1) =>
        Mac(window).SimulateMouseUp(p, button, m, clickCount);

    /// <summary>Sends a synthetic mouse move or drag.</summary>
    public static void SimulateMouseMove(this Gpx.Window window, Point p, MouseButton? pressedButton = null, Modifiers m = default) =>
        Mac(window).SimulateMouseMove(p, pressedButton, m);

    /// <summary>Sends a synthetic mouse-exit event.</summary>
    public static void SimulateMouseExit(this Gpx.Window window, Point p) =>
        Mac(window).SimulateMouseExit(p);

    /// <summary>Sends a synthetic scroll event.</summary>
    public static void SimulateScroll(this Gpx.Window window, Point p, Point delta, bool precise = true, TouchPhase phase = TouchPhase.Moved, Modifiers m = default) =>
        Mac(window).SimulateScroll(p, delta, precise, phase, m);

    /// <summary>Commits text through the macOS text input client.</summary>
    public static void SimulateImeInsert(this Gpx.Window window, string text, Utf16Range? replacementRange = null) =>
        Mac(window).SimulateImeInsert(text, replacementRange);

    /// <summary>Sets a composition through the macOS text input client.</summary>
    public static void SimulateImeSetMarkedText(this Gpx.Window window, string text, Utf16Range selectedRange, Utf16Range? replacementRange = null) =>
        Mac(window).SimulateImeSetMarkedText(text, selectedRange, replacementRange);

    /// <summary>Clears marked text through the macOS text input client.</summary>
    public static void SimulateImeUnmark(this Gpx.Window window) =>
        Mac(window).SimulateImeUnmark();

    /// <summary>Posts a synthetic AppKit occlusion notification.</summary>
    public static void SimulateOcclusionChange(this Gpx.Window window) =>
        Mac(window).SimulateOcclusionChange();

    /// <summary>Sends a synthetic file-drop event.</summary>
    public static bool SimulateFileDrop(this Gpx.Window window, FileDropPhase phase, Point position, IReadOnlyList<string>? paths = null, string? pasteboardName = null) =>
        Mac(window).SimulateFileDrop(phase, position, paths, pasteboardName);

    /// <summary>Sends a synthetic pressure event.</summary>
    public static bool SimulatePressure(this Gpx.Window window, Point position, float pressure, int stage, Modifiers modifiers = default) =>
        Mac(window).SimulatePressure(position, pressure, stage, modifiers);

    /// <summary>Sends a synthetic magnification event.</summary>
    public static bool SimulateMagnify(this Gpx.Window window, Point position, float magnification, int nsEventPhase, Modifiers modifiers = default) =>
        Mac(window).SimulateMagnify(position, magnification, nsEventPhase, modifiers);
}
