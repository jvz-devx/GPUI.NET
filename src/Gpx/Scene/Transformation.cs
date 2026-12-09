using System;

namespace Gpx;

/// <summary>
/// A 2D affine transform (GPUI: TransformationMatrix). Maps (x, y) to (M11·x + M12·y + Dx, M21·x + M22·y + Dy).
/// Compose with <see cref="Then"/>: a.Then(b) applies a first, then b.
/// </summary>
public readonly record struct TransformationMatrix(float M11, float M12, float M21, float M22, float Dx, float Dy)
{
    /// <summary>The identity transform.</summary>
    public static TransformationMatrix Identity => new(1, 0, 0, 1, 0, 0);
    /// <summary>Moves by (x, y).</summary>
    public static TransformationMatrix Translation(float x, float y) => new(1, 0, 0, 1, x, y);
    /// <summary>Scales by (sx, sy) around the origin.</summary>
    public static TransformationMatrix Scaling(float sx, float sy) => new(sx, 0, 0, sy, 0, 0);
    /// <summary>Rotates by radians around the origin; positive turns clockwise on screen (y points down).</summary>
    public static TransformationMatrix Rotation(float radians)
    {
        float c = MathF.Cos(radians), s = MathF.Sin(radians);
        return new(c, -s, s, c, 0, 0);
    }

    /// <summary>True when this is the identity (within 1e-6).</summary>
    public bool IsIdentity => MathF.Abs(M11 - 1) < 1e-6f && MathF.Abs(M12) < 1e-6f && MathF.Abs(M21) < 1e-6f && MathF.Abs(M22 - 1) < 1e-6f
        && MathF.Abs(Dx) < 1e-6f && MathF.Abs(Dy) < 1e-6f;

    /// <summary>This transform followed by next.</summary>
    public TransformationMatrix Then(TransformationMatrix next) => new(
        next.M11 * M11 + next.M12 * M21, next.M11 * M12 + next.M12 * M22,
        next.M21 * M11 + next.M22 * M21, next.M21 * M12 + next.M22 * M22,
        next.M11 * Dx + next.M12 * Dy + next.Dx, next.M21 * Dx + next.M22 * Dy + next.Dy);

    /// <summary>Maps a point.</summary>
    public Point Apply(Point p) => new(M11 * p.X + M12 * p.Y + Dx, M21 * p.X + M22 * p.Y + Dy);

    /// <summary>The inverse transform; null when the matrix is singular (e.g. a zero scale).</summary>
    public TransformationMatrix? Inverse()
    {
        float det = M11 * M22 - M12 * M21;
        if (MathF.Abs(det) < 1e-12f) return null;
        float i11 = M22 / det, i12 = -M12 / det, i21 = -M21 / det, i22 = M11 / det;
        return new(i11, i12, i21, i22, -(i11 * Dx + i12 * Dy), -(i21 * Dx + i22 * Dy));
    }

    /// <summary>The axis-aligned box of the unit square (0,0)–(1,1) after this transform, snapped outward to whole pixels.</summary>
    public (int X, int Y, IntSize Size) UnitSquarePixelBounds()
    {
        var a = Apply(new Point(0, 0)); var b = Apply(new Point(1, 0)); var c = Apply(new Point(0, 1)); var d = Apply(new Point(1, 1));
        float minX = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X)), maxX = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X));
        float minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y)), maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        int x0 = (int)MathF.Floor(minX + 1e-3f), y0 = (int)MathF.Floor(minY + 1e-3f);
        int x1 = (int)MathF.Ceiling(maxX - 1e-3f), y1 = (int)MathF.Ceiling(maxY - 1e-3f);
        return (x0, y0, new IntSize(Math.Max(0, x1 - x0), Math.Max(0, y1 - y0)));
    }
}

/// <summary>
/// How an SVG is drawn relative to its bounds (GPUI: svg().with_transformation(Transformation)). Scale and rotation turn around the
/// center of the element's bounds, then Translate moves it (logical px); Alpha multiplies the SVG's alpha only.
/// Layout and hit testing keep the untransformed bounds, as in GPUI.
/// </summary>
public readonly record struct Transformation(Size Scale, Point Translate, float Rotate, float Alpha)
{
    /// <summary>No change.</summary>
    public static Transformation None => new(new Size(1, 1), new Point(0, 0), 0, 1);
    /// <summary>Scales along each axis.</summary>
    public static Transformation Scaled(Size scale) => None with { Scale = scale };
    /// <summary>Scales both axes by factor.</summary>
    public static Transformation Scaled(float factor) => None with { Scale = new Size(factor, factor) };
    /// <summary>Moves by offset (logical px).</summary>
    public static Transformation Translated(Point offset) => None with { Translate = offset };
    /// <summary>Rotates by radians (clockwise on screen).</summary>
    public static Transformation Rotated(float radians) => None with { Rotate = radians };
    /// <summary>Multiplies the SVG's alpha by alpha.</summary>
    public static Transformation Faded(float alpha) => None with { Alpha = alpha };
    /// <summary>Same transformation with another scale.</summary>
    public Transformation WithScaling(Size scale) => this with { Scale = scale };
    /// <summary>Same transformation with another translation.</summary>
    public Transformation WithTranslation(Point offset) => this with { Translate = offset };
    /// <summary>Same transformation with another rotation.</summary>
    public Transformation WithRotation(float radians) => this with { Rotate = radians };
    /// <summary>Same transformation with another alpha factor.</summary>
    public Transformation WithAlpha(float alpha) => this with { Alpha = alpha };

    /// <summary>The device-space matrix for bounds whose center is center (device px): scale, then rotate, around the center, then translate.</summary>
    public TransformationMatrix ToMatrix(Point center, float scaleFactor) =>
        TransformationMatrix.Translation(-center.X, -center.Y)
            .Then(TransformationMatrix.Scaling(Scale.Width, Scale.Height))
            .Then(TransformationMatrix.Rotation(Rotate))
            .Then(TransformationMatrix.Translation(center.X + Translate.X * scaleFactor, center.Y + Translate.Y * scaleFactor));
}

/// <summary>
/// A looping SVG animation (GPUI: TimedTransformation) for Svg.WithTimedTransformation. <see cref="TimedTransformation.At"/> takes the elapsed time
/// modulo Period and interpolates From to To at that fraction, so the cycle restarts at From every Period (or runs back to From
/// when Alternate is set). Scale, translation, rotation and alpha each go through their own easing. The clock is the app's
/// animation clock, so all timed SVGs in an app run in step. With App.ReduceMotion on, the SVG is drawn at From and requests no frames.
/// Gpx note: each animated frame re-renders the SVG's view (GPUI animates the sprite in the scene without re-rendering).
/// </summary>
public sealed record TimedTransformation(TimeSpan Period)
{
    /// <summary>Pose at the start of each period.</summary>
    public Transformation From { get; init; } = Transformation.None;
    /// <summary>Pose reached at the end of each period.</summary>
    public Transformation To { get; init; } = Transformation.None;
    /// <summary>Easing of the scale (default Easing.Linear).</summary>
    public Func<float, float> ScaleEasing { get; init; } = Easing.Linear;
    /// <summary>Easing of the translation.</summary>
    public Func<float, float> TranslationEasing { get; init; } = Easing.Linear;
    /// <summary>Easing of the rotation.</summary>
    public Func<float, float> RotationEasing { get; init; } = Easing.Linear;
    /// <summary>Easing of the alpha.</summary>
    public Func<float, float> AlphaEasing { get; init; } = Easing.Linear;
    /// <summary>Go from From to To and back within each period instead of jumping back.</summary>
    public bool Alternate { get; init; }

    /// <summary>One clockwise turn of start per period (GPUI: TimedTransformation::rotation).</summary>
    public static TimedTransformation Rotation(TimeSpan period, Transformation start) =>
        new(period) { From = start, To = start with { Rotate = start.Rotate + MathF.Tau } };
    /// <summary>A timed transformation that stays at transformation.</summary>
    public static implicit operator TimedTransformation(Transformation transformation) =>
        new(TimeSpan.Zero) { From = transformation, To = transformation };

    /// <summary>Same, starting each period at start.</summary>
    public TimedTransformation WithFrom(Transformation start) => this with { From = start };
    /// <summary>Same, ending each period at end.</summary>
    public TimedTransformation WithTo(Transformation end) => this with { To = end };
    /// <summary>Same with one easing for every value.</summary>
    public TimedTransformation WithEasing(Func<float, float> easing) =>
        this with { ScaleEasing = easing, TranslationEasing = easing, RotationEasing = easing, AlphaEasing = easing };
    /// <summary>Same, going back and forth.</summary>
    public TimedTransformation WithAlternate(bool alternate = true) => this with { Alternate = alternate };

    /// <summary>True when there is something to animate (a positive period and From ≠ To).</summary>
    public bool IsAnimated => Period > TimeSpan.Zero && From != To;

    /// <summary>The pose elapsed after the clock started.</summary>
    public Transformation At(TimeSpan elapsed)
    {
        if (Period <= TimeSpan.Zero) return From;
        long ticks = elapsed.Ticks % Period.Ticks; if (ticks < 0) ticks += Period.Ticks;
        float d = (float)((double)ticks / Period.Ticks);
        if (Alternate) d = 1 - MathF.Abs(2 * d - 1);
        float L(float a, float b, Func<float, float> e) => a + (b - a) * e(d);
        return new Transformation(
            new Size(L(From.Scale.Width, To.Scale.Width, ScaleEasing), L(From.Scale.Height, To.Scale.Height, ScaleEasing)),
            new Point(L(From.Translate.X, To.Translate.X, TranslationEasing), L(From.Translate.Y, To.Translate.Y, TranslationEasing)),
            L(From.Rotate, To.Rotate, RotationEasing),
            L(From.Alpha, To.Alpha, AlphaEasing));
    }
}

/// <summary>Software fallback for IPlatform.RasterizeSvg with a transform.</summary>
public static class SvgTransformRaster
{
    /// <summary>
    /// Rasterizes the SVG with the platform's untransformed RasterizeSvg at the size the unit box maps to (so a scale-up stays sharp),
    /// then resamples it (bilinear, premultiplied) through unitToOutput into an image of size. Null when the platform cannot rasterize.
    /// </summary>
    public static RgbaImage? Rasterize(IPlatform platform, ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput)
    {
        if (size.Width <= 0 || size.Height <= 0) return null;
        float lenX = MathF.Sqrt(unitToOutput.M11 * unitToOutput.M11 + unitToOutput.M21 * unitToOutput.M21);
        float lenY = MathF.Sqrt(unitToOutput.M12 * unitToOutput.M12 + unitToOutput.M22 * unitToOutput.M22);
        int cw = Math.Clamp((int)MathF.Round(lenX), 1, 4096), ch = Math.Clamp((int)MathF.Round(lenY), 1, 4096);
        var src = platform.RasterizeSvg(svg, new IntSize(cw, ch));
        if (src is null) return null;
        return Resample(src, unitToOutput, size);
    }

    /// <summary>Draws src (filling the unit box) through unitToOutput into a transparent image of size (bilinear, premultiplied).</summary>
    public static RgbaImage Resample(RgbaImage src, TransformationMatrix unitToOutput, IntSize size)
    {
        var o = new byte[size.Width * size.Height * 4];
        if (unitToOutput.Inverse() is not { } inv) return new RgbaImage(size.Width, size.Height, o);
        int sw = src.Width, sh = src.Height; var sp = src.Pixels;
        for (int y = 0; y < size.Height; y++)
            for (int x = 0; x < size.Width; x++)
            {
                var u = inv.Apply(new Point(x + 0.5f, y + 0.5f));
                float fx = u.X * sw - 0.5f, fy = u.Y * sh - 0.5f;
                int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
                float tx = fx - x0, ty = fy - y0;
                float r = 0, g = 0, b = 0, a = 0;
                for (int j = 0; j < 2; j++)
                    for (int i = 0; i < 2; i++)
                    {
                        int sx = x0 + i, sy = y0 + j;
                        if ((uint)sx >= (uint)sw || (uint)sy >= (uint)sh) continue;
                        float wgt = (i == 0 ? 1 - tx : tx) * (j == 0 ? 1 - ty : ty);
                        int k = (sy * sw + sx) * 4;
                        float pa = sp[k + 3] / 255f * wgt;
                        r += sp[k] * pa; g += sp[k + 1] * pa; b += sp[k + 2] * pa; a += pa;
                    }
                if (a <= 0) continue;
                int q = (y * size.Width + x) * 4;
                o[q] = (byte)Math.Clamp(MathF.Round(r / a), 0, 255);
                o[q + 1] = (byte)Math.Clamp(MathF.Round(g / a), 0, 255);
                o[q + 2] = (byte)Math.Clamp(MathF.Round(b / a), 0, 255);
                o[q + 3] = (byte)Math.Clamp(MathF.Round(a * 255), 0, 255);
            }
        return new RgbaImage(size.Width, size.Height, o);
    }
}
