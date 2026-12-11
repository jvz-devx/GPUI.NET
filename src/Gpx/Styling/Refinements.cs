// Reusable style refinements..NET CONVENIENCE. A preset is a Func<StyleRefinement, StyleRefinement>,
// the same shape GPUI uses for state styles (.hover(|s| s.bg(..))), so one preset works as a base style (.Apply(p)),
// as a hover/active/focus refinement (.Hover(p)) and composes with Compose/Then.
namespace Gpx.Styling;

/// <summary>Composition helpers for style presets (<c>Func&lt;StyleRefinement, StyleRefinement&gt;</c>).</summary>
public static class Refinements
{
    /// <summary>A preset that applies parts left to right (later parts win where they set the same field).</summary>
    public static Func<StyleRefinement, StyleRefinement> Compose(params Func<StyleRefinement, StyleRefinement>[] parts) => s =>
    {
        foreach (var p in parts) s = Run(p, s);
        return s;
    };

    /// <summary>A preset that applies first, then next.</summary>
    public static Func<StyleRefinement, StyleRefinement> Then(this Func<StyleRefinement, StyleRefinement> first, Func<StyleRefinement, StyleRefinement> next)
        => s => Run(next, Run(first, s));

    /// <summary>Evaluates a preset into a fresh refinement (useful for inspecting or caching it).</summary>
    public static StyleRefinement Build(this Func<StyleRefinement, StyleRefinement> preset) => Run(preset, new StyleRefinement());

    /// <summary>A preset that merges a fixed refinement.</summary>
    public static Func<StyleRefinement, StyleRefinement> From(StyleRefinement r) => s => s.Refine(r);

    // A preset may mutate and return its input (the usual fluent style) or return a different refinement; merge the latter.
    static StyleRefinement Run(Func<StyleRefinement, StyleRefinement> p, StyleRefinement s)
    {
        var r = p(s);
        if (!ReferenceEquals(r, s)) s.Refine(r);
        return s;
    }

    /// <summary>Applies a preset to this element's base style (.NET convenience; GPUI writes the calls inline).</summary>
    /// <typeparam name="T">The element type, kept so the call chains.</typeparam>
    /// <param name="e">The element.</param>
    /// <param name="preset">Called once, now, with the element's base style. A preset that returns a different refinement has
    /// that refinement merged into the base style.</param>
    /// <returns><paramref name="e"/>, for chaining.</returns>
    public static T Apply<T>(this T e, Func<StyleRefinement, StyleRefinement> preset) where T : IStyled { Run(preset, e.Style); return e; }

    /// <summary>Merges a refinement into this element's base style.</summary>
    public static T Apply<T>(this T e, StyleRefinement refinement) where T : IStyled { e.Style.Refine(refinement); return e; }
}

/// <summary>Theme-driven presets (.NET convenience). Each returns a preset reading the theme's tokens.</summary>
public static class ThemeStyles
{
    /// <summary>Surface background with primary text color.</summary>
    public static Func<StyleRefinement, StyleRefinement> Surface(this Theme t) => StyleProvenance.Named("ThemeStyles.Surface", s => s.Bg(t.Colors.Surface).TextColor(t.Colors.Text), t);

    /// <summary>App background with primary text, theme font family and body size.</summary>
    public static Func<StyleRefinement, StyleRefinement> AppRoot(this Theme t) => StyleProvenance.Named("ThemeStyles.AppRoot", s => s.Bg(t.Colors.Background).TextColor(t.Colors.Text)
        .FontFamily(t.Typography.FontFamily).TextSize(t.Typography.SizeBase), t);

    /// <summary>Card: surface, 1px border, medium radius, medium padding, small shadow.</summary>
    public static Func<StyleRefinement, StyleRefinement> Card(this Theme t) => StyleProvenance.Named("ThemeStyles.Card", s => s.Bg(t.Colors.Surface).TextColor(t.Colors.Text)
        .Border1().BorderColor(t.Colors.Border).Rounded(t.Radii.Md).P(t.Spacing.Md).ShadowSm(), t);

    /// <summary>Raised hover state for cards/rows (use with .Hover).</summary>
    public static Func<StyleRefinement, StyleRefinement> CardHover(this Theme t) => StyleProvenance.Named("ThemeStyles.CardHover", s => s.Bg(t.Colors.SurfaceRaised).BorderColor(t.Colors.BorderStrong), t);

    /// <summary>Primary button base: accent fill, text-on-accent, small radius, padding.</summary>
    /// <param name="t">The theme whose tokens the preset reads each time it runs.</param>
    /// <returns>The preset.</returns>
    public static Func<StyleRefinement, StyleRefinement> ButtonPrimary(this Theme t) => StyleProvenance.Named("ThemeStyles.ButtonPrimary", s => s.Bg(t.Colors.Accent).TextColor(t.Colors.TextOnAccent)
        .Rounded(t.Radii.Sm).Px(t.Spacing.Md).Py(t.Spacing.Sm).CursorPointer(), t);

    /// <summary>Primary button hover refinement.</summary>
    /// <param name="t">The theme whose tokens the preset reads each time it runs.</param>
    /// <returns>The preset.</returns>
    public static Func<StyleRefinement, StyleRefinement> ButtonPrimaryHover(this Theme t) => StyleProvenance.Named("ThemeStyles.ButtonPrimaryHover", s => s.Bg(t.Colors.AccentHover), t);

    /// <summary>Primary button pressed refinement.</summary>
    /// <param name="t">The theme whose tokens the preset reads each time it runs.</param>
    /// <returns>The preset.</returns>
    public static Func<StyleRefinement, StyleRefinement> ButtonPrimaryActive(this Theme t) => StyleProvenance.Named("ThemeStyles.ButtonPrimaryActive", s => s.Bg(t.Colors.AccentActive), t);

    /// <summary>Focus ring: 2px border in the focus color.</summary>
    public static Func<StyleRefinement, StyleRefinement> FocusRing(this Theme t) => StyleProvenance.Named("ThemeStyles.FocusRing", s => s.Border2().BorderColor(t.Colors.Focus), t);

    /// <summary>Body text: theme family, base size, body weight, primary color, body line height.</summary>
    public static Func<StyleRefinement, StyleRefinement> Body(this Theme t) => StyleProvenance.Named("ThemeStyles.Body", s => s.FontFamily(t.Typography.FontFamily)
        .TextSize(t.Typography.SizeBase).FontWeight(t.Typography.Body).TextColor(t.Colors.Text).LineHeight(t.Typography.LineHeight), t);

    /// <summary>Muted secondary text (small size, muted color).</summary>
    /// <param name="t">The theme whose tokens the preset reads each time it runs.</param>
    /// <returns>The preset.</returns>
    public static Func<StyleRefinement, StyleRefinement> Muted(this Theme t) => StyleProvenance.Named("ThemeStyles.Muted", s => s.TextSize(t.Typography.SizeSm).TextColor(t.Colors.TextMuted), t);

    /// <summary>Heading text (heading size, strong weight).</summary>
    public static Func<StyleRefinement, StyleRefinement> Heading(this Theme t) => StyleProvenance.Named("ThemeStyles.Heading", s => s.TextSize(t.Typography.SizeHeading).FontWeight(t.Typography.Strong).TextColor(t.Colors.Text), t);

    /// <summary>Monospace text.</summary>
    public static Func<StyleRefinement, StyleRefinement> Mono(this Theme t) => StyleProvenance.Named("ThemeStyles.Mono", s => s.FontFamily(t.Typography.MonoFamily), t);
}
