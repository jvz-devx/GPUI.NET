// KitGallery self-test on Windows, Linux and headless. Shared by examples/KitGalleryWin, examples/KitGalleryLinux and
// examples/KitGalleryWin/Headless (linked, not copied). The macOS KitGallery (examples/KitGallery) keeps its own AppKit self-test.
using Gpx;

namespace KitGalleryExample;

interface IKitDriver
{
    string Name { get; }
    // One sentence for the evidence: how input is injected and what that does and does not prove.
    string Injection { get; }
    void Click(Point logical);
    // Keymap form ("tab", "shift-down", "secondary-k"); "secondary" is control here.
    void Keys(string keystrokes);
    // ASCII only in this self-test.
    void Text(string text);
    // True when the clipboard is private to this run (GPX_PASTEBOARD_NAME); otherwise the copy step is skipped (not checked).
    bool PrivateClipboard { get; }
    // Null when this driver has no native accessibility client (the Gpx-level tree is still checked).
    Task<NativeA11ySnapshot?> NativeAccessibility(TimeSpan timeout);
}

// One "ControlType:Name" string per element.
sealed record NativeA11ySnapshot(string Client, IReadOnlyList<string> Items, string? Error, string Json);

// Same host mapping as KeyBinding.
static class KitKeys
{
    public static IEnumerable<Keystroke> Parse(string keystrokes) =>
        keystrokes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Keystroke.Parse);
}
