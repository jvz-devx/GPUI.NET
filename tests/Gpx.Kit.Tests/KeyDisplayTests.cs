using Gpx;
using Gpx.ComponentKit;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

/// <summary>
/// Per-OS shortcut display (lane K1; upstream: Keystroke display with an explicit OperatingSystem, crates/gpui/src/platform/keystroke.rs):
/// macOS glyphs, Windows words matching the native Win32 menu text, Linux as upstream. Portable: every OS is rendered on any host
/// through the explicit-OS overloads and the injectable <see cref="KeyDisplay.Os"/>.
/// </summary>
static class KeyDisplayTests
{
    sealed record OpenPalette : IAction;

    static readonly string[] Glyphs = ["⌃", "⌥", "⇧", "⌘", "↩", "⌫", "⌦", "⇥", "←", "→", "↑", "↓"];

    static void Table(KeyDisplayOs os, params (string Binding, string Shown)[] rows)
    {
        foreach (var (binding, shown) in rows)
            Assert.Equal(shown, KeyDisplay.Format(binding, os), $"{os}: {binding}");
    }

    /// <summary>Runs body with <see cref="KeyDisplay.Os"/> set to os and restores it.</summary>
    static void WithOs(KeyDisplayOs os, Action body)
    {
        var before = KeyDisplay.Os;
        KeyDisplay.Os = os;
        try { body(); }
        finally { KeyDisplay.Os = before; }
    }

    public static void Register(TestRegistry t) => t.Group("keys", t =>
    {
        t.Test("macOS: modifier glyphs in AppKit menu order (⌃⌥⇧⌘), key glyphs, strokes separated by a space", () =>
            Table(KeyDisplayOs.MacOS,
                ("cmd-shift-p", "⇧⌘P"), ("cmd-k", "⌘K"), ("cmd-k cmd-s", "⌘K ⌘S"), ("ctrl-alt-delete", "⌃⌥⌦"),
                ("ctrl-alt-shift-cmd-x", "⌃⌥⇧⌘X"), ("cmd-enter", "⌘↩"), ("cmd-backspace", "⌘⌫"), ("tab", "⇥"),
                ("cmd-right", "⌘→"), ("cmd-left", "⌘←"), ("escape", "Esc"), ("space", "Space"), ("cmd-]", "⌘]"), ("cmd--", "⌘-"),
                ("f5", "F5"), ("pageup", "Pageup")));

        t.Test("Windows: words like the native Win32 menu text (WindowsKeyDisplay), Win for the platform key, strokes ', '", () =>
        {
            // The same rows as tests/Gpx.Windows.Tests (WindowsKeyDisplay.Format), so Kit and the native menu bar agree.
            Table(KeyDisplayOs.Windows,
                ("ctrl-s", "Ctrl+S"), ("ctrl-shift-p", "Ctrl+Shift+P"), ("ctrl-alt-delete", "Ctrl+Alt+Del"), ("cmd-shift-z", "Win+Shift+Z"),
                ("ctrl-k ctrl-s", "Ctrl+K, Ctrl+S"), ("alt-f4", "Alt+F4"), ("ctrl-pagedown", "Ctrl+PgDn"), ("escape", "Esc"), ("ctrl--", "Ctrl+-"),
                ("ctrl-enter", "Ctrl+Enter"), ("ctrl-backspace", "Ctrl+Backspace"), ("ctrl-right", "Ctrl+Right"), ("ctrl-]", "Ctrl+]"),
                ("fn-f12", "Fn+F12"), ("ctrl-alt-shift-cmd-x", "Ctrl+Alt+Win+Shift+X"));
            Assert.Equal("", KeyDisplay.Format(null, KeyDisplayOs.Windows));
            Assert.Equal("", KeyDisplay.Format("  ", KeyDisplayOs.Windows));
        });

        t.Test("Linux: upstream display (ctrl-/alt-/shift- words, super as ❖, one-character keys upper-cased, named keys as written)", () =>
            Table(KeyDisplayOs.Linux,
                ("ctrl-shift-p", "ctrl-shift-P"), ("cmd-k", "❖K"), ("ctrl-k ctrl-s", "ctrl-K ctrl-S"), ("alt-enter", "alt-enter"),
                ("ctrl-alt-shift-cmd-x", "ctrl-alt-❖shift-X"), ("f5", "f5"), ("escape", "escape"), ("ctrl--", "ctrl--")));

        t.Test("unrecognized shortcut text is shown as written", () =>
        {
            foreach (var os in Enum.GetValues<KeyDisplayOs>())
                Table(os, ("Ctrl+D", "Ctrl+D"), (" ctrl-k then F4 ", " ctrl-k then F4 "));
        });

        t.Test("no macOS glyph is shown on Windows or Linux", () =>
        {
            string[] bindings = ["cmd-k", "ctrl-shift-p", "ctrl-alt-delete", "cmd-enter", "ctrl-backspace", "tab", "ctrl-left", "ctrl-right",
                "ctrl-up", "ctrl-down", "alt-shift-tab", "cmd-k cmd-s"];
            foreach (var os in new[] { KeyDisplayOs.Windows, KeyDisplayOs.Linux })
                foreach (var b in bindings)
                {
                    var shown = KeyDisplay.Format(b, os);
                    Assert.False(Glyphs.Any(shown.Contains), $"{os}: {b} → {shown}");
                }
        });

        t.Test("secondary-: Format resolves it for the OS it formats for (⌘ on macOS, Ctrl on Windows, ctrl- on Linux)", () =>
        {
            Assert.Equal("⌘K", KeyDisplay.Format("secondary-k", KeyDisplayOs.MacOS));
            Assert.Equal("⇧⌘Z", KeyDisplay.Format("secondary-shift-z", KeyDisplayOs.MacOS));
            Assert.Equal("⌘K ⌘S", KeyDisplay.Format("secondary-k secondary-s", KeyDisplayOs.MacOS));
            Assert.Equal("Ctrl+K", KeyDisplay.Format("secondary-k", KeyDisplayOs.Windows));
            Assert.Equal("Ctrl+Shift+Z", KeyDisplay.Format("secondary-shift-z", KeyDisplayOs.Windows));
            Assert.Equal("Ctrl+K, Ctrl+S", KeyDisplay.Format("secondary-k secondary-s", KeyDisplayOs.Windows));
            Assert.Equal("ctrl-K", KeyDisplay.Format("secondary-k", KeyDisplayOs.Linux));
            Assert.Equal("ctrl--", KeyDisplay.Format("secondary--", KeyDisplayOs.Linux));
        });

        t.Test("secondary-: a KeyBinding resolves it per OS (host by default, explicit for other keymaps)", () =>
        {
            var host = new KeyBinding("secondary-k", new OpenPalette());
            Assert.Equal(OperatingSystem.IsMacOS() ? "cmd-k" : "ctrl-k", host.Keystrokes[0].ToString());
            Assert.Equal("cmd-k", new KeyBinding("secondary-k", new OpenPalette(), null, secondaryIsPlatform: true).Keystrokes[0].ToString());
            Assert.Equal("ctrl-shift-z", new KeyBinding("secondary-shift-z", new OpenPalette(), null, secondaryIsPlatform: false).Keystrokes[0].ToString());
            Assert.Equal("ctrl-k ctrl-s", string.Join(" ", new KeyBinding("secondary-k secondary-s", new OpenPalette(), null, false).Keystrokes));
        });

        t.Test("Os defaults to the host OS", () =>
        {
            var expected = OperatingSystem.IsMacOS() ? KeyDisplayOs.MacOS : OperatingSystem.IsWindows() ? KeyDisplayOs.Windows : KeyDisplayOs.Linux;
            Assert.Equal(expected, KeyDisplay.HostOs);
            Assert.Equal(KeyDisplay.HostOs, KeyDisplay.Os);
            Assert.Equal(KeyDisplay.Format("cmd-k", KeyDisplay.HostOs), KeyDisplay.Format("cmd-k"));
        });

        t.Test("labels from the keymap per OS: ForAction and a Kit button's accessible name follow the bound chord", () =>
        {
            foreach (var (os, shown) in new[] { (KeyDisplayOs.MacOS, "⌘K"), (KeyDisplayOs.Windows, "Ctrl+K"), (KeyDisplayOs.Linux, "ctrl-K") })
                WithOs(os, () =>
                {
                    bool bound = false;
                    var cx = H.Open((w, app) =>
                    {
                        if (!bound) { bound = true; app.BindKeys(new KeyBinding("secondary-k", new OpenPalette(), null, secondaryIsPlatform: os == KeyDisplayOs.MacOS)); }
                        var label = KeyDisplay.ForAction(app, new OpenPalette()) is { } k ? "Commands  " + k : "Commands";
                        return Div().P(10).Child(Kit.Button(label));
                    });
                    Assert.Equal(shown, cx.Update(app => KeyDisplay.ForAction(app, new OpenPalette())), $"{os}: ForAction");
                    Assert.Equal(os == KeyDisplayOs.MacOS ? "cmd-k" : "ctrl-k", cx.Update(app => KeyDisplay.BindingFor(app, new OpenPalette())), $"{os}: bound chord");
                    cx.Window!.AccessibilityActive = true;
                    cx.RunUntilParked();
                    var names = cx.Window!.AccessibilityTree.Nodes.Where(n => n.Role == AccessibilityRole.Button).Select(n => n.Label).ToList();
                    Assert.True(names.Contains("Commands  " + shown), $"{os}: button names {string.Join(" | ", names)}");
                });
        });
    });
}
