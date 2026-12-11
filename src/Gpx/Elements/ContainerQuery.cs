// A container query element. GPUI: container_query / ContainerQuery in gpui/src/elements/container_query.rs (@7c643f45).
// Behaviour mirrored, code written fresh.
namespace Gpx;

/// <summary>
/// Renders its content from the size it was given (GPUI: container_query), like a CSS container query:
/// <code>Ui.ContainerQuery((size, w, cx) =&gt; size.Width &lt; 240 ? Ui.Div().Child("Narrow") : Ui.Div().Child("Wide"))</code>
/// The element fills its parent by default (as .SizeFull()); style it to size it differently. Its size comes only from its style and
/// the parent: the content is built after layout, laid out as its own root in exactly that size and placed at the element's origin,
/// so it cannot make the element larger.
/// </summary>
/// <remarks>
/// The default height is 100% of the parent, which needs a parent of definite height, as in CSS: a flex item that its row
/// does not stretch (<c>ItemsCenter()</c>, <c>ItemsStart()</c>, <c>ItemsEnd()</c>) or a plain auto-height <c>Ui.Div()</c>
/// takes its height from its content, and then this element is 0 tall. Give the parent a height, stretch it
/// (<c>.SelfStretch()</c>), or give this element its own height (<c>.H(..)</c>). See "Percentage heights inside centred rows"
/// in docs/STYLING.md.
/// </remarks>
public sealed class ContainerQuery : Element<bool, AnyElement?>, IStyled
{
    readonly Func<Size, Window, App, IIntoElement> _render;

    /// <summary>Creates the element; render receives the element's laid-out size (logical px).</summary>
    public ContainerQuery(Func<Size, Window, App, IIntoElement> render)
    {
        _render = render ?? throw new ArgumentNullException(nameof(render));
        Style.Width = Length.Full;
        Style.Height = Length.Full;
    }

    /// <summary>The element's own style (default: full width and height of the parent).</summary>
    public StyleRefinement Style { get; } = new();

    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (window.RequestLayout(window.ResolveDivBaseStyle(Style, null), [], cx), true);

    /// <inheritdoc/>
    public override AnyElement? Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        var child = _render(bounds.Size, window, cx).IntoElement();
        child.LayoutAsRoot(AvailableSize.Definite(bounds.Size), window, cx);
        child.PrepaintAt(bounds.Origin, window, cx);
        return child;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref AnyElement? child, Window window, App cx)
    {
        if (child is not null) child.Paint(window, cx);
    }
}
