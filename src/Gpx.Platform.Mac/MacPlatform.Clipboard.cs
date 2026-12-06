using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// SS6 clipboard parity (lane M2): typed pasteboard items on the clipboard and the Find pasteboard (upstream gpui_macos platform.rs
// read_from_clipboard / write_to_clipboard / read_from_find_pasteboard / write_to_find_pasteboard + pasteboard.rs). Original code.
public sealed unsafe partial class MacPlatform
{
    // NSPasteboard selection is process-wide in the shim, like the pasteboards themselves.
    static string? s_pasteboardName, s_findPasteboardName;

    static string? NonEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>The private named pasteboard the clipboard uses, or null for the general pasteboard.</summary>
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

    /// <summary>Tests: switches both pasteboards to private named ones (both names required, so a test can never fall back to the
    /// user's general or Find pasteboard). The previous private pasteboards are released.</summary>
    internal static void UsePrivatePasteboards(string clipboard, string find)
    {
        if (NonEmpty(clipboard) is null || NonEmpty(find) is null) throw new ArgumentException("private pasteboard names must not be empty");
        UseClipboardPasteboard(clipboard);
        UseFindPasteboard(find);
    }

    /// <summary>Tests: releases the private pasteboards (contents dropped) and returns to the general / system Find pasteboard.</summary>
    internal static void ReleasePrivatePasteboards()
    {
        N.gpx_clipboard_release();   // releases both private pasteboards
        s_pasteboardName = null; s_findPasteboardName = null;
    }

    /// <inheritdoc/>
    public ClipboardItem? ReadFromClipboard() => MacPasteboard.Read(MacPasteboard.Clipboard);
    /// <inheritdoc/>
    public void WriteToClipboard(ClipboardItem item) => MacPasteboard.Write(MacPasteboard.Clipboard, item);
    /// <summary>The macOS clipboard is synchronous: a completed task with <see cref="ReadFromClipboard"/> (as upstream's default).</summary>
    public Task<ClipboardItem?> ReadFromClipboardAsync()
    {
        try { return Task.FromResult(ReadFromClipboard()); }
        catch (Exception e) { return Task.FromException<ClipboardItem?>(e); }
    }
    /// <inheritdoc/>
    public ClipboardItem? ReadFromFindPasteboard() => MacPasteboard.Read(MacPasteboard.Find);
    /// <inheritdoc/>
    public void WriteToFindPasteboard(ClipboardItem item) => MacPasteboard.Write(MacPasteboard.Find, item);

    // ---- test hooks (private pasteboards only)
    static int Which(bool find) => find ? MacPasteboard.Find : MacPasteboard.Clipboard;
    static void RequirePrivate(bool find)
    {
        if (N.gpx_pasteboard_is_private(Which(find)) == 0)
            throw new InvalidOperationException("pasteboard test hooks need a private named pasteboard (UsePrivatePasteboards / GPX_PASTEBOARD_NAME)");
    }
    /// <summary>Tests: the pasteboard's types (UTIs), in the order AppKit reports them.</summary>
    internal static IReadOnlyList<string> PasteboardTypes(bool find = false) => MacPasteboard.Types(Which(find));
    /// <summary>Tests: raw bytes stored for a type, or null.</summary>
    internal static byte[]? PasteboardData(string type, bool find = false) => MacPasteboard.Data(Which(find), type);
    /// <summary>Tests: NSPasteboard.changeCount.</summary>
    internal static long PasteboardChangeCount(bool find = false) => N.gpx_pasteboard_change_count(Which(find));
    /// <summary>Tests: what another app does — clears the private pasteboard and writes raw data for one type.</summary>
    internal static void SimulateForeignWrite(string type, ReadOnlySpan<byte> bytes, bool find = false)
    {
        RequirePrivate(find);
        N.gpx_pasteboard_clear(Which(find));
        MacPasteboard.SetData(Which(find), type, bytes);
    }
    /// <summary>Tests: adds raw data for one type without clearing (e.g. a stale metadata hash).</summary>
    internal static void SimulateForeignAdd(string type, ReadOnlySpan<byte> bytes, bool find = false)
    {
        RequirePrivate(find);
        MacPasteboard.SetData(Which(find), type, bytes);
    }
    /// <summary>Tests: a Finder-style file copy (file URLs, the filenames list and the paths as text) to the private pasteboard.</summary>
    internal static void SimulateFileCopy(IReadOnlyList<string> paths, bool find = false)
    {
        RequirePrivate(find);
        MacPasteboard.WritePaths(Which(find), paths);
    }
}
