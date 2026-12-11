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

/// <summary>Assets from a directory on disk. Use '/'-separated paths relative to <see cref="Root"/>.</summary>
/// <remarks>Containment is lexical. Symlinks and junctions are followed by the file system and can point outside
/// <see cref="Root"/>. Use a trusted asset tree; this is not a file-system sandbox.</remarks>
public sealed class FileAssetSource(string root) : IAssetSource
{
    /// <summary>The directory assets are read from.</summary>
    public string Root { get; } = System.IO.Path.GetFullPath(root);
    /// <inheritdoc/>
    public byte[]? Load(string path)
    {
        var full = Resolve(path);
        return full is not null && File.Exists(full) ? File.ReadAllBytes(full) : null;
    }
    /// <inheritdoc/>
    public IReadOnlyList<string> List(string path)
    {
        var dir = Resolve(path);
        if (dir is null || !Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(Root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
    }

    string? Resolve(string path)
    {
        if (System.IO.Path.IsPathRooted(path)) return null;
        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path, Root));
        var directory = System.IO.Path.TrimEndingDirectorySeparator(Root);
        var prefix = System.IO.Path.EndsInDirectorySeparator(directory) ? directory : directory + System.IO.Path.DirectorySeparatorChar;
        return full.Equals(directory, StringComparison.Ordinal) || full.StartsWith(prefix, StringComparison.Ordinal) ? full : null;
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
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public IHttpClient? HttpClient { get => Core.Http; set { Core.CheckThread(nameof(HttpClient)); Core.Http = value; } }

    /// <summary>Where ImageSource.Path and Svg.Path look first (GPUI: asset_source). Null: paths are files on disk.</summary>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public IAssetSource? AssetSource { get => Core.Assets; set { Core.CheckThread(nameof(AssetSource)); Core.Assets = value; } }

    /// <summary>Loads path from <see cref="AssetSource"/>, falling back to the file system. Null when neither has it.</summary>
    /// <param name="path">An asset path, or a file-system path when no asset source has it.</param>
    /// <returns>The bytes, or null when neither the asset source nor the file system has the file (an I/O or access error also gives
    /// null).</returns>
    public byte[]? LoadAsset(string path) => Core.LoadAsset(path);
}
