namespace Gpx;

/// <summary>Where the app's assets and images come from: the asset source, the HTTP client, the decoded image cache and the
/// SVG source cache (Assets.cs, Elements/Img.cs). Talks only to <see cref="AppCore"/>, never to another app unit (GPA008).</summary>
internal sealed class AppAssets(AppCore core)
{
    internal IAssetSource? Source { get; private set; }
    internal IHttpClient? Http { get; private set; }
    public readonly ImageCache Images = new();
    internal readonly ImageTileCache ImageTiles = new();
    SvgSourceCache? _svg;

    internal void SetSource(IAssetSource? source) { core.CheckThread(nameof(App.AssetSource)); Source = source; }
    internal void SetHttpClient(IHttpClient? client) { core.CheckThread(nameof(App.HttpClient)); Http = client; }

    internal SvgSourceCache Svg => _svg ??= new(core);

    internal void ClearSvg()
    {
        _svg?.Clear();
        _svg = null;
    }

    /// <summary>The asset source's bytes for path, else the file at path, else null.</summary>
    public byte[]? Load(string path)
    {
        if (Source?.Load(path) is { } d) return d;
        try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
