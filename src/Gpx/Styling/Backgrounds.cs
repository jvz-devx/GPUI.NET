// Background constructors mirroring GPUI's free functions linear_gradient(), linear_color_stop(), solid_background()
// (gpui/src/color.rs) and pattern_slash() / checkerboard() / Background::color_space (S #8, added by B 2026-12-06).
// Owner: agent S (finished; B maintains).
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

    /// <summary>
    /// Diagonal "/" stripes of color with transparent gaps (GPUI: pattern_slash). width and interval are logical px measured along the
    /// x axis; the window scales them to device px. Renderers without pattern support must skip and report it.
    /// </summary>
    public static Background PatternSlash(Rgba color, float width, float interval) => Background.PatternSlash(color, width, interval);

    /// <summary>Checkerboard of color and transparent cells, size logical px each (GPUI: checkerboard).</summary>
    public static Background Checkerboard(Rgba color, float size) => Background.Checkerboard(color, size);

    /// <summary>The gradient g interpolated in space (GPUI: Background::color_space). Non-gradients are returned unchanged.</summary>
    public static Background WithColorSpace(this Background g, ColorSpace space) => g.WithColorSpace(space);
}
