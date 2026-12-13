// Immediate-mode drawing element (GPUI: canvas(prepaint, paint) in gpui/src/elements/canvas.rs).
namespace Gpx;

/// <summary>An element that calls user code to prepaint and paint within its laid-out bounds.</summary>
public sealed class Canvas<T> : Element<bool, T>, IStyled, IAnimPatchCanvas
{
    readonly Func<Bounds, Window, App, T> _prepaint;
    readonly Action<Bounds, T, Window, App> _paint;
    bool _purePrepaint;
    /// <summary>Creates a canvas: prepaint computes state from the bounds, paint draws with it.</summary>
    public Canvas(Func<Bounds, Window, App, T> prepaint, Action<Bounds, T, Window, App> paint) { _prepaint = prepaint; _paint = paint; }
    /// <summary>Style of the canvas box (size it, it has no content size).</summary>
    public StyleRefinement Style { get; } = new();

    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (window.RequestLayout(window.ResolveDivBaseStyle(Style, null), [], cx), true);
    /// <inheritdoc/>
    public override T Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        if (!window.IsRecordingAnimPatch) return _prepaint(bounds, window, cx);
        var mark = window.BeginAnimPatchPrepaint();
        var result = _prepaint(bounds, window, cx);
        _purePrepaint = window.EndAnimPatchPrepaint(mark);
        return result;
    }
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref T prepaint, Window window, App cx)
    {
        cx.Core.CheckThread("Window.WithTextStyle");
        if (!window.IsRecordingAnimPatch)
        {
            // TextOrNull: reading Style.Text would allocate an empty text refinement per canvas and frame.
            using var text = window.PushTextStyleScope(Style.TextOrNull);
            _paint(bounds, prepaint, window, cx);
            return;
        }
        var mark = window.BeginAnimPatchPaint();
        using (var text = window.PushTextStyleScope(Style.TextOrNull))
            _paint(bounds, prepaint, window, cx);
        window.EndAnimPatchPaint(this, bounds, _purePrepaint, mark);
    }

    void IAnimPatchCanvas.RepaintForAnimationPatch(Bounds bounds, Window window, App cx)
    {
        window.BeginAnimPatchCanvasPrepaint();
        var prepaint = _prepaint(bounds, window, cx);
        if (window.IsClosed) return;
        window.BeginAnimPatchCanvasPaint();
        cx.Core.CheckThread("Window.WithTextStyle");
        using var text = window.PushTextStyleScope(Style.TextOrNull);
        _paint(bounds, prepaint, window, cx);
    }
}

/// <summary>An element that renders nothing and takes no space.</summary>
public sealed class EmptyElement : Element<bool, bool>
{
    // Never written to: resolving it gives every empty element of a window one default style.
    static readonly StyleRefinement s_unstyled = new();

    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (window.RequestLayout(window.ResolveDivBaseStyle(s_unstyled, null), [], cx), true);
    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx) => true;
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx) { }
}
