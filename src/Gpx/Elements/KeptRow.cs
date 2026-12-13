namespace Gpx;

// The build and its layout have different inputs: a change in width should wrap the same text again, while
// a change in a model read by the row builder should replace the whole row. Prepaint and paint always run.
internal sealed class KeptRow(AnyElement element, RenderRecord build)
{
    internal readonly AnyElement Element = element;
    internal readonly RenderRecord Build = build;
    readonly int _layoutIds = LayoutIdCount(element);
    RenderRecord? _layout;
    AvailableSize _available;
    TextStyle? _text;
    float _scale, _rem;
    Size _size;

    // Custom elements, views and components can run arbitrary code in RequestLayout. Keep their builds,
    // but let them request layout normally (-1). Count ids while checking the tree so a wide grid row
    // doesn't repeatedly grow both of its path and state buffers while recording its layout.
    static int LayoutIdCount(AnyElement element)
    {
        if (element.Inner is not (Div or StyledText or EmptyElement or Svg or Img { HasPlaceholder: false })) return -1;
        int count = element.ElementId is null ? 0 : 1;
        if (element.Inner is not Div div) return count;
        var children = div.ChildElements;
        for (int i = 0; i < children.Count; i++)
        {
            int child = LayoutIdCount(children[i]);
            if (child < 0) return -1;
            count += child;
        }
        return count;
    }

    internal Size Layout(AvailableSize available, Window w, App cx)
    {
        if (_layoutIds < 0 || w.InspectorActive)
        {
            _layout = null;
            return Element.LayoutAsRoot(available, w, cx);
        }
        var text = w.TextStyle();
        if (_layout is { } kept && _available == available && _scale == w.ScaleFactor && _rem == w.RemSize
            && Equals(_text, text) && kept.CanKeep(w))
        {
            kept.Keep(w, cx);
            return _size;
        }
        var record = new RenderRecord();
        var scope = record.Begin(w, cx, _layoutIds);
        try { _size = w.ViewCache.LayoutRow(Element, available, cx, record); }
        finally { record.End(scope, w, cx); }
        _layout = record;
        _available = available;
        _scale = w.ScaleFactor;
        _rem = w.RemSize;
        _text = text;
        return _size;
    }
}
