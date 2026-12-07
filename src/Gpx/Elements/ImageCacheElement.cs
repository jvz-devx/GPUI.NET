// Scoped image caches (lane C4). GPUI: image_cache(), ImageCacheElement, RetainAllImageCache, retain_all(), Img::image_cache in
// gpui/src/elements/image_cache.rs and img.rs (@7c643f45). Behaviour mirrored, code written fresh. Upstream's open ImageCache trait (custom
// cache policies) is not ported: Gpx ships the retain-all policy upstream ships.
namespace Gpx;

/// <summary>
/// An image cache that keeps every image loaded through it until it is cleared or dropped (GPUI: RetainAllImageCache). Img elements
/// inside <see cref="Ui.ImageCache(ImageCacheProvider)"/>, or with <see cref="Img.ImageCache"/>, load into it instead of the app-wide
/// cache, so a view can drop all of its images at once (for example a gallery page) without touching images used elsewhere.
/// Create it as an entity (<c>cx.New(_ =&gt; new RetainAllImageCache())</c>) or let <see cref="Ui.RetainAll"/> keep one per element id.
/// </summary>
public sealed class RetainAllImageCache
{
    internal readonly ImageCache Cache = new() { ByteBudget = null };
    /// <summary>Number of images in the cache (loading, loaded or failed).</summary>
    public int Count => Cache.Count;
    /// <summary>Number of loads this cache started.</summary>
    public int LoadCount => Cache.Loads;
    /// <summary>State of source in this cache (None when it was never requested here).</summary>
    public ImageLoadState State(ImageSource source) => Cache.Peek(source.Key)?.State ?? ImageLoadState.None;
    /// <summary>Removes source; the next Img showing it through this cache loads it again (GPUI: remove).</summary>
    public bool Remove(ImageSource source) => Cache.Remove(source.Key);
    /// <summary>Removes every image (GPUI: clear).</summary>
    public void Clear() => Cache.Clear();
}

/// <summary>Where an <see cref="ImageCacheElement"/> gets its cache (GPUI: ImageCacheProvider): an entity you own, or one kept in the
/// element's state by id (<see cref="RetainAll"/>).</summary>
public abstract class ImageCacheProvider
{
    private protected ImageCacheProvider() { }
    internal abstract ElementId? StateId { get; }
    internal abstract RetainAllImageCache Provide(GlobalElementId? id, Window window, App cx);

    /// <summary>A retain-all cache kept in element state under id (GPUI: retain_all): created on first use, kept while the element keeps
    /// being rendered with that id, dropped with the element.</summary>
    public static ImageCacheProvider RetainAll(ElementId id) => new RetainAllProvider(id);
    /// <summary>Uses the cache entity.</summary>
    public static implicit operator ImageCacheProvider(Entity<RetainAllImageCache> cache) => new EntityProvider(cache);

    sealed class EntityProvider(Entity<RetainAllImageCache> cache) : ImageCacheProvider
    {
        internal override ElementId? StateId => null;
        internal override RetainAllImageCache Provide(GlobalElementId? id, Window window, App cx) => cache.Read(cx);
    }

    sealed class RetainAllProvider(ElementId stateId) : ImageCacheProvider
    {
        internal override ElementId? StateId => stateId;
        internal override RetainAllImageCache Provide(GlobalElementId? id, Window window, App cx) =>
            window.WithElementState<RetainAllImageCache, RetainAllImageCache>(id!, (s, _) => { s ??= new RetainAllImageCache(); return (s, s); });
    }
}

/// <summary>
/// A container whose Img descendants load through one image cache (GPUI: ImageCacheElement / image_cache()). Styled and filled with
/// children like a div without interactivity. An Img with its own <see cref="Img.ImageCache"/> uses that one; nested ImageCache
/// elements win over outer ones; outside any, images use the app-wide cache.
/// </summary>
public sealed class ImageCacheElement : Element<AnyElement, bool>, IStyled, IParentElement
{
    readonly ImageCacheProvider _provider;
    readonly Div _content = new();
    RetainAllImageCache? _cache;

    /// <summary>Creates the element over provider.</summary>
    public ImageCacheElement(ImageCacheProvider provider) { _provider = provider ?? throw new ArgumentNullException(nameof(provider)); }
    /// <inheritdoc/>
    public StyleRefinement Style => _content.Style;
    /// <inheritdoc/>
    public void AddChild(AnyElement child) => _content.AddChild(child);
    /// <inheritdoc/>
    public override ElementId? ElementId => _provider.StateId;

    /// <inheritdoc/>
    public override (LayoutId, AnyElement) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var cache = _cache = _provider.Provide(id, window, cx);
        var content = _content.IntoElement();
        window.PushImageCache(cache);
        try { return (content.RequestLayout(window, cx), content); }
        finally { window.PopImageCache(); }
    }

    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement content, Window window, App cx) { content.Prepaint(window, cx); return true; }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement content, ref bool prepaint, Window window, App cx)
    {
        if (_cache is { } cache) window.PushImageCache(cache);
        try { content.Paint(window, cx); }
        finally { if (_cache is not null) window.PopImageCache(); }
    }
}

public sealed partial class Window
{
    readonly List<RetainAllImageCache> _imageCacheStack = [];
    internal void PushImageCache(RetainAllImageCache cache) => _imageCacheStack.Add(cache);
    internal void PopImageCache() => _imageCacheStack.RemoveAt(_imageCacheStack.Count - 1);
    /// <summary>The image cache of the innermost ImageCache element being laid out or painted, or null.</summary>
    internal RetainAllImageCache? CurrentImageCache => _imageCacheStack.Count > 0 ? _imageCacheStack[^1] : null;
}
