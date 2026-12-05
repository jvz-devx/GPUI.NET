// Text styling (GPUI: TextStyle / TextStyleRefinement / HighlightStyle / UnderlineStyle / StrikethroughStyle / TextRun).
namespace Gpx;

/// <summary>Underline decoration. Color null = text color.</summary>
public readonly record struct UnderlineStyle(float Thickness = 1, Rgba? Color = null, bool Wavy = false);
/// <summary>Strikethrough decoration. Color null = text color.</summary>
public readonly record struct StrikethroughStyle(float Thickness = 1, Rgba? Color = null);

/// <summary>Where single-line text is cut when it does not fit.</summary>
public enum TruncateSide
{
    /// <summary>"very long te…" (GPUI TextOverflow::Truncate).</summary>
    End,
    /// <summary>"…ong text here": keeps the end, e.g. for paths (GPUI TextOverflow::TruncateStart).</summary>
    Start,
    /// <summary>"long fi…name.rs": keeps both ends, e.g. for file names (GPUI TextOverflow::TruncateMiddle).</summary>
    Middle,
}

/// <summary>How overflowing text is shown when it does not fit (GPUI: TextOverflow::Truncate / TruncateStart / TruncateMiddle).</summary>
/// <param name="Ellipsis">The string shown where text was cut.</param>
/// <param name="Side">Which part of the text is cut.</param>
public sealed record TextOverflow(string Ellipsis, TruncateSide Side = TruncateSide.End)
{
    /// <summary>Cut at the end with "…".</summary>
    public static readonly TextOverflow Truncate = new("…");
    /// <summary>Cut at the start with "…".</summary>
    public static readonly TextOverflow TruncateStart = new("…", TruncateSide.Start);
    /// <summary>Cut in the middle with "…".</summary>
    public static readonly TextOverflow TruncateMiddle = new("…", TruncateSide.Middle);
}

/// <summary>A run of Length UTF-16 code units sharing one font and decoration (GPUI: TextRun).</summary>
public readonly record struct TextRun(int Length, Font Font, Rgba Color, Rgba? BackgroundColor = null,
    UnderlineStyle? Underline = null, StrikethroughStyle? Strikethrough = null);

/// <summary>Resolved text style (GPUI: TextStyle). Defaults: system UI font, 1 rem, normal weight, line height 1.618 × font size, black.</summary>
public sealed record TextStyle
{
    public Rgba Color { get; init; } = Rgba.Black;
    public string FontFamily { get; init; } = Font.SystemUi;
    public Length FontSize { get; init; } = Length.Rems(1);
    public FontWeight FontWeight { get; init; } = FontWeight.Normal;
    public FontStyle FontStyle { get; init; } = FontStyle.Normal;
    /// <summary>Px/Rems: absolute; Fraction: multiple of the font size.</summary>
    public Length LineHeight { get; init; } = Length.Fraction(1.618034f);
    public Rgba? BackgroundColor { get; init; }
    public UnderlineStyle? Underline { get; init; }
    public StrikethroughStyle? Strikethrough { get; init; }
    public WhiteSpace WhiteSpace { get; init; } = WhiteSpace.Normal;
    public TextOverflow? TextOverflow { get; init; }
    public TextAlign TextAlign { get; init; } = TextAlign.Left;
    /// <summary>Maximum number of lines (null = unlimited).</summary>
    public int? LineClamp { get; init; }

    public Font Font => new(FontFamily, FontWeight, FontStyle);
    public float FontSizePx(float remSize) => FontSize.ResolveAbsolute(remSize, remSize);
    public float LineHeightPx(float remSize)
    {
        float fs = FontSizePx(remSize);
        return LineHeight.Kind == LengthKind.Fraction ? MathF.Round(LineHeight.Value * fs) : LineHeight.ResolveAbsolute(remSize);
    }
    public TextRun ToRun(int length) => new(length, Font, Color, BackgroundColor, Underline, Strikethrough);

    public TextStyle Refine(TextStyleRefinement r) => this with
    {
        Color = r.Color ?? Color,
        FontFamily = r.FontFamily ?? FontFamily,
        FontSize = r.FontSize ?? FontSize,
        FontWeight = r.FontWeight ?? FontWeight,
        FontStyle = r.FontStyle ?? FontStyle,
        LineHeight = r.LineHeight ?? LineHeight,
        BackgroundColor = r.BackgroundColor ?? BackgroundColor,
        Underline = r.Underline ?? Underline,
        Strikethrough = r.Strikethrough ?? Strikethrough,
        WhiteSpace = r.WhiteSpace ?? WhiteSpace,
        TextOverflow = r.TextOverflow ?? TextOverflow,
        TextAlign = r.TextAlign ?? TextAlign,
        LineClamp = r.LineClamp ?? LineClamp,
    };
}

/// <summary>Partial text style; set fields override (GPUI: TextStyleRefinement).</summary>
public sealed class TextStyleRefinement
{
    public Rgba? Color;
    public string? FontFamily;
    public Length? FontSize;
    public FontWeight? FontWeight;
    public FontStyle? FontStyle;
    public Length? LineHeight;
    public Rgba? BackgroundColor;
    public UnderlineStyle? Underline;
    public StrikethroughStyle? Strikethrough;
    public WhiteSpace? WhiteSpace;
    public TextOverflow? TextOverflow;
    public TextAlign? TextAlign;
    public int? LineClamp;

    public bool IsEmpty => Color is null && FontFamily is null && FontSize is null && FontWeight is null && FontStyle is null
        && LineHeight is null && BackgroundColor is null && Underline is null && Strikethrough is null && WhiteSpace is null
        && TextOverflow is null && TextAlign is null && LineClamp is null;

    public TextStyleRefinement Refine(TextStyleRefinement r)
    {
        Color = r.Color ?? Color; FontFamily = r.FontFamily ?? FontFamily; FontSize = r.FontSize ?? FontSize;
        FontWeight = r.FontWeight ?? FontWeight; FontStyle = r.FontStyle ?? FontStyle; LineHeight = r.LineHeight ?? LineHeight;
        BackgroundColor = r.BackgroundColor ?? BackgroundColor; Underline = r.Underline ?? Underline;
        Strikethrough = r.Strikethrough ?? Strikethrough; WhiteSpace = r.WhiteSpace ?? WhiteSpace;
        TextOverflow = r.TextOverflow ?? TextOverflow; TextAlign = r.TextAlign ?? TextAlign; LineClamp = r.LineClamp ?? LineClamp;
        return this;
    }
    public TextStyleRefinement Clone() => new TextStyleRefinement().Refine(this);
}

/// <summary>Style overrides for a highlighted text range (GPUI: HighlightStyle).</summary>
public readonly record struct HighlightStyle(Rgba? Color = null, FontWeight? FontWeight = null, FontStyle? FontStyle = null,
    Rgba? BackgroundColor = null, UnderlineStyle? Underline = null, StrikethroughStyle? Strikethrough = null, float? FadeOut = null);
