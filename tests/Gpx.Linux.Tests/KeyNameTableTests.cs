using System.Text;
using Gpx.Platform.Linux.Input;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>The shared key-name and typed-text strings of the X11/Wayland key translation (OS-independent).</summary>
static class KeyNameTableTests
{
    public static void Register(TestRegistry suite) => suite.Group("portable/keytables", tests =>
    {
        tests.Test("key names equal the per-call rules for every keysym below 0x10000 and every unshifted character", () =>
        {
            // The name depends on the keysym alone for named, function, keypad and modifier keys, and on the unshifted pair otherwise.
            uint[] levelZero = [0, 0x20, 0x41, 0x61, 0x7e, 0x7f, 0x9f, 0xa0, 0xc9, 0xff, 0x100, 0xffe1];
            uint[] characters = [0, 0x1f, 0x20, 0x41, 0x7f, 0x80, 0xa0, 0xc9, 0xdf, 0xff, 0x100, 0x130, 0x1f600, 0x10ffff, 0x110000, uint.MaxValue];
            for (uint keysym = 0; keysym < 0x10000; keysym++)
            {
                Same(keysym, keysym, 0);
                Same(keysym, 0x61, 0x61);
                Same(keysym, 0, 0);
                // Latin-1 keysyms and the two pages that hold the named, function, keypad and modifier keys get every pair.
                if (keysym >= 0x100 && keysym < 0xfe00) continue;
                foreach (uint zero in levelZero)
                    foreach (uint character in characters)
                        Same(keysym, zero, character);
            }
            foreach (uint keysym in new uint[] { 0x10000, 0x1000041, 0x100ffbe, 0xffffffbe, uint.MaxValue })
                foreach (uint zero in levelZero)
                    foreach (uint character in characters)
                        Same(keysym, zero, character);
            // Printable keys: every Unicode value as the unshifted character, then every unshifted keysym without one.
            for (uint character = 0; character <= 0x110100; character++)
            {
                if (character is >= 0xd800 and <= 0xdfff) continue;
                Same(0x61, 0x61, character);
            }
            for (uint zero = 0; zero < 0x20000; zero++) Same(0x41, zero, 0);
            // A surrogate code point is not a character: it was rejected before and still is.
            foreach (uint surrogate in new uint[] { 0xd800, 0xdbff, 0xdc00, 0xdfff })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => Reference(0x61, 0x61, surrogate));
                Assert.Throws<ArgumentOutOfRangeException>(() => X11InputMapping.KeyName(0x61, 0x61, surrogate));
            }
        });

        tests.Test("typed text equals the UTF-8 and Latin-1 decoding of every one- and two-byte sequence", () =>
        {
            Span<byte> bytes = stackalloc byte[4];
            for (int a = 0; a < 256; a++)
            {
                bytes[0] = (byte)a;
                Assert.Equal(Encoding.UTF8.GetString(bytes[..1]), X11InputMapping.TypedUtf8(bytes[..1]), $"UTF-8 byte 0x{a:x2}");
                Assert.Equal(Encoding.Latin1.GetString(bytes[..1]), X11InputMapping.TypedLatin1(bytes[..1]), $"Latin-1 byte 0x{a:x2}");
                for (int b = 0; b < 256; b++)
                {
                    bytes[1] = (byte)b;
                    if (Encoding.UTF8.GetString(bytes[..2]) != X11InputMapping.TypedUtf8(bytes[..2])) Assert.Fail($"UTF-8 bytes 0x{a:x2} 0x{b:x2}");
                    if (Encoding.Latin1.GetString(bytes[..2]) != X11InputMapping.TypedLatin1(bytes[..2])) Assert.Fail($"Latin-1 bytes 0x{a:x2} 0x{b:x2}");
                }
            }
            foreach (string text in new[] { "€", "😀", "é", "ab", "éè", "" })
            {
                var utf8 = Encoding.UTF8.GetBytes(text);
                Assert.Equal(text, X11InputMapping.TypedUtf8(utf8), "UTF-8 of " + text);
                var latin1 = Encoding.Latin1.GetBytes(text);
                Assert.Equal(Encoding.Latin1.GetString(latin1), X11InputMapping.TypedLatin1(latin1), "Latin-1 of " + text);
            }
        });

        tests.Test("ASCII and Latin-1 key names, function keys, keypad digits and single typed characters are shared strings: a key press allocates none", () =>
        {
            long Measure()
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                int length = 0;
                Span<byte> one = stackalloc byte[1], two = stackalloc byte[2];
                for (uint character = 0; character < 256; character++)
                {
                    length += X11InputMapping.KeyName(0x61, 0x61, character)?.Length ?? 0;
                    length += X11InputMapping.KeyName(0x41, character, 0)?.Length ?? 0;
                    one[0] = (byte)character;
                    length += X11InputMapping.TypedLatin1(one).Length;
                    if (character < 128) { length += X11InputMapping.TypedUtf8(one).Length; continue; }
                    two[0] = (byte)(0xc0 | character >> 6);
                    two[1] = (byte)(0x80 | character & 0x3f);
                    length += X11InputMapping.TypedUtf8(two).Length;
                }
                for (uint keysym = 0xff00; keysym <= 0xffff; keysym++) length += X11InputMapping.KeyName(keysym, keysym, 0)?.Length ?? 0;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.True(length > 0);
                return bytes;
            }
            Measure();
            Assert.Equal(0L, Measure(), "bytes allocated for 768 key names and 512 typed characters");
            Assert.True(ReferenceEquals(X11InputMapping.KeyName(0x41, 0x61, 0x61), X11InputMapping.TypedUtf8("a"u8)), "letter and typed character");
            Assert.True(ReferenceEquals(X11InputMapping.KeyName(0xe9, 0xe9, 0xe9), X11InputMapping.TypedUtf8([0xc3, 0xa9])), "Latin-1 letter and typed character");
            Assert.True(ReferenceEquals(X11InputMapping.KeyName(0xffe0, 0xffe0, 0), X11InputMapping.KeyName(0xffe0, 0xffe0, 0)), "f35");
            Assert.True(ReferenceEquals(X11InputMapping.KeyName(0xffb7, 0xffb7, 0), X11InputMapping.KeyName(0x37, 0x37, 0x37)), "keypad 7 and 7");
            Assert.Equal("\u00c9".ToLowerInvariant(), X11InputMapping.KeyName(0xc9, 0xc9, 0xc9), "an upper-case Latin-1 key names its lower-case character");
            Assert.Equal("\u0100".ToLowerInvariant(), X11InputMapping.KeyName(0x3c0, 0x3e0, 0x100), "a character past Latin-1 still gets its own string");
        });
    });

    static void Same(uint keysym, uint levelZeroKeysym, uint levelZeroChar)
    {
        string? expected = Reference(keysym, levelZeroKeysym, levelZeroChar), actual = X11InputMapping.KeyName(keysym, levelZeroKeysym, levelZeroChar);
        if (expected != actual)
            Assert.Fail($"keysym 0x{keysym:x}, unshifted keysym 0x{levelZeroKeysym:x}, unshifted character U+{levelZeroChar:X4}: expected <{expected}>, got <{actual}>");
    }

    /// <summary>The translation as it was written before the tables: one string per call.</summary>
    static string? Reference(uint keysym, uint levelZeroKeysym, uint levelZeroChar)
    {
        switch (keysym)
        {
            case 0xff0d: case 0xff8d: return "enter";
            case 0xff09: case 0xfe20: return "tab";
            case 0xff08: return "backspace";
            case 0xff1b: return "escape";
            case 0xffff: case 0xff9f: return "delete";
            case 0xff50: case 0xff95: return "home";
            case 0xff51: case 0xff96: return "left";
            case 0xff52: case 0xff97: return "up";
            case 0xff53: case 0xff98: return "right";
            case 0xff54: case 0xff99: return "down";
            case 0xff55: case 0xff9a: return "pageup";
            case 0xff56: case 0xff9b: return "pagedown";
            case 0xff57: case 0xff9c: return "end";
            case 0xff63: case 0xff9e: return "insert";
            case 0xff67: return "menu";
            case 0x20: case 0xff80: return "space";
            case 0xffaa: return "*";
            case 0xffab: return "+";
            case 0xffad: return "-";
            case 0xffae: case 0xffac: return ".";
            case 0xffaf: return "/";
        }
        if (keysym is >= 0xffbe and <= 0xffe0) return "f" + (keysym - 0xffbe + 1);
        if (keysym is >= 0xffb0 and <= 0xffb9) return ((char)('0' + keysym - 0xffb0)).ToString();
        if (X11InputMapping.ModifierOf(keysym) is not null) return null;
        uint c = levelZeroChar != 0 ? levelZeroChar : (levelZeroKeysym is >= 0x20 and <= 0x7e or >= 0xa0 and <= 0xff ? levelZeroKeysym : 0);
        if (c >= 0x20 && c != 0x7f && !(c is >= 0x80 and < 0xa0) && c <= 0x10ffff)
            return char.ConvertFromUtf32((int)c).ToLowerInvariant();
        return null;
    }
}
