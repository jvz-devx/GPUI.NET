// Pixel packing for the software GDI presenter: SoftwareRaster's R,G,B,A frame becomes the B,G,R,X rows of a 32-bit BI_RGB DIB.
// Pure and OS-independent (unit-tested on every OS by tests/Gpx.Windows.Tests).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Gpx.Platform.Windows.Rendering;

internal static class BgrxPacker
{
    /// <summary>Writes every R,G,B,A pixel of <paramref name="rgba"/> to <paramref name="bgrx"/> as B,G,R,255. Both spans hold the
    /// same whole number of 4-byte pixels and must not overlap.</summary>
    public static void Pack(ReadOnlySpan<byte> rgba, Span<byte> bgrx)
    {
        // A byte shuffle is one instruction with SSSE3 (pshufb) and on Arm64 (tbl). Without either the runtime emulates it byte by
        // byte, which is slower than the scalar loop.
        if (Vector128.IsHardwareAccelerated && (Ssse3.IsSupported || AdvSimd.IsSupported)) PackVector128(rgba, bgrx);
        else PackScalar(rgba, bgrx);
    }

    /// <summary>Four pixels per step: a byte shuffle swaps R and B, an OR sets the fourth byte. The scalar loop finishes the last
    /// one to three pixels.</summary>
    internal static void PackVector128(ReadOnlySpan<byte> rgba, Span<byte> bgrx)
    {
        CheckLengths(rgba, bgrx);
        ref byte source = ref MemoryMarshal.GetReference(rgba);
        ref byte target = ref MemoryMarshal.GetReference(bgrx);
        nuint length = (nuint)bgrx.Length, offset = 0;
        var order = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
        var opaque = Vector128.Create((byte)0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255);
        for (; offset + 16 <= length; offset += 16)
            (Vector128.Shuffle(Vector128.LoadUnsafe(ref source, offset), order) | opaque).StoreUnsafe(ref target, offset);
        PackScalar(rgba[(int)offset..], bgrx[(int)offset..]);
    }

    /// <summary>One pixel per step; the reference the vector path must match byte for byte.</summary>
    internal static void PackScalar(ReadOnlySpan<byte> rgba, Span<byte> bgrx)
    {
        CheckLengths(rgba, bgrx);
        for (int i = 0; i < bgrx.Length; i += 4)
        {
            bgrx[i] = rgba[i + 2];
            bgrx[i + 1] = rgba[i + 1];
            bgrx[i + 2] = rgba[i];
            bgrx[i + 3] = 255;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void CheckLengths(ReadOnlySpan<byte> rgba, Span<byte> bgrx)
    {
        if (rgba.Length != bgrx.Length || (bgrx.Length & 3) != 0)
            throw new ArgumentException("Source and destination must hold the same whole number of 4-byte pixels.");
    }
}
