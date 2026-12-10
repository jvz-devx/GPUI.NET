// Shortcut text for native Win32 menus (pure; portable tests): "ctrl-shift-p" → "Ctrl+Shift+P", "cmd-k cmd-s" → "Win+K, Win+S".
// Modifier order and the platform key = Windows key follow upstream (gpui keystroke.rs); words use the Win32 menu convention.
namespace Gpx.Platform.Windows.Input;

internal static class WindowsKeyDisplay
{
    // Unparseable text is shown as written; null or blank yields "".
    public static string Format(string? keystrokes)
    {
        if (string.IsNullOrWhiteSpace(keystrokes)) return "";
        var strokes = new List<string>();
        foreach (var stroke in keystrokes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Keystroke k;
            try { k = Keystroke.Parse(stroke); }
            catch (FormatException) { return keystrokes; }
            var parts = new List<string>(5);
            if (k.Modifiers.Control) parts.Add("Ctrl");
            if (k.Modifiers.Alt) parts.Add("Alt");
            if (k.Modifiers.Platform) parts.Add("Win");
            if (k.Modifiers.Shift) parts.Add("Shift");
            if (k.Modifiers.Function) parts.Add("Fn");
            parts.Add(KeyName(k.Key));
            strokes.Add(string.Join("+", parts));
        }
        return string.Join(", ", strokes);
    }

    public static string KeyName(string key) => key switch
    {
        "" => "",
        "enter" => "Enter", "escape" => "Esc", "backspace" => "Backspace", "delete" => "Del", "insert" => "Ins", "tab" => "Tab",
        "space" => "Space", "left" => "Left", "right" => "Right", "up" => "Up", "down" => "Down", "home" => "Home", "end" => "End",
        "pageup" => "PgUp", "pagedown" => "PgDn",
        { Length: 1 } one => one.ToUpperInvariant(),
        ['f', .. var n] when n.Length is 1 or 2 && n.All(char.IsAsciiDigit) => "F" + n,
        var other => char.ToUpperInvariant(other[0]) + other[1..],
    };
}
