// Core Wayland C ABI structures (wayland-util.h, wayland-cursor.h).
// Portable (no native calls) so struct layout and 24.8 fixed-point math can be tested on any OS.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Gpx.Platform.Linux.Wayland.Interop;

/// <summary>Matches C <c>struct wl_array</c> from <c>wayland-util.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlArray
{
    public nuint Size;
    public nuint Alloc;
    public void* Data;

    public readonly ReadOnlySpan<T> AsSpan<T>() where T : unmanaged
    {
        if (Data == null || Size == 0) return ReadOnlySpan<T>.Empty;
        int count = checked((int)(Size / (nuint)sizeof(T)));
        return new ReadOnlySpan<T>(Data, count);
    }
}

/// <summary>Matches C <c>union wl_argument</c> from <c>wayland-util.h</c> (8 bytes on 64-bit platforms).</summary>
[StructLayout(LayoutKind.Explicit, Size = 8)]
internal unsafe struct WlArgument
{
    /// <summary>Signed 32-bit integer (<c>i</c>).</summary>
    [FieldOffset(0)] public int I;
    /// <summary>Unsigned 32-bit integer (<c>u</c>).</summary>
    [FieldOffset(0)] public uint U;
    /// <summary>Signed 24.8 fixed-point number (<c>f</c>).</summary>
    [FieldOffset(0)] public int F;
    /// <summary>NUL-terminated UTF-8 string (<c>s</c> / <c>?s</c>).</summary>
    [FieldOffset(0)] public byte* S;
    /// <summary>Object / proxy pointer (<c>o</c> / <c>?o</c>, or child proxy created for <c>n</c> in events).</summary>
    [FieldOffset(0)] public nint O;
    /// <summary>New object id (<c>n</c>).</summary>
    [FieldOffset(0)] public uint N;
    /// <summary>Pointer to <see cref="WlArray"/> (<c>a</c>).</summary>
    [FieldOffset(0)] public WlArray* A;
    /// <summary>File descriptor (<c>h</c>).</summary>
    [FieldOffset(0)] public int H;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromInt(int value) => new() { I = value };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromUInt(uint value) => new() { U = value };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromFixed(int wlFixed) => new() { F = wlFixed };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromFixed(double value) => new() { F = WlFixed.FromDouble(value) };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromString(byte* utf8NullTerminated) => new() { S = utf8NullTerminated };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromObject(nint proxy) => new() { O = proxy };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromNewId(uint id = 0) => new() { N = id };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromArray(WlArray* array) => new() { A = array };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WlArgument FromFd(int fd) => new() { H = fd };
}

/// <summary>Wayland 24.8 signed fixed-point conversions matching <c>wl_fixed_*</c> in <c>wayland-util.h</c>.</summary>
internal static class WlFixed
{
    public const double Scale = 256.0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double ToDouble(int f) => f / Scale;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ToSingle(int f) => (float)(f / Scale);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FromDouble(double value) => (int)Math.Round(value * Scale, MidpointRounding.ToEven);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FromSingle(float value) => FromDouble(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToInt(int f) => f / 256;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FromInt(int value) => value * 256;
}

/// <summary>Matches C <c>struct wl_message</c> from <c>wayland-util.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlMessage
{
    public byte* Name;
    public byte* Signature;
    public WlInterface** Types;
}

/// <summary>Matches C <c>struct wl_interface</c> from <c>wayland-util.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlInterface
{
    public byte* Name;
    public int Version;
    public int MethodCount;
    public WlMessage* Methods;
    public int EventCount;
    public WlMessage* Events;
}

/// <summary>Matches C <c>struct wl_cursor_image</c> from <c>wayland-cursor.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct WlCursorImage
{
    public uint Width;
    public uint Height;
    public uint HotspotX;
    public uint HotspotY;
    public uint Delay;
}

/// <summary>Matches C <c>struct wl_cursor</c> from <c>wayland-cursor.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlCursor
{
    public uint ImageCount;
    public WlCursorImage** Images;
    public byte* Name;
}
