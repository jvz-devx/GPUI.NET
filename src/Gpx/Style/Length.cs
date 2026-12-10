// Lengths (GPUI: Length / DefiniteLength / AbsoluteLength, px(), rems(), relative(); gpui/src/geometry.rs).
namespace Gpx;

/// <summary>Unit of a Length.</summary>
public enum LengthKind { /** <summary>Determined by content or layout rules.</summary> */ Auto, /** <summary>Logical pixels.</summary> */ Px, /** <summary>Multiples of the window rem size.</summary> */ Rems, /** <summary>Fraction of the parent size (1 = 100%).</summary> */ Fraction }

/// <summary>
/// A CSS-like length: Auto, logical pixels, rems (multiples of the window rem size) or a fraction of the parent
/// (1 = 100%). Floats convert implicitly to pixels.
/// </summary>
public readonly record struct Length(LengthKind Kind, float Value)
{
    /// <summary>Auto: size from content or layout rules.</summary>
    public static readonly Length Auto = new(LengthKind.Auto, 0);
    /// <summary>Zero pixels.</summary>
    public static readonly Length Zero = new(LengthKind.Px, 0);
    /// <summary>100% of the parent.</summary>
    public static readonly Length Full = new(LengthKind.Fraction, 1);
    /// <summary>A length in logical pixels.</summary>
    public static Length Px(float px) => new(LengthKind.Px, px);
    /// <summary>A length in rems (multiples of the window rem size).</summary>
    public static Length Rems(float rems) => new(LengthKind.Rems, rems);
    /// <summary>Fraction of the containing block (1 = 100%).</summary>
    public static Length Fraction(float f) => new(LengthKind.Fraction, f);
    /// <summary>Converts pixels to a Length.</summary>
    public static implicit operator Length(float px) => Px(px);
    /// <summary>Converts pixels to a Length.</summary>
    public static implicit operator Length(int px) => Px(px);
    /// <summary>True for Auto.</summary>
    public bool IsAuto => Kind == LengthKind.Auto;
    /// <summary>True for a fraction (percentage) of the parent.</summary>
    public bool IsFraction => Kind == LengthKind.Fraction;

    /// <summary>Resolves to logical px. Auto → null; Fraction → null when percentBase is null.</summary>
    public float? Resolve(float remSize, float? percentBase) => Kind switch
    {
        LengthKind.Px => Value,
        LengthKind.Rems => Value * remSize,
        LengthKind.Fraction => percentBase is { } b ? Value * b : null,
        _ => null,
    };

    /// <summary>Resolves to px treating Auto as 0 and Fraction relative to percentBase (default 0).</summary>
    public float ResolveAbsolute(float remSize, float percentBase = 0) => Resolve(remSize, percentBase) ?? 0;

    /// <summary>The same length with the sign flipped, e.g. <c>Ml(-Length.Rems(0.5f))</c> for a negative margin.</summary>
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

/// <summary>Unit constructors mirroring GPUI's px(), rems(), relative(), auto().</summary>
internal static class Units
{
    /// <summary>A length in logical pixels.</summary>
    public static Length Px(float v) => Length.Px(v);
    /// <summary>A length in rems.</summary>
    public static Length Rems(float v) => Length.Rems(v);
    /// <summary>Fraction of the parent (1 = 100%).</summary>
    public static Length Relative(float f) => Length.Fraction(f);
    /// <summary>A percentage of the parent (0–100).</summary>
    public static Length Percent(float p) => Length.Fraction(p / 100f);
    /// <summary>Auto.</summary>
    public static Length Auto => Length.Auto;
}
