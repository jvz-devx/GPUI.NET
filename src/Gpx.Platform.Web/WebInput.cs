namespace Gpx.Platform.Web;

internal static class WebInput
{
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
