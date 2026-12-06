// Immediate-mode drawing element (GPUI: canvas(prepaint, paint) in gpui/src/elements/canvas.rs).
namespace Gpx;

/// <summary>An element that calls user code to prepaint and paint within its laid-out bounds.</summary>
public sealed class Canvas<T> : Element<bool, T>, IStyled
{
    readonly Func<Bounds, Window, App, T> _prepaint;
    readonly Action<Bounds, T, Window, App> _paint;
    /// <summary>Creates a canvas: prepaint computes state from the bounds, paint draws with it.</summary>
    public Canvas(Func<Bounds, Window, App, T> prepaint, Action<Bounds, T, Window, App> paint) { _prepaint = prepaint; _paint = paint; }
    /// <summary>Style of the canvas box (size it, it has no content size).</summary>
    public StyleRefinement Style { get; } = new();

    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (window.RequestLayout(new Style().Refine(Style), [], cx), true);
    /// <inheritdoc/>
    public override T Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx) => _prepaint(bounds, window, cx);
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref T prepaint, Window window, App cx)
    {
        var style = new Style().Refine(Style);
        var state = prepaint;
        window.WithTextStyle(style.Text, () => _paint(bounds, state, window, cx));
    }
}

/// <summary>An element that renders nothing and takes no space.</summary>
public sealed class EmptyElement : Element<bool, bool>
{
    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (window.RequestLayout(new Style(), [], cx), true);
    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx) => true;
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx) { }
}
