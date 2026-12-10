using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Testing;

/// <summary>Injects synthetic input into a window opened by <see cref="WindowsPlatform"/> and reads its frame metrics, for tests and
/// diagnostics. Every method throws <see cref="ArgumentException"/> for a window another platform opened.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsWindowSimulation
{
    static WindowsWindow Win(Gpx.Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return Win(window.PlatformWindow);
    }
    static WindowsWindow Win(IPlatformWindow window) =>
        window as WindowsWindow ?? throw new ArgumentException("The window was not opened by WindowsPlatform.", nameof(window));

    /// <summary>Reads the number of draws and the client size in device pixels.</summary>
    /// <exception cref="ArgumentException">The window was not opened by <see cref="WindowsPlatform"/>.</exception>
    public static (long DrawCount, IntSize DevicePixelSize) GetFrameMetrics(Gpx.Window window)
    {
        var w = Win(window);
        return (w.DrawCount, w.DevicePixelSize);
    }

    /// <summary>Returns the window's HWND, for in-process native clients such as UI Automation.</summary>
    /// <exception cref="ArgumentException">The window was not opened by <see cref="WindowsPlatform"/>.</exception>
    public static nint GetHwnd(Gpx.Window window) => Win(window).Hwnd;

    /// <summary>Why the window runs on a CPU fallback renderer instead of the requested GPU renderer, or null when it does not.</summary>
    /// <exception cref="ArgumentException">The window was not opened by <see cref="WindowsPlatform"/>.</exception>
    public static string? GetRendererFallbackReason(Gpx.Window window) => Win(window).FallbackReason;

    /// <summary>Sends a synthetic mouse click.</summary>
    public static void SimulateClick(this Gpx.Window window, Point logical) =>
        Win(window).SimulateClick(logical);

    /// <summary>Sends a synthetic virtual keystroke with a scoped modifier override.</summary>
    public static void SimulateVirtualKey(this Gpx.Window window, int vk, char? typedChar = null, Modifiers? modifiers = null)
    {
        var w = Win(window);
        var previous = w.SimulatedModifiers;
        w.SimulatedModifiers = modifiers;
        try { w.SimulateVirtualKey(vk, typedChar); }
        finally { w.SimulatedModifiers = previous; }
    }

    /// <summary>Inserts synthetic text.</summary>
    public static void SimulateText(this Gpx.Window window, string text) =>
        Win(window).SimulateText(text);

    /// <summary>Sends a synthetic IME composition update.</summary>
    public static void SimulateImeComposition(this Gpx.Window window, string composing, int cursor) =>
        Win(window).SimulateImeComposition(composing, cursor);

    /// <summary>Sends a synthetic IME commit.</summary>
    public static void SimulateImeCommit(this Gpx.Window window, string text) =>
        Win(window).SimulateImeCommit(text);
}
