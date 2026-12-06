// Owner: agent S. .NET convenience on top of C's state refinements (not upstream GPUI API).
namespace Gpx.Styling;

/// <summary>
/// State-style conveniences that upstream GPUI does not have. Upstream gpui has no "disabled" refinement; Zed's UI code
/// styles disabled controls with conditional builders (<c>.when(disabled, ...)</c>). <see cref="Disabled{T}"/> packages
/// that pattern. Labelled a .NET convenience in docs/STYLING.md.
/// </summary>
public static class StateStyles
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Interactivity, object> s_disabled = new();

    /// <summary>
    /// True when <see cref="Disabled{T}"/> was applied with <c>disabled: true</c> to the element owning this interactivity
    /// (for inspectors; core GPUI/Gpx has no disabled state). Recorded only for disabled elements, so it costs nothing otherwise.
    /// </summary>
    public static bool IsDisabled(Interactivity interactivity) => s_disabled.TryGetValue(interactivity, out _);

    /// <summary>The default disabled look: 50% opacity and the not-allowed cursor.</summary>
    public static StyleRefinement DefaultDisabled(StyleRefinement s) => s.Opacity(0.5f).CursorNotAllowed();

    /// <summary>
    /// When <paramref name="disabled"/> is true: removes the hover, active, group-hover and group-active refinements set so far
    /// and merges <paramref name="style"/> (default <see cref="DefaultDisabled"/>) into the base style, so pointer states no
    /// longer change the look. Focus refinements are kept. Call it after the state refinements. It changes style only: it
    /// does not remove click or key listeners (register those conditionally, e.g. <c>.When(!disabled, e =&gt; e.OnClick(...))</c>).
    /// When <paramref name="disabled"/> is false the element is unchanged.
    /// </summary>
    public static T Disabled<T>(this T e, bool disabled, Func<StyleRefinement, StyleRefinement>? style = null) where T : IInteractiveElement, IStyled
    {
        if (!disabled) return e;
        var i = e.Interactivity;
        i.HoverStyle = null; i.ActiveStyle = null; i.GroupHoverStyle = null; i.GroupActiveStyle = null;
        s_disabled.AddOrUpdate(i, s_disabled);
        return e.Apply(style ?? DefaultDisabled);
    }
}
