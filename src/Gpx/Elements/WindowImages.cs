namespace Gpx;

/// <summary>Image cache scopes and results held for the next layout of one window.</summary>
internal sealed class WindowImages
{
    Dictionary<string, ImageCache.Entry>? _completed;
    SvgTileBuild? _svg;
    internal SvgTileBuild Svg => _svg ??= new();
    internal ImageCache? Scoped { get; private set; }

    internal Scope Use(RetainAllImageCache? cache)
    {
        var previous = Scoped;
        if (cache is not null) Scoped = cache.Cache;
        return new(this, previous);
    }

    internal readonly ref struct Scope(WindowImages images, ImageCache? previous)
    {
        public void Dispose() => images.Scoped = previous;
    }

    // Only the app cache evicts. Keep its deliveries alive through the next full frame, even if they
    // lost their LRU slot before layout. ImageCache still owns lookup via its weak consumer index.
    internal void HoldUntilLayout(string key, ImageCache.Entry entry) => (_completed ??= new(StringComparer.Ordinal))[key] = entry;
    internal bool Discard(string key) => _completed?.Remove(key) ?? false;
    internal void ClearCompleted() => _completed?.Clear();
}
