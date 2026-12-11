// Lengths (GPUI: Length / DefiniteLength / AbsoluteLength, px(), rems(), relative(); gpui/src/geometry.rs).
namespace Gpx;

/// <summary>Unit of a Length.</summary>
public enum LengthKind { /** <summary>Determined by content or layout rules.</summary> */ Auto, /** <summary>Logical pixels.</summary> */ Px, /** <summary>Multiples of the window rem size.</summary> */ Rems, /** <summary>Fraction of the parent size (1 = 100%).</summary> */ Fraction }

/// <summary>
/// A CSS-like length: Auto, logical pixels, rems (multiples of the window rem size) or a fraction of the parent
/// (1 = 100%). Floats convert implicitly to pixels.
/// </summary>
/// <param name="Kind">The unit.</param>
/// <param name="Value">The amount in that unit: logical pixels, rems, or a fraction where 1 is 100%. Ignored for Auto.</param>
public readonly record struct Length(LengthKind Kind, float Value)
{
    /// <summary>Auto: size from content or layout rules.</summary>
    public static readonly Length Auto = new(LengthKind.Auto, 0);
    /// <summary>Zero pixels.</summary>
    public static readonly Length Zero = new(LengthKind.Px, 0);
    /// <summary>100% of the parent.</summary>
    public static readonly Length Full = new(LengthKind.Fraction, 1);
    /// <summary>A length in logical pixels.</summary>
    /// <param name="px">Logical pixels (scaled by the window's scale factor when drawn).</param>
    /// <returns>A pixel length.</returns>
    public static Length Px(float px) => new(LengthKind.Px, px);
    /// <summary>A length in rems (multiples of the window rem size).</summary>
    /// <param name="rems">Multiples of the window rem size, resolved at layout time.</param>
    /// <returns>A rem length.</returns>
    public static Length Rems(float rems) => new(LengthKind.Rems, rems);
    /// <summary>Fraction of the containing block (1 = 100%).</summary>
    /// <param name="f">The fraction of the parent's size; 0.5 is 50%.</param>
    /// <returns>A fractional length.</returns>
    public static Length Fraction(float f) => new(LengthKind.Fraction, f);
    /// <summary>Converts pixels to a Length.</summary>
    /// <param name="px">Logical pixels.</param>
    /// <returns><see cref="Px(float)"/> of <paramref name="px"/>.</returns>
    public static implicit operator Length(float px) => Px(px);
    /// <summary>Converts pixels to a Length.</summary>
    /// <param name="px">Logical pixels.</param>
    /// <returns><see cref="Px(float)"/> of <paramref name="px"/>.</returns>
    public static implicit operator Length(int px) => Px(px);
    /// <summary>True for Auto.</summary>
    public bool IsAuto => Kind == LengthKind.Auto;
    /// <summary>True for a fraction (percentage) of the parent.</summary>
    public bool IsFraction => Kind == LengthKind.Fraction;

    /// <summary>Resolves to logical px. Auto → null; Fraction → null when percentBase is null.</summary>
    /// <param name="remSize">Pixels per rem.</param>
    /// <param name="percentBase">The parent size in pixels that a fraction applies to, or null when it is unknown.</param>
    /// <returns>The length in logical pixels, or null for Auto and for a fraction without <paramref name="percentBase"/>.</returns>
    public float? Resolve(float remSize, float? percentBase) => Kind switch
    {
        LengthKind.Px => Value,
        LengthKind.Rems => Value * remSize,
        LengthKind.Fraction => percentBase is { } b ? Value * b : null,
        _ => null,
    };

    /// <summary>Resolves to px treating Auto as 0 and Fraction relative to percentBase (default 0).</summary>
    /// <param name="remSize">Pixels per rem.</param>
    /// <param name="percentBase">The parent size in pixels that a fraction applies to.</param>
    /// <returns>The length in logical pixels; 0 for Auto.</returns>
    public float ResolveAbsolute(float remSize, float percentBase = 0) => Resolve(remSize, percentBase) ?? 0;

    /// <summary>The same length with the sign flipped, e.g. <c>Ml(-Length.Rems(0.5f))</c> for a negative margin.</summary>
    /// <param name="l">The length to negate.</param>
    /// <returns>The same unit with the value negated.</returns>
    public static Length operator -(Length l) => l with { Value = -l.Value };

    /// <inheritdoc/>
    public override string ToString() => Kind switch
    {
        LengthKind.Auto => "auto",
        LengthKind.Px => $"{Value}px",
        LengthKind.Rems => $"{Value}rem",
        _ => $"{Value * 100}%",
    };
}

/// <summary>Shorthand for <c>Length.Px</c>, mirroring GPUI's px(). Used by tests.</summary>
internal static class Units
{
    /// <summary>A length in logical pixels.</summary>
    public static Length Px(float v) => Length.Px(v);
}
