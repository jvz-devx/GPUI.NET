// Autoscroll requests (GPUI: Window::request_autoscroll / take_autoscroll): an element asks, during prepaint, that the nearest
// scrolling ancestor show a rectangle, as a text field does for its caret. The ancestor takes the request after its children
// prepainted and scrolls the least distance that shows it; the next (paint-only) frame draws the new position.
namespace Gpx;

public partial class Window
{
    Bounds? _autoscroll;

    /// <summary>Asks the nearest ancestor that scrolls (<c>OverflowYScroll</c>, <c>OverflowXScroll</c>) to scroll the least distance
    /// that shows <paramref name="bounds"/>, as a text field does to keep its caret in view (GPUI: <c>request_autoscroll</c>).</summary>
    /// <remarks>Call it from an element's prepaint. The ancestor applies it after its children prepaint, and the content moves
    /// on the next frame, which is scheduled. A later request in the same frame replaces an earlier one; a request no scrolling
    /// ancestor takes is dropped when the next frame starts.</remarks>
    /// <param name="bounds">The rectangle to show, in window coordinates as laid out this frame.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RequestAutoscroll(Bounds bounds)
    {
        _core.CheckThread("Window.RequestAutoscroll");
        _autoscroll = bounds;
    }

    /// <summary>The pending autoscroll request, cleared (taken by the nearest scrolling ancestor in prepaint).</summary>
    internal Bounds? TakeAutoscroll()
    {
        var request = _autoscroll;
        _autoscroll = null;
        return request;
    }
}
