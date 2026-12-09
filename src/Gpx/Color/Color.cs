using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Gpx;

/// <summary>sRGB color with straight (non-premultiplied) alpha, each channel 0..1. Used in scene primitives.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Rgba(float R, float G, float B, float A)
{
    /// <summary>Fully transparent.</summary>
    public static readonly Rgba Transparent = new(0, 0, 0, 0);
    /// <summary>Opaque black.</summary>
    public static readonly Rgba Black = new(0, 0, 0, 1);
    /// <summary>Opaque white.</summary>
    public static readonly Rgba White = new(1, 1, 1, 1);
    /// <summary>From 0xRRGGBB with alpha 1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rgba FromRgb(uint hex) => new(((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f, 1f);
    /// <summary>From 0xRRGGBBAA.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rgba FromRgba(uint hex) => new(((hex >> 24) & 0xFF) / 255f, ((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f);
    /// <summary>The same color with a different alpha.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Rgba WithAlpha(float a) => this with { A = a };
    /// <summary>True when alpha is zero.</summary>
    public bool IsTransparent
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => A <= 0f;
    }
    /// <summary>Converts to hue/saturation/lightness.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Hsla ToHsla()
    {
        float max = MathF.Max(R, MathF.Max(G, B)), min = MathF.Min(R, MathF.Min(G, B));
        float l = (max + min) / 2, h = 0, s = 0, d = max - min;
        if (d > 1e-6f)
        {
            s = l > 0.5f ? d / (2 - max - min) : d / (max + min);
            if (max == R) h = (G - B) / d + (G < B ? 6 : 0);
            else if (max == G) h = (B - R) / d + 2;
            else h = (R - G) / d + 4;
            h /= 6;
        }
        return new Hsla(h, s, l, A);
    }

    /// <summary>True when every channel equals the same channel of other. As with float.Equals, NaN equals NaN and 0 equals -0.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Equals(Rgba other) => Vector128.IsHardwareAccelerated
        ? ColorChannels.Equal(Unsafe.As<Rgba, Vector128<float>>(ref Unsafe.AsRef(in this)), Unsafe.As<Rgba, Vector128<float>>(ref other))
        : R.Equals(other.R) && G.Equals(other.G) && B.Equals(other.B) && A.Equals(other.A);

    /// <summary>A hash of the four channels; equal colors have equal hashes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override int GetHashCode() => ColorChannels.Hash(ref Unsafe.As<Rgba, float>(ref Unsafe.AsRef(in this)));
}

/// <summary>Hue/saturation/lightness/alpha, each 0..1 (GPUI's primary color type).</summary>
public readonly record struct Hsla(float H, float S, float L, float A)
{
    /// <summary>Converts to RGBA.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Rgba ToRgba()
    {
        if (S <= 0) return new Rgba(L, L, L, A);
        float q = L < 0.5f ? L * (1 + S) : L + S - L * S, p = 2 * L - q;
        if (!Vector128.IsHardwareAccelerated) return new Rgba(Hue(p, q, H + 1f / 3), Hue(p, q, H), Hue(p, q, H - 1f / 3), A);

        // Red, green and blue are Hue(p, q, t) for three hues a third apart, so they run side by side in one vector. Each of the
        // three does the arithmetic of Hue in the same order and picks its result with the same comparisons: the same bits.
        var t = Vector128.Create(H + 1f / 3, H, H - 1f / 3, 0f);
        t = Vector128.ConditionalSelect(Vector128.LessThan(t, Vector128<float>.Zero), t + Vector128<float>.One, t);
        t = Vector128.ConditionalSelect(Vector128.GreaterThan(t, Vector128<float>.One), t - Vector128<float>.One, t);
        var low = Vector128.Create(p);
        float span = q - p;
        var rising = low + Vector128.Create(span * 6) * t;
        var falling = low + Vector128.Create(span) * (Vector128.Create(2f / 3) - t) * Vector128.Create(6f);
        var rgb = Vector128.ConditionalSelect(Vector128.LessThan(t, Vector128.Create(1f / 6)), rising,
            Vector128.ConditionalSelect(Vector128.LessThan(t, Vector128.Create(0.5f)), Vector128.Create(q),
                Vector128.ConditionalSelect(Vector128.LessThan(t, Vector128.Create(2f / 3)), falling, low)));
        return new Rgba(rgb.ToScalar(), rgb.GetElement(1), rgb.GetElement(2), A);

        static float Hue(float p, float q, float t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1f / 6) return p + (q - p) * 6 * t;
            if (t < 0.5f) return q;
            if (t < 2f / 3) return p + (q - p) * (2f / 3 - t) * 6;
            return p;
        }
    }
    /// <summary>The same color with alpha multiplied by the factor.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Hsla Opacity(float factor) => this with { A = A * factor };
    /// <summary>Converts HSLA to RGBA.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator Rgba(Hsla c) => c.ToRgba();
    /// <summary>Converts RGBA to HSLA.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator Hsla(Rgba c) => c.ToHsla();

    /// <summary>True when every component equals the same component of other. As with float.Equals, NaN equals NaN and 0 equals -0.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Equals(Hsla other) => Vector128.IsHardwareAccelerated
        ? ColorChannels.Equal(Unsafe.As<Hsla, Vector128<float>>(ref Unsafe.AsRef(in this)), Unsafe.As<Hsla, Vector128<float>>(ref other))
        : H.Equals(other.H) && S.Equals(other.S) && L.Equals(other.L) && A.Equals(other.A);

    /// <summary>A hash of the four components; equal colors have equal hashes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override int GetHashCode() => ColorChannels.Hash(ref Unsafe.As<Hsla, float>(ref Unsafe.AsRef(in this)));
}

// Equality and hashing of the four floats of a color. Both give what the members a record struct generates would give (float.Equals
// per component, and the hash of the components combined the same way), without a comparer call per component.
static class ColorChannels
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Equal(Vector128<float> left, Vector128<float> right)
    {
        // A component matches when its values are equal (0 equals -0) or when both are NaN.
        var equal = Vector128.Equals(left, right);
        var bothNaN = ~(Vector128.Equals(left, left) | Vector128.Equals(right, right));
        return (equal | bothNaN).AsInt32() == Vector128<int>.AllBitsSet;
    }

    // first is the first of the four components in the color itself: float.GetHashCode reads each one where it lies, where a copy
    // passed by value would go through the stack on its way from a float register to an integer one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Hash(ref float first) =>
        ((first.GetHashCode() * -1521134295 + Unsafe.Add(ref first, 1).GetHashCode()) * -1521134295
            + Unsafe.Add(ref first, 2).GetHashCode()) * -1521134295 + Unsafe.Add(ref first, 3).GetHashCode();
}

/// <summary>Color constructors mirroring GPUI's rgb()/rgba()/hsla() free functions.</summary>
public static class Colors
{
    /// <summary>Opaque color from 0xRRGGBB.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rgba Rgb(uint hex) => Rgba.FromRgb(hex);
    /// <summary>Color from 0xRRGGBBAA.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rgba RgbaHex(uint hex) => Rgba.FromRgba(hex);
    /// <summary>Color from hue, saturation, lightness and alpha (all 0–1).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Hsla Hsla(float h, float s, float l, float a) => new(h, s, l, a);
    /// <summary>Opaque white.</summary>
    public static Rgba White => Rgba.White;
    /// <summary>Opaque black.</summary>
    public static Rgba Black => Rgba.Black;
    /// <summary>Fully transparent.</summary>
    public static Rgba Transparent => Rgba.Transparent;
}
