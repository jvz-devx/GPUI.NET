using Gpx.Platform.Windows.Input;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>OS-independent parts of the Win32 translation (run on macOS too).</summary>
static class PortableTests
{
    public static void Register(TestRegistry t) => t.Group("portable", t =>
    {
        t.Test("evidence/JSON strings round-trip all ASCII controls, quotes and backslashes", () =>
        {
            string controls = new(Enumerable.Range(0, 32).Select(i => (char)i).ToArray());
            string original = controls + "\"\\ literal \\u001a\r\n\t";
            var json = Evidence.Q(original);
            using var document = System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal(original, document.RootElement.GetString());
            foreach (char c in controls)
                Assert.True(json.Contains($"\\u{(int)c:x4}", StringComparison.OrdinalIgnoreCase), $"missing escape for U+{(int)c:X4}");
            Assert.Equal("null", Evidence.Q(null));
        });
        t.Test("keyname/letters digits named", () =>
        {
            Assert.Equal("a", Win32InputMapping.KeyName(0x41));
            Assert.Equal("z", Win32InputMapping.KeyName(0x5A));
            Assert.Equal("0", Win32InputMapping.KeyName(0x30));
            Assert.Equal("enter", Win32InputMapping.KeyName(0x0D));
            Assert.Equal("backspace", Win32InputMapping.KeyName(0x08));
            Assert.Equal("tab", Win32InputMapping.KeyName(0x09));
            Assert.Equal("escape", Win32InputMapping.KeyName(0x1B));
            Assert.Equal("pageup", Win32InputMapping.KeyName(0x21));
            Assert.Equal("left", Win32InputMapping.KeyName(0x25));
            Assert.Equal("delete", Win32InputMapping.KeyName(0x2E));
            Assert.Equal("f1", Win32InputMapping.KeyName(0x70));
            Assert.Equal("f12", Win32InputMapping.KeyName(0x7B));
        });
        t.Test("keyname/oem keys use the layout's unshifted char", () =>
        {
            Assert.Equal(";", Win32InputMapping.KeyName(0xBA, ';'));
            Assert.Equal("-", Win32InputMapping.KeyName(0xBD, '-'));
            Assert.Null(Win32InputMapping.KeyName(0xFF, '\0'));
        });
        t.Test("keyname/roundtrips through Keystroke.Parse", () =>
        {
            foreach (var vk in new[] { 0x41, 0x0D, 0x25, 0x70, 0x2E })
            {
                var name = Win32InputMapping.KeyName(vk)!;
                Assert.Equal(name, Keystroke.Parse("ctrl-" + name).Key);
            }
        });
        t.Test("keychar/ctrl suppresses, altgr types, platform suppresses", () =>
        {
            Assert.Equal("a", Win32InputMapping.KeyChar("a", Modifiers.None));
            Assert.Null(Win32InputMapping.KeyChar("a", new Modifiers(Control: true)));
            Assert.Equal("€", Win32InputMapping.KeyChar("€", new Modifiers(Control: true, Alt: true)));
            Assert.Null(Win32InputMapping.KeyChar("a", new Modifiers(Platform: true)));
            Assert.Null(Win32InputMapping.KeyChar("\r", Modifiers.None));
            Assert.Null(Win32InputMapping.KeyChar(null, Modifiers.None));
        });
        t.Test("modifier vks", () =>
        {
            foreach (var vk in new[] { 0x10, 0x11, 0x12, 0x5B, 0xA0, 0xA5 }) Assert.True(Win32InputMapping.IsModifierKey(vk), $"vk {vk:X}");
            Assert.False(Win32InputMapping.IsModifierKey(0x41));
        });
        t.Test("lparam/signed coordinates", () =>
        {
            Assert.Equal((10, 20), Win32InputMapping.PointFromLParam((20 << 16) | 10));
            Assert.Equal((-5, -7), Win32InputMapping.PointFromLParam(unchecked((nint)(((-7 & 0xFFFF) << 16) | (-5 & 0xFFFF)))));
        });
        t.Test("wheel/vertical forward = +y lines, shift = horizontal, hwheel right = -x", () =>
        {
            Assert.Equal(new Point(0, 3), Win32InputMapping.WheelLines(120, false, false, 3, 3));
            Assert.Equal(new Point(0, -3), Win32InputMapping.WheelLines(-120, false, false, 3, 3));
            Assert.Equal(new Point(3, 0), Win32InputMapping.WheelLines(120, false, true, 3, 3));
            Assert.Equal(new Point(-3, 0), Win32InputMapping.WheelLines(120, true, false, 3, 3));
            Assert.Equal(new Point(0, 1.5f), Win32InputMapping.WheelLines(60, false, false, 3, 3));
        });
        t.Test("clicks/double click within time and slop, reset otherwise", () =>
        {
            var c = new ClickCounter();
            Assert.Equal(1, c.Register(MouseButton.Left, 100, 100, 1000, 500, 4, 4));
            Assert.Equal(2, c.Register(MouseButton.Left, 101, 100, 1200, 500, 4, 4));
            Assert.Equal(3, c.Register(MouseButton.Left, 101, 101, 1400, 500, 4, 4));
            Assert.Equal(1, c.Register(MouseButton.Left, 101, 101, 2000, 500, 4, 4));   // too slow
            Assert.Equal(1, c.Register(MouseButton.Right, 101, 101, 2100, 500, 4, 4));  // other button
            Assert.Equal(1, c.Register(MouseButton.Right, 140, 101, 2200, 500, 4, 4));  // moved
        });
    });
}
