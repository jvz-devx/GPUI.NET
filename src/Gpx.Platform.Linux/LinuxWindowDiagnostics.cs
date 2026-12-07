using System.Runtime.Versioning;
using Gpx.Platform.Linux.Wayland.Windowing;

namespace Gpx.Platform.Linux;

/// <summary>In-process diagnostics for a window opened by <see cref="LinuxPlatform"/>. Call on the window's UI thread.</summary>
[SupportedOSPlatform("linux")]
public static class LinuxWindowDiagnostics
{
    /// <summary>Reads the number of draws and current renderer size in device pixels.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static (long DrawCount, IntSize DevicePixelSize) GetFrameMetrics(IPlatformWindow window) => window switch
    {
        X11Window x11 => (x11.DrawCount, x11.DevicePixelSize),
        WaylandWindow wayland => (wayland.DrawCount, wayland.DevicePixelSize),
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Sends synthetic Gpx input to this window only, without sending events to the desktop or other apps.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static DispatchEventResult DispatchSyntheticInput(IPlatformWindow window, PlatformInput input) => window switch
    {
        X11Window x11 => x11.OnInput?.Invoke(input) ?? DispatchEventResult.Unhandled,
        WaylandWindow wayland => wayland.DispatchInput(input),
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Inserts diagnostic text into the window's focused input handler, if present. Does not use the system IME.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static void InsertSyntheticText(IPlatformWindow window, string text)
    {
        var handler = window switch
        {
            X11Window x11 => x11.InputHandler,
            WaylandWindow wayland => wayland.InputHandler,
            _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
        };
        handler?.ReplaceTextInRange(null, text);
    }
}
