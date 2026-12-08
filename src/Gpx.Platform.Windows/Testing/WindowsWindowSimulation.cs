using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Testing;

/// <summary>Injects synthetic input into a window for tests and diagnostics.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsWindowSimulation
{
    /// <summary>Sends a synthetic mouse click.</summary>
    public static void SimulateClick(this WindowsWindow window, Point logical) =>
        window.SimulateClick(logical);

    /// <summary>Sends a synthetic virtual keystroke with a scoped modifier override.</summary>
    public static void SimulateVirtualKey(this WindowsWindow window, int vk, char? typedChar = null, Modifiers? modifiers = null)
    {
        var previous = window.SimulatedModifiers;
        window.SimulatedModifiers = modifiers;
        try { window.SimulateVirtualKey(vk, typedChar); }
        finally { window.SimulatedModifiers = previous; }
    }

    /// <summary>Inserts synthetic text.</summary>
    public static void SimulateText(this WindowsWindow window, string text) =>
        window.SimulateText(text);

    /// <summary>Sends a synthetic IME composition update.</summary>
    public static void SimulateImeComposition(this WindowsWindow window, string composing, int cursor) =>
        window.SimulateImeComposition(composing, cursor);

    /// <summary>Sends a synthetic IME commit.</summary>
    public static void SimulateImeCommit(this WindowsWindow window, string text) =>
        window.SimulateImeCommit(text);
}
