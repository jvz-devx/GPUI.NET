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
            foreach (var (vk, name) in new[] { (0x41, "a"), (0x5A, "z"), (0x30, "0"), (0x0D, "enter"), (0x08, "backspace"), (0x09, "tab"),
                         (0x1B, "escape"), (0x21, "pageup"), (0x25, "left"), (0x2E, "delete"), (0x70, "f1"), (0x7B, "f12") })
                Assert.Equal(name, Win32InputMapping.KeyName(vk));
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
        // R12-ARCH: X11 and Windows shared one click counter; Windows keeps the system double-click time and half the system
        // double-click rectangle (integer division, device px) on each axis.
        t.Test("clicks/double click follows the same-button interval and half-rectangle rule on random presses", () =>
            Prop.ForAll(g => { int ms = g.Int(100, 900); return (Presses: Presses(g, ms), Ms: ms, Cx: g.Int(0, 9), Cy: g.Int(0, 9)); }, c =>
            {
                var counter = new ClickCounter();
                var actual = c.Presses.Select(p => Win32InputMapping.RegisterClick(counter, p.B, (int)p.X, (int)p.Y, p.Ms, (uint)c.Ms, c.Cx, c.Cy)).ToList();
                Assert.SequenceEqual(ClickModel(c.Presses, c.Ms, c.Cx / 2, c.Cy / 2), actual);
            }));
        t.Test("clicks/double click within time and slop, reset otherwise", () =>
        {
            var c = new ClickCounter();
            Assert.Equal(1, Win32InputMapping.RegisterClick(c, MouseButton.Left, 100, 100, 1000, 500, 4, 4));
            Assert.Equal(2, Win32InputMapping.RegisterClick(c, MouseButton.Left, 101, 100, 1200, 500, 4, 4));
            Assert.Equal(3, Win32InputMapping.RegisterClick(c, MouseButton.Left, 101, 101, 1400, 500, 4, 4));
            Assert.Equal(1, Win32InputMapping.RegisterClick(c, MouseButton.Left, 101, 101, 2000, 500, 4, 4));   // too slow
            Assert.Equal(1, Win32InputMapping.RegisterClick(c, MouseButton.Right, 101, 101, 2100, 500, 4, 4));  // other button
            Assert.Equal(1, Win32InputMapping.RegisterClick(c, MouseButton.Right, 140, 101, 2200, 500, 4, 4));  // moved
        });
    });
    // The click-count rule both desktop backends promise: a press counts up when it is the same button as the previous press,
    // at most intervalMs later and at most slopX/slopY away on each axis; otherwise it starts again at 1.
    static List<int> ClickModel(IEnumerable<(MouseButton B, float X, float Y, long Ms)> presses, long intervalMs, float slopX, float slopY)
    {
        var counts = new List<int>();
        (MouseButton B, float X, float Y, long Ms)? last = null;
        foreach (var p in presses)
        {
            bool same = last is { } l && l.B == p.B && p.Ms - l.Ms <= intervalMs && Math.Abs(p.X - l.X) <= slopX && Math.Abs(p.Y - l.Y) <= slopY;
            counts.Add(same ? counts[^1] + 1 : 1);
            last = p;
        }
        return counts;
    }

    // Gaps land on the interval and one either side often, so the boundary is always exercised.
    static List<(MouseButton B, float X, float Y, long Ms)> Presses(Gen g, int intervalMs)
    {
        long ms = g.Int(0, 100_000);
        float x = g.Int(-50, 50), y = g.Int(-50, 50);
        return g.List(1, 30, g =>
        {
            ms += g.Chance(0.4) ? intervalMs + g.Int(-1, 1) : g.Int(0, 2 * intervalMs); x += g.Int(-6, 6); y += g.Int(-6, 6);
            return (g.Pick(MouseButton.Left, MouseButton.Right, MouseButton.Middle), x, y, ms);
        });
    }
}
