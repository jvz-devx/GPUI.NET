// Images and SVG icons (GPUI: elements/img.rs, elements/svg.rs, image_cache.rs, ObjectFit in style.rs).
// Platforms decode images and rasterize SVGs. The core loads and caches images, lays them out and paints them.
// SVGs are drawn as alpha masks tinted with the text color.
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Gpx;

/// <summary>How an image fills its element (GPUI: ObjectFit). The default for Img is Contain.</summary>
public enum ObjectFit
{
    /// <summary>Stretch to the element's bounds (aspect ratio not kept).</summary>
    Fill,
    /// <summary>Scale to fit inside, keeping the aspect ratio; centered.</summary>
    Contain,
    /// <summary>Scale to cover the bounds, keeping the aspect ratio; centered and clipped.</summary>
    Cover,
    /// <summary>Like Contain, but never scales up.</summary>
    ScaleDown,
    /// <summary>Natural size, centered and clipped.</summary>
    None,
}

/// <summary>Object-fit geometry.</summary>
public static class ObjectFitExtensions
{
    /// <summary>Where an image of imageSize is drawn inside bounds (GPUI: ObjectFit::get_bounds).</summary>
    public static Bounds Fit(this ObjectFit fit, Bounds bounds, Size imageSize)
    {
        if (imageSize.Width <= 0 || imageSize.Height <= 0) return bounds;
        float sx = bounds.Width / imageSize.Width, sy = bounds.Height / imageSize.Height;
        float s = fit switch
        {
            ObjectFit.Fill => 0,
            ObjectFit.Contain => MathF.Min(sx, sy),
            ObjectFit.Cover => MathF.Max(sx, sy),
            ObjectFit.ScaleDown => MathF.Min(1, MathF.Min(sx, sy)),
            _ => 1,
        };
        if (fit == ObjectFit.Fill) return bounds;
        var size = new Size(imageSize.Width * s, imageSize.Height * s);
        return new Bounds(new Point(bounds.Left + (bounds.Width - size.Width) / 2, bounds.Top + (bounds.Height - size.Height) / 2), size);
    }
}

/// <summary>
/// Where an image comes from (GPUI: ImageSource / Resource). Sources with the same key share one cache entry. Loading and decoding
/// run on the background executor; the element shows its loading content meanwhile and re-renders when the image is ready.
/// A string converts to <see cref="Uri(string)"/> when it starts with http:// or https://, else to <see cref="Path"/> (GPUI: From&lt;&amp;str&gt;).
/// </summary>
public sealed class ImageSource
{
    internal readonly string Key;
    internal readonly Func<AppCore, Task<byte[]?>>? Loader;
    internal readonly DecodedImage? Decoded;
    ImageSource(string key, Func<AppCore, Task<byte[]?>>? loader, DecodedImage? decoded) { Key = key; Loader = loader; Decoded = decoded; }
    ImageSource(string key, Func<AppCore, byte[]?> loader) : this(key, core => Task.FromResult(loader(core)), null) { }

    /// <summary>
    /// An http(s) URL fetched with <see cref="App.HttpClient"/> on the background executor (GPUI: Resource::Uri). Without a client the load
    /// fails with a message naming App.HttpClient.
    /// </summary>
    public static ImageSource Uri(string url) => Uri(new Uri(url, UriKind.Absolute));
    /// <summary>An http(s) URL (see <see cref="Uri(string)"/>).</summary>
    public static ImageSource Uri(Uri url)
    {
        if (url.Scheme != "http" && url.Scheme != "https") throw new ArgumentException($"ImageSource.Uri needs an http or https URL, got '{url}'. Fix: use ImageSource.Path for files and assets.", nameof(url));
        return new("uri:" + url.AbsoluteUri, async core =>
            core.Http is { } http ? await http.GetBytesAsync(url).ConfigureAwait(false)
            : throw new InvalidOperationException("no HTTP client. Fix: set app.HttpClient (e.g. new SystemHttpClient()) before showing URL images"), null);
    }

    /// <summary>An asset path (App.AssetSource), else a file path (GPUI: Resource::Embedded / Path).</summary>
    public static ImageSource Path(string path) => new("path:" + path, core => core.LoadAsset(path));
    /// <summary>Encoded bytes (PNG, JPEG, GIF, …); key identifies them in the cache.</summary>
    public static ImageSource Bytes(string key, byte[] data) => new("bytes:" + key, _ => data);
    /// <summary>An already decoded image (GPUI: Arc&lt;RenderImage&gt;); no loading step.</summary>
    public static ImageSource Image(DecodedImage image, string key) => new("image:" + key, null, image);
    /// <summary>One already decoded frame.</summary>
    /// <param name="image">The frame; drawn as a still image.</param>
    /// <param name="key">Identifies the image in the cache; give different images different keys.</param>
    /// <returns>A source that needs no loading.</returns>
    public static ImageSource Image(RgbaImage image, string key) => Image(new DecodedImage([new ImageFrame(image, TimeSpan.Zero)]), key);
    /// <summary><see cref="Uri(string)"/> for http:// and https:// strings, else <see cref="Path"/>.</summary>
    public static implicit operator ImageSource(string pathOrUrl) =>
        pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? Uri(pathOrUrl) : Path(pathOrUrl);
    /// <inheritdoc/>
    public override string ToString() => Key;
}

/// <summary>State of an image in the app's cache.</summary>
public enum ImageLoadState
{
    /// <summary>Not requested yet.</summary>
    None,
    /// <summary>Loading or decoding on the background executor.</summary>
    Loading,
    /// <summary>Decoded and ready.</summary>
    Loaded,
    /// <summary>Loading or decoding failed (see Error).</summary>
    Failed,
}

/// <summary>Deduplicates pending image loads and bounds completed entries unless configured to retain all.</summary>
internal sealed class ImageCache
{
    internal sealed class Entry
    {
        public ImageLoadState State;
        public DecodedImage? Image;
        public string? Error;
        public ulong Id;
        public TimeSpan LoadedAt;
        public readonly List<WeakReference<Window>> Waiters = [];

        public void AddWaiter(Window window)
        {
            if (window.IsClosed) return;
            bool registered = false;
            for (int index = Waiters.Count - 1; index >= 0; index--)
            {
                if (!Waiters[index].TryGetTarget(out var existing) || existing.IsClosed) Waiters.RemoveAt(index);
                else if (ReferenceEquals(existing, window)) registered = true;
            }
            if (!registered) Waiters.Add(new(window));
        }
        public LinkedListNode<string>? Recency;
        public long Bytes;
        public bool UsedByWindow;
        // One atlas tile builder per frame of the image, kept so that painting a cached image does not allocate a closure each time.
        public ImageTileBuild?[]? TileBuilds;
        // The layout style of the last element that took this image's natural size, with the image and the style it was made for.
        public DecodedImage? SizedImage;
        public Style? SizedFrom, Sized;
    }
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    readonly Dictionary<string, WeakReference<Entry>> _evictedConsumers = new(StringComparer.Ordinal);
    readonly LinkedList<string> _completed = new();
    int _nextConsumerSweep = 128;
    long? _byteBudget = 8 * 1024 * 1024;
    const int CompletedEntryLimit = 4096;
    static long s_nextId;
    public int Count => _entries.Count;
    public int Loads;
    internal long DecodedBytes { get; private set; }
    internal long? ByteBudget
    {
        get => _byteBudget;
        set
        {
            if (value is < 0) throw new ArgumentOutOfRangeException(nameof(value));
            _byteBudget = value;
            Trim();
        }
    }

    public Entry? Peek(string key) => _entries.GetValueOrDefault(key) ?? FindConsumer(key);

    Entry? FindConsumer(string key)
    {
        if (!_evictedConsumers.TryGetValue(key, out var reference)) return null;
        if (reference.TryGetTarget(out var entry)) return entry;
        _evictedConsumers.Remove(key);
        return null;
    }

    void RememberConsumer(string key, Entry entry)
    {
        if (!entry.UsedByWindow) return;
        _evictedConsumers[key] = new(entry);
        if (_evictedConsumers.Count < _nextConsumerSweep) return;
        foreach (var (candidate, reference) in _evictedConsumers)
            if (!reference.TryGetTarget(out _)) _evictedConsumers.Remove(candidate);
        _nextConsumerSweep = Math.Max(128, 2 * _evictedConsumers.Count);
    }

    public Entry Get(ImageSource src, Window? window, AppCore core)
    {
        if (_entries.TryGetValue(src.Key, out var e))
        {
            if (window is not null)
            {
                e.UsedByWindow = true;
                if (e.State == ImageLoadState.Loading) e.AddWaiter(window);
            }
            if (e.Recency is { Next: not null } node) { _completed.Remove(node); _completed.AddLast(node); }
            return e;
        }
        if (window?.CompletedImage(this, src.Key) is { } delivered) return delivered;
        if (FindConsumer(src.Key) is { } live) return live;
        e = new Entry { Id = (ulong)Interlocked.Increment(ref s_nextId), UsedByWindow = window is not null };
        _entries[src.Key] = e;
        if (src.Decoded is { Frames.Count: > 0 } d)
        {
            Complete(src.Key, e, d, null, core.Platform.Dispatcher.Now);
            return e;
        }
        e.State = ImageLoadState.Loading;
        if (window is not null) e.AddWaiter(window);
        Loads++;
        var platform = core.Platform;
        _ = core.Background.Run(async () =>
        {
            DecodedImage? img = null; string? error = null;
            try
            {
                var bytes = src.Loader is { } load ? await load(core).ConfigureAwait(false) : null;
                if (bytes is null) error = $"no data for image {src}";
                else if ((img = platform.DecodeImage(bytes)) is not { Frames.Count: > 0 }) { img = null; error = $"platform '{platform.Name}' could not decode image {src}"; }
            }
            catch (Exception ex) { error = $"loading image {src} failed: {ex.Message}"; }
            platform.Dispatcher.DispatchOnMainThread(() => core.Batch(() =>
            {
                if (!ReferenceEquals(Peek(src.Key), e)) return; // removed meanwhile
                Complete(src.Key, e, img, error, platform.Dispatcher.Now);
                if (error is not null) Console.Error.WriteLine("[gpx] " + error);
                foreach (var waiter in e.Waiters)
                {
                    if (!waiter.TryGetTarget(out var w) || w.IsClosed) continue;
                    if (_byteBudget is not null) w.DeliverImage(this, src.Key, e);
                    w.Refresh();
                }
                e.Waiters.Clear();
            }));
            return 0; // the async overload (deterministic under the headless scheduler)
        }, CancellationToken.None); // a shared entry: a load started from a cancelled Spawn would otherwise stay Loading
        return e;
    }

    void Complete(string key, Entry entry, DecodedImage? image, string? error, TimeSpan now)
    {
        entry.Image = image;
        entry.Error = error;
        entry.State = image is null ? ImageLoadState.Failed : ImageLoadState.Loaded;
        entry.LoadedAt = now;
        if (image is not null)
        {
            var frames = image.Frames;
            for (int index = 0; index < frames.Count; index++) entry.Bytes += frames[index].Image.Pixels.LongLength;
        }
        if (entry.Bytes > _byteBudget)
        {
            Remove(key, dropped: false);
            return;
        }
        DecodedBytes += entry.Bytes;
        entry.Recency = _completed.AddLast(key);
        Trim();
    }

    void Trim()
    {
        if (_byteBudget is not { } budget) return;
        while (_completed.First is { } oldest && (DecodedBytes > budget || _completed.Count > CompletedEntryLimit))
            Remove(oldest.Value, dropped: false);
    }

    public bool Remove(string key) => Remove(key, dropped: true);

    bool Remove(string key, bool dropped)
    {
        bool removedConsumer = dropped && FindConsumer(key) is not null;
        if (dropped) _evictedConsumers.Remove(key);
        if (!_entries.Remove(key, out var entry)) return removedConsumer;
        if (dropped) entry.Waiters.Clear();
        else RememberConsumer(key, entry);
        if (entry.Recency is { } node)
        {
            _completed.Remove(node);
            entry.Recency = null;
            DecodedBytes -= entry.Bytes;
        }
        return true;
    }

    public void Clear()
    {
        foreach (var entry in _entries.Values) { entry.Waiters.Clear(); entry.Recency = null; }
        _entries.Clear();
        _evictedConsumers.Clear();
        _nextConsumerSweep = 128;
        _completed.Clear();
        DecodedBytes = 0;
    }
}

public partial class App
{
    /// <summary>Cache state of an image source (Loading while its background load runs).</summary>
    /// <param name="source">The image source.</param>
    /// <returns>The cached entry's state, or <see cref="ImageLoadState.None"/> when the source is not in the cache.</returns>
    public ImageLoadState ImageState(ImageSource source) => Core.Images.Peek(source.Key)?.State ?? ImageLoadState.None;
    /// <summary>Why the image failed to load, or null.</summary>
    /// <param name="source">The image source.</param>
    /// <returns>The failure message of the cached entry, or null when it did not fail or is not cached.</returns>
    public string? ImageError(ImageSource source) => Core.Images.Peek(source.Key)?.Error;
    /// <summary>Starts loading source without showing it (GPUI: preloading through the image cache).</summary>
    /// <param name="source">The image to load into the cache; a source already cached or loading is left as it is.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void PreloadImage(ImageSource source) { Core.CheckThread(nameof(PreloadImage)); Core.Images.Get(source, null, Core); }
    /// <summary>Drops an image from the cache; the next Img showing it loads it again (GPUI: drop_image).</summary>
    /// <param name="source">The image to drop.</param>
    /// <returns>True when the cache or a window held the image.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public bool DropImage(ImageSource source)
    {
        Core.CheckThread(nameof(DropImage));
        bool removed = Core.Images.Remove(source.Key);
        foreach (var window in Core.Windows) removed |= window.DiscardCompletedImage(Core.Images, source.Key);
        return removed;
    }
    /// <summary>Number of entries kept by the default cache, including in-progress loads.</summary>
    internal int CachedImageCount => Core.Images.Count;
    /// <summary>Maximum decoded bytes kept for reuse by the default cache (8 MiB, up to 4,096 completed entries).
    /// Live image consumers can hold decoded results outside this budget. Set to null to retain all cached entries until dropped.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative value.</exception>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public long? DecodedImageCacheBudget { get => Core.Images.ByteBudget; set { Core.CheckThread(nameof(DecodedImageCacheBudget)); Core.Images.ByteBudget = value; } }
}

public sealed partial class Window
{
    Dictionary<(ImageCache Cache, string Key), ImageCache.Entry>? _completedImages;

    internal void DeliverImage(ImageCache cache, string key, ImageCache.Entry entry) => (_completedImages ??= new())[(cache, key)] = entry;
    internal ImageCache.Entry? CompletedImage(ImageCache cache, string key) => _completedImages?.GetValueOrDefault((cache, key));
    internal bool DiscardCompletedImage(ImageCache cache, string key) => _completedImages?.Remove((cache, key)) ?? false;
    void ClearCompletedImages() => _completedImages?.Clear();
}

/// <summary>
/// Shows an image (GPUI: img()). Without an explicit size it takes the image's pixel size as logical px; with one dimension set,
/// the other follows the aspect ratio. While loading it shows <see cref="WithLoading"/> content, after a failure
/// <see cref="WithFallback"/> content (both default to nothing). Animated images (GIF/APNG frames) advance with the app clock.
/// Styled and interactive like a div without children: rounded corners, borders, opacity, hit testing.
/// </summary>
public sealed class Img : Element<DivFrameState, DivFrameState>, IStyled, IStatefulInteractiveElement
{
    readonly DivFrameState _state = new();
    Func<IIntoElement>? _loading, _fallback;
    Gpx.ImageCache.Entry? _entry;

    /// <summary>Shows source.</summary>
    public Img(ImageSource source) { Source = source; }
    /// <summary>The image shown.</summary>
    public ImageSource Source { get; }
    /// <summary>How the image fills the element (default Contain).</summary>
    public Gpx.ObjectFit Fit { get; private set; } = Gpx.ObjectFit.Contain;
    /// <summary>Draw in grayscale.</summary>
    public bool IsGrayscale { get; private set; }
    /// <inheritdoc/>
    public Interactivity Interactivity { get; } = new();
    /// <inheritdoc/>
    public StyleRefinement Style => Interactivity.BaseStyle;
    /// <inheritdoc/>
    public override ElementId? ElementId => Interactivity.ElementId;

    /// <summary>Sets the object fit (GPUI: object_fit).</summary>
    public Img ObjectFit(Gpx.ObjectFit fit) { Fit = fit; return this; }
    /// <summary>Draws the image in grayscale (GPUI: grayscale).</summary>
    public Img Grayscale(bool on = true) { IsGrayscale = on; return this; }
    /// <summary>Content shown while the image loads (GPUI: with_loading).</summary>
    public Img WithLoading(Func<IIntoElement> content) { _loading = content; return this; }
    /// <summary>Content shown when the image failed to load (GPUI: with_fallback).</summary>
    public Img WithFallback(Func<IIntoElement> content) { _fallback = content; return this; }
    /// <summary>Loads through cache instead of the enclosing ImageCache element or the app-wide cache (GPUI: Img::image_cache).</summary>
    public Img ImageCache(Entity<RetainAllImageCache> cache) { _imageCache = cache; return this; }
    Entity<RetainAllImageCache>? _imageCache;

    /// <inheritdoc/>
    public override (LayoutId, DivFrameState) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var state = _state;
        state.SetChildren(null);
        var store = (_imageCache is { } own ? own.Read(cx) : window.CurrentImageCache)?.Cache ?? cx.Core.Images;
        var entry = _entry = store.Get(Source, window, cx.Core);
        if (entry.State == ImageLoadState.Loading && _loading is not null) state.Children.Add(_loading().IntoElement());
        else if (entry.State == ImageLoadState.Failed && _fallback is not null) state.Children.Add(_fallback().IntoElement());
        var layoutId = Interactivity.RequestLayout(id, window, cx, (state, entry), static (style, w, c, args) =>
        {
            var (state, entry) = args;
            if (entry.State == ImageLoadState.Loaded && entry.Image is { } loaded) style = NaturalSizeStyle(entry, loaded, style);
            state.Style = style;
            var children = state.LayoutChildren;
            var ids = children.Count == 0 ? [] : new LayoutId[children.Count];
            using (w.PushTextStyleScope(style.Text))
                for (int i = 0; i < ids.Length; i++) ids[i] = children[i].RequestLayout(w, c);
            return w.RequestLayout(style, ids, c);
        }, frame: state);
        return (layoutId, state);
    }

    // A loaded image lays out at its natural size and aspect ratio unless the style sets them. The style passed in may be one the
    // window shares between elements, so the natural size goes into a copy. The copy is kept with the image: the same image under
    // the same style gets the same copy again, also in later frames.
    static Style NaturalSizeStyle(Gpx.ImageCache.Entry entry, DecodedImage loaded, Style style)
    {
        var size = new Size(loaded.First.Width, loaded.First.Height);
        bool sizes = style.Width.IsAuto && style.Height.IsAuto, ratio = style.AspectRatio is null && size.Height > 0;
        if (!sizes && !ratio) return style;
        if (ReferenceEquals(entry.SizedFrom, style) && ReferenceEquals(entry.SizedImage, loaded) && entry.Sized is { } kept) return kept;
        var sized = style.Clone();
        if (sizes) { sized.Width = Length.Px(size.Width); sized.Height = Length.Px(size.Height); }
        if (ratio) sized.AspectRatio = size.Width / size.Height;
        entry.SizedImage = loaded;
        entry.SizedFrom = style;
        return entry.Sized = sized;
    }

    /// <inheritdoc/>
    public override DivFrameState Prepaint(GlobalElementId? id, Bounds bounds, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        Interactivity.Prepaint(id, bounds, bounds.Size, window, cx, st, static (style, scrollOffset, hitbox, w, c, frame) =>
        {
            frame.Hitbox = hitbox; frame.Style = style;
            using var opacity = w.PushElementOpacityScope(style.Opacity);
            using var text = w.PushTextStyleScope(style.Text);
            foreach (var child in frame.LayoutChildren) child.Prepaint(w, c);
        }, frame: st);
        return st;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref DivFrameState layout, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        if (st.Style is { Display: Display.None }) return;
        using var opacity = window.PushElementOpacityScope(st.Style?.Opacity);
        Interactivity.Paint(id, bounds, st.Hitbox, window, cx, (Image: this, Frame: st, bounds), static (style, w, c, args) =>
            args.Image.PaintContent(style, args.bounds, args.Frame, w, c), frame: st);
    }

    void PaintContent(Style style, Bounds bounds, DivFrameState st, Window w, App c)
    {
        if (_entry is { State: ImageLoadState.Loaded, Image: { } img } entry)
        {
            var borders = style.ResolvedBorderWidths(w.RemSize);
            var inner = new Bounds(bounds.Left + borders.Left, bounds.Top + borders.Top,
                MathF.Max(0, bounds.Width - borders.Left - borders.Right), MathF.Max(0, bounds.Height - borders.Top - borders.Bottom));
            var frames = img.Frames;
            int frame = FrameAt(frames, c.Now - entry.LoadedAt);
            if (frames.Count > 1) w.RequestAnimationFrame();
            var radii = style.ResolvedCornerRadii(bounds.Size, w.RemSize);
            var builds = entry.TileBuilds;
            if (builds is null || builds.Length != frames.Count) builds = entry.TileBuilds = new ImageTileBuild?[frames.Count];
            using (w.PushContentMaskScope(inner))
                w.PaintImage(Fit.Fit(inner, new Size(img.First.Width, img.First.Height)), radii, frames[frame].Image,
                    entry.Id * 4096 + (ulong)frame, IsGrayscale, ref builds[frame]);
        }
        using var text = w.PushTextStyleScope(style.Text);
        foreach (var child in st.LayoutChildren) child.Paint(w, c);
    }

    static int FrameAt(IReadOnlyList<ImageFrame> frames, TimeSpan elapsed)
    {
        int count = frames.Count;
        if (count <= 1) return 0;
        long total = 0;
        for (int i = 0; i < count; i++) total += Math.Max(1, frames[i].Delay.Ticks);
        long t = elapsed.Ticks % total;
        for (int i = 0; i < count; i++) { t -= Math.Max(1, frames[i].Delay.Ticks); if (t < 0) return i; }
        return count - 1;
    }
}

/// <summary>
/// An SVG icon drawn as an alpha mask in the current text color (GPUI: svg().path(..).text_color(..)). Rasterized by the platform
/// at the element's device size (sharp at every scale); size it with the style methods (e.g. .Size(Length.Px(16))).
/// </summary>
public sealed class Svg : Element<DivFrameState, DivFrameState>, IStyled, IStatefulInteractiveElement
{
    readonly DivFrameState _state = new();
    string? _path; byte[]? _data; string _key = ""; TimedTransformation? _transformation;

    /// <summary>Loads the SVG from an asset or file path (cached per app).</summary>
    public Svg Path(string path) { _path = path; _data = null; _key = "path:" + path; return this; }
    /// <summary>Uses SVG bytes directly; key identifies them in the atlas.</summary>
    /// <param name="key">Identifies the bytes in the atlas; give different SVGs different keys.</param>
    /// <param name="svg">The SVG document bytes; replaces a path set earlier.</param>
    /// <returns>This element, for chaining.</returns>
    public Svg Source(string key, byte[] svg) { _data = svg; _path = null; _key = "bytes:" + key; return this; }
    /// <summary>Scales, rotates and moves the drawn SVG around the center of its bounds, and fades it (GPUI: with_transformation).
    /// Layout and hit testing keep the untransformed bounds.</summary>
    public Svg WithTransformation(Transformation transformation) { _transformation = transformation; return this; }
    /// <summary>Animates the SVG between two poses, repeating every period (GPUI: with_timed_transformation). Drawn at From, with no
    /// frames requested, while App.ReduceMotion is on.</summary>
    public Svg WithTimedTransformation(TimedTransformation transformation) { _transformation = transformation; return this; }

    Transformation? Pose(Window w, App c)
    {
        if (_transformation is not { } t) return null;
        if (!t.IsAnimated || c.ReduceMotion) return t.From;
        w.RequestAnimationFrame();
        return t.At(c.Now - c.Core.AnimationEpoch);
    }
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
        state.SetChildren(null);
        var layoutId = Interactivity.RequestLayout(id, window, cx, state, static (style, w, c, frame) => { frame.Style = style; return w.RequestLayout(style, [], c); },
            frame: state);
        return (layoutId, state);
    }

    /// <inheritdoc/>
    public override DivFrameState Prepaint(GlobalElementId? id, Bounds bounds, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        Interactivity.Prepaint(id, bounds, bounds.Size, window, cx, st, static (style, scrollOffset, hitbox, w, c, frame) => { frame.Hitbox = hitbox; frame.Style = style; },
            frame: st);
        return st;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref DivFrameState layout, ref DivFrameState state, Window window, App cx)
    {
        var st = state;
        if (st.Style is { Display: Display.None }) return;
        using var opacity = window.PushElementOpacityScope(st.Style?.Opacity);
        Interactivity.Paint(id, bounds, st.Hitbox, window, cx, (Icon: this, bounds), static (style, w, c, args) =>
        {
            var (icon, bounds) = args;
            var data = icon._data;
            if (data is null && icon._path is { } p)
                data = SvgSourceCache.Load(c.Core, p);
            if (data is null) return;
            using var text = w.PushTextStyleScope(style.Text);
            w.PaintSvg(bounds, icon._key, data, w.TextStyle().Color, icon.Pose(w, c));
        }, frame: st);
    }
}

internal sealed class SvgSourceCache(Dictionary<string, byte[]?> sources)
{
    const int EntryLimit = 256;
    const int ByteLimit = 4 * 1024 * 1024;
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AppCore, SvgSourceCache> s_caches = new();
    readonly LinkedList<string> _recency = new();
    readonly Dictionary<string, LinkedListNode<string>> _nodes = new(StringComparer.Ordinal);
    long _bytes;

    internal static byte[]? Load(AppCore core, string path) =>
        s_caches.GetValue(core, static app => new(app.SvgData)).GetOrLoad(core, path);

    internal static void Clear(AppCore core)
    {
        if (s_caches.Remove(core)) core.SvgData.Clear();
    }

    byte[]? GetOrLoad(AppCore core, string path)
    {
        if (_nodes.TryGetValue(path, out var existing))
        {
            _recency.Remove(existing);
            _recency.AddLast(existing);
            return sources[path];
        }

        // An asset source that throws is logged and remembered like a missing file, as a failed image load is (GPUI svg.rs:
        // log_err), so one broken icon does not fail the frame or reload on every paint.
        byte[]? data;
        try
        {
            data = core.LoadAsset(path);
            if (data is null) Console.Error.WriteLine($"[gpx] svg '{path}' not found in App.AssetSource or on disk");
        }
        catch (Exception ex)
        {
            data = null;
            Console.Error.WriteLine($"[gpx] loading svg '{path}' failed: {ex.GetType().Name}: {ex.Message}");
        }
        var bytes = data?.LongLength ?? 0;
        if (bytes > ByteLimit) return data;

        while (_recency.First is { } oldest && (sources.Count >= EntryLimit || _bytes + bytes > ByteLimit))
        {
            _recency.RemoveFirst();
            _nodes.Remove(oldest.Value);
            sources.Remove(oldest.Value, out var evicted);
            _bytes -= evicted?.LongLength ?? 0;
        }
        _bytes += bytes;
        sources[path] = data;
        _nodes[path] = _recency.AddLast(path);
        return data;
    }
}

// Asks an atlas for the alpha tile of an SVG. An atlas runs the builder it is given before GetOrInsertWith returns, so the request
// lives in the fields of one object per window instead of a closure per painted SVG. The fields are cleared after every call.
internal sealed class SvgTileBuild
{
    readonly Func<(IntSize Size, byte[] Pixels)?> _build;
    IPlatformBackend? _platform;
    byte[]? _svg;
    IntSize _size;
    TransformationMatrix? _unitToOutput;

    internal SvgTileBuild() => _build = Rasterize;

    internal AtlasTile? Tile(IPlatformAtlas atlas, ulong id, IPlatformBackend platform, byte[] svg, IntSize size, TransformationMatrix? unitToOutput)
    {
        (_platform, _svg, _size, _unitToOutput) = (platform, svg, size, unitToOutput);
        try { return atlas.GetOrInsertWith(new AtlasKey(AtlasTextureKind.Monochrome, default) { ImageId = id }, _build); }
        finally { (_platform, _svg) = (null, null); }
    }

    (IntSize Size, byte[] Pixels)? Rasterize()
    {
        var img = _unitToOutput is { } matrix ? _platform!.RasterizeSvg(_svg!, _size, matrix) : _platform!.RasterizeSvg(_svg!, _size);
        if (img is null) return null;
        var a8 = new byte[img.Width * img.Height];
        for (int i = 0; i < a8.Length; i++) a8[i] = img.Pixels[i * 4 + 3];
        return (new IntSize(img.Width, img.Height), a8);
    }
}

/// <summary>The atlas tile builder of one image at one tile size. Immutable, so an atlas may keep it.</summary>
internal sealed class ImageTileBuild(RgbaImage image, int maxTileSize)
{
    internal readonly RgbaImage Image = image;
    internal readonly int MaxTileSize = maxTileSize;
    Func<(IntSize Size, byte[] Pixels)?>? _build;
    internal Func<(IntSize Size, byte[] Pixels)?> Build => _build ??= () => Window.BuildImageTile(Image, MaxTileSize);
}

/// <summary>
/// Premultiplied BGRA8 tile pixels from straight RGBA8 images. Every color byte is (c * a + 127) / 255, the rounding of
/// <see cref="RgbaImage.ToPremultipliedBgra"/>; the vector and scalar paths produce the same bytes.
/// </summary>
internal static class ImageTiles
{
    /// <summary>The bytes of <see cref="RgbaImage.ToPremultipliedBgra"/>: whole pixels converted, any trailing bytes zero.</summary>
    internal static byte[] Premultiply(byte[] source)
    {
        var output = GC.AllocateUninitializedArray<byte>(source.Length);
        int whole = source.Length & ~3;
        Premultiply(ref MemoryMarshal.GetArrayDataReference(source), ref MemoryMarshal.GetArrayDataReference(output), whole >> 2);
        output.AsSpan(whole).Clear();
        return output;
    }

    /// <summary>
    /// Scales image down to width x height by taking the source pixel under the centre of each output pixel, then premultiplies.
    /// </summary>
    internal static byte[] Downsample(RgbaImage image, int width, int height)
    {
        int sourceWidth = image.Width, sourceHeight = image.Height;
        var source = image.Pixels;
        int length = checked(width * height * 4);
        // An image whose pixel array is shorter than its size says takes the checked loop, which throws where it always did.
        if (sourceWidth <= 0 || sourceHeight <= 0 || (long)sourceWidth * sourceHeight * 4 > source.Length)
            return DownsampleChecked(image, width, height, new byte[length]);

        var output = GC.AllocateUninitializedArray<byte>(length);
        int[] rented = ArrayPool<int>.Shared.Rent(width);
        try
        {
            // The source column of every output column, computed once instead of one 64-bit division per pixel.
            var columns = rented.AsSpan(0, width);
            for (int col = 0; col < columns.Length; col++) columns[col] = (int)(((2L * col + 1) * sourceWidth) / (2L * width));
            ref int column = ref MemoryMarshal.GetReference(columns);
            ref uint from = ref Unsafe.As<byte, uint>(ref MemoryMarshal.GetArrayDataReference(source));
            ref uint to = ref Unsafe.As<byte, uint>(ref MemoryMarshal.GetArrayDataReference(output));
            for (int row = 0; row < height; row++)
            {
                int sourceRow = (int)(((2L * row + 1) * sourceHeight) / (2L * height));
                ref uint line = ref Unsafe.Add(ref from, (nint)sourceRow * sourceWidth);
                ref uint target = ref Unsafe.Add(ref to, (nint)row * width);
                int col = 0;
                for (; col <= width - 4; col += 4)
                {
                    uint a = Unsafe.Add(ref line, Unsafe.Add(ref column, col)), b = Unsafe.Add(ref line, Unsafe.Add(ref column, col + 1));
                    uint c = Unsafe.Add(ref line, Unsafe.Add(ref column, col + 2)), d = Unsafe.Add(ref line, Unsafe.Add(ref column, col + 3));
                    Unsafe.Add(ref target, col) = a; Unsafe.Add(ref target, col + 1) = b;
                    Unsafe.Add(ref target, col + 2) = c; Unsafe.Add(ref target, col + 3) = d;
                }
                for (; col < width; col++) Unsafe.Add(ref target, col) = Unsafe.Add(ref line, Unsafe.Add(ref column, col));
                ref byte pixels = ref Unsafe.As<uint, byte>(ref target);
                Premultiply(ref pixels, ref pixels, width);
            }
        }
        finally { ArrayPool<int>.Shared.Return(rented); }
        return output;
    }

    static byte[] DownsampleChecked(RgbaImage image, int width, int height, byte[] pixels)
    {
        int dest = 0;
        for (int row = 0; row < height; row++)
        {
            int sourceRow = (int)(((2L * row + 1) * image.Height) / (2L * height)) * image.Width;
            for (int col = 0; col < width; col++)
            {
                int source = (sourceRow + (int)(((2L * col + 1) * image.Width) / (2L * width))) * 4;
                int alpha = image.Pixels[source + 3];
                pixels[dest++] = (byte)((image.Pixels[source + 2] * alpha + 127) / 255);
                pixels[dest++] = (byte)((image.Pixels[source + 1] * alpha + 127) / 255);
                pixels[dest++] = (byte)((image.Pixels[source] * alpha + 127) / 255);
                pixels[dest++] = (byte)alpha;
            }
        }
        return pixels;
    }

    // Converts count RGBA pixels at source to premultiplied BGRA at target. The two may be the same memory.
    static void Premultiply(ref byte source, ref byte target, int count)
    {
        int index = 0;
        if (Vector128.IsHardwareAccelerated && count >= 4)
        {
            // The alpha byte multiplies by 255, which leaves it unchanged after the division.
            var keepAlpha = Vector128.Create((byte)0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255);
            var half = Vector128.Create((ushort)127);
            var one = Vector128<ushort>.One;
            for (; index <= count - 4; index += 4)
            {
                var pixels = Vector128.LoadUnsafe(ref source, (nuint)index * 4);
                var color = Vector128.Shuffle(pixels, Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15));
                var alpha = Vector128.Shuffle(pixels, Vector128.Create((byte)3, 3, 3, 3, 7, 7, 7, 7, 11, 11, 11, 11, 15, 15, 15, 15)) | keepAlpha;
                var low = Vector128.WidenLower(color) * Vector128.WidenLower(alpha) + half;
                var high = Vector128.WidenUpper(color) * Vector128.WidenUpper(alpha) + half;
                // x / 255 == (x + 1 + (x >> 8)) >> 8 for every x below 65,535; the products here stay under 65,153.
                low = (low + one + (low >>> 8)) >>> 8;
                high = (high + one + (high >>> 8)) >>> 8;
                Vector128.Narrow(low, high).StoreUnsafe(ref target, (nuint)index * 4);
            }
        }
        for (; index < count; index++)
        {
            nint offset = (nint)index * 4;
            int red = Unsafe.Add(ref source, offset), green = Unsafe.Add(ref source, offset + 1), blue = Unsafe.Add(ref source, offset + 2);
            int alpha = Unsafe.Add(ref source, offset + 3);
            Unsafe.Add(ref target, offset) = (byte)((blue * alpha + 127) / 255);
            Unsafe.Add(ref target, offset + 1) = (byte)((green * alpha + 127) / 255);
            Unsafe.Add(ref target, offset + 2) = (byte)((red * alpha + 127) / 255);
            Unsafe.Add(ref target, offset + 3) = (byte)alpha;
        }
    }
}

public sealed partial class Window
{
    /// <summary>
    /// Paints a full-color image into bounds (logical px), stretched to them, with corner radii, the current content mask and element
    /// opacity (GPUI: paint_image). imageId must identify the pixels (same id = same pixels).
    /// </summary>
    /// <param name="bounds">Where to draw, in window coordinates (logical pixels).</param>
    /// <param name="cornerRadii">Corner radii in logical pixels.</param>
    /// <param name="image">The pixels; an image with no width or height paints nothing.</param>
    /// <param name="imageId">The atlas key for these pixels: reuse it only for identical pixels.</param>
    /// <param name="grayscale">True to draw the image in grayscale.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase.</exception>
    public void PaintImage(Bounds bounds, Corners cornerRadii, RgbaImage image, ulong imageId, bool grayscale = false)
    {
        ImageTileBuild? build = null;
        PaintImage(bounds, cornerRadii, image, imageId, grayscale, ref build);
    }

    // build keeps the tile builder of an earlier call for the same pixels and tile size, so a caller that holds on to it
    // (Img, per cache entry and frame) paints a cached image without allocating one.
    internal void PaintImage(Bounds bounds, Corners cornerRadii, RgbaImage image, ulong imageId, bool grayscale, ref ImageTileBuild? build)
    {
        _core.CheckThread("Window.PaintImage");
        if (_phase != FramePhase.Paint)
            throw new InvalidOperationException($"Window.PaintImage was called during {_phase}. Fix: call it from an element's Paint (Ui.Img(..) does this for you).");
        if (image.Width <= 0 || image.Height <= 0) return;
        var atlas = PlatformWindow.SpriteAtlas;
        int maxTileSize = atlas.MaxTileSize;
        var imageKey = AtlasKey.ForImage(imageId);
        if (atlas.UsesSoftwareImageBudget)
        {
            int edge = Math.Max(image.Width, image.Height);
            double displayScale = Math.Max((double)bounds.Width * _scale / image.Width, (double)bounds.Height * _scale / image.Height);
            const int pixelBudget = Gpx.Rendering.SoftwareAtlas.ImageByteBudget / 4;
            double budgetScale = Math.Sqrt(pixelBudget / ((double)image.Width * image.Height));
            double scale = Math.Min(1, Math.Min(displayScale, budgetScale));
            if (scale >= 0 && scale < 1)
            {
                maxTileSize = Math.Clamp((int)Math.Min(Math.Ceiling(edge * displayScale), Math.Floor(edge * budgetScale)), 1, Math.Min(edge, pixelBudget));
                imageKey = AtlasKey.ForImageResolution(imageId, maxTileSize);
            }
        }
        var tile = (long)image.Width * image.Height >= FrameAtlasImages.MinimumPixels && AtlasMaintenance.FrameImages(atlas) is { } frameImages
            ? frameImages.GetSource(imageId, image, maxTileSize)
            : UploadImage(atlas, imageKey, image, maxTileSize, ref build);
        if (tile is not { } t) return;
        _scene.Insert(new PolychromeSprite
        {
            Bounds = bounds.Scale(_scale),
            ContentMask = DeviceMask,
            CornerRadii = cornerRadii.Scale(_scale),
            Opacity = ElementOpacity,
            Grayscale = grayscale ? 1u : 0u,
            Tile = t,
        });

        static AtlasTile? UploadImage(IPlatformAtlas atlas, AtlasKey key, RgbaImage image, int maxTileSize, ref ImageTileBuild? build)
        {
            if (build is null || build.MaxTileSize != maxTileSize || !ReferenceEquals(build.Image, image)) build = new(image, maxTileSize);
            return atlas.GetOrInsertWith(key, build.Build);
        }
    }

    SvgTileBuild? _svgTileBuild;

    internal static (IntSize Size, byte[] Pixels) BuildImageTile(RgbaImage image, int maxTileSize)
    {
        int edge = Math.Max(image.Width, image.Height);
        if (edge <= maxTileSize) return (new(image.Width, image.Height), ImageTiles.Premultiply(image.Pixels));

        int width = Math.Max(1, (int)((long)image.Width * maxTileSize / edge));
        int height = Math.Max(1, (int)((long)image.Height * maxTileSize / edge));
        return (new(width, height), ImageTiles.Downsample(image, width, height));
    }

    /// <summary>
    /// Paints an SVG as an alpha mask tinted with color (GPUI: paint_svg), rasterized by the platform at the device size of bounds.
    /// key identifies the SVG data. Nothing is drawn when the platform cannot rasterize SVG (IPlatformBackend.RasterizeSvg returns null).
    /// </summary>
    /// <param name="bounds">Where to draw, in window coordinates (logical pixels); rounded to whole device pixels.</param>
    /// <param name="key">Identifies the SVG data in the atlas, together with the device size.</param>
    /// <param name="svg">The SVG document bytes.</param>
    /// <param name="color">The tint for the SVG's alpha mask.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase.</exception>
    public void PaintSvg(Bounds bounds, string key, byte[] svg, Rgba color) { _core.CheckThread("Window.PaintSvg"); PaintSvg(bounds, key, svg, color, null); }

    /// <summary>
    /// Paints an SVG like PaintSvg(bounds, key, svg, color), drawn through transformation (GPUI: paint_svg with a TransformationMatrix).
    /// Gpx rasterizes the transformed SVG into an axis-aligned tile that covers the transformed bounds
    /// (IPlatformBackend.RasterizeSvg with a matrix), so the renderers draw an ordinary MonochromeSprite.
    /// </summary>
    /// <param name="bounds">Where to draw before the transformation, in window coordinates (logical pixels).</param>
    /// <param name="key">Identifies the SVG data in the atlas.</param>
    /// <param name="svg">The SVG document bytes.</param>
    /// <param name="color">The tint for the SVG's alpha mask.</param>
    /// <param name="transformation">Scale, rotation, translation and alpha to apply, or null for none. An identity transform
    /// with alpha below 1 only fades <paramref name="color"/>.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase.</exception>
    public void PaintSvg(Bounds bounds, string key, byte[] svg, Rgba color, Transformation? transformation)
    {
        _core.CheckThread("Window.PaintSvg");
        if (transformation is { } tr && !(tr.Scale == new Size(1, 1) && tr.Translate == default && tr.Rotate == 0))
        {
            PaintTransformedSvg(bounds, key, svg, tr.Alpha >= 1 ? color : color with { A = color.A * Math.Clamp(tr.Alpha, 0, 1) }, tr);
            return;
        }
        if (transformation is { Alpha: < 1 } fade) color = color with { A = color.A * Math.Clamp(fade.Alpha, 0, 1) };
        if (_phase != FramePhase.Paint)
            throw new InvalidOperationException($"Window.PaintSvg was called during {_phase}. Fix: call it from an element's Paint (Ui.Svg() does this for you).");
        var device = bounds.Scale(_scale);
        float x = MathF.Round(device.Left), y = MathF.Round(device.Top);
        var size = new IntSize((int)MathF.Round(device.Width), (int)MathF.Round(device.Height));
        if (size.Width <= 0 || size.Height <= 0) return;
        ulong id = SvgTileId(key, size);
        var tile = (_svgTileBuild ??= new()).Tile(PlatformWindow.SpriteAtlas, id, _core.Platform, svg, size, null);
        if (tile is not { } t) return;
        _scene.Insert(new MonochromeSprite
        {
            Bounds = new Bounds(x, y, size.Width, size.Height),
            ContentMask = DeviceMask,
            Color = Fade(color),
            Tile = t,
        });
    }

    void PaintTransformedSvg(Bounds bounds, string key, byte[] svg, Rgba color, Transformation tr)
    {
        if (_phase != FramePhase.Paint)
            throw new InvalidOperationException($"Window.PaintSvg was called during {_phase}. Fix: call it from an element's Paint (Ui.Svg() does this for you).");
        var device = bounds.Scale(_scale);
        float x = MathF.Round(device.Left), y = MathF.Round(device.Top);
        float w = MathF.Round(device.Width), h = MathF.Round(device.Height);
        if (w <= 0 || h <= 0) return;
        var unitToDevice = TransformationMatrix.Scaling(w, h).Then(TransformationMatrix.Translation(x, y))
            .Then(tr.ToMatrix(new Point(x + w / 2, y + h / 2), _scale));
        var (ox, oy, size) = unitToDevice.UnitSquarePixelBounds();
        if (size.Width <= 0 || size.Height <= 0 || size.Width > 8192 || size.Height > 8192) return;
        // Quantized to 1/16 device px (<= 1/32 px error) and rasterized with the quantized matrix, so the tile id matches its pixels and
        // an animated transform reuses tiles instead of adding one per frame (a 24 px icon spinning has a few hundred distinct poses).
        var exact = unitToDevice.Then(TransformationMatrix.Translation(-ox, -oy));
        static float Q(float f) => MathF.Round(f * 16) / 16;
        var unitToOutput = new TransformationMatrix(Q(exact.M11), Q(exact.M12), Q(exact.M21), Q(exact.M22), Q(exact.Dx), Q(exact.Dy));
        ulong id = SvgTileId(key, size, unitToOutput);
        var tile = (_svgTileBuild ??= new()).Tile(PlatformWindow.SpriteAtlas, id, _core.Platform, svg, size, unitToOutput);
        if (tile is not { } t) return;
        _scene.Insert(new MonochromeSprite
        {
            Bounds = new Bounds(ox, oy, size.Width, size.Height),
            ContentMask = DeviceMask,
            Color = Fade(color),
            Tile = t,
        });
    }

    static ulong SvgTileId(string key, IntSize size, TransformationMatrix m)
    {
        ulong h = SvgTileId(key, size);
        // The (already 1/16 px quantized) matrix is part of the identity.
        foreach (float f in (ReadOnlySpan<float>)[m.M11, m.M12, m.M21, m.M22, m.Dx, m.Dy])
        { h ^= (ulong)(long)MathF.Round(f * 16); h *= 1099511628211UL; }
        return h | (1UL << 63);
    }

    static ulong SvgTileId(string key, IntSize size)
    {
        // FNV-1a over the key and size; the high bit keeps SVG ids apart from Img ids (entry id * 4096 + frame).
        ulong h = 14695981039346656037UL;
        foreach (char ch in key) { h ^= ch; h *= 1099511628211UL; }
        h ^= (ulong)(uint)size.Width; h *= 1099511628211UL;
        h ^= (ulong)(uint)size.Height; h *= 1099511628211UL;
        return h | (1UL << 63);
    }
}
