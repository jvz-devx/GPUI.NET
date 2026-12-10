// Pure, OS-independent pieces of Win32 input translation (unit-tested on every OS). Behavior mirrors upstream gpui_windows
// keyboard.rs + events.rs (key names, wheel units, click counting), not their code.
namespace Gpx.Platform.Windows.Input;

internal static class Win32InputMapping
{
    public const int WHEEL_DELTA = 120;
    public const int VK_PROCESSKEY = 0xE5;

    // Key names and typed characters are mostly one ASCII character or f1..f24: shared strings, so a key press allocates none.
    static readonly string[] s_ascii = Enumerable.Range(0, 128).Select(i => ((char)i).ToString()).ToArray();
    static readonly string[] s_functionKeys = Enumerable.Range(1, 24).Select(i => "f" + i).ToArray();

    public static string CharString(char c) => c < 128 ? s_ascii[c] : c.ToString();

    // Gpx key name for a virtual-key code; unshiftedChar is MapVirtualKey(vk, MAPVK_VK_TO_CHAR) for layout-dependent OEM keys.
    public static string? KeyName(int vk, char unshiftedChar = '\0') => vk switch
    {
        0x08 => "backspace", 0x09 => "tab", 0x0D => "enter", 0x1B => "escape", 0x20 => "space",
        0x21 => "pageup", 0x22 => "pagedown", 0x23 => "end", 0x24 => "home",
        0x25 => "left", 0x26 => "up", 0x27 => "right", 0x28 => "down", 0x2D => "insert", 0x2E => "delete", 0x5D => "menu",
        >= 0x30 and <= 0x39 => s_ascii[vk],                     // '0'..'9'
        >= 0x41 and <= 0x5A => s_ascii[vk + 32],                // 'a'..'z'
        >= 0x70 and <= 0x87 => s_functionKeys[vk - 0x70],       // F1..F24
        >= 0x60 and <= 0x69 => s_ascii['0' + vk - 0x60],        // numpad digits
        0x6A => "*", 0x6B => "+", 0x6D => "-", 0x6E => ".", 0x6F => "/",
        _ when unshiftedChar >= ' ' && !char.IsControl(unshiftedChar) => CharString(char.ToLowerInvariant(unshiftedChar)),
        _ => null,
    };

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C or 0x14;

    // The typed text, or null for non-printing keys and with ctrl/cmd held (AltGr = ctrl+alt still types, as on Windows).
    public static string? KeyChar(string? typed, Modifiers m)
    {
        if (string.IsNullOrEmpty(typed) || m.Platform) return null;
        if (m.Control && !m.Alt) return null;
        foreach (var c in typed) if (char.IsControl(c)) return null;
        return typed;
    }

    // Signed x/y (GET_X_LPARAM / GET_Y_LPARAM).
    public static (int X, int Y) PointFromLParam(nint lParam) => ((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));

    // Lines, with upstream's signs: wheel forward = +y, WM_MOUSEHWHEEL tilt right = -x; Shift+vertical scrolls horizontally.
    public static Point WheelLines(short wheelDelta, bool horizontal, bool shift, int linesPerNotch, int charsPerNotch)
    {
        if (horizontal) return new Point(-wheelDelta / (float)WHEEL_DELTA * charsPerNotch, 0);
        float d = wheelDelta / (float)WHEEL_DELTA * linesPerNotch;
        return shift ? new Point(d, 0) : new Point(0, d);
    }
}

// Windows has no per-event click count unless CS_DBLCLKS is used.
internal sealed class ClickCounter
{
    MouseButton? _button;
    long _lastMs = long.MinValue / 2;
    int _x, _y, _count;
    public int Register(MouseButton button, int x, int y, long nowMs, uint doubleClickMs, int slopX, int slopY)
    {
        bool same = _button == button && nowMs - _lastMs <= doubleClickMs && Math.Abs(x - _x) <= slopX / 2 && Math.Abs(y - _y) <= slopY / 2;
        _count = same ? _count + 1 : 1;
        _button = button; _lastMs = nowMs; _x = x; _y = y;
        return _count;
    }
}
