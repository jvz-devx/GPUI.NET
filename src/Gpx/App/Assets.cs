// Asset loading (GPUI: AssetSource / App::asset_source, Application::with_assets). Used by ImageSource.Path and Svg.Path.
namespace Gpx;

/// <summary>Loads bundled files by path (GPUI: AssetSource). Called from background threads for images: implementations must be thread-safe.</summary>
public interface IAssetSource
{
    /// <summary>The file's bytes, or null when there is none at path.</summary>
    byte[]? Load(string path);
    /// <summary>Paths under a directory prefix (for icon pickers and the like).</summary>
    IReadOnlyList<string> List(string path);
}

/// <summary>Assets from a directory on disk (paths are relative to Root, '/' separated).</summary>
public sealed class FileAssetSource(string root) : IAssetSource
{
    /// <summary>The directory assets are read from.</summary>
    public string Root { get; } = System.IO.Path.GetFullPath(root);
    /// <inheritdoc/>
    public byte[]? Load(string path)
    {
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(Root, path));
        if (!full.StartsWith(Root, StringComparison.Ordinal)) return null; // no escaping the root with ../
        return File.Exists(full) ? File.ReadAllBytes(full) : null;
    }
    /// <inheritdoc/>
    public IReadOnlyList<string> List(string path)
    {
        var dir = System.IO.Path.Combine(Root, path);
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(Root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
    }
}

/// <summary>Assets held in memory (tests, generated icons).</summary>
public sealed class MemoryAssetSource : IAssetSource
{
    readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    readonly Lock _gate = new();
    /// <summary>Adds or replaces a file.</summary>
    public MemoryAssetSource Add(string path, byte[] data) { lock (_gate) _files[path] = data; return this; }
    /// <summary>Adds or replaces a UTF-8 text file (e.g. an SVG).</summary>
    public MemoryAssetSource Add(string path, string text) => Add(path, System.Text.Encoding.UTF8.GetBytes(text));
    /// <inheritdoc/>
    public byte[]? Load(string path) { lock (_gate) return _files.TryGetValue(path, out var d) ? d : null; }
    /// <inheritdoc/>
    public IReadOnlyList<string> List(string path) { lock (_gate) return _files.Keys.Where(k => k.StartsWith(path, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray(); }
}

/// <summary>
/// Fetches URLs for <see cref="ImageSource.Uri(string)"/> (GPUI: HttpClient behind App::http_client). Called on the background
/// executor; implementations must be thread-safe. Throw (or return a faulted task) on failure; the message becomes the image error.
/// </summary>
public interface IHttpClient
{
    /// <summary>The response body of a GET request.</summary>
    Task<byte[]> GetBytesAsync(Uri uri, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="IHttpClient"/> over System.Net.Http.HttpClient (AOT-safe). Non-success status codes throw.</summary>
public sealed class SystemHttpClient(System.Net.Http.HttpClient? client = null) : IHttpClient
{
    readonly System.Net.Http.HttpClient _client = client ?? new System.Net.Http.HttpClient();
    /// <inheritdoc/>
    public async Task<byte[]> GetBytesAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        using var response = await _client.GetAsync(uri, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }
}

public partial class App
{
    /// <summary>
    /// Client used for http(s) image sources (GPUI: App::http_client / set_http_client). Null by default (like GPUI's null client):
    /// URL images then fail with a message saying to set it, e.g. <c>app.HttpClient = new SystemHttpClient();</c>.
    /// </summary>
    public IHttpClient? HttpClient { get => Core.Http; set => Core.Http = value; }

    /// <summary>Where ImageSource.Path and Svg.Path look first (GPUI: asset_source). Null: paths are files on disk.</summary>
    public IAssetSource? AssetSource { get => Core.Assets; set => Core.Assets = value; }

    /// <summary>Loads path from <see cref="AssetSource"/>, falling back to the file system. Null when neither has it.</summary>
    public byte[]? LoadAsset(string path) => Core.LoadAsset(path);
}
