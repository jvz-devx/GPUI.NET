// Clipboard items (GPUI: ClipboardItem / ClipboardEntry / ClipboardString / Image / ImageFormat / ClipboardReadError, gpui
// platform.rs @7c643f45). Shape and behavior read from upstream.
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Gpx;

/// <summary>Image encodings a clipboard image entry can carry (GPUI: ImageFormat). The order is the order platforms try them when
/// reading a pasteboard that offers several (most likely to be pasted first), as upstream.</summary>
public enum ImageFormat
{
    /** <summary>PNG (image/png).</summary> */ Png,
    /** <summary>JPEG (image/jpeg).</summary> */ Jpeg,
    /** <summary>WebP (image/webp).</summary> */ Webp,
    /** <summary>GIF (image/gif).</summary> */ Gif,
    /** <summary>SVG (image/svg+xml).</summary> */ Svg,
    /** <summary>BMP (image/bmp).</summary> */ Bmp,
    /** <summary>TIFF (image/tiff).</summary> */ Tiff,
    /** <summary>ICO (image/ico).</summary> */ Ico,
    /** <summary>Netpbm (.pbm, .ppm, .pgm; image/x-portable-anymap).</summary> */ Pnm,
}

/// <summary>MIME type and file extension of an <see cref="ImageFormat"/> (GPUI: ImageFormat::mime_type / extension).</summary>
public static class ImageFormats
{
    /// <summary>Every format in reading-preference order.</summary>
    public static IReadOnlyList<ImageFormat> All { get; } = Enum.GetValues<ImageFormat>();

    /// <summary>The MIME type, e.g. "image/png".</summary>
    public static string MimeType(this ImageFormat format) => format switch
    {
        ImageFormat.Png => "image/png",
        ImageFormat.Jpeg => "image/jpeg",
        ImageFormat.Webp => "image/webp",
        ImageFormat.Gif => "image/gif",
        ImageFormat.Svg => "image/svg+xml",
        ImageFormat.Bmp => "image/bmp",
        ImageFormat.Tiff => "image/tiff",
        ImageFormat.Ico => "image/ico",
        ImageFormat.Pnm => "image/x-portable-anymap",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>The usual file extension without the dot, e.g. "png".</summary>
    public static string Extension(this ImageFormat format) => format switch
    {
        ImageFormat.Png => "png",
        ImageFormat.Jpeg => "jpg",
        ImageFormat.Webp => "webp",
        ImageFormat.Gif => "gif",
        ImageFormat.Svg => "svg",
        ImageFormat.Bmp => "bmp",
        ImageFormat.Tiff => "tiff",
        ImageFormat.Ico => "ico",
        ImageFormat.Pnm => "pnm",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>The format for a MIME type (case-insensitive; "image/jpg" and "image/tif" accepted), or null.</summary>
    public static ImageFormat? FromMimeType(string mimeType) => mimeType.Trim().ToLowerInvariant() switch
    {
        "image/png" => ImageFormat.Png,
        "image/jpeg" or "image/jpg" => ImageFormat.Jpeg,
        "image/webp" => ImageFormat.Webp,
        "image/gif" => ImageFormat.Gif,
        "image/svg+xml" => ImageFormat.Svg,
        "image/bmp" => ImageFormat.Bmp,
        "image/tiff" or "image/tif" => ImageFormat.Tiff,
        "image/ico" or "image/x-icon" or "image/vnd.microsoft.icon" => ImageFormat.Ico,
        "image/x-portable-anymap" or "image/x-portable-bitmap" or "image/x-portable-pixmap" or "image/x-portable-graymap" => ImageFormat.Pnm,
        _ => null,
    };
}

/// <summary>One representation inside a <see cref="ClipboardItem"/> (GPUI: ClipboardEntry): <see cref="ClipboardString"/>,
/// <see cref="ClipboardImage"/> or <see cref="ClipboardExternalPaths"/>. Entries compare by value.</summary>
public abstract record ClipboardEntry
{
    private protected ClipboardEntry() { }

    /// <summary>A text entry without metadata.</summary>
    public static implicit operator ClipboardEntry(string text) => new ClipboardString(text);
}

/// <summary>Text on the clipboard with optional app metadata (GPUI: ClipboardString). Metadata travels with the text inside the same
/// process family (e.g. an editor's selection kind); platforms drop it when another app replaced the text since it was written.</summary>
/// <param name="Text">The text.</param>
/// <param name="Metadata">Opaque metadata (often JSON), or null.</param>
public sealed record ClipboardString(string Text, string? Metadata = null) : ClipboardEntry
{
    /// <summary>A copy with the metadata replaced by <paramref name="metadata"/> serialized as JSON (GPUI: with_json_metadata). Uses
    /// source-generated metadata so it stays trim/AOT safe.</summary>
    public ClipboardString WithJsonMetadata<T>(T metadata, JsonTypeInfo<T> typeInfo) => this with { Metadata = JsonSerializer.Serialize(metadata, typeInfo) };

    /// <summary>The metadata parsed as JSON, or default when there is none or it does not parse (GPUI: metadata_json).</summary>
    public T? MetadataJson<T>(JsonTypeInfo<T> typeInfo)
    {
        if (Metadata is null) return default;
        // Metadata comes from another process and may hold a lone surrogate, which is not JSON text (Deserialize(string) threw
        // ArgumentException on it while transcoding).
        var utf8 = new byte[Encoding.UTF8.GetMaxByteCount(Metadata.Length)];
        if (System.Text.Unicode.Utf8.FromUtf16(Metadata, utf8, out _, out int length, replaceInvalidSequences: false) != System.Buffers.OperationStatus.Done)
            return default;
        try { return JsonSerializer.Deserialize(utf8.AsSpan(0, length), typeInfo); }
        catch (JsonException) { return default; }
    }

    /// <summary>Hash platforms store next to the metadata to detect that the text was replaced (GPUI: text_hash). Stable across
    /// processes and runs: 64-bit FNV-1a of the UTF-8 bytes. Upstream uses SeaHash of Rust's string hashing; the two are not
    /// interchangeable, so Gpx metadata is not read by Zed or the other way round (they also use different pasteboard types).</summary>
    public static ulong TextHash(string text) => Fnv1a(Encoding.UTF8.GetBytes(text));

    internal static ulong Fnv1a(ReadOnlySpan<byte> bytes)
    {
        ulong h = 14695981039346656037UL;
        foreach (var b in bytes) { h ^= b; h *= 1099511628211UL; }
        return h;
    }
}

/// <summary>Encoded image bytes on the clipboard (GPUI: ClipboardEntry::Image(Image)). Equal when format and bytes are equal.</summary>
/// <param name="Format">The encoding of <paramref name="Bytes"/>.</param>
/// <param name="Bytes">The encoded image (not decoded pixels).</param>
public sealed record ClipboardImage(ImageFormat Format, byte[] Bytes) : ClipboardEntry
{
    ulong? _id;
    /// <summary>Content id: a stable hash of the bytes (GPUI: Image::id).</summary>
    public ulong Id => _id ??= ClipboardString.Fnv1a(Bytes);

    /// <inheritdoc/>
    public bool Equals(ClipboardImage? other) =>
        other is not null && (ReferenceEquals(this, other) || (Format == other.Format && Bytes.AsSpan().SequenceEqual(other.Bytes)));

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Format, Id);
}

/// <summary>File paths on the clipboard (GPUI: ClipboardEntry::ExternalPaths), e.g. files copied in Finder. Equal when the paths are
/// equal in order.</summary>
/// <param name="Paths">The paths.</param>
public sealed record ClipboardExternalPaths(ExternalPaths Paths) : ClipboardEntry
{
    /// <summary>Creates the entry from a list of paths.</summary>
    public ClipboardExternalPaths(IReadOnlyList<string> paths) : this(new ExternalPaths(paths)) { }
}

/// <summary>
/// What a clipboard (or pasteboard) holds: one or more entries (GPUI: ClipboardItem). Compares by value. Writing an item with no entries
/// clears the clipboard; several string entries are written as one string (their texts joined, the first metadata kept), as upstream.
/// </summary>
public sealed class ClipboardItem : IEquatable<ClipboardItem>
{
    readonly ClipboardEntry[] _entries;

    /// <summary>An item with the given entries, in order.</summary>
    public ClipboardItem(IEnumerable<ClipboardEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _entries = entries.ToArray();
        foreach (var e in _entries) ArgumentNullException.ThrowIfNull(e, nameof(entries));
    }

    /// <summary>An item with the given entries.</summary>
    public ClipboardItem(params ClipboardEntry[] entries) : this((IEnumerable<ClipboardEntry>)entries) { }

    /// <summary>A text item without metadata (same as <see cref="FromString"/>; kept from the v0.1 text-only record).</summary>
    public ClipboardItem(string text) : this(new ClipboardString(text)) { }

    /// <summary>The entries, in order (GPUI: entries).</summary>
    public IReadOnlyList<ClipboardEntry> Entries => _entries;

    /// <summary>A text item without metadata (GPUI: new_string).</summary>
    public static ClipboardItem FromString(string text) => new(new ClipboardString(text));
    /// <summary>A text item with metadata (GPUI: new_string_with_metadata).</summary>
    public static ClipboardItem FromStringWithMetadata(string text, string metadata) => new(new ClipboardString(text, metadata));
    /// <summary>A text item whose metadata is <paramref name="metadata"/> as JSON (GPUI: new_string_with_json_metadata).</summary>
    public static ClipboardItem FromStringWithJsonMetadata<T>(string text, T metadata, JsonTypeInfo<T> typeInfo) =>
        new(new ClipboardString(text).WithJsonMetadata(metadata, typeInfo));
    /// <summary>An image item (GPUI: new_image).</summary>
    public static ClipboardItem FromImage(ClipboardImage image) => new(image);
    /// <summary>A file-paths item.</summary>
    public static ClipboardItem FromPaths(IReadOnlyList<string> paths) => new(new ClipboardExternalPaths(paths));

    /// <summary>All string entries' text joined; when there is none, the external paths joined; null when that is empty too (GPUI:
    /// ClipboardItem::text — like upstream, an item holding only an empty string has no text).</summary>
    public string? Text => JoinedText();

    string? JoinedText()
    {
        var sb = new StringBuilder();
        foreach (var e in _entries) if (e is ClipboardString s) sb.Append(s.Text);
        if (sb.Length == 0)
            foreach (var e in _entries) if (e is ClipboardExternalPaths p) foreach (var path in p.Paths.Paths) sb.Append(path);
        return sb.Length > 0 ? sb.ToString() : null;
    }

    /// <summary>The metadata when the item is exactly one string entry, else null (GPUI: ClipboardItem::metadata).</summary>
    public string? Metadata => _entries is [ClipboardString s] ? s.Metadata : null;

    /// <summary>The first image entry, or null.</summary>
    public ClipboardImage? Image => _entries.OfType<ClipboardImage>().FirstOrDefault();

    /// <summary>The paths of the first external-paths entry, or null.</summary>
    public IReadOnlyList<string>? Paths => _entries.OfType<ClipboardExternalPaths>().FirstOrDefault()?.Paths.Paths;

    /// <summary>The single string a platform writes for this item when it is not exactly one image or path entry: string entries
    /// joined, the first metadata kept (GPUI's macOS pasteboard write for several entries). Null when the item has no string entry.</summary>
    public ClipboardString? CombinedString()
    {
        if (_entries is [ClipboardString only]) return only;
        StringBuilder? sb = null; string? metadata = null;
        foreach (var e in _entries)
        {
            if (e is not ClipboardString s) continue;
            (sb ??= new()).Append(s.Text);
            metadata ??= s.Metadata;
        }
        return sb is null ? null : new ClipboardString(sb.ToString(), metadata);
    }

    /// <summary>A text item.</summary>
    public static implicit operator ClipboardItem(string text) => FromString(text);

    /// <inheritdoc/>
    public bool Equals(ClipboardItem? other) => other is not null && _entries.AsSpan().SequenceEqual(other._entries);
    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is ClipboardItem o && Equals(o);
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var e in _entries) h.Add(e);
        return h.ToHashCode();
    }
    /// <summary>Value equality.</summary>
    public static bool operator ==(ClipboardItem? a, ClipboardItem? b) => a is null ? b is null : a.Equals(b);
    /// <summary>Value inequality.</summary>
    public static bool operator !=(ClipboardItem? a, ClipboardItem? b) => !(a == b);

    /// <inheritdoc/>
    public override string ToString() => "ClipboardItem[" + string.Join(", ", _entries.Select(e => e switch
    {
        ClipboardString s => s.Metadata is null ? $"String({s.Text.Length} chars)" : $"String({s.Text.Length} chars, metadata)",
        ClipboardImage i => $"Image({i.Format}, {i.Bytes.Length} bytes)",
        ClipboardExternalPaths p => $"Paths({p.Paths.Paths.Count})",
        _ => e.GetType().Name,
    })) + "]";
}

/// <summary>Why an asynchronous clipboard read failed (GPUI: ClipboardReadError).</summary>
public enum ClipboardReadError
{
    /** <summary>The clipboard is not available in this context.</summary> */ Unavailable,
    /** <summary>The platform or the user refused access.</summary> */ Denied,
    /** <summary>The contents could not be turned into a <see cref="ClipboardItem"/>.</summary> */ UnsupportedContent,
}

/// <summary>The failure of <see cref="App.ReadFromClipboardAsync"/> (GPUI: Err(ClipboardReadError)). <see cref="ClipboardReadException.Error"/> says which
/// kind it is; the message is for people, not for matching.</summary>
public sealed class ClipboardReadException : Exception
{
    /// <summary>Creates the exception for <paramref name="error"/>; <paramref name="detail"/> is the platform's reason for Denied.</summary>
    public ClipboardReadException(ClipboardReadError error, string? detail = null) : base(error switch
    {
        ClipboardReadError.Unavailable => "no clipboard is available to read from",
        ClipboardReadError.Denied => "the platform refused to let the app read the clipboard: " + (detail ?? ""),
        _ => "the clipboard holds data that cannot be turned into a ClipboardItem",
    })
    { Error = error; Detail = detail; }

    /// <summary>The kind of failure.</summary>
    public ClipboardReadError Error { get; }
    /// <summary>The platform's reason (Denied), or null.</summary>
    public string? Detail { get; }
}
