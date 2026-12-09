// Pure, OS-independent pieces of Win32 input translation (unit-tested on every OS by tests/Gpx.Windows.Tests).
// Behavior mirrors gpui_windows/src/keyboard.rs + events.rs (key names, wheel units, click counting) — not their code.
namespace Gpx.Platform.Windows.Input;

internal static class Win32InputMapping
{
    public const int WHEEL_DELTA = 120;
    public const int VK_PROCESSKEY = 0xE5;

    // Key names and typed characters are mostly one ASCII character or f1..f24: shared strings, so a key press allocates none.
    static readonly string[] s_ascii = AsciiStrings();
    static readonly string[] s_functionKeys = FunctionKeyNames();

    static string[] AsciiStrings()
    {
        var table = new string[128];
        for (int i = 0; i < table.Length; i++) table[i] = ((char)i).ToString();
        return table;
    }

    static string[] FunctionKeyNames()
    {
        var table = new string[24];
        for (int i = 0; i < table.Length; i++) table[i] = "f" + (i + 1);
        return table;
    }

    /// <summary>The one-character string for <paramref name="c"/>: a shared instance for ASCII, a new string otherwise.</summary>
    public static string CharString(char c) => c < 128 ? s_ascii[c] : c.ToString();

    /// <summary>Gpx key name (src/Gpx/Platform/Input.cs) for a virtual-key code. unshiftedChar is MapVirtualKey(vk, MAPVK_VK_TO_CHAR)
    /// for OEM keys (layout-dependent punctuation); null when unknown.</summary>
    public static string? KeyName(int vk, char unshiftedChar = '\0')
    {
        switch (vk)
        {
            case 0x08: return "backspace";
            case 0x09: return "tab";
            case 0x0D: return "enter";
            case 0x1B: return "escape";
            case 0x20: return "space";
            case 0x21: return "pageup";
            case 0x22: return "pagedown";
            case 0x23: return "end";
            case 0x24: return "home";
            case 0x25: return "left";
            case 0x26: return "up";
            case 0x27: return "right";
            case 0x28: return "down";
            case 0x2D: return "insert";
            case 0x2E: return "delete";
            case 0x5D: return "menu";
        }
        if (vk is >= 0x30 and <= 0x39) return s_ascii[vk];                                 // '0'..'9'
        if (vk is >= 0x41 and <= 0x5A) return s_ascii[vk + 32];                            // 'a'..'z'
        if (vk is >= 0x70 and <= 0x87) return s_functionKeys[vk - 0x70];                    // F1..F24
        if (vk is >= 0x60 and <= 0x69) return s_ascii['0' + vk - 0x60];                     // numpad digits
        switch (vk)
        {
            case 0x6A: return "*";
            case 0x6B: return "+";
            case 0x6D: return "-";
            case 0x6E: return ".";
            case 0x6F: return "/";
        }
        if (unshiftedChar >= ' ' && !char.IsControl(unshiftedChar)) return CharString(char.ToLowerInvariant(unshiftedChar));
        return null;
    }

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C or 0x14;

    /// <summary>KeyChar per the input contract: the typed text, or null for non-printing keys and when ctrl/cmd is held
    /// (AltGr = ctrl+alt still types, as on Windows).</summary>
    public static string? KeyChar(string? typed, Modifiers m)
    {
        if (string.IsNullOrEmpty(typed)) return null;
        if (m.Platform) return null;
        if (m.Control && !m.Alt) return null;
        foreach (var c in typed) if (char.IsControl(c)) return null;
        return typed;
    }

    /// <summary>Signed x/y from a mouse message lParam (GET_X_LPARAM / GET_Y_LPARAM).</summary>
    public static (int X, int Y) PointFromLParam(nint lParam) => ((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));

    /// <summary>Wheel delta in lines. Vertical: wheel forward (positive) = +y. Horizontal (WM_MOUSEHWHEEL): tilt right = -x,
    /// matching gpui_windows events.rs sign conventions. Shift+vertical wheel scrolls horizontally there as well.</summary>
    public static Point WheelLines(short wheelDelta, bool horizontal, bool shift, int linesPerNotch, int charsPerNotch)
    {
        if (horizontal) return new Point(-wheelDelta / (float)WHEEL_DELTA * charsPerNotch, 0);
        float d = wheelDelta / (float)WHEEL_DELTA * linesPerNotch;
        return shift ? new Point(d, 0) : new Point(0, d);
    }
}

/// <summary>Click counting for mouse-down events (Windows has no per-event click count unless CS_DBLCLKS is used).</summary>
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
