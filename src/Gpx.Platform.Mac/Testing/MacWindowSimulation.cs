namespace Gpx.Platform.Mac.Testing;

/// <summary>Injects synthetic input into a window for tests and diagnostics.</summary>
public static class MacWindowSimulation
{
    /// <summary>Clicks at a window-content point through AppKit (mouse down + up NSEvents).</summary>
    public static void PostMouseClick(IPlatformWindow w, Point p, MouseButton b = MouseButton.Left, int clickCount = 1, Modifiers m = default)
        => RequireMacWindow(w).SimulateClick(p, b, m, clickCount);

    /// <summary>Moves (or drags, when <paramref name="pressed"/> is set) the mouse through AppKit.</summary>
    public static void PostMouseMove(IPlatformWindow w, Point p, MouseButton? pressed = null) => RequireMacWindow(w).SimulateMouseMove(p, pressed);

    /// <summary>Types keystrokes ("cmd-s", "a b enter") as key NSEvents through AppKit.</summary>
    public static void PostKeystroke(IPlatformWindow w, string keystrokes) => RequireMacWindow(w).SimulateKeystrokes(keystrokes);

    /// <summary>Types text: each US-ANSI-typeable character as key down/up NSEvents (→ keyDown → interpretKeyEvents → insertText),
    /// anything else (non-ASCII, emoji, CJK) via insertText, the way an input method commits text.</summary>
    public static void PostText(IPlatformWindow w, string text) => RequireMacWindow(w).SimulateText(text);

    /// <summary>Sets IME marked text through the NSTextInputClient path, as an input method would.</summary>
    public static void PostMarkedText(IPlatformWindow w, string marked, Utf16Range selected) => RequireMacWindow(w).SimulateImeSetMarkedText(marked, selected);

    /// <summary>Posts a precise (trackpad-style) scroll wheel event built from a CGEvent.</summary>
    public static void PostScrollWheel(IPlatformWindow w, Point p, Point deltaPx, TouchPhase phase = TouchPhase.Moved)
        => RequireMacWindow(w).SimulateScroll(p, deltaPx, precise: true, phase);

    static MacWindow RequireMacWindow(IPlatformWindow w) => w as MacWindow ?? throw new ArgumentException("not a MacWindow", nameof(w));

    /// <summary>Sends a sequence of synthetic keystrokes.</summary>
    public static void SimulateKeystrokes(this MacWindow window, string keystrokes) =>
        window.SimulateKeystrokes(keystrokes);

    /// <summary>Inserts synthetic text.</summary>
    public static void SimulateText(this MacWindow window, string text) =>
        window.SimulateText(text);

    /// <summary>Sends a synthetic key-down or key-up event.</summary>
    public static void SimulateKey(this MacWindow window, Keystroke k, bool down, bool isRepeat = false) =>
        window.SimulateKey(k, down, isRepeat);

    /// <summary>Sends a synthetic mouse click.</summary>
    public static void SimulateClick(this MacWindow window, Point position, MouseButton button = MouseButton.Left, Modifiers modifiers = default, int clickCount = 1) =>
        window.SimulateClick(position, button, modifiers, clickCount);

    /// <summary>Sends a synthetic mouse-down event.</summary>
    public static void SimulateMouseDown(this MacWindow window, Point p, MouseButton button = MouseButton.Left, Modifiers m = default, int clickCount = 1) =>
        window.SimulateMouseDown(p, button, m, clickCount);

    /// <summary>Sends a synthetic mouse-up event.</summary>
    public static void SimulateMouseUp(this MacWindow window, Point p, MouseButton button = MouseButton.Left, Modifiers m = default, int clickCount = 1) =>
        window.SimulateMouseUp(p, button, m, clickCount);

    /// <summary>Sends a synthetic mouse move or drag.</summary>
    public static void SimulateMouseMove(this MacWindow window, Point p, MouseButton? pressedButton = null, Modifiers m = default) =>
        window.SimulateMouseMove(p, pressedButton, m);

    /// <summary>Sends a synthetic mouse-exit event.</summary>
    public static void SimulateMouseExit(this MacWindow window, Point p) =>
        window.SimulateMouseExit(p);

    /// <summary>Sends a synthetic scroll event.</summary>
    public static void SimulateScroll(this MacWindow window, Point p, Point delta, bool precise = true, TouchPhase phase = TouchPhase.Moved, Modifiers m = default) =>
        window.SimulateScroll(p, delta, precise, phase, m);

    /// <summary>Commits text through the macOS text input client.</summary>
    public static void SimulateImeInsert(this MacWindow window, string text, Utf16Range? replacementRange = null) =>
        window.SimulateImeInsert(text, replacementRange);

    /// <summary>Sets a composition through the macOS text input client.</summary>
    public static void SimulateImeSetMarkedText(this MacWindow window, string text, Utf16Range selectedRange, Utf16Range? replacementRange = null) =>
        window.SimulateImeSetMarkedText(text, selectedRange, replacementRange);

    /// <summary>Clears marked text through the macOS text input client.</summary>
    public static void SimulateImeUnmark(this MacWindow window) =>
        window.SimulateImeUnmark();

    /// <summary>Posts a synthetic AppKit occlusion notification.</summary>
    public static void SimulateOcclusionChange(this MacWindow window) =>
        window.SimulateOcclusionChange();

    /// <summary>Sends a synthetic file-drop event.</summary>
    public static bool SimulateFileDrop(this MacWindow window, FileDropPhase phase, Point position, IReadOnlyList<string>? paths = null, string? pasteboardName = null) =>
        window.SimulateFileDrop(phase, position, paths, pasteboardName);

    /// <summary>Sends a synthetic pressure event.</summary>
    public static bool SimulatePressure(this MacWindow window, Point position, float pressure, int stage, Modifiers modifiers = default) =>
        window.SimulatePressure(position, pressure, stage, modifiers);

    /// <summary>Sends a synthetic magnification event.</summary>
    public static bool SimulateMagnify(this MacWindow window, Point position, float magnification, int nsEventPhase, Modifiers modifiers = default) =>
        window.SimulateMagnify(position, magnification, nsEventPhase, modifiers);
}
