// Free-function constructors mirroring GPUI's div(), uniform_list(), canvas(), quad(), fill(), outline().
namespace Gpx;

/// <summary>Element and paint constructors (GPUI: div(), uniform_list(), canvas(), quad(), fill(), outline()).</summary>
/// <remarks>Each element constructor returns a new element. Elements are built on the UI thread inside a view's
/// <c>Render</c> and live for one frame unless an element id keeps their state.</remarks>
public static class Ui
{
    /// <summary>A new container (GPUI: div()).</summary>
    /// <returns>A new, empty <see cref="Gpx.Div"/> with no style, children or listeners.</returns>
    /// <example>
    /// Inside a view's Render: a row with a label and a clickable element.
    /// <code>
    /// Ui.Div().Flex().Gap2().P4()
    ///     .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel($"Count: {Count}").Child($"Count: {Count}"))
    ///     .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("Increment").Child("+")
    ///         .OnClick(cx.Listener&lt;ClickEvent&gt;((self, e, window, cx) =&gt;
    ///         {
    ///             self.Count++;
    ///             cx.Notify();
    ///         })));
    /// </code>
    /// </example>
    public static Div Div() => new();
    /// <summary>A text element (GPUI: a SharedString used as an element).</summary>
    /// <param name="text">The text to show; null shows nothing.</param>
    /// <returns>A new <see cref="StyledText"/> that uses the inherited text style.</returns>
    public static StyledText Text(string text) => new(text);
    /// <summary>A virtualized list of count equal-height items (GPUI: uniform_list).</summary>
    /// <remarks>Only the items in the visible range are rendered. One measured item (index 0 unless
    /// <see cref="UniformList.WithWidthFromItem"/> picks another) sets every item's height. The list scrolls vertically; size it
    /// (for example <c>.H(..)</c> or <c>.SizeFull()</c>).</remarks>
    /// <typeparam name="R">The item element type.</typeparam>
    /// <param name="id">The list's element id.</param>
    /// <param name="count">The number of items.</param>
    /// <param name="render">Called with a range of item indices (in the prepaint phase, and once to measure an item); returns
    /// one element per index.</param>
    /// <returns>A new <see cref="Gpx.UniformList"/>.</returns>
    public static UniformList UniformList<R>(ElementId id, int count, Func<ItemRange, Window, App, IEnumerable<R>> render) where R : IIntoElement
        => new(id, count, (range, w, cx) => render(range, w, cx).Cast<IIntoElement>());
    /// <summary>An element that runs prepaint/paint callbacks in its bounds (GPUI: canvas).</summary>
    /// <remarks>A canvas has no content size: give it a size through its <see cref="Canvas{T}.Style"/>. Paint calls such as
    /// <see cref="Window.PaintQuad"/> are allowed inside <paramref name="paint"/>, which runs inside the canvas's text style.</remarks>
    /// <typeparam name="T">The state passed from prepaint to paint.</typeparam>
    /// <param name="prepaint">Called once per frame in the prepaint phase with the canvas's bounds in window coordinates
    /// (logical px); returns the state for <paramref name="paint"/>.</param>
    /// <param name="paint">Called once per frame in the paint phase with the same bounds and the prepaint state.</param>
    /// <returns>A new <see cref="Canvas{T}"/>.</returns>
    public static Canvas<T> Canvas<T>(Func<Bounds, Window, App, T> prepaint, Action<Bounds, T, Window, App> paint) => new(prepaint, paint);
    /// <summary>An element that renders nothing.</summary>
    /// <returns>A new <see cref="EmptyElement"/>; it takes no space.</returns>
    public static EmptyElement Empty() => new();
    /// <summary>An image (GPUI: img(source)); a string is an asset or file path, or an http(s) URL.</summary>
    /// <param name="source">What to show. A string converts implicitly: one starting with http:// or https:// is
    /// <see cref="ImageSource.Uri(string)"/>, anything else <see cref="ImageSource.Path"/>.</param>
    /// <returns>A new <see cref="Gpx.Img"/> that fits the image with <see cref="ObjectFit.Contain"/>.</returns>
    public static Img Img(ImageSource source) => new(source);
    /// <summary>An SVG icon tinted with the text color (GPUI: svg()); set its source with .Path(..) or .Source(..).</summary>
    /// <returns>A new <see cref="Gpx.Svg"/> with no source; it draws nothing until one is set.</returns>
    public static Svg Svg() => new();
    /// <summary>A container whose Img descendants load through the given cache (GPUI: image_cache()); pass an
    /// Entity&lt;RetainAllImageCache&gt; or <see cref="RetainAll"/>.</summary>
    /// <param name="provider">The cache: an <see cref="Entity{T}"/> of <see cref="RetainAllImageCache"/> (converts implicitly) or
    /// <see cref="RetainAll"/>.</param>
    /// <returns>A new <see cref="ImageCacheElement"/>; add the images as its children.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is null.</exception>
    public static ImageCacheElement ImageCache(ImageCacheProvider provider) => new(provider);
    /// <summary>A retain-all image cache kept in element state under id (GPUI: retain_all), for <see cref="ImageCache"/>.</summary>
    /// <param name="id">The element id the cache is kept under; the cache lives while an element with this id keeps rendering.</param>
    /// <returns>A provider for <see cref="ImageCache"/>.</returns>
    public static ImageCacheProvider RetainAll(ElementId id) => ImageCacheProvider.RetainAll(id);
    /// <summary>Renders content from the size the element was given (GPUI: container_query); fills its parent by default.</summary>
    /// <param name="render">Called in the prepaint phase with the size the element was laid out at (logical px); returns the
    /// content.</param>
    /// <returns>A new <see cref="Gpx.ContainerQuery"/> whose width and height are 100% of its parent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="render"/> is null.</exception>
    public static ContainerQuery ContainerQuery(Func<Size, Window, App, IIntoElement> render) => new(render);

    /// <summary>A quad to paint with Window.PaintQuad.</summary>
    /// <param name="bounds">The rectangle in window coordinates (logical px).</param>
    /// <param name="radii">Corner radii in logical px.</param>
    /// <param name="background">The fill.</param>
    /// <param name="borderWidths">Border widths per edge in logical px.</param>
    /// <param name="borderColor">The border color.</param>
    /// <param name="borderStyle">Solid (default) or dashed.</param>
    /// <returns>The paint request; nothing is drawn until it is passed to <see cref="Window.PaintQuad"/> in the paint phase.</returns>
    public static PaintQuad Quad(Bounds bounds, Corners radii, Background background, Edges borderWidths, Rgba borderColor, BorderStyle borderStyle = BorderStyle.Solid)
        => new(bounds, radii, background, borderWidths, borderColor, borderStyle);
    /// <summary>Shows an app-produced surface: <c>Ui.Surface(src).Size(..).RoundedMd()</c>.</summary>
    /// <param name="source">The surface whose latest frame is shown.</param>
    /// <returns>A new <see cref="SurfaceElement"/>; size it, it has no content size.</returns>
    public static SurfaceElement Surface(SurfaceSource source) => new(source);
    /// <summary>A virtualized list of variable-height items (GPUI: list(state, render)). Size it, e.g. .SizeFull().</summary>
    /// <param name="state">The list's item count, measured heights and scroll position; keep it across frames (for example in
    /// the view).</param>
    /// <param name="renderItem">Called in the prepaint phase with an item index; returns that item's element. Only items in or near
    /// the visible range (within <see cref="ListState.Overdraw"/>) are rendered.</param>
    /// <returns>A new <see cref="ListElement"/>.</returns>
    public static ListElement List(ListState state, Func<int, Window, App, IIntoElement> renderItem) => new(state, renderItem);
    /// <summary>Text with clickable / hoverable ranges (GPUI: InteractiveText::new(id, styled_text)).</summary>
    /// <param name="id">The element id.</param>
    /// <param name="text">The text to show.</param>
    /// <returns>A new <see cref="Gpx.InteractiveText"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static InteractiveText InteractiveText(ElementId id, StyledText text) => new(id, text);
    /// <summary>Draws child after the rest of the window, on top (GPUI: deferred).</summary>
    /// <param name="child">The element to draw on top; it keeps its place in layout.</param>
    /// <returns>A new <see cref="Gpx.Deferred"/> with priority 0 (see <see cref="Deferred.WithPriority"/>).</returns>
    public static Deferred Deferred(IIntoElement child) => new(child);
    /// <summary>An element positioned at a point or next to a target, kept inside the window (GPUI: anchored).</summary>
    /// <returns>A new <see cref="Gpx.Anchored"/>; add children and set where it attaches.</returns>
    public static Anchored Anchored() => new();
    /// <summary>A filled rectangle (GPUI: fill()).</summary>
    /// <param name="bounds">The rectangle in window coordinates (logical px).</param>
    /// <param name="background">The fill.</param>
    /// <returns>A paint request with square corners and no border, for <see cref="Window.PaintQuad"/>.</returns>
    public static PaintQuad Fill(Bounds bounds, Background background) => new(bounds, Corners.Zero, background, Edges.Zero, Rgba.Transparent);
    /// <summary>A 1px outline (GPUI: outline()).</summary>
    /// <param name="bounds">The rectangle in window coordinates (logical px).</param>
    /// <param name="color">The border color.</param>
    /// <param name="style">Solid (default) or dashed.</param>
    /// <returns>A paint request with a transparent fill and square corners, for <see cref="Window.PaintQuad"/>.</returns>
    public static PaintQuad Outline(Bounds bounds, Rgba color, BorderStyle style = BorderStyle.Solid)
        => new(bounds, Corners.Zero, Background.Solid(Rgba.Transparent), Edges.All(1), color, style);
}
