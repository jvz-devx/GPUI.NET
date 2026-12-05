// PHASE-1 CONTRACT (lead). Platform input events (GPUI: PlatformInput). Producer: platform (agent A / headless B).
// Consumer: Window input dispatch (agent C). Positions are logical pixels in window content coordinates (top-left origin).
namespace Gpx;

/// <summary>Modifier key state. Platform = Cmd on macOS.</summary>
public readonly record struct Modifiers(bool Control = false, bool Alt = false, bool Shift = false, bool Platform = false, bool Function = false)
{
    public static readonly Modifiers None = default;
    public bool Any => Control || Alt || Shift || Platform || Function;
    public static Modifiers Command => new(Platform: true);
}

public enum MouseButton { Left, Right, Middle, Navigate }

/// <summary>
/// A key press. Key names are lowercase: "a".."z", "0".."9", punctuation as the unshifted character,
/// and named keys: enter, tab, escape, backspace, delete, space, left, right, up, down, home, end, pageup, pagedown, f1..f12.
/// KeyChar is the text the press would type (with shift/alt applied), or null for non-printing keys.
/// Text form (Parse/ToString) mirrors GPUI: "cmd-shift-z", "ctrl-a", "alt-left", "enter".
/// </summary>
public sealed record Keystroke(Modifiers Modifiers, string Key, string? KeyChar = null)
{
    public static Keystroke Parse(string source)
    {
        var parts = source.Split('-');
        bool ctrl = false, alt = false, shift = false, cmd = false, fn = false;
        string key = "";
        for (int i = 0; i < parts.Length; i++)
        {
            var p = parts[i];
            if (p.Length == 0 && i == parts.Length - 1) { key = "-"; break; }
            if (i < parts.Length - 1)
            {
                switch (p)
                {
                    case "ctrl": case "control": ctrl = true; continue;
                    case "alt": case "option": alt = true; continue;
                    case "shift": shift = true; continue;
                    case "cmd": case "super": case "win": case "platform": cmd = true; continue;
                    case "fn": fn = true; continue;
                }
            }
            key = p;
        }
        return new Keystroke(new Modifiers(ctrl, alt, shift, cmd, fn), key);
    }
    public override string ToString()
    {
        var m = Modifiers; var s = "";
        if (m.Control) s += "ctrl-"; if (m.Alt) s += "alt-"; if (m.Shift) s += "shift-"; if (m.Platform) s += "cmd-"; if (m.Function) s += "fn-";
        return s + Key;
    }
}

/// <summary>Base of every platform input event.</summary>
public abstract record PlatformInput;
public sealed record KeyDownEvent(Keystroke Keystroke, bool IsHeld = false) : PlatformInput;
public sealed record KeyUpEvent(Keystroke Keystroke) : PlatformInput;
public sealed record ModifiersChangedEvent(Modifiers Modifiers) : PlatformInput;
public sealed record MouseDownEvent(MouseButton Button, Point Position, Modifiers Modifiers, int ClickCount = 1, bool FirstMouse = false) : PlatformInput;
public sealed record MouseUpEvent(MouseButton Button, Point Position, Modifiers Modifiers, int ClickCount = 1) : PlatformInput;
public sealed record MouseMoveEvent(Point Position, MouseButton? PressedButton, Modifiers Modifiers) : PlatformInput;
public sealed record MouseExitEvent(Point Position, MouseButton? PressedButton, Modifiers Modifiers) : PlatformInput;
public enum TouchPhase { Started, Moved, Ended }
/// <summary>Precise = pixel deltas (trackpad); otherwise Delta is in lines.</summary>
public readonly record struct ScrollDelta(Point Delta, bool Precise)
{
    /// <summary>Pixel delta; line deltas are multiplied by lineHeight.</summary>
    public Point PixelDelta(float lineHeight) => Precise ? Delta : Delta * lineHeight;
}
public sealed record ScrollWheelEvent(Point Position, ScrollDelta Delta, Modifiers Modifiers, TouchPhase Phase = TouchPhase.Moved) : PlatformInput;

/// <summary>Result of dispatching a platform input event (GPUI: DispatchEventResult).</summary>
public readonly record struct DispatchEventResult(bool Propagate, bool DefaultPrevented)
{
    public static readonly DispatchEventResult Unhandled = new(true, false);
    public static readonly DispatchEventResult Handled = new(false, true);
}

/// <summary>UTF-16 code-unit range [Start, End) used across the platform text-input boundary (as GPUI does).</summary>
public readonly record struct Utf16Range(int Start, int End)
{
    public int Length => End - Start;
    public bool IsEmpty => End <= Start;
}

/// <summary>Selection reported to the platform IME. Reversed = the caret is at Start.</summary>
public readonly record struct Utf16Selection(Utf16Range Range, bool Reversed);

/// <summary>
/// Text input bridge between the platform IME (NSTextInputClient on macOS) and the focused element
/// (GPUI: InputHandler / PlatformInputHandler). Set via IPlatformWindow.SetInputHandler by the Window (agent C) on every
/// frame where a focused element registered one. All ranges are UTF-16 offsets into the element's document.
/// Bounds are window-content logical pixels.
/// </summary>
public interface IPlatformInputHandler
{
    Utf16Selection? SelectedTextRange(bool ignoreDisabledInput);
    Utf16Range? MarkedTextRange();
    string? TextForRange(Utf16Range range, out Utf16Range adjustedRange);
    void ReplaceTextInRange(Utf16Range? replacementRange, string text);
    void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange);
    void UnmarkText();
    Bounds? BoundsForRange(Utf16Range range);
    int? CharacterIndexForPoint(Point point);
    bool AcceptsTextInput { get; }
}

public enum CursorStyle { Arrow, IBeam, PointingHand, ClosedHand, OpenHand, ResizeLeftRight, ResizeUpDown, OperationNotAllowed }
