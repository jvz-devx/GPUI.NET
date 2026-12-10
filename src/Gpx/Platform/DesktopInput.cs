// Input translation pieces the desktop backends share. Each backend keeps its OS tables (keysyms, virtual keys, key codes).
namespace Gpx;

internal static class KeyText
{
    // One-character strings for U+0000..U+00FF: key events hand these out instead of building one per event.
    static readonly string[] s_chars = CreateChars();

    static string[] CreateChars()
    {
        var chars = new string[256];
        for (int i = 0; i < chars.Length; i++) chars[i] = ((char)i).ToString();
        return chars;
    }

    /// <summary>The character as a string; up to U+00FF a shared one.</summary>
    public static string Char(int c) => (uint)c < 256 ? s_chars[c] : ((char)c).ToString();

    /// <summary>KeyChar per the input contract (X11, Wayland and Windows): the typed text, or null for non-printing keys and while
    /// ctrl (without alt, so AltGr-style combinations still type) or the platform key is held. macOS has no AltGr and applies
    /// its own rule.</summary>
    public static string? KeyChar(string? typed, Modifiers m)
    {
        if (string.IsNullOrEmpty(typed) || m.Platform) return null;
        if (m.Control && !m.Alt) return null;
        foreach (var ch in typed) if (char.IsControl(ch)) return null;
        return typed;
    }
}

/// <summary>Click counting for backends whose OS gives no click count (X11, Windows): a press of the same button within the
/// interval and within the slop on each axis counts up. Wayland keeps its own (wrapping compositor time, per-surface reset).</summary>
internal sealed class ClickCounter
{
    MouseButton? _button;
    long _lastMs = long.MinValue / 2;
    Point _last;
    int _count;

    /// <summary>Registers a press and returns its click count (1, 2, 3, ...).</summary>
    public int Register(MouseButton button, Point p, long nowMs, long intervalMs, float slopX, float slopY)
    {
        bool same = _button == button && nowMs - _lastMs <= intervalMs && MathF.Abs(p.X - _last.X) <= slopX && MathF.Abs(p.Y - _last.Y) <= slopY;
        _count = same ? _count + 1 : 1;
        _button = button; _lastMs = nowMs; _last = p;
        return _count;
    }
}
