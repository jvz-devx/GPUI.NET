// Free-function constructors mirroring GPUI's div(), uniform_list(), canvas(), quad(), fill(), outline().
namespace Gpx;

/// <summary>Element and paint constructors (GPUI: div(), uniform_list(), canvas(), quad(), fill(), outline()).</summary>
public static class Ui
{
    /// <summary>A new container (GPUI: div()).</summary>
    public static Div Div() => new();
    /// <summary>A text element (GPUI: a SharedString used as an element).</summary>
    public static StyledText Text(string text) => new(text);
    /// <summary>A virtualized list of count equal-height items (GPUI: uniform_list).</summary>
    public static UniformList UniformList<R>(ElementId id, int count, Func<ItemRange, Window, App, IEnumerable<R>> render) where R : IIntoElement
        => new(id, count, (range, w, cx) => render(range, w, cx).Cast<IIntoElement>());
    /// <summary>An element that runs prepaint/paint callbacks in its bounds (GPUI: canvas).</summary>
    public static Canvas<T> Canvas<T>(Func<Bounds, Window, App, T> prepaint, Action<Bounds, T, Window, App> paint) => new(prepaint, paint);
    /// <summary>An element that renders nothing.</summary>
    public static EmptyElement Empty() => new();
    /// <summary>An image (GPUI: img(source)); a string is an asset or file path.</summary>
    public static Img Img(ImageSource source) => new(source);
    /// <summary>An SVG icon tinted with the text color (GPUI: svg()); set its source with .Path(..) or .Source(..).</summary>
    public static Svg Svg() => new();
    /// <summary>A container whose Img descendants load through the given cache (GPUI: image_cache()); pass an
    /// Entity&lt;RetainAllImageCache&gt; or <see cref="RetainAll"/>.</summary>
    public static ImageCacheElement ImageCache(ImageCacheProvider provider) => new(provider);
    /// <summary>A retain-all image cache kept in element state under id (GPUI: retain_all), for <see cref="ImageCache"/>.</summary>
    public static ImageCacheProvider RetainAll(ElementId id) => ImageCacheProvider.RetainAll(id);
    /// <summary>Renders content from the size the element was given (GPUI: container_query); fills its parent by default.</summary>
    public static ContainerQuery ContainerQuery(Func<Size, Window, App, IIntoElement> render) => new(render);

    /// <summary>A quad to paint with Window.PaintQuad.</summary>
    public static PaintQuad Quad(Bounds bounds, Corners radii, Background background, Edges borderWidths, Rgba borderColor, BorderStyle borderStyle = BorderStyle.Solid)
        => new(bounds, radii, background, borderWidths, borderColor, borderStyle);
    /// <summary>Shows an app-produced surface (DX13): <c>Ui.Surface(src).Size(..).RoundedMd()</c>.</summary>
    public static SurfaceElement Surface(SurfaceSource source) => new(source);
    /// <summary>A virtualized list of variable-height items (GPUI: list(state, render)). Size it, e.g. .SizeFull().</summary>
    public static ListElement List(ListState state, Func<int, Window, App, IIntoElement> renderItem) => new(state, renderItem);
    /// <summary>Text with clickable / hoverable ranges (GPUI: InteractiveText::new(id, styled_text)).</summary>
    public static InteractiveText InteractiveText(ElementId id, StyledText text) => new(id, text);
    /// <summary>Draws child after the rest of the window, on top (GPUI: deferred).</summary>
    public static Deferred Deferred(IIntoElement child) => new(child);
    /// <summary>An element positioned at a point or next to a target, kept inside the window (GPUI: anchored).</summary>
    public static Anchored Anchored() => new();
    /// <summary>A filled rectangle (GPUI: fill()).</summary>
    public static PaintQuad Fill(Bounds bounds, Background background) => new(bounds, Corners.Zero, background, Edges.Zero, Rgba.Transparent);
    /// <summary>A 1px outline (GPUI: outline()).</summary>
    public static PaintQuad Outline(Bounds bounds, Rgba color, BorderStyle style = BorderStyle.Solid)
        => new(bounds, Corners.Zero, Background.Solid(Rgba.Transparent), Edges.All(1), color, style);
}
