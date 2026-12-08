// Text styling (GPUI: TextStyle / TextStyleRefinement / HighlightStyle / UnderlineStyle / StrikethroughStyle / TextRun).
using System.Runtime.CompilerServices;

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
    /// <summary>Text color.</summary>
    public Rgba Color { get; init; } = Rgba.Black;
    /// <summary>Font family name.</summary>
    public string FontFamily { get; init; } = Font.SystemUi;
    /// <summary>Font size (rems resolve against the window rem size).</summary>
    public Length FontSize { get; init; } = Length.Rems(1);
    /// <summary>Font weight.</summary>
    public FontWeight FontWeight { get; init; } = FontWeight.Normal;
    /// <summary>Upright or italic.</summary>
    public FontStyle FontStyle { get; init; } = FontStyle.Normal;
    /// <summary>OpenType feature settings (GPUI: TextStyle.font_features).</summary>
    public FontFeatures FontFeatures { get; init; } = FontFeatures.Empty;
    /// <summary>Fallback families (GPUI: TextStyle.font_fallbacks), or null.</summary>
    public FontFallbacks? FontFallbacks { get; init; }
    /// <summary>Px/Rems: absolute; Fraction: multiple of the font size.</summary>
    public Length LineHeight { get; init; } = Length.Fraction(1.618034f);
    /// <summary>Background color behind the glyphs, if any.</summary>
    public Rgba? BackgroundColor { get; init; }
    /// <summary>Underline, if any.</summary>
    public UnderlineStyle? Underline { get; init; }
    /// <summary>Strikethrough, if any.</summary>
    public StrikethroughStyle? Strikethrough { get; init; }
    /// <summary>Whether text wraps (Normal) or stays on one line (Nowrap).</summary>
    public WhiteSpace WhiteSpace { get; init; } = WhiteSpace.Normal;
    /// <summary>How a line that does not fit is cut (ellipsis and side), if at all.</summary>
    public TextOverflow? TextOverflow { get; init; }
    /// <summary>Horizontal alignment of lines.</summary>
    public TextAlign TextAlign { get; init; } = TextAlign.Left;
    /// <summary>Maximum number of lines (null = unlimited).</summary>
    public int? LineClamp { get; init; }

    /// <summary>The font described by family, weight, style, features and fallbacks.</summary>
    public Font Font => new(FontFamily, FontWeight, FontStyle) { Features = FontFeatures, Fallbacks = FontFallbacks };
    /// <summary>Font size in pixels for the given rem size.</summary>
    public float FontSizePx(float remSize) => FontSize.ResolveAbsolute(remSize, remSize);
    /// <summary>Line height in pixels for the given rem size.</summary>
    public float LineHeightPx(float remSize)
    {
        float fs = FontSizePx(remSize);
        return LineHeight.Kind == LengthKind.Fraction ? MathF.Round(LineHeight.Value * fs) : LineHeight.ResolveAbsolute(remSize);
    }
    /// <summary>A text run of the given length with this style.</summary>
    public TextRun ToRun(int length) => new(length, Font, Color, BackgroundColor, Underline, Strikethrough);

    /// <summary>A copy with every set field of the refinement applied.</summary>
    /// <remarks>Text styles are immutable, so refining one style with equal refinements may return the same instance.</remarks>
    public TextStyle Refine(TextStyleRefinement r)
    {
        // Window.TextStyle() refines the inherited style for every text element in every frame; equal inputs share one result.
        var values = new RefinementValues(r);
        var memo = t_refined ??= new RefinedStyle[RefinedStyles];
        ref var slot = ref memo[HashCode.Combine(RuntimeHelpers.GetHashCode(this), values) & (RefinedStyles - 1)];
        if (ReferenceEquals(slot.Source, this) && slot.Values.Equals(values)) return slot.Result!;
        var result = Apply(r);
        slot = new RefinedStyle(this, values, result);
        return result;
    }

    const int RefinedStyles = 64; // a power of two
    [ThreadStatic] static RefinedStyle[]? t_refined;
    readonly record struct RefinedStyle(TextStyle? Source, RefinementValues Values, TextStyle? Result);
    readonly record struct RefinementValues(Rgba? Color, string? FontFamily, Length? FontSize, FontWeight? FontWeight, FontStyle? FontStyle,
        FontFeatures? FontFeatures, FontFallbacks? FontFallbacks, Length? LineHeight, Rgba? BackgroundColor, UnderlineStyle? Underline,
        StrikethroughStyle? Strikethrough, WhiteSpace? WhiteSpace, TextOverflow? TextOverflow, TextAlign? TextAlign, int? LineClamp)
    {
        public RefinementValues(TextStyleRefinement r) : this(r.Color, r.FontFamily, r.FontSize, r.FontWeight, r.FontStyle, r.FontFeatures,
            r.FontFallbacks, r.LineHeight, r.BackgroundColor, r.Underline, r.Strikethrough, r.WhiteSpace, r.TextOverflow, r.TextAlign, r.LineClamp) { }
    }

    TextStyle Apply(TextStyleRefinement r) => this with
    {
        Color = r.Color ?? Color,
        FontFamily = r.FontFamily ?? FontFamily,
        FontSize = r.FontSize ?? FontSize,
        FontWeight = r.FontWeight ?? FontWeight,
        FontStyle = r.FontStyle ?? FontStyle,
        FontFeatures = r.FontFeatures ?? FontFeatures,
        FontFallbacks = r.FontFallbacks ?? FontFallbacks,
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
    /// <summary>Text color, or null to inherit.</summary>
    public Rgba? Color;
    /// <summary>Font family, or null to inherit.</summary>
    public string? FontFamily;
    /// <summary>Font size, or null to inherit.</summary>
    public Length? FontSize;
    /// <summary>Font weight, or null to inherit.</summary>
    public FontWeight? FontWeight;
    /// <summary>Font style, or null to inherit.</summary>
    public FontStyle? FontStyle;
    /// <summary>OpenType feature settings, or null to inherit.</summary>
    public FontFeatures? FontFeatures;
    /// <summary>Fallback families, or null to inherit.</summary>
    public FontFallbacks? FontFallbacks;
    /// <summary>Line height, or null to inherit.</summary>
    public Length? LineHeight;
    /// <summary>Text background color, or null to inherit.</summary>
    public Rgba? BackgroundColor;
    /// <summary>Underline, or null to inherit.</summary>
    public UnderlineStyle? Underline;
    /// <summary>Strikethrough, or null to inherit.</summary>
    public StrikethroughStyle? Strikethrough;
    /// <summary>White-space mode, or null to inherit.</summary>
    public WhiteSpace? WhiteSpace;
    /// <summary>Overflow (ellipsis) mode, or null to inherit.</summary>
    public TextOverflow? TextOverflow;
    /// <summary>Text alignment, or null to inherit.</summary>
    public TextAlign? TextAlign;
    /// <summary>Maximum number of lines, or null for no limit.</summary>
    public int? LineClamp;

    /// <summary>True when no field is set.</summary>
    public bool IsEmpty => Color is null && FontFamily is null && FontSize is null && FontWeight is null && FontStyle is null
        && FontFeatures is null && FontFallbacks is null && LineHeight is null && BackgroundColor is null && Underline is null && Strikethrough is null && WhiteSpace is null
        && TextOverflow is null && TextAlign is null && LineClamp is null;

    /// <summary>Applies the set fields of another refinement on top of this one (mutates and returns this).</summary>
    public TextStyleRefinement Refine(TextStyleRefinement r)
    {
        Color = r.Color ?? Color; FontFamily = r.FontFamily ?? FontFamily; FontSize = r.FontSize ?? FontSize;
        FontWeight = r.FontWeight ?? FontWeight; FontStyle = r.FontStyle ?? FontStyle; LineHeight = r.LineHeight ?? LineHeight;
        FontFeatures = r.FontFeatures ?? FontFeatures; FontFallbacks = r.FontFallbacks ?? FontFallbacks;
        BackgroundColor = r.BackgroundColor ?? BackgroundColor; Underline = r.Underline ?? Underline;
        Strikethrough = r.Strikethrough ?? Strikethrough; WhiteSpace = r.WhiteSpace ?? WhiteSpace;
        TextOverflow = r.TextOverflow ?? TextOverflow; TextAlign = r.TextAlign ?? TextAlign; LineClamp = r.LineClamp ?? LineClamp;
        return this;
    }
    /// <summary>A copy of this refinement.</summary>
    public TextStyleRefinement Clone() => new TextStyleRefinement().Refine(this);
}

/// <summary>Style overrides for a highlighted text range (GPUI: HighlightStyle).</summary>
public readonly record struct HighlightStyle(Rgba? Color = null, FontWeight? FontWeight = null, FontStyle? FontStyle = null,
    Rgba? BackgroundColor = null, UnderlineStyle? Underline = null, StrikethroughStyle? Strikethrough = null, float? FadeOut = null);
