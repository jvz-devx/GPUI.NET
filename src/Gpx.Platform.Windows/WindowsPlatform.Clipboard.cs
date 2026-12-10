// The Win32 clipboard (upstream gpui_windows clipboard.rs, typed items). Writing offers CF_UNICODETEXT (+ metadata formats) and
// each image's own format plus a PNG copy; file paths are not written (as upstream). Reading takes the first text, image (CF_DIB as
// BMP) and CF_HDROP list in placement order. GPX_PASTEBOARD_NAME keeps everything in a process-private store instead (tests).
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsPlatform
{
    static ClipboardItem? s_privateItem;
    static uint s_hashFormat, s_metadataFormat;
    static readonly Dictionary<uint, ImageFormat> s_imageFormats = new();
    static readonly Dictionary<ImageFormat, uint> s_imageFormatIds = new();

    /// <summary>When GPX_PASTEBOARD_NAME is set, the clipboard is private to this process (tests never touch the user's clipboard).</summary>
    public static bool UsesPrivateClipboard => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME"));

    internal string? LastClipboardError { get; private set; } // null after a clean write

    internal string? ReadClipboardText()
    {
        if (UsesPrivateClipboard) return s_privateItem?.CombinedString()?.Text;
        if (!OpenClipboardRetry()) return null;
        try { return User32.IsClipboardFormatAvailable(User32.CF_UNICODETEXT) != 0 ? ReadText() : null; }
        finally { User32.CloseClipboard(); }
    }

    internal void WriteClipboardText(string text) => WriteItem(ClipboardItem.FromString(text));
    void IPlatformBackend.WriteToClipboard(ClipboardItem item) => WriteItem(item); // no entries: empties the clipboard

    ClipboardItem? IPlatformBackend.ReadFromClipboard()
    {
        if (UsesPrivateClipboard) return s_privateItem;
        EnsureFormats();
        if (!OpenClipboardRetry()) { LastClipboardError = "OpenClipboard failed (another process holds the clipboard)"; return null; }
        try
        {
            var entries = new List<ClipboardEntry>(3);
            bool text = false, image = false, files = false;
            uint format = 0;
            while ((format = User32.EnumClipboardFormats(format)) != 0)
            {
                if (!text && format == User32.CF_UNICODETEXT)
                {
                    if (ReadText() is { } s) { entries.Add(new ClipboardString(s, ReadMetadata(s))); text = true; }
                }
                else if (!image && (format == User32.CF_DIB || s_imageFormats.ContainsKey(format)))
                {
                    if (ReadImage(format) is { } i) { entries.Add(i); image = true; }
                }
                else if (!files && format == User32.CF_HDROP)
                {
                    nint h = User32.GetClipboardData(User32.CF_HDROP);
                    if (h != 0) { entries.Add(new ClipboardExternalPaths(Ole.Paths(h))); files = true; }
                }
            }
            return entries.Count == 0 ? null : new ClipboardItem(entries);
        }
        finally { User32.CloseClipboard(); }
    }

    internal void WriteItem(ClipboardItem item)
    {
        if (UsesPrivateClipboard) { s_privateItem = ClipboardCodec.PrivateRoundTrip(item); return; }
        EnsureFormats();
        if (!OpenClipboardRetry()) { LastClipboardError = "OpenClipboard failed (another process holds the clipboard)"; return; }
        string? error = null;
        try
        {
            if (User32.EmptyClipboard() == 0) { error = "EmptyClipboard failed"; return; }
            bool text = false;
            foreach (var e in item.Entries)
            {
                if (e is ClipboardString && !text) { text = true; error ??= WriteText(item.CombinedString()!); }
                else if (e is ClipboardImage i) error ??= WriteImage(i);
            }
        }
        finally
        {
            User32.CloseClipboard();
            LastClipboardError = error;
            if (error is not null) ReportException("write_to_clipboard", new InvalidOperationException(error));
        }
    }

    static void EnsureFormats()
    {
        if (s_hashFormat != 0) return;
        foreach (var f in new[] { ImageFormat.Png, ImageFormat.Gif, ImageFormat.Jpeg, ImageFormat.Svg })
        {
            uint id = RegisterFormat(ClipboardCodec.NativeFormatName(f)!);
            if (id == 0) continue;
            s_imageFormats[id] = f;
            s_imageFormatIds[f] = id;
        }
        s_metadataFormat = RegisterFormat(ClipboardCodec.MetadataFormatName);
        s_hashFormat = RegisterFormat(ClipboardCodec.HashFormatName);
    }

    internal static uint RegisterFormat(string name) { fixed (char* n = name) return User32.RegisterClipboardFormatW(n); }

    static string? WriteText(ClipboardString s)
    {
        var normalized = ClipboardCodec.NormalizedText(s.Text);
        var wire = ClipboardCodec.WireText(s.Text);
        fixed (char* p = wire) if (!SetBytes(User32.CF_UNICODETEXT, new ReadOnlySpan<byte>(p, wire.Length * 2))) return "SetClipboardData(CF_UNICODETEXT) failed";
        if (s.Metadata is null) return null;
        if (!SetBytes(s_hashFormat, ClipboardCodec.HashBlock(normalized))) return "SetClipboardData(text hash) failed";
        var meta = (s.Metadata + "\0").ToCharArray();
        fixed (char* p = meta) if (!SetBytes(s_metadataFormat, new ReadOnlySpan<byte>(p, meta.Length * 2))) return "SetClipboardData(metadata) failed";
        return null;
    }

    static string? WriteImage(ClipboardImage image)
    {
        string? error = null;
        if (s_imageFormatIds.TryGetValue(image.Format, out uint native) && !SetBytes(native, image.Bytes))
            error = $"SetClipboardData({ClipboardCodec.NativeFormatName(image.Format)}) failed";
        if (!ClipboardCodec.NeedsPngCopy(image.Format)) return error;
        // The PNG copy every image reader understands (upstream converts with the image crate; Gpx decodes with WIC).
        var decoded = Imaging.WicImageDecoder.Decode(image.Bytes);
        if (decoded is null) return error ?? $"no PNG copy: WIC could not decode the {image.Format} image";
        if (!SetBytes(s_imageFormatIds[ImageFormat.Png], ClipboardCodec.EncodePng(decoded.First))) return error ?? "SetClipboardData(PNG copy) failed";
        return error;
    }

    static bool SetBytes(uint format, ReadOnlySpan<byte> data)
    {
        if (format == 0) return false;
        nint h = Kernel32.GlobalAlloc(Kernel32.GMEM_MOVEABLE, (nuint)Math.Max(data.Length, 1));
        if (h == 0) return false;
        var p = Kernel32.GlobalLock(h);
        if (p == null) { Kernel32.GlobalFree(h); return false; }
        data.CopyTo(new Span<byte>(p, data.Length));
        Kernel32.GlobalUnlock(h);
        if (User32.SetClipboardData(format, h) != 0) return true; // the system owns h now
        Kernel32.GlobalFree(h);
        return false;
    }

    // GlobalSize-bounded bytes of a format, or null; the clipboard must be open.
    internal static byte[]? ReadBytes(uint format)
    {
        nint h = User32.GetClipboardData(format);
        if (h == 0) return null;
        nuint size = Kernel32.GlobalSize(h);
        var p = Kernel32.GlobalLock(h);
        if (p == null) return null;
        try { return new ReadOnlySpan<byte>(p, (int)size).ToArray(); }
        finally { Kernel32.GlobalUnlock(h); }
    }

    static string? ReadText() => WireText(ReadBytes(User32.CF_UNICODETEXT));

    static string? ReadMetadata(string text) => s_hashFormat == 0 || ReadBytes(s_hashFormat) is not { } hash
        || !ClipboardCodec.HashMatches(hash, text) ? null : WireText(ReadBytes(s_metadataFormat));

    static string? WireText(byte[]? b) => b is null ? null
        : ClipboardCodec.ReadWireText(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(b.AsSpan(0, b.Length & ~1)));

    static ClipboardImage? ReadImage(uint format)
    {
        if (ReadBytes(format) is not { } bytes) return null;
        if (format == User32.CF_DIB) return ClipboardCodec.DibToBmp(bytes) is { } bmp ? new ClipboardImage(ImageFormat.Bmp, bmp) : null;
        return new ClipboardImage(s_imageFormats[format], bytes);
    }

    bool OpenClipboardRetry()
    {
        for (int i = 0; i < 5; i++)
        {
            if (User32.OpenClipboard(_dispatcher.MessageWindow) != 0) return true;
            Thread.Sleep(5);
        }
        return false;
    }
}
