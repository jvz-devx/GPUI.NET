// PHASE-1 CONTRACT (lead). After phase 1 owned by agent B.
using System.Runtime.InteropServices;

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
    public static Rgba FromRgb(uint hex) => new(((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f, 1f);
    /// <summary>From 0xRRGGBBAA.</summary>
    public static Rgba FromRgba(uint hex) => new(((hex >> 24) & 0xFF) / 255f, ((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f);
    /// <summary>The same color with a different alpha.</summary>
    public Rgba WithAlpha(float a) => this with { A = a };
    /// <summary>True when alpha is zero.</summary>
    public bool IsTransparent => A <= 0f;
    /// <summary>Converts to hue/saturation/lightness.</summary>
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
}

/// <summary>Hue/saturation/lightness/alpha, each 0..1 (GPUI's primary color type).</summary>
public readonly record struct Hsla(float H, float S, float L, float A)
{
    /// <summary>Converts to RGBA.</summary>
    public Rgba ToRgba()
    {
        if (S <= 0) return new Rgba(L, L, L, A);
        float q = L < 0.5f ? L * (1 + S) : L + S - L * S, p = 2 * L - q;
        return new Rgba(Hue(p, q, H + 1f / 3), Hue(p, q, H), Hue(p, q, H - 1f / 3), A);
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
    public Hsla Opacity(float factor) => this with { A = A * factor };
    /// <summary>Converts HSLA to RGBA.</summary>
    public static implicit operator Rgba(Hsla c) => c.ToRgba();
    /// <summary>Converts RGBA to HSLA.</summary>
    public static implicit operator Hsla(Rgba c) => c.ToHsla();
}

/// <summary>Color constructors mirroring GPUI's rgb()/rgba()/hsla() free functions.</summary>
public static class Colors
{
    /// <summary>Opaque color from 0xRRGGBB.</summary>
    public static Rgba Rgb(uint hex) => Rgba.FromRgb(hex);
    /// <summary>Color from 0xRRGGBBAA.</summary>
    public static Rgba RgbaHex(uint hex) => Rgba.FromRgba(hex);
    /// <summary>Color from hue, saturation, lightness and alpha (all 0–1).</summary>
    public static Hsla Hsla(float h, float s, float l, float a) => new(h, s, l, a);
    /// <summary>Opaque white.</summary>
    public static Rgba White => Rgba.White;
    /// <summary>Opaque black.</summary>
    public static Rgba Black => Rgba.Black;
    /// <summary>Fully transparent.</summary>
    public static Rgba Transparent => Rgba.Transparent;
}
