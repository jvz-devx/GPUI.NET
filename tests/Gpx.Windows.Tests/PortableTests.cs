using Gpx.Platform.Windows.Input;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>OS-independent parts of the Win32 translation (run on macOS too).</summary>
static class PortableTests
{
    public static void Register(TestRegistry t) => t.Group("portable", t =>
    {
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
        t.Test("keyname/secondary never combines with explicit control or platform", () =>
        {
            foreach (var secondaryIsPlatform in new[] { false, true })
            {
                foreach (var text in new[] { "secondary-ctrl", "secondary-cmd", "secondary-ctrl-s", "secondary-cmd-s",
                             "control-secondary-s", "super-secondary-s", "ctrl-secondary", "cmd-secondary" })
                    Assert.Throws<FormatException>(() => Keystroke.Parse(text, secondaryIsPlatform));
                Assert.Equal(new Modifiers(Control: !secondaryIsPlatform, Platform: secondaryIsPlatform),
                    Keystroke.Parse("secondary-s", secondaryIsPlatform).Modifiers);
            }
        });
        t.Test("modifier vks", () =>
        {
            foreach (var vk in new[] { 0x10, 0x11, 0x12, 0x5B, 0xA0, 0xA5 }) Assert.True(Win32InputMapping.IsModifierKey(vk), $"vk {vk:X}");
            Assert.False(Win32InputMapping.IsModifierKey(0x41));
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
