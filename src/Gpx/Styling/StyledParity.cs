// Hand-written upstream Styled helpers that agent B's StyledExtensions does not provide yet (owner: agent S).
// Behavior mirrors gpui/src/styled.rs and gpui_macros/src/styles.rs (box_shadow_style_methods) at zed @ 7c643f45.
// Exact upstream API (not .NET conveniences). Coordination: B must not add methods with these names to StyledExtensions
// (ambiguous calls); if B wants to own one, file internal design notes and S removes it here in the same step.
namespace Gpx;

public static partial class StyledParityExtensions
{
    static readonly Rgba Black5 = new(0, 0, 0, 0.05f);

    /// <summary>Smallest drop shadow: 0×1px offset, no blur, black at 5% (upstream <c>shadow_2xs</c>).</summary>
    public static T Shadow2xs<T>(this T e) where T : IStyled
    {
        e.Style.BoxShadows = [new BoxShadow(Black5, new Point(0, 1), 0)];
        return e;
    }

    /// <summary>Extra-small drop shadow: 0×1px offset, 2px blur, black at 5% (upstream <c>shadow_xs</c>).</summary>
    public static T ShadowXs<T>(this T e) where T : IStyled
    {
        e.Style.BoxShadows = [new BoxShadow(Black5, new Point(0, 1), 2)];
        return e;
    }

    /// <summary>Sets how overflowing text is truncated (upstream <c>text_overflow</c>).</summary>
    public static T TextOverflow<T>(this T e, TextOverflow overflow) where T : IStyled { e.Style.Text.TextOverflow = overflow; return e; }

    /// <summary>Sets the text alignment inside the element (upstream <c>text_align</c>).</summary>
    public static T TextAlign<T>(this T e, TextAlign align) where T : IStyled { e.Style.Text.TextAlign = align; return e; }

    /// <summary>
    /// Clips overflow on both axes, disables wrapping and truncates with an ellipsis at the end
    /// (upstream <c>truncate</c> = <c>overflow_hidden().whitespace_nowrap().text_ellipsis()</c>).
    /// </summary>
    public static T Truncate<T>(this T e) where T : IStyled
    {
        var s = e.Style;
        s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden;
        s.Text.WhiteSpace = WhiteSpace.Nowrap;
        s.Text.TextOverflow = Gpx.TextOverflow.Truncate;
        return e;
    }

    /// <summary>Sets flex-grow to 1 (upstream <c>flex_grow_1</c>).</summary>
    public static T FlexGrow1<T>(this T e) where T : IStyled { e.Style.FlexGrow = 1; return e; }

    /// <summary>Sets flex-shrink to 1 (upstream <c>flex_shrink_1</c>).</summary>
    public static T FlexShrink1<T>(this T e) where T : IStyled { e.Style.FlexShrink = 1; return e; }

    /// <summary>Clears align-content in this refinement so the default applies (upstream <c>content_normal</c>).</summary>
    public static T ContentNormal<T>(this T e) where T : IStyled { e.Style.AlignContent = null; return e; }

    /// <summary>
    /// Clears the underline set on this element's text style (upstream <c>text_decoration_none</c>). Like upstream this
    /// unsets the refinement field; it does not force "no underline" over an underline inherited from an ancestor.
    /// </summary>
    public static T TextDecorationNone<T>(this T e) where T : IStyled { e.Style.Text.Underline = null; return e; }

    // Upstream text_decoration_* helpers start from UnderlineStyle::default() (thickness 0, no color, straight) when no
    // underline is set yet, so e.g. text_decoration_color alone yields an invisible 0px underline. Mirrored exactly.
    static UnderlineStyle CurrentUnderline(StyleRefinement s) => s.Text.Underline ?? new UnderlineStyle(0, null, false);

    /// <summary>Sets the underline color, creating a default (0px) underline when none is set (upstream <c>text_decoration_color</c>).</summary>
    public static T TextDecorationColor<T>(this T e, Rgba color) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Color = color }; return e; }
    /// <summary>Sets the underline color from an HSLA color (upstream <c>text_decoration_color</c>).</summary>
    public static T TextDecorationColor<T>(this T e, Hsla color) where T : IStyled => e.TextDecorationColor(color.ToRgba());
    /// <summary>Makes the underline a straight line (upstream <c>text_decoration_solid</c>).</summary>
    public static T TextDecorationSolid<T>(this T e) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Wavy = false }; return e; }
    /// <summary>Makes the underline wavy (upstream <c>text_decoration_wavy</c>).</summary>
    public static T TextDecorationWavy<T>(this T e) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Wavy = true }; return e; }
    /// <summary>Sets the underline thickness to 0px (upstream <c>text_decoration_0</c>).</summary>
    public static T TextDecoration0<T>(this T e) where T : IStyled => e.DecorationThickness(0);
    /// <summary>Sets the underline thickness to 1px (upstream <c>text_decoration_1</c>).</summary>
    public static T TextDecoration1<T>(this T e) where T : IStyled => e.DecorationThickness(1);
    /// <summary>Sets the underline thickness to 2px (upstream <c>text_decoration_2</c>).</summary>
    public static T TextDecoration2<T>(this T e) where T : IStyled => e.DecorationThickness(2);
    /// <summary>Sets the underline thickness to 4px (upstream <c>text_decoration_4</c>).</summary>
    public static T TextDecoration4<T>(this T e) where T : IStyled => e.DecorationThickness(4);
    /// <summary>Sets the underline thickness to 8px (upstream <c>text_decoration_8</c>).</summary>
    public static T TextDecoration8<T>(this T e) where T : IStyled => e.DecorationThickness(8);
    static T DecorationThickness<T>(this T e, float px) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Thickness = px }; return e; }

    /// <summary>Sets family, weight, style, OpenType features and fallbacks from a font (upstream <c>font</c>).</summary>
    public static T Font<T>(this T e, Font font) where T : IStyled
    {
        var t = e.Style.Text;
        t.FontFamily = font.Family; t.FontWeight = font.Weight; t.FontStyle = font.Style;
        t.FontFeatures = font.Features; t.FontFallbacks = font.Fallbacks;
        return e;
    }
    /// <summary>Sets the OpenType feature settings for this element's text (TextStyleRefinement.font_features).</summary>
    public static T FontFeatures<T>(this T e, FontFeatures features) where T : IStyled { e.Style.Text.FontFeatures = features; return e; }
    /// <summary>Sets OpenType feature settings from tag/value pairs, e.g. ("calt", 0), ("tnum", 1).</summary>
    public static T FontFeatures<T>(this T e, params (string Tag, uint Value)[] settings) where T : IStyled => e.FontFeatures(new FontFeatures(settings));
    /// <summary>Sets the fallback families for this element's text (TextStyleRefinement.font_fallbacks).</summary>
    public static T FontFallbacks<T>(this T e, params string[] families) where T : IStyled { e.Style.Text.FontFallbacks = new FontFallbacks(families); return e; }

    /// <summary>Cursor while hovering: <c>move</c>, which upstream maps to the closed hand (gpui_macros styles.rs cursor_move).</summary>
    public static T CursorMove<T>(this T e) where T : IStyled { e.Style.Cursor = CursorStyle.ClosedHand; return e; }
    /// <summary>Cursor while hovering: <c>no-drop</c>, which upstream maps to OperationNotAllowed (gpui_macros styles.rs cursor_no_drop).</summary>
    public static T CursorNoDrop<T>(this T e) where T : IStyled { e.Style.Cursor = CursorStyle.OperationNotAllowed; return e; }
}
