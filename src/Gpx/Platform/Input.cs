// Platform input events (GPUI: PlatformInput). Platforms produce events for the core dispatch tree.
// Positions are logical pixels in window content coordinates (top-left origin).
using System.Runtime.CompilerServices;
using System.Text;

namespace Gpx;

/// <summary>Modifier key state. Platform = Cmd on macOS.</summary>
public readonly record struct Modifiers(bool Control = false, bool Alt = false, bool Shift = false, bool Platform = false, bool Function = false)
{
    /// <summary>No modifiers pressed.</summary>
    public static readonly Modifiers None = default;
    /// <summary>True when any modifier is pressed.</summary>
    public bool Any => Control || Alt || Shift || Platform || Function;
    /// <summary>Only the platform key (Cmd on macOS).</summary>
    public static Modifiers Command => new(Platform: true);

    // Written out so key matching inlines it: the generated member compares each flag through EqualityComparer<bool>.
    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Equals(Modifiers other) =>
        Control == other.Control && Alt == other.Alt && Shift == other.Shift && Platform == other.Platform && Function == other.Function;

    // Same value as the generated record hash.
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        const int Factor = -1521134295;
        unchecked
        {
            return (((Control.GetHashCode() * Factor + Alt.GetHashCode()) * Factor + Shift.GetHashCode()) * Factor + Platform.GetHashCode()) * Factor
                + Function.GetHashCode();
        }
    }
}

/// <summary>A mouse button.</summary>
public enum MouseButton { /** <summary>Primary button.</summary> */ Left, /** <summary>Secondary button.</summary> */ Right, /** <summary>Middle button / wheel press.</summary> */ Middle, /** <summary>Back/forward side button.</summary> */ Navigate }

/// <summary>
/// A key press. Key names are single characters or named keys such as enter, tab, escape, backspace, delete, space,
/// left, right, up, down, home, end, pageup, pagedown, insert, menu and f1..f35. Platform letter and named keys are lowercase.
/// KeyChar is the text the press would type (with shift/alt applied), or null for non-printing keys.
/// Text form (Parse/ToString) mirrors GPUI: "cmd-shift-z", "ctrl-a", "alt-left", "enter".
/// </summary>
public sealed record Keystroke(Modifiers Modifiers, string Key, string? KeyChar = null)
{
    /// <summary>Parses the text form, e.g. "cmd-shift-z" or "enter". "secondary-" means cmd on macOS and ctrl elsewhere (GPUI).
    /// Do not combine <c>secondary</c> with <c>ctrl</c> or <c>cmd</c> (including their aliases).
    /// Modifier and named-key spellings ignore case. Write Shift explicitly for modified shortcuts, e.g. "ctrl-shift-s".
    /// The parser also accepts <c>unknown-</c> followed by digits for unmapped keys in recordings.</summary>
    /// <exception cref="FormatException">The keystroke has an invalid modifier or key.</exception>
    public static Keystroke Parse(string source) => Parse(source, secondaryIsPlatform: OperatingSystem.IsMacOS());
    /// <summary>Parses the text form with an explicit meaning for "secondary-": the platform key (macOS) or control (Windows, Linux).
    /// Do not combine <c>secondary</c> with <c>ctrl</c> or <c>cmd</c> (including their aliases).</summary>
    /// <exception cref="FormatException">The keystroke has an invalid modifier or key.</exception>
    public static Keystroke Parse(string source, bool secondaryIsPlatform)
    {
        ArgumentNullException.ThrowIfNull(source);
        int keyStart = source == "-" || source.EndsWith("--", StringComparison.Ordinal)
            ? source.Length - 1
            : source.LastIndexOf('-') + 1;
        const string unknownPrefix = "unknown-";
        int unknownStart = keyStart - unknownPrefix.Length;
        bool unknownKey = unknownStart >= 0 && keyStart < source.Length &&
            (unknownStart == 0 || source[unknownStart - 1] == '-') &&
            source.AsSpan(unknownStart, unknownPrefix.Length).Equals(unknownPrefix, StringComparison.OrdinalIgnoreCase) &&
            source.AsSpan(keyStart).IndexOfAnyExceptInRange('0', '9') < 0;
        if (unknownKey) keyStart = unknownStart;

        bool ctrl = false, alt = false, shift = false, cmd = false, fn = false, secondary = false;
        for (int start = 0; start < keyStart;)
        {
            int end = source.IndexOf('-', start);
            string token = source[start..end];
            switch (token.ToLowerInvariant())
            {
                case "ctrl" or "control" when !ctrl: ctrl = true; break;
                case "alt" or "option" when !alt: alt = true; break;
                case "shift" when !shift: shift = true; break;
                case "cmd" or "super" or "win" or "platform" when !cmd: cmd = true; break;
                case "fn" when !fn: fn = true; break;
                case "secondary" when !secondary: secondary = true; break;
                default: throw InvalidSyntax(source, $"unknown or repeated modifier '{token}'");
            }
            start = end + 1;
        }

        string key = source[keyStart..];
        if (key.Length == 0) throw InvalidSyntax(source, "missing key");
        var modifiers = new Modifiers(ctrl || (secondary && !secondaryIsPlatform), alt, shift,
            cmd || (secondary && secondaryIsPlatform), fn);
        if (secondary && (ctrl || cmd))
            throw InvalidSyntax(source, "'secondary' cannot be combined with 'ctrl' or 'cmd'");
        if (Rune.TryGetRuneAt(key, 0, out var character) && character.Utf16SequenceLength == key.Length &&
            !Rune.IsWhiteSpace(character) && !Rune.IsControl(character))
            return new Keystroke(modifiers, modifiers.Any && key.Length == 1 && char.IsAsciiLetterUpper(key[0]) ? key.ToLowerInvariant() : key);

        string name = key.ToLowerInvariant();
        if ((secondary && name is "ctrl" or "control" or "cmd" or "super" or "win" or "platform") ||
            ((ctrl || cmd) && name == "secondary"))
            throw InvalidSyntax(source, "'secondary' cannot be combined with 'ctrl' or 'cmd'");
        // "secondary-secondary" names one modifier twice, the second time as the key. Upstream (keystroke.rs parse_internal at
        // 7c643f45) ORs a repeated modifier and, when every component is a modifier, makes it the key with the modifier cleared, so
        // the stroke equals "secondary" alone. Gpx keeps a lone "secondary" as the key name, so this is the key with no secondary
        // modifier. Before, it was ctrl (or cmd) + "secondary", whose text "ctrl-secondary" does not parse.
        if (secondary && name == "secondary")
            modifiers = secondaryIsPlatform ? modifiers with { Platform = false } : modifiers with { Control = false };
        if (unknownKey || name is "enter" or "tab" or "escape" or "backspace" or "delete" or "space" or "left" or "right" or
            "up" or "down" or "home" or "end" or "pageup" or "pagedown" or "insert" or "menu" or
            "shift" or "control" or "ctrl" or "alt" or "platform" or "cmd" or "function" or "fn" or "secondary" ||
            IsFunctionKey(name))
            return new Keystroke(modifiers, name);

        throw InvalidSyntax(source, $"unknown key '{key}'");
    }

    static bool IsFunctionKey(string name) => name is ['f', >= '1' and <= '9'] or
        ['f', '1' or '2', >= '0' and <= '9'] or ['f', '3', >= '0' and <= '5'];

    internal static FormatException InvalidSyntax(string source, string reason) =>
        new($"Invalid keystroke '{source}': {reason}. Use '-' between modifiers and the key, e.g. 'ctrl-s' or 'cmd-shift-k'.");

    /// <inheritdoc/>
    public override string ToString()
    {
        var m = Modifiers; var s = "";
        if (m.Control) s += "ctrl-"; if (m.Alt) s += "alt-"; if (m.Shift) s += "shift-"; if (m.Platform) s += "cmd-"; if (m.Function) s += "fn-";
        return s + Key;
    }
}

/// <summary>Base of every platform input event.</summary>
public abstract record PlatformInput;
/// <summary>A key was pressed (IsHeld = auto-repeat).</summary>
public sealed record KeyDownEvent(Keystroke Keystroke, bool IsHeld = false) : PlatformInput;
/// <summary>A key was released.</summary>
public sealed record KeyUpEvent(Keystroke Keystroke) : PlatformInput;
/// <summary>The set of pressed modifier keys changed.</summary>
public sealed record ModifiersChangedEvent(Modifiers Modifiers) : PlatformInput;
/// <summary>A mouse button was pressed (FirstMouse = the click also activated the window).</summary>
public sealed record MouseDownEvent(MouseButton Button, Point Position, Modifiers Modifiers, int ClickCount = 1, bool FirstMouse = false) : PlatformInput;
/// <summary>A mouse button was released.</summary>
public sealed record MouseUpEvent(MouseButton Button, Point Position, Modifiers Modifiers, int ClickCount = 1) : PlatformInput;
/// <summary>The mouse moved inside the window (PressedButton = drag).</summary>
public sealed record MouseMoveEvent(Point Position, MouseButton? PressedButton, Modifiers Modifiers) : PlatformInput;
/// <summary>The mouse left the window.</summary>
public sealed record MouseExitEvent(Point Position, MouseButton? PressedButton, Modifiers Modifiers) : PlatformInput;
/// <summary>Phase of a scroll gesture.</summary>
public enum TouchPhase { /** <summary>Gesture began.</summary> */ Started, /** <summary>Gesture continues.</summary> */ Moved, /** <summary>Gesture ended.</summary> */ Ended }
/// <summary>Precise = pixel deltas (trackpad); otherwise Delta is in lines.</summary>
public readonly record struct ScrollDelta(Point Delta, bool Precise)
{
    /// <summary>Pixel delta; line deltas are multiplied by lineHeight.</summary>
    public Point PixelDelta(float lineHeight) => Precise ? Delta : Delta * lineHeight;
}
/// <summary>Scroll wheel or trackpad scroll.</summary>
public sealed record ScrollWheelEvent(Point Position, ScrollDelta Delta, Modifiers Modifiers, TouchPhase Phase = TouchPhase.Moved) : PlatformInput;
/// <summary>Stage of a force-touch trackpad press (GPUI: PressureStage).</summary>
public enum PressureStage { /** <summary>No pressure.</summary> */ Zero, /** <summary>Normal click pressure.</summary> */ Normal, /** <summary>Pressed hard enough for a force click.</summary> */ Force }
/// <summary>Force-touch trackpad pressure changed (macOS; GPUI: MousePressureEvent). Pressure is 0..1 within Stage.</summary>
public sealed record MousePressureEvent(Point Position, float Pressure, PressureStage Stage, Modifiers Modifiers) : PlatformInput;
/// <summary>Trackpad pinch/magnify (GPUI: PinchEvent). Delta &gt; 0 zooms in (0.1 = 10% larger), &lt; 0 zooms out.</summary>
public sealed record PinchEvent(Point Position, float Delta, Modifiers Modifiers, TouchPhase Phase = TouchPhase.Moved) : PlatformInput;
/// <summary>
/// Paths of files dragged in from the OS (GPUI: ExternalPaths). While they are over the window they are the active drag value,
/// so <c>.OnDrop&lt;ExternalPaths&gt;(...)</c> and <c>.DragOver&lt;ExternalPaths&gt;(...)</c> work as for in-app drags.
/// </summary>
public sealed record ExternalPaths(IReadOnlyList<string> Paths)
{
    /// <summary>Equal when both hold the same paths in the same order.</summary>
    public bool Equals(ExternalPaths? other) => other is not null && Paths.SequenceEqual(other.Paths);
    /// <summary>Hash over the paths.</summary>
    public override int GetHashCode() { var h = new HashCode(); foreach (var p in Paths) h.Add(p); return h.ToHashCode(); }
}
/// <summary>Step of an OS file drag over a window (GPUI: FileDropEvent variants).</summary>
public enum FileDropPhase
{
    /** <summary>Files entered the window (Paths set).</summary> */ Entered,
    /** <summary>The drag moved over the window.</summary> */ Pending,
    /** <summary>The files were dropped.</summary> */ Submit,
    /** <summary>The drag left the window without a drop.</summary> */ Exited,
}
/// <summary>
/// An OS file drag over the window (GPUI: FileDropEvent). Core turns it into an in-app drag of <see cref="ExternalPaths"/>: Entered/Pending
/// are mouse moves with the left button held, Submit is a mouse up (the result's Propagate is false when a drop target took the files),
/// Exited cancels the drag. Platforms send Entered with the paths, then Pending, then Submit or Exited.
/// </summary>
public sealed record FileDropEvent(FileDropPhase Phase, Point Position, ExternalPaths? Paths = null) : PlatformInput;

/// <summary>Result of dispatching a platform input event (GPUI: DispatchEventResult).</summary>
public readonly record struct DispatchEventResult(bool Propagate, bool DefaultPrevented)
{
    /// <summary>Not handled: the platform should continue default processing.</summary>
    public static readonly DispatchEventResult Unhandled = new(true, false);
    /// <summary>Handled: default processing is suppressed.</summary>
    public static readonly DispatchEventResult Handled = new(false, true);
}

/// <summary>UTF-16 code-unit range [Start, End) used across the platform text-input boundary (as GPUI does).</summary>
public readonly record struct Utf16Range(int Start, int End)
{
    /// <summary>Number of code units.</summary>
    public int Length => End - Start;
    /// <summary>True when the range has no code units.</summary>
    public bool IsEmpty => End <= Start;
}

/// <summary>Selection reported to the platform IME. Reversed = the caret is at Start.</summary>
public readonly record struct Utf16Selection(Utf16Range Range, bool Reversed);

/// <summary>
/// Text input bridge between the platform IME (NSTextInputClient on macOS) and the focused element
/// (GPUI: InputHandler / PlatformInputHandler). Set via IPlatformWindow.SetInputHandler by the Window on every
/// frame where a focused element registered one. All ranges are UTF-16 offsets into the element's document.
/// Bounds are window-content logical pixels.
/// </summary>
internal interface IPlatformInputHandler
{
    /// <summary>Current selection, or null when there is none.</summary>
    Utf16Selection? SelectedTextRange(bool ignoreDisabledInput);
    /// <summary>Range of the marked (composing) text, if any.</summary>
    Utf16Range? MarkedTextRange();
    /// <summary>Text in the range; adjustedRange is the range actually returned.</summary>
    string? TextForRange(Utf16Range range, out Utf16Range adjustedRange);
    /// <summary>Replaces the range (or the marked text / selection when null) with text and unmarks.</summary>
    void ReplaceTextInRange(Utf16Range? replacementRange, string text);
    /// <summary>Commits IME text as part of the current composition's undo step.</summary>
    /// <remarks>
    /// A platform may first commit empty text to remove preedit before dispatching a key binding, then commit the
    /// unhandled key's text with <paramref name="followsPreeditRemoval"/> set. Group the two calls only if the editor
    /// did not change in between. The default treats each call as an ordinary replacement.
    /// </remarks>
    void CommitComposition(Utf16Range? replacementRange, string text, bool followsPreeditRemoval = false)
        => ReplaceTextInRange(replacementRange, text);
    /// <summary>Replaces the range with newText and marks it as composing text.</summary>
    void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange);
    /// <summary>Commits the marked text.</summary>
    void UnmarkText();
    /// <summary>Window bounds of the range (for the IME candidate window).</summary>
    Bounds? BoundsForRange(Utf16Range range);
    /// <summary>UTF-16 index at a window point, if any.</summary>
    int? CharacterIndexForPoint(Point point);
    /// <summary>False when the element is read-only.</summary>
    bool AcceptsTextInput { get; }
    /// <summary>True when the focused text input is a secure (password) field (default false). Platforms use it for OS-level
    /// protection such as macOS secure event input; the core reports it from <c>.AriaSecure()</c> or
    /// <see cref="IElementInputHandler.IsSecure"/>.</summary>
    bool IsSecure => false;
}

/// <summary>Mouse cursor shape.</summary>
public enum CursorStyle { /** <summary>Default arrow.</summary> */ Arrow, /** <summary>Text cursor.</summary> */ IBeam, /** <summary>Link / clickable.</summary> */ PointingHand, /** <summary>Dragging.</summary> */ ClosedHand, /** <summary>Draggable.</summary> */ OpenHand, /** <summary>Horizontal resize.</summary> */ ResizeLeftRight, /** <summary>Vertical resize.</summary> */ ResizeUpDown, /** <summary>Action not allowed.</summary> */ OperationNotAllowed,
    // Cursor styles follow upstream gpui CursorStyle @7c643f45. Platforms without a native match fall back to Arrow and say so in their docs.
    /** <summary>Crosshair (precise selection).</summary> */ Crosshair,
    /** <summary>Resize toward the left edge.</summary> */ ResizeLeft,
    /** <summary>Resize toward the right edge.</summary> */ ResizeRight,
    /** <summary>Resize toward the top edge.</summary> */ ResizeUp,
    /** <summary>Resize toward the bottom edge.</summary> */ ResizeDown,
    /** <summary>Diagonal resize, top-left ↔ bottom-right (nwse).</summary> */ ResizeUpLeftDownRight,
    /** <summary>Diagonal resize, top-right ↔ bottom-left (nesw).</summary> */ ResizeUpRightDownLeft,
    /** <summary>Column resize (col-resize).</summary> */ ResizeColumn,
    /** <summary>Row resize (row-resize).</summary> */ ResizeRow,
    /** <summary>Text cursor for vertical layout.</summary> */ IBeamCursorForVerticalLayout,
    /** <summary>Drag will create a link/alias.</summary> */ DragLink,
    /** <summary>Drag will copy.</summary> */ DragCopy,
    /** <summary>Context menu available.</summary> */ ContextualMenu }
