using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Typed clipboard and Find pasteboard items, as upstream gpui_macos platform.rs + pasteboard.rs. Original code.
public sealed unsafe partial class MacPlatform
{
    // NSPasteboard selection is process-wide in the shim, like the pasteboards themselves.
    static string? s_pasteboardName, s_findPasteboardName;

    static string? NonEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>The private named pasteboard the clipboard uses, or null for the general one.</summary>
    public static string? PasteboardName => s_pasteboardName;
    /// <summary>The private named pasteboard the Find pasteboard calls use, or null for the system Find pasteboard.</summary>
    public static string? FindPasteboardName => s_findPasteboardName;

    static void UseClipboardPasteboard(string? name)
    {
        s_pasteboardName = NonEmpty(name);
        var n = s_pasteboardName ?? "";
        fixed (char* p = n) N.gpx_clipboard_use_named(s_pasteboardName is null ? null : p, n.Length);
    }

    static void UseFindPasteboard(string? name)
    {
        s_findPasteboardName = NonEmpty(name);
        var n = s_findPasteboardName ?? "";
        fixed (char* p = n) N.gpx_find_pasteboard_use_named(s_findPasteboardName is null ? null : p, n.Length);
    }

    /// <summary>Both names required, so a test can never fall back to the user's pasteboards.</summary>
    internal static void UsePrivatePasteboards(string clipboard, string find)
    {
        if (NonEmpty(clipboard) is null || NonEmpty(find) is null) throw new ArgumentException("private pasteboard names must not be empty");
        UseClipboardPasteboard(clipboard);
        UseFindPasteboard(find);
    }

    internal static void ReleasePrivatePasteboards()
    {
        N.gpx_clipboard_release();   // releases both private pasteboards
        s_pasteboardName = null; s_findPasteboardName = null;
    }

    internal ClipboardItem? ReadFromClipboard() => MacPasteboard.Read(MacPasteboard.Clipboard);
    internal void WriteToClipboard(ClipboardItem item) => MacPasteboard.Write(MacPasteboard.Clipboard, item);
    // The macOS clipboard is synchronous (as upstream's default).
    internal Task<ClipboardItem?> ReadFromClipboardAsync()
    {
        try { return Task.FromResult(ReadFromClipboard()); }
        catch (Exception e) { return Task.FromException<ClipboardItem?>(e); }
    }
    internal ClipboardItem? ReadFromFindPasteboard() => MacPasteboard.Read(MacPasteboard.Find);
    internal void WriteToFindPasteboard(ClipboardItem item) => MacPasteboard.Write(MacPasteboard.Find, item);

    // Test hooks work on private pasteboards only.
    static int Which(bool find) => find ? MacPasteboard.Find : MacPasteboard.Clipboard;
    static void RequirePrivate(bool find)
    {
        if (N.gpx_pasteboard_is_private(Which(find)) == 0)
            throw new InvalidOperationException("pasteboard test hooks need a private named pasteboard (UsePrivatePasteboards / GPX_PASTEBOARD_NAME)");
    }
    /// <summary>UTIs in the order AppKit reports them.</summary>
    internal static IReadOnlyList<string> PasteboardTypes(bool find = false) => MacPasteboard.Types(Which(find));
    internal static long PasteboardChangeCount(bool find = false) => N.gpx_pasteboard_change_count(Which(find));
    internal static void SimulateForeignWrite(string type, ReadOnlySpan<byte> bytes, bool find = false)
    {
        RequirePrivate(find);
        N.gpx_pasteboard_clear(Which(find));
        MacPasteboard.SetData(Which(find), type, bytes);
    }
    internal static void SimulateForeignAdd(string type, ReadOnlySpan<byte> bytes, bool find = false)
    {
        RequirePrivate(find);
        MacPasteboard.SetData(Which(find), type, bytes);
    }
    /// <summary>Finder-style: file URLs, the filenames list and the paths as text.</summary>
    internal static void SimulateFileCopy(IReadOnlyList<string> paths, bool find = false)
    {
        RequirePrivate(find);
        MacPasteboard.WritePaths(Which(find), paths);
    }
}
