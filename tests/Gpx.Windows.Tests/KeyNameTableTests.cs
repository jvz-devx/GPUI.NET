using Gpx.Platform.Windows.Input;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>The shared key-name and typed-character strings of the Win32 translation (OS-independent).</summary>
static class KeyNameTableTests
{
    public static void Register(TestRegistry suite) => suite.Group("portable/keytables", tests =>
    {
        tests.Test("key names equal the per-call rules for every virtual key and every unshifted character", () =>
        {
            for (int vk = 0; vk <= 0xFF; vk++)
                for (int unshifted = 0; unshifted <= char.MaxValue; unshifted++)
                {
                    string? expected = Reference(vk, (char)unshifted), actual = Win32InputMapping.KeyName(vk, (char)unshifted);
                    if (expected != actual) Assert.Fail($"vk 0x{vk:X2}, unshifted U+{unshifted:X4}: expected <{expected}>, got <{actual}>");
                }
            foreach (int vk in new[] { int.MinValue, -1, 0x100, 0x16F, 0x170, 0x187, 0x188, 0xFFFF, int.MaxValue })
                foreach (char unshifted in new[] { '\0', ' ', 'a', 'Z', '\u007f', '\u0080', 'É', '\uD83D', '￿' })
                    Assert.Equal(Reference(vk, unshifted), Win32InputMapping.KeyName(vk, unshifted), $"vk {vk}, unshifted U+{(int)unshifted:X4}");
            for (int c = 0; c <= char.MaxValue; c++)
                if (Win32InputMapping.CharString((char)c) is not { Length: 1 } text || text[0] != c) Assert.Fail($"typed character U+{c:X4}");
        });

        tests.Test("ASCII key names, function keys and typed ASCII characters are shared strings: a key press allocates none", () =>
        {
            long Measure()
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                int length = 0;
                for (int vk = 0; vk <= 0xFF; vk++)
                    for (char unshifted = '\0'; unshifted < 128; unshifted++)
                        length += Win32InputMapping.KeyName(vk, unshifted)?.Length ?? 0;
                for (char typed = '\0'; typed < 128; typed++) length += Win32InputMapping.CharString(typed).Length;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.True(length > 0);
                return bytes;
            }
            Measure();
            Assert.Equal(0L, Measure(), "bytes allocated for 32,768 key names and 128 typed characters");
            Assert.True(ReferenceEquals(Win32InputMapping.KeyName(0x41), Win32InputMapping.KeyName(0x41)), "letter");
            Assert.True(ReferenceEquals(Win32InputMapping.KeyName(0x87), Win32InputMapping.KeyName(0x87)), "f24");
            Assert.True(ReferenceEquals(Win32InputMapping.KeyName(0xBA, ';'), Win32InputMapping.CharString(';')), "OEM key and typed character");
            Assert.Equal("é", Win32InputMapping.KeyName(0xDE, 'É'), "a non-ASCII layout character still gets its own string");
        });
    });

    /// <summary>The translation as it was written before the tables: one string per call.</summary>
    static string? Reference(int vk, char unshiftedChar)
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
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x41 and <= 0x5A) return ((char)(vk + 32)).ToString();
        if (vk is >= 0x70 and <= 0x87) return "f" + (vk - 0x70 + 1);
        if (vk is >= 0x60 and <= 0x69) return ((char)('0' + vk - 0x60)).ToString();
        switch (vk)
        {
            case 0x6A: return "*";
            case 0x6B: return "+";
            case 0x6D: return "-";
            case 0x6E: return ".";
            case 0x6F: return "/";
        }
        if (unshiftedChar >= ' ' && !char.IsControl(unshiftedChar)) return char.ToLowerInvariant(unshiftedChar).ToString();
        return null;
    }
}
