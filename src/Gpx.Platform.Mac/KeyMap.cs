// The reverse table (synthetic events) assumes the US ANSI layout; real events use the active layout's characters.
namespace Gpx.Platform.Mac;

internal static class KeyMap
{
    static readonly Dictionary<ushort, string> s_named = new()
    {
        [36] = "enter", [76] = "enter", [48] = "tab", [53] = "escape", [51] = "backspace", [117] = "delete", [49] = "space",
        [123] = "left", [124] = "right", [125] = "down", [126] = "up", [115] = "home", [119] = "end", [116] = "pageup", [121] = "pagedown",
        [122] = "f1", [120] = "f2", [99] = "f3", [118] = "f4", [96] = "f5", [97] = "f6", [98] = "f7", [100] = "f8",
        [101] = "f9", [109] = "f10", [103] = "f11", [111] = "f12", [114] = "insert",
    };

    static readonly Dictionary<ushort, (char Base, char Shift)> s_us = new()
    {
        [0] = ('a', 'A'), [1] = ('s', 'S'), [2] = ('d', 'D'), [3] = ('f', 'F'), [4] = ('h', 'H'), [5] = ('g', 'G'), [6] = ('z', 'Z'),
        [7] = ('x', 'X'), [8] = ('c', 'C'), [9] = ('v', 'V'), [11] = ('b', 'B'), [12] = ('q', 'Q'), [13] = ('w', 'W'), [14] = ('e', 'E'),
        [15] = ('r', 'R'), [16] = ('y', 'Y'), [17] = ('t', 'T'), [18] = ('1', '!'), [19] = ('2', '@'), [20] = ('3', '#'), [21] = ('4', '$'),
        [22] = ('6', '^'), [23] = ('5', '%'), [24] = ('=', '+'), [25] = ('9', '('), [26] = ('7', '&'), [27] = ('-', '_'), [28] = ('8', '*'),
        [29] = ('0', ')'), [30] = (']', '}'), [31] = ('o', 'O'), [32] = ('u', 'U'), [33] = ('[', '{'), [34] = ('i', 'I'), [35] = ('p', 'P'),
        [37] = ('l', 'L'), [38] = ('j', 'J'), [39] = ('\'', '"'), [40] = ('k', 'K'), [41] = (';', ':'), [42] = ('\\', '|'), [43] = (',', '<'),
        [44] = ('/', '?'), [45] = ('n', 'N'), [46] = ('m', 'M'), [47] = ('.', '>'), [50] = ('\u0060', '~'),
    };

    static readonly Dictionary<string, ushort> s_codeForName;
    static readonly Dictionary<char, ushort> s_codeForChar;

    // NSEvent function-key unicodes.
    static readonly Dictionary<string, char> s_namedChars = new()
    {
        ["enter"] = '\r', ["tab"] = '\t', ["escape"] = '\u001b', ["backspace"] = '\u007f', ["space"] = ' ',
        ["up"] = '', ["down"] = '', ["left"] = '', ["right"] = '', ["delete"] = '', ["home"] = '',
        ["end"] = '', ["pageup"] = '', ["pagedown"] = '', ["insert"] = '',
        ["f1"] = '', ["f2"] = '', ["f3"] = '', ["f4"] = '', ["f5"] = '', ["f6"] = '',
        ["f7"] = '', ["f8"] = '', ["f9"] = '', ["f10"] = '', ["f11"] = '', ["f12"] = '',
    };

    // Indexed by key code or character so a key press does no hashing and builds no string.
    static readonly string?[] s_nameForCode = new string?[128];
    static readonly bool[] s_functionKey = new bool[128];
    static readonly string?[] s_usBaseForCode = new string?[128];
    static readonly string[] s_lowerChars = new string[256];

    static KeyMap()
    {
        s_codeForName = new();
        foreach (var (code, name) in s_named) s_codeForName.TryAdd(name, code);
        s_codeForChar = new();
        foreach (var (code, (b, s)) in s_us) { s_codeForChar.TryAdd(b, code); s_codeForChar.TryAdd(s, code); }
        for (int c = 0; c < s_lowerChars.Length; c++)
        {
            string lower = KeyText.Char(c).ToLowerInvariant();
            s_lowerChars[c] = lower.Length == 1 ? KeyText.Char(lower[0]) : lower;
        }
        foreach (var (code, name) in s_named)
        {
            s_nameForCode[code] = name;
            s_functionKey[code] = name is not ("enter" or "tab" or "escape" or "backspace" or "space");
        }
        foreach (var (code, (b, _)) in s_us) s_usBaseForCode[code] = KeyText.Char(b);
    }

    /// <summary>Keys whose AppKit events always carry the Function flag; it is not reported as a modifier for them.</summary>
    public static bool IsFunctionKey(ushort code) => code < s_functionKey.Length && s_functionKey[code];

    /// <summary>One character up to U+00FF is a shared string.</summary>
    public static string Text(ReadOnlySpan<char> characters) =>
        characters.Length == 1 ? KeyText.Char(characters[0]) : characters.ToString();

    public static string KeyName(ushort code, ReadOnlySpan<char> unmodified)
    {
        if (code < s_nameForCode.Length && s_nameForCode[code] is { } named) return named;
        if (unmodified.Length > 0 && !char.IsControl(unmodified[0]) && !(unmodified[0] >= '' && unmodified[0] <= ''))
            return unmodified.Length == 1 && unmodified[0] < s_lowerChars.Length ? s_lowerChars[unmodified[0]] : unmodified.ToString().ToLowerInvariant();
        if (code < s_usBaseForCode.Length && s_usBaseForCode[code] is { } us) return us;
        return "unknown-" + code;
    }

    public static bool IsPrintable(ReadOnlySpan<char> s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s)
            if (char.IsControl(c) || (c >= '' && c <= '')) return false;
        return true;
    }

    // Reverse the same US layout used to encode the event, including shifted punctuation.
    internal static Keystroke? TypedKeystroke(char c)
    {
        if (!s_codeForChar.TryGetValue(c, out var code)) return null;
        var (key, shifted) = s_us[code];
        return new Keystroke(new Modifiers(Shift: c == shifted), KeyText.Char(key), KeyText.Char(c));
    }

    /// <summary>US ANSI. Returns false for unknown keys.</summary>
    public static bool TryEncode(Keystroke k, out ushort code, out string chars, out string unmodified)
    {
        chars = unmodified = "";
        if (s_codeForName.TryGetValue(k.Key, out code))
        {
            var c = s_namedChars.TryGetValue(k.Key, out var ch) ? ch.ToString() : "";
            chars = unmodified = c;
            return true;
        }
        if (k.Key.Length == 1 && s_codeForChar.TryGetValue(k.Key[0], out code))
        {
            var (b, s) = s_us[code];
            unmodified = b.ToString();
            chars = k.KeyChar ?? (k.Modifiers.Shift ? s.ToString() : b.ToString());
            if (k.Modifiers.Control && char.IsAsciiLetter(b)) chars = ((char)(char.ToLowerInvariant(b) - 'a' + 1)).ToString();
            return true;
        }
        code = 0;
        return false;
    }
}
