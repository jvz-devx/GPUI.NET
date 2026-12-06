// Lane C2: hint text for the example apps, read from the keymap so it matches the bindings on every OS. Bindings are written with
// GPUI's "secondary-" modifier (cmd on macOS, ctrl on Windows/Linux); this returns the resolved chord in binding syntax, so macOS
// still shows "cmd-0" and Windows/Linux "ctrl-0". (Kit apps use Gpx.ComponentKit.KeyDisplay for OS-styled labels instead.)
using Gpx;

namespace Gpx.Examples;

/// <summary>Key binding text for hints ("cmd-0" on macOS when the app binds "secondary-0").</summary>
public static class KeyHints
{
    /// <summary>The highest-precedence binding of action (the last one added, as upstream's keystroke_text_for), in binding syntax;
    /// "" when the action is not bound.</summary>
    public static string For(App cx, IAction action)
    {
        KeyBinding? last = null;
        foreach (var b in cx.Keymap.BindingsForAction(action)) last = b;
        return last is null ? "" : string.Join(" ", last.Keystrokes);
    }
}
