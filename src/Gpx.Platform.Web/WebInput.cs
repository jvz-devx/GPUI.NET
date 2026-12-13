namespace Gpx.Platform.Web;

internal static class WebInput
{
    internal static string Role(AccessibilityRole role) => role switch
    {
        AccessibilityRole.TextInput => "textbox",
        AccessibilityRole.RadioButton => "radio",
        AccessibilityRole.Image => "img",
        AccessibilityRole.ProgressIndicator => "progressbar",
        AccessibilityRole.ScrollArea or AccessibilityRole.Canvas => "group",
        AccessibilityRole.StaticText or AccessibilityRole.Label => "",
        _ => role.ToString().ToLowerInvariant(),
    };

    // DOM reports motion of the viewport, Gpx reports motion of its contents.
    internal static ScrollDelta Wheel(Point delta, int mode, Size viewport) => mode switch
    {
        1 => new(delta * -1, false),
        2 => new(new(-delta.X * viewport.Width, -delta.Y * viewport.Height), true),
        _ => new(delta * -1, true),
    };

    internal static void Edit(IPlatformInputHandler? handler, string operation, string text)
    {
        if (handler is not { AcceptsTextInput: true } || handler is PlatformInputHandler { IsCurrentFocus: false }) return;
        switch (operation)
        {
            case "insert": handler.ReplaceTextInRange(null, text); break;
            case "mark": handler.ReplaceAndMarkTextInRange(null, text, new(text.Length, text.Length)); break;
            case "commit" when text.Length != 0 || handler.MarkedTextRange() != null:
                handler.CommitComposition(null, text);
                break;
        }
    }

    internal static PlatformInput Key(string key, int flags, bool down, bool repeat)
    {
        var modifiers = Decode(flags);
        if (key is "Control" or "Meta" or "Alt" or "Shift") return new ModifiersChangedEvent(modifiers);
        string name = key switch
        {
            " " => "space", "ArrowUp" => "up", "ArrowDown" => "down",
            "ArrowLeft" => "left", "ArrowRight" => "right", "ContextMenu" => "menu",
            _ => key.ToLowerInvariant(),
        };
        // Printable input arrives separately, after the browser has applied its keyboard layout and IME.
        var stroke = new Keystroke(modifiers, name);
        return down ? new KeyDownEvent(stroke, repeat) : new KeyUpEvent(stroke);
    }

    internal static Modifiers Decode(int flags) => new((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0);

    internal static MouseButton Button(int button) => button switch
    {
        0 => MouseButton.Left, 1 => MouseButton.Middle, 2 => MouseButton.Right, _ => MouseButton.Navigate,
    };

    internal static MouseButton? Pressed(int buttons) =>
        (buttons & 1) != 0 ? MouseButton.Left : (buttons & 2) != 0 ? MouseButton.Right :
        (buttons & 4) != 0 ? MouseButton.Middle : buttons == 0 ? null : MouseButton.Navigate;
}
