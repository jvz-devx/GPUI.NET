using System.Buffers.Binary;
using System.Text;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// Typed pasteboard items (lane M2, SS6). Behavior follows upstream gpui_macos pasteboard.rs @7c643f45: reading prefers file paths (with
/// the text as a second entry), then text (UTF-8 "public.utf8-plain-text", metadata only when its stored text hash still matches), then
/// the first image type in <see cref="ImageFormats.All"/> order; writing an empty item clears, one string writes text (+ hash + metadata),
/// one image writes its bytes under its UTI, one path entry writes nothing, several entries write their strings joined. Original code.
/// </summary>
internal static unsafe class MacPasteboard
{
    public const int Clipboard = 0, Find = 1;
    public const string StringType = "public.utf8-plain-text";
    /// <summary>Gpx's private pasteboard types for metadata (upstream uses "zed-text-hash" / "zed-metadata").</summary>
    public const string TextHashType = "gpx-text-hash", MetadataType = "gpx-metadata";
    static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    /// <summary>Uniform type identifier of an image format (upstream UTType mapping).</summary>
    public static string Uti(ImageFormat f) => f switch
    {
        ImageFormat.Png => "public.png",
        ImageFormat.Jpeg => "public.jpeg",
        ImageFormat.Webp => "org.webmproject.webp",
        ImageFormat.Gif => "com.compuserve.gif",
        ImageFormat.Svg => "public.svg-image",
        ImageFormat.Bmp => "com.microsoft.bmp",
        ImageFormat.Tiff => "public.tiff",
        ImageFormat.Ico => "com.microsoft.ico",
        ImageFormat.Pnm => "public.pbm",
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    public static ClipboardItem? Read(int which)
    {
        if (Paths(which) is { Count: > 0 } paths)
        {
            var entries = new List<ClipboardEntry> { new ClipboardExternalPaths(paths) };
            if (ReadString(which) is { } s) entries.Add(s);
            return new ClipboardItem(entries);
        }
        if (ReadString(which) is { } text) return new ClipboardItem(text);
        // Difference: a type whose data is empty is skipped (AppKit offers derived types, e.g. TIFF for any image, that convert to nothing
        // when it cannot decode the source); upstream would return an empty image.
        foreach (var f in ImageFormats.All)
            if (Data(which, Uti(f)) is { Length: > 0 } bytes) return new ClipboardItem(new ClipboardImage(f, bytes));
        return null;
    }

    static ClipboardString? ReadString(int which)
    {
        if (Data(which, StringType) is not { } bytes) return null;
        var text = Encoding.UTF8.GetString(bytes);   // lossy, as upstream
        string? metadata = null;
        if (Data(which, TextHashType) is { Length: 8 } hash && BinaryPrimitives.ReadUInt64BigEndian(hash) == ClipboardString.TextHash(text)
            && Data(which, MetadataType) is { } meta)
        {
            try { metadata = s_strictUtf8.GetString(meta); } catch (DecoderFallbackException) { }
        }
        return new ClipboardString(text, metadata);
    }

    public static void Write(int which, ClipboardItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        switch (item.Entries)
        {
            case []: N.gpx_pasteboard_clear(which); break;
            case [ClipboardString s]: WriteString(which, s); break;
            case [ClipboardImage img]:
                N.gpx_pasteboard_clear(which);
                SetData(which, Uti(img.Format), img.Bytes);
                break;
            case [ClipboardExternalPaths]: break;   // upstream writes nothing for a lone path entry
            default: WriteString(which, item.CombinedString() ?? new ClipboardString("")); break;
        }
    }

    static void WriteString(int which, ClipboardString s)
    {
        N.gpx_pasteboard_clear(which);
        SetData(which, StringType, Encoding.UTF8.GetBytes(s.Text));
        if (s.Metadata is null) return;
        Span<byte> hash = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(hash, ClipboardString.TextHash(s.Text));
        SetData(which, TextHashType, hash);
        SetData(which, MetadataType, Encoding.UTF8.GetBytes(s.Metadata));
    }

    public static byte[]? Data(int which, string type)
    {
        byte* data; int len;
        fixed (char* t = type)
            if (N.gpx_pasteboard_data(which, t, type.Length, &data, &len) == 0) return null;
        try { return new ReadOnlySpan<byte>(data, len).ToArray(); }
        finally { N.gpx_free(data); }
    }

    public static bool SetData(int which, string type, ReadOnlySpan<byte> bytes)
    {
        fixed (char* t = type) fixed (byte* b = bytes)
            return N.gpx_pasteboard_set_data(which, t, type.Length, b, bytes.Length) != 0;
    }

    public static IReadOnlyList<string>? Paths(int which)
    {
        ushort* s; int len;
        if (N.gpx_pasteboard_paths(which, &s, &len) == 0) return null;
        return N.TakeString(s, len).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    public static IReadOnlyList<string> Types(int which)
    {
        ushort* s; int len;
        if (N.gpx_pasteboard_types(which, &s, &len) == 0) return [];
        return N.TakeString(s, len).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    public static bool WritePaths(int which, IReadOnlyList<string> paths)
    {
        var joined = string.Join('\0', paths);
        fixed (char* j = joined) return N.gpx_pasteboard_write_paths(which, j, joined.Length) != 0;
    }
}
