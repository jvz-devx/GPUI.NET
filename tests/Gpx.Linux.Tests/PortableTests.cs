using Gpx.Platform.Linux.Input;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>OS-independent X11 translation rules (run on macOS too).</summary>
static class PortableTests
{
    public static void Register(TestRegistry t) => t.Group("portable", t =>
    {
        t.Test("keys/letters use the unshifted key name", () =>
        {
            Assert.Equal("a", X11InputMapping.KeyName(0x61, 0x61, 0x61));
            Assert.Equal("a", X11InputMapping.KeyName(0x41, 0x61, 0x61)); // shift-a: keysym A, level 0 = a
            Assert.Equal("1", X11InputMapping.KeyName(0x21, 0x31, 0x31)); // shift-1 types '!', key stays "1"
            Assert.Equal("/", X11InputMapping.KeyName(0x3f, 0x2f, 0x2f));
            Assert.Equal("é", X11InputMapping.KeyName(0xe9, 0xe9, 0xe9));
        });
        t.Test("keys/named keys", () =>
        {
            (uint Sym, string Name)[] cases = [(0xff0d, "enter"), (0xff8d, "enter"), (0xff09, "tab"), (0xfe20, "tab"), (0xff08, "backspace"),
                (0xff1b, "escape"), (0xffff, "delete"), (0xff51, "left"), (0xff52, "up"), (0xff53, "right"), (0xff54, "down"),
                (0xff50, "home"), (0xff57, "end"), (0xff55, "pageup"), (0xff56, "pagedown"), (0x20, "space"), (0xffbe, "f1"), (0xffc9, "f12"),
                (0xffb7, "7"), (0xff96, "left"), (0xffab, "+")];
            foreach (var (sym, name) in cases) Assert.Equal(name, X11InputMapping.KeyName(sym, sym, 0), $"keysym 0x{sym:x}");
        });
        t.Test("keys/modifier keysyms have no key name", () =>
        {
            foreach (uint sym in new uint[] { 0xffe1, 0xffe2, 0xffe3, 0xffe4, 0xffe9, 0xffea, 0xffeb, 0xffec })
            {
                Assert.Null(X11InputMapping.KeyName(sym, sym, 0), $"0x{sym:x}");
                Assert.NotNull(X11InputMapping.ModifierOf(sym));
            }
        });
        t.Test("modifiers/state bits and press-release updates", () =>
        {
            var m = X11InputMapping.ModifiersFromState(X11InputMapping.ControlMask | X11InputMapping.Mod4Mask | X11InputMapping.LockMask);
            Assert.True(m.Control && m.Platform && !m.Shift && !m.Alt);
            var after = X11InputMapping.Apply(Modifiers.None, 0xffe1, true);
            Assert.True(after.Shift);
            Assert.False(X11InputMapping.Apply(after, 0xffe2, false).Shift);
            Assert.True(X11InputMapping.Apply(Modifiers.None, 0xffeb, true).Platform, "Super = platform");
        });
        t.Test("keychar/contract rules", () =>
        {
            Assert.Equal("A", X11InputMapping.KeyChar("A", new Modifiers(Shift: true)));
            Assert.Null(X11InputMapping.KeyChar("a", new Modifiers(Control: true)));
            Assert.Equal("@", X11InputMapping.KeyChar("@", new Modifiers(Control: true, Alt: true)), "AltGr-style ctrl+alt still types");
            Assert.Null(X11InputMapping.KeyChar("a", new Modifiers(Platform: true)));
            Assert.Null(X11InputMapping.KeyChar("\r", Modifiers.None));
            Assert.Null(X11InputMapping.KeyChar("", Modifiers.None));
        });
        t.Test("mouse/buttons wheel and pressed state", () =>
        {
            Assert.Equal(MouseButton.Left, X11InputMapping.Button(1));
            Assert.Equal(MouseButton.Middle, X11InputMapping.Button(2));
            Assert.Equal(MouseButton.Right, X11InputMapping.Button(3));
            Assert.Null(X11InputMapping.Button(4));
            Assert.Equal(new Point(0, 1), X11InputMapping.WheelLines(4)!.Value);
            Assert.Equal(new Point(0, -1), X11InputMapping.WheelLines(5)!.Value);
            Assert.Equal(new Point(1, 0), X11InputMapping.WheelLines(6)!.Value);
            Assert.Equal(MouseButton.Left, X11InputMapping.PressedButton(1u << 8));
            Assert.Null(X11InputMapping.PressedButton(0));
        });
        t.Test("mouse/click counting interval and slop", () =>
        {
            var c = new ClickCounter();
            Assert.Equal(1, c.Register(MouseButton.Left, new Point(10, 10), 1000));
            Assert.Equal(2, c.Register(MouseButton.Left, new Point(11, 10), 1200));
            Assert.Equal(3, c.Register(MouseButton.Left, new Point(11, 11), 1500));
            Assert.Equal(1, c.Register(MouseButton.Left, new Point(11, 11), 2500), "after the interval");
            Assert.Equal(1, c.Register(MouseButton.Left, new Point(40, 11), 2600), "moved beyond slop");
            Assert.Equal(1, c.Register(MouseButton.Right, new Point(40, 11), 2700), "other button");
        });
        t.Test("scale/Xft.dpi and GPX_X11_SCALE_FACTOR parsing", () =>
        {
            Assert.Equal(2f, X11InputMapping.ScaleFromResources("Xft.antialias:\t1\nXft.dpi:\t192\n")!.Value);
            Assert.Equal(1.5f, X11InputMapping.ScaleFromResources("Xft.dpi: 144")!.Value);
            Assert.Null(X11InputMapping.ScaleFromResources("Xcursor.size: 24"));
            Assert.Null(X11InputMapping.ScaleFromResources(null));
            Assert.Equal(1.25f, X11InputMapping.ScaleFromEnvironment("1.25")!.Value);
            Assert.Null(X11InputMapping.ScaleFromEnvironment(""));
            var e = Assert.Throws<ArgumentException>(() => X11InputMapping.ScaleFromEnvironment("-2"));
            Assert.True(e.Message.Contains("GPX_X11_SCALE_FACTOR") && e.Message.Contains("positive"), e.Message);
        });
    });
}
