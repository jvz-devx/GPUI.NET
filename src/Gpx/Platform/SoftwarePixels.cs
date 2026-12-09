// Pixel packing for the CPU presenters: SoftwareRaster's straight R,G,B,A frame becomes the 32-bit pixels that X11 (XPutImage
// ZPixmap: B,G,R,0), Wayland (wl_shm XRGB8888: B,G,R,FF; ARGB8888: premultiplied B,G,R,A) and GDI (BI_RGB DIB: B,G,R,FF) read.
// Pure and OS-independent; tests/Gpx.Core.Tests/SoftwarePresenterTests.cs holds every path to the scalar formulas byte for byte.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Gpx.Rendering;

internal static class SoftwarePixels
{
    /// <summary>Whether the packers take the 128-bit path. A byte shuffle is one instruction with SSSE3 (pshufb) and on Arm64 (tbl);
    /// without either the runtime emulates it byte by byte, which is slower than the scalar loop. The shuffles write bytes and the
    /// scalar loops native words, and the two agree only on little-endian hosts.</summary>
    internal static bool Vectorized => Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && (Ssse3.IsSupported || AdvSimd.IsSupported);

    /// <summary>Writes every R,G,B,A pixel of <paramref name="rgba"/> as the word <c>fourth &lt;&lt; 24 | R &lt;&lt; 16 | G &lt;&lt; 8 | B</c>
    /// (bytes B, G, R, fourth in memory on little-endian hosts). Source alpha is dropped. The spans must not overlap.</summary>
    internal static void PackBgrx(ReadOnlySpan<byte> rgba, Span<uint> destination, byte fourth)
    {
        CheckLengths(rgba, destination);
        BgrxScalar(rgba, destination, fourth, Vectorized ? BgrxVector128(rgba, destination, fourth) : 0);
    }

    /// <summary>Writes every pixel as <c>A &lt;&lt; 24 | R' &lt;&lt; 16 | G' &lt;&lt; 8 | B'</c> with each colour multiplied by alpha:
    /// c' = (c × a + 127) / 255, exactly. The spans must not overlap.</summary>
    internal static void PackPremultipliedBgra(ReadOnlySpan<byte> rgba, Span<uint> destination)
    {
        CheckLengths(rgba, destination);
        PremultipliedScalar(rgba, destination, Vectorized ? PremultipliedVector128(rgba, destination) : 0);
    }

    /// <summary>Tests: <see cref="PackBgrx"/> one pixel per step, the reference the vector path must match.</summary>
    internal static void PackBgrxScalar(ReadOnlySpan<byte> rgba, Span<uint> destination, byte fourth)
    {
        CheckLengths(rgba, destination);
        BgrxScalar(rgba, destination, fourth, 0);
    }

    /// <summary>Tests: <see cref="PackBgrx"/> through the 128-bit path whatever <see cref="Vectorized"/> says (little-endian hosts only).</summary>
    internal static void PackBgrxVector128(ReadOnlySpan<byte> rgba, Span<uint> destination, byte fourth)
    {
        CheckLengths(rgba, destination);
        BgrxScalar(rgba, destination, fourth, BgrxVector128(rgba, destination, fourth));
    }

    /// <summary>Tests: <see cref="PackPremultipliedBgra"/> one pixel per step.</summary>
    internal static void PackPremultipliedBgraScalar(ReadOnlySpan<byte> rgba, Span<uint> destination)
    {
        CheckLengths(rgba, destination);
        PremultipliedScalar(rgba, destination, 0);
    }

    /// <summary>Tests: <see cref="PackPremultipliedBgra"/> through the 128-bit path whatever <see cref="Vectorized"/> says.</summary>
    internal static void PackPremultipliedBgraVector128(ReadOnlySpan<byte> rgba, Span<uint> destination)
    {
        CheckLengths(rgba, destination);
        PremultipliedScalar(rgba, destination, PremultipliedVector128(rgba, destination));
    }

    /// <summary>Four pixels per step; returns the first pixel it did not write (the scalar loop finishes the last one to three).</summary>
    static int BgrxVector128(ReadOnlySpan<byte> rgba, Span<uint> destination, byte fourth)
    {
        ref byte src = ref MemoryMarshal.GetReference(rgba);
        ref uint dst = ref MemoryMarshal.GetReference(destination);
        // Index 0x80 is out of range, so Shuffle writes 0 in the fourth byte; X11's 0 needs nothing more.
        var bgr = Vector128.Create((byte)2, 1, 0, 0x80, 6, 5, 4, 0x80, 10, 9, 8, 0x80, 14, 13, 12, 0x80);
        int i = 0, last = destination.Length - 4;
        if (fourth == 0)
        {
            for (; i <= last; i += 4)
                Vector128.Shuffle(Vector128.LoadUnsafe(ref src, (nuint)i * 4), bgr).AsUInt32().StoreUnsafe(ref dst, (nuint)i);
        }
        else
        {
            var fill = Vector128.Create((uint)fourth << 24).AsByte();
            for (; i <= last; i += 4)
                (Vector128.Shuffle(Vector128.LoadUnsafe(ref src, (nuint)i * 4), bgr) | fill).AsUInt32().StoreUnsafe(ref dst, (nuint)i);
        }
        return i;
    }

    static int PremultipliedVector128(ReadOnlySpan<byte> rgba, Span<uint> destination)
    {
        ref byte src = ref MemoryMarshal.GetReference(rgba);
        ref uint dst = ref MemoryMarshal.GetReference(destination);
        // Colour lanes multiply by alpha and the alpha lane by 255. With t = c * a + 128, (t + (t >> 8)) >> 8 equals
        // (c * a + 127) / 255 for every pair of bytes, and no step leaves 16 bits.
        var alphaLanes = Vector128.Create(0xFF000000u).AsByte();
        var bgra = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
        var alpha = Vector128.Create((byte)3, 3, 3, 0x80, 7, 7, 7, 0x80, 11, 11, 11, 0x80, 15, 15, 15, 0x80);
        var half = Vector128.Create((ushort)128);
        int i = 0, last = destination.Length - 4;
        for (; i <= last; i += 4)
        {
            var v = Vector128.LoadUnsafe(ref src, (nuint)i * 4);
            var c = Vector128.Shuffle(v, bgra);
            var a = Vector128.Shuffle(v, alpha) | alphaLanes;
            var lo = Vector128.WidenLower(c) * Vector128.WidenLower(a) + half;
            var hi = Vector128.WidenUpper(c) * Vector128.WidenUpper(a) + half;
            lo = Vector128.ShiftRightLogical(lo + Vector128.ShiftRightLogical(lo, 8), 8);
            hi = Vector128.ShiftRightLogical(hi + Vector128.ShiftRightLogical(hi, 8), 8);
            Vector128.Narrow(lo, hi).AsUInt32().StoreUnsafe(ref dst, (nuint)i);
        }
        return i;
    }

    static void BgrxScalar(ReadOnlySpan<byte> rgba, Span<uint> destination, byte fourth, int i)
    {
        uint high = (uint)fourth << 24;
        for (; i < destination.Length; i++)
        {
            int k = i * 4;
            destination[i] = high | (uint)(rgba[k] << 16 | rgba[k + 1] << 8 | rgba[k + 2]);
        }
    }

    static void PremultipliedScalar(ReadOnlySpan<byte> rgba, Span<uint> destination, int i)
    {
        for (; i < destination.Length; i++)
        {
            int k = i * 4;
            int a = rgba[k + 3];
            int r = (rgba[k] * a + 127) / 255;
            int g = (rgba[k + 1] * a + 127) / 255;
            int b = (rgba[k + 2] * a + 127) / 255;
            destination[i] = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void CheckLengths(ReadOnlySpan<byte> rgba, Span<uint> destination)
    {
        if (rgba.Length != (long)destination.Length * 4) throw new ArgumentException("RGBA and destination sizes differ.");
    }
}
