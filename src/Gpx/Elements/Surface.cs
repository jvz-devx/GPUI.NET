// The element that shows an app-produced surface (DX13). Styled and interactive like a div without children: size and
// position come from layout, the frame is drawn between the background and the border, clipped by ancestors' overflow and
// the element's rounded corners; hitbox/focus/listeners come from Interactivity (agent C).
namespace Gpx;

/// <summary>Shows the frames of a <see cref="SurfaceSource"/> (DX13; .NET extension, see SurfaceSource).</summary>
public sealed class SurfaceElement : Element<DivFrameState, DivFrameState>, IStyled, IStatefulInteractiveElement
{
    readonly DivFrameState _state = new();
    /// <summary>The source shown.</summary>
    public SurfaceSource Source { get; }
    /// <summary>Shows source; size it with the usual style methods (e.g. .Size(..), .Flex1()).</summary>
    public SurfaceElement(SurfaceSource source) { Source = source; }

    /// <inheritdoc/>
    public Interactivity Interactivity { get; } = new();
    /// <inheritdoc/>
    public StyleRefinement Style => Interactivity.BaseStyle;
    /// <inheritdoc/>
    public override ElementId? ElementId => Interactivity.ElementId;

    /// <inheritdoc/>
    public override (LayoutId, DivFrameState) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var state = _state;
        state.Children.Clear();
        var layoutId = Interactivity.RequestLayout(id, window, cx, (style, w, c) => { state.Style = style; return w.RequestLayout(style, Array.Empty<LayoutId>(), c); });
        return (layoutId, state);
    }

    /// <inheritdoc/>
    public override DivFrameState Prepaint(GlobalElementId? id, Bounds bounds, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        Interactivity.Prepaint(id, bounds, bounds.Size, window, cx, (style, scrollOffset, hitbox, w, c) => { st.Hitbox = hitbox; st.Style = style; });
        return st;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref DivFrameState layout, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        if (st.Style is { Display: Display.None }) return;
        var src = Source;
        window.WithElementOpacity(st.Style?.Opacity, () =>
            Interactivity.Paint(id, bounds, st.Hitbox, window, cx, (style, w, c) =>
            {
                var borders = style.ResolvedBorderWidths(w.RemSize);
                var inner = new Bounds(bounds.Left + borders.Left, bounds.Top + borders.Top,
                    MathF.Max(0, bounds.Width - borders.Left - borders.Right), MathF.Max(0, bounds.Height - borders.Top - borders.Bottom));
                var r = style.ResolvedCornerRadii(bounds.Size, w.RemSize);
                w.PaintSurface(inner, r, src);
            }));
    }
}
