// Background constructors mirroring GPUI's free functions linear_gradient(), linear_color_stop(), solid_background()
// (gpui/src/color.rs). Owner: agent S. pattern_slash()/checkerboard() and ColorSpace (sRGB vs Oklab interpolation) are
// not representable in the current Background primitive (src/Gpx/Scene/Primitives.cs): gap, see docs/STYLING.md.
namespace Gpx;

/// <summary>One stop of a two-stop linear gradient: a color at a position 0..1 along the gradient line (GPUI: LinearColorStop).</summary>
/// <param name="Color">Stop color (straight alpha).</param>
/// <param name="Percentage">Position along the gradient line, 0 = start, 1 = end.</param>
public readonly record struct LinearColorStop(Rgba Color, float Percentage);

/// <summary>Background constructors with GPUI's names (GPUI: linear_gradient / linear_color_stop / solid_background).</summary>
public static class Backgrounds
{
    /// <summary>A solid fill (GPUI: solid_background).</summary>
    public static Background SolidBackground(Rgba color) => Background.Solid(color);

    /// <summary>A color stop at percentage (0..1) along the gradient line (GPUI: linear_color_stop).</summary>
    public static LinearColorStop LinearColorStop(Rgba color, float percentage) => new(color, percentage);

    /// <summary>
    /// A two-stop linear gradient (GPUI: linear_gradient). Angle in degrees, same convention as GPUI: 0 runs bottom to top,
    /// 90 left to right, 180 top to bottom. Colors interpolate in sRGB (GPUI's default color space).
    /// </summary>
    public static Background LinearGradient(float angle, LinearColorStop from, LinearColorStop to)
        => new(BackgroundKind.LinearGradient, angle, from.Color, from.Percentage, to.Color, to.Percentage);
}
