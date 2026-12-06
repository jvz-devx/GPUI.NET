// KitGallery self-test on Windows, Linux and headless (lane X3, K2). Shared by examples/KitGalleryWin, examples/KitGalleryLinux and
// examples/KitGalleryWin/Headless (linked, not copied). The macOS KitGallery (examples/KitGallery) keeps its own AppKit self-test.
using Gpx;

namespace KitGalleryExample;

/// <summary>Window input, frame readback and optional native accessibility for the gallery checks.</summary>
interface IKitDriver
{
    /// <summary>Short id of the driver for evidence.</summary>
    string Name { get; }
    /// <summary>One sentence for the evidence: how input is injected and what that does and does not prove.</summary>
    string Injection { get; }
    /// <summary>The platform window under test.</summary>
    IPlatformWindow Native { get; }
    /// <summary>Left click at a window-logical point (move, press, release).</summary>
    void Click(Point logical);
    /// <summary>Space-separated keystrokes in keymap form ("tab", "shift-down", "secondary-k"); "secondary" is control here.</summary>
    void Keys(string keystrokes);
    /// <summary>Types text as character input (ASCII only in this self-test).</summary>
    void Text(string text);
    /// <summary>True when the app's clipboard is private to this run (GPX_PASTEBOARD_NAME honoured by the backend), so a copy
    /// step cannot touch the user's clipboard. The copy step is skipped (and listed as not checked) otherwise.</summary>
    bool PrivateClipboard { get; }
    /// <summary>Walks the window's native accessibility export with an in-process client, or returns null when this driver has
    /// none (the Gpx-level tree is still checked).</summary>
    Task<NativeA11ySnapshot?> NativeAccessibility(TimeSpan timeout);
}

/// <summary>What a native accessibility client saw: one "ControlType:Name" string per element.</summary>
sealed record NativeA11ySnapshot(string Client, IReadOnlyList<string> Items, string? Error, string Json);

/// <summary>Keystroke text as the drivers read it: uses the same host mapping as KeyBinding.</summary>
static class KitKeys
{
    public static IEnumerable<Keystroke> Parse(string keystrokes) =>
        keystrokes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Keystroke.Parse);
}
