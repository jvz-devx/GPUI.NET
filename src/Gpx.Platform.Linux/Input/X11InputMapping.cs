// Pure, OS-independent pieces of X11 input translation (unit-tested on every OS by tests/Gpx.Linux.Tests portable/*).
// Behavior mirrors gpui_linux/src/linux/platform.rs keystroke_from_xkb + x11/client.rs (key names, modifier bits, wheel buttons,
// click counting) — not its code. One deliberate difference, required by the Gpx input contract (src/Gpx/Platform/Input.cs): the
// key name is the UNSHIFTED key ("shift-1", not "!"), as on the macOS and Windows backends; upstream Linux reports the shifted symbol.
namespace Gpx.Platform.Linux.Input;

/// <summary>Keysym/modifier/button translation shared by the X11 backend and its tests.</summary>
internal static class X11InputMapping
{
    /// <summary>X11 modifier state bits (X.h).</summary>
    public const uint ShiftMask = 1, LockMask = 2, ControlMask = 4, Mod1Mask = 8, Mod4Mask = 64;

    /// <summary>Gpx modifiers from an X event state field: Mod1 = Alt, Mod4 = Super = Platform (GPUI's "platform" key on Linux).</summary>
    public static Modifiers ModifiersFromState(uint state) =>
        new(Control: (state & ControlMask) != 0, Alt: (state & Mod1Mask) != 0, Shift: (state & ShiftMask) != 0, Platform: (state & Mod4Mask) != 0);

    /// <summary>The modifier a modifier keysym controls, or null for other keys.</summary>
    public static string? ModifierOf(uint keysym) => keysym switch
    {
        0xffe1 or 0xffe2 => "shift",
        0xffe3 or 0xffe4 => "control",
        0xffe9 or 0xffea or 0xffe7 or 0xffe8 => "alt",
        0xffeb or 0xffec => "platform",
        0xffe5 or 0xfe03 or 0xff7f => "lock",   // Caps_Lock, ISO_Level3_Shift (AltGr), Num_Lock: not reported as Gpx modifiers
        _ => null,
    };

    /// <summary>Modifiers after a modifier key press/release (the X state field holds the state *before* the event).</summary>
    public static Modifiers Apply(Modifiers before, uint keysym, bool pressed) => ModifierOf(keysym) switch
    {
        "shift" => before with { Shift = pressed },
        "control" => before with { Control = pressed },
        "alt" => before with { Alt = pressed },
        "platform" => before with { Platform = pressed },
        _ => before,
    };

    // Key events hand out strings from these tables instead of building one per event. Each entry is made with the expression the
    // event path used before, so the names are the same strings by value.
    static readonly string[] s_chars = CreateChars();                 // one-character strings for U+0000..U+00FF
    static readonly string[] s_functionKeys = CreateFunctionKeys();   // "f1".."f35"
    static readonly string?[] s_printableNames = CreatePrintableNames();

    static string[] CreateChars()
    {
        var chars = new string[256];
        for (int i = 0; i < chars.Length; i++) chars[i] = ((char)i).ToString();
        return chars;
    }

    static string[] CreateFunctionKeys()
    {
        var names = new string[35];
        for (uint i = 0; i < names.Length; i++) names[i] = "f" + (i + 1);
        return names;
    }

    static string?[] CreatePrintableNames()
    {
        var names = new string?[256];
        for (int c = 0x20; c < names.Length; c++)
        {
            if (c is >= 0x7f and < 0xa0) continue;
            string name = char.ConvertFromUtf32(c).ToLowerInvariant();
            names[c] = name.Length == 1 && name[0] < 256 ? s_chars[name[0]] : name;
        }
        return names;
    }

    /// <summary>Text typed by a key, from the UTF-8 bytes the keymap gives for it. One character up to U+00FF is a shared string.</summary>
    public static string TypedUtf8(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length == 1 && utf8[0] < 0x80) return s_chars[utf8[0]];
        // U+0080..U+00FF is the lead byte C2 or C3 and one continuation byte.
        if (utf8.Length == 2 && (utf8[0] is 0xc2 or 0xc3) && (utf8[1] & 0xc0) == 0x80) return s_chars[((utf8[0] & 0x1f) << 6) | (utf8[1] & 0x3f)];
        return System.Text.Encoding.UTF8.GetString(utf8);
    }

    /// <summary>Text typed by a key, from the Latin-1 bytes XLookupString gives for it. One character is a shared string.</summary>
    public static string TypedLatin1(ReadOnlySpan<byte> latin1) =>
        latin1.Length == 1 ? s_chars[latin1[0]] : System.Text.Encoding.Latin1.GetString(latin1);

    /// <summary>Gpx key name for a keysym. levelZeroKeysym is the key's unshifted keysym (layout level 0), levelZeroChar its
    /// Unicode value (0 when none). Returns null for keys Gpx does not name (modifiers, dead keys without a character).</summary>
    public static string? KeyName(uint keysym, uint levelZeroKeysym, uint levelZeroChar)
    {
        switch (keysym)
        {
            case 0xff0d: case 0xff8d: return "enter";          // Return, KP_Enter
            case 0xff09: case 0xfe20: return "tab";            // Tab, ISO_Left_Tab (shift-tab)
            case 0xff08: return "backspace";
            case 0xff1b: return "escape";
            case 0xffff: case 0xff9f: return "delete";         // Delete, KP_Delete
            case 0xff50: case 0xff95: return "home";
            case 0xff51: case 0xff96: return "left";
            case 0xff52: case 0xff97: return "up";
            case 0xff53: case 0xff98: return "right";
            case 0xff54: case 0xff99: return "down";
            case 0xff55: case 0xff9a: return "pageup";         // Prior
            case 0xff56: case 0xff9b: return "pagedown";       // Next
            case 0xff57: case 0xff9c: return "end";
            case 0xff63: case 0xff9e: return "insert";
            case 0xff67: return "menu";
            case 0x20: case 0xff80: return "space";
            case 0xffaa: return "*";
            case 0xffab: return "+";
            case 0xffad: return "-";
            case 0xffae: case 0xffac: return ".";              // KP_Decimal, KP_Separator
            case 0xffaf: return "/";
        }
        if (keysym is >= 0xffbe and <= 0xffe0) return s_functionKeys[keysym - 0xffbe];   // F1..F35
        if (keysym is >= 0xffb0 and <= 0xffb9) return s_chars['0' + keysym - 0xffb0];     // KP_0..KP_9
        if (ModifierOf(keysym) is not null) return null;
        // Printable keys: the unshifted character of the key (contract: punctuation as the unshifted character).
        uint c = levelZeroChar != 0 ? levelZeroChar : (levelZeroKeysym is >= 0x20 and <= 0x7e or >= 0xa0 and <= 0xff ? levelZeroKeysym : 0);
        if (c < (uint)s_printableNames.Length) return s_printableNames[c];
        if (c <= 0x10ffff) return char.ConvertFromUtf32((int)c).ToLowerInvariant();
        return null;
    }

    /// <summary>KeyChar per the input contract: the typed text, or null for non-printing keys and while ctrl (without alt, so
    /// AltGr-style combinations still type) or the platform (super) key is held.</summary>
    public static string? KeyChar(string? typed, Modifiers m)
    {
        if (string.IsNullOrEmpty(typed)) return null;
        if (m.Platform) return null;
        if (m.Control && !m.Alt) return null;
        foreach (var ch in typed) if (char.IsControl(ch)) return null;
        return typed;
    }

    /// <summary>Mouse button for an X button number (1 left, 2 middle, 3 right, 8/9 back/forward); null for wheel buttons 4–7.</summary>
    public static MouseButton? Button(uint xButton) => xButton switch
    {
        1 => MouseButton.Left, 2 => MouseButton.Middle, 3 => MouseButton.Right, 8 or 9 => MouseButton.Navigate, _ => null,
    };

    /// <summary>Wheel delta in lines for X buttons 4–7 (4 = wheel up = +y, 5 = down = −y, 6 = left = +x, 7 = right = −x;
    /// same sign convention as the macOS and Windows backends: positive y scrolls content toward its start).</summary>
    public static Point? WheelLines(uint xButton) => xButton switch
    {
        4 => new Point(0, 1), 5 => new Point(0, -1), 6 => new Point(1, 0), 7 => new Point(-1, 0), _ => null,
    };

    /// <summary>The pressed button from a motion state mask (Button1Mask..Button3Mask), if any.</summary>
    public static MouseButton? PressedButton(uint state) =>
        (state & (1 << 8)) != 0 ? MouseButton.Left : (state & (1 << 10)) != 0 ? MouseButton.Right : (state & (1 << 9)) != 0 ? MouseButton.Middle : null;

    /// <summary>Scale factor from the X resource database string (Xft.dpi / 96), mirroring gpui_linux x11 get_scale_factor
    /// (env override → Xft.dpi → 1.0; the RandR mode is not implemented). Returns null when Xft.dpi is absent or invalid.</summary>
    public static float? ScaleFromResources(string? resources)
    {
        if (string.IsNullOrEmpty(resources)) return null;
        foreach (var raw in resources.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("Xft.dpi", StringComparison.Ordinal)) continue;
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            if (float.TryParse(line[(colon + 1)..].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dpi) && dpi > 0 && float.IsFinite(dpi))
                return dpi / 96f;
        }
        return null;
    }

    /// <summary>Parses GPX_X11_SCALE_FACTOR: a positive finite number, or null (unset/empty). Throws with the fix for invalid values.</summary>
    public static float? ScaleFromEnvironment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0 && float.IsFinite(s)) return s;
        throw new ArgumentException($"GPX_X11_SCALE_FACTOR must be a positive number such as 1, 1.5 or 2 (got '{value}'). Unset it to use Xft.dpi.");
    }
}

/// <summary>Click counting for button presses (X11 has no click count): same button within the interval and slop counts up.</summary>
internal sealed class ClickCounter
{
    MouseButton? _button;
    long _lastMs = long.MinValue / 2;
    float _x, _y;
    int _count;
    /// <summary>Double-click interval (GPUI's Linux default is 400 ms).</summary>
    public int IntervalMs { get; init; } = 400;
    /// <summary>Maximum movement in logical px between clicks of one multi-click.</summary>
    public float Slop { get; init; } = 4;
    /// <summary>Registers a press and returns its click count (1, 2, 3, ...).</summary>
    public int Register(MouseButton button, Point p, long nowMs)
    {
        bool same = _button == button && nowMs - _lastMs <= IntervalMs && MathF.Abs(p.X - _x) <= Slop && MathF.Abs(p.Y - _y) <= Slop;
        _count = same ? _count + 1 : 1;
        _button = button; _lastMs = nowMs; _x = p.X; _y = p.Y;
        return _count;
    }
}
