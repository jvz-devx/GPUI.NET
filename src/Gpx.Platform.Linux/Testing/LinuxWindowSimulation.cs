using System.Runtime.Versioning;
using Gpx.Platform.Linux.Wayland.Windowing;

namespace Gpx.Platform.Linux.Testing;

/// <summary>In-process input and diagnostics for a window opened by <see cref="LinuxPlatform"/>. Call on the window's UI thread.</summary>
[SupportedOSPlatform("linux")]
public static class LinuxWindowSimulation
{
    static IPlatformWindow Platform(Gpx.Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window.PlatformWindow;
    }

    /// <summary>Reads the number of draws and current renderer size in device pixels.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static (long DrawCount, IntSize DevicePixelSize) GetFrameMetrics(Gpx.Window window) => GetFrameMetrics(Platform(window));

    /// <summary>True when the window is a Wayland surface, false when it is an X11 window.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static bool IsWayland(Gpx.Window window) => Platform(window) switch
    {
        X11Window => false,
        WaylandWindow => true,
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Returns the Xlib <c>Display*</c> of an X11 window, or 0 on Wayland.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static nint GetX11Display(Gpx.Window window) => Platform(window) switch
    {
        X11Window x11 => x11.Surface.Handle0,
        WaylandWindow => 0,
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Why the window runs on a CPU fallback renderer instead of the requested GPU renderer, or null when it does not.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static string? GetRendererFallbackReason(Gpx.Window window) => Platform(window) switch
    {
        X11Window x11 => x11.FallbackReason,
        WaylandWindow wayland => wayland.FallbackReason,
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Captures the window from the X server. Returns null on Wayland or if readback is unavailable.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static RgbaImage? CaptureFromServer(Gpx.Window window) => CaptureFromServer(Platform(window));

    /// <summary>Sends synthetic Gpx input to this window only, without sending events to the desktop or other apps.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static DispatchEventResult DispatchSyntheticInput(Gpx.Window window, PlatformInput input) => DispatchSyntheticInput(Platform(window), input);

    /// <summary>Inserts diagnostic text into the window's focused input handler, if present. Does not use the system IME.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    public static void InsertSyntheticText(Gpx.Window window, string text) => InsertSyntheticText(Platform(window), text);

    /// <summary>Reads the number of draws and current renderer size in device pixels.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    internal static (long DrawCount, IntSize DevicePixelSize) GetFrameMetrics(IPlatformWindow window) => window switch
    {
        X11Window x11 => (x11.DrawCount, x11.DevicePixelSize),
        WaylandWindow wayland => (wayland.DrawCount, wayland.DevicePixelSize),
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Captures the window from the X server. Returns null on Wayland or if readback is unavailable.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    internal static RgbaImage? CaptureFromServer(IPlatformWindow window) => window switch
    {
        X11Window x11 => x11.CaptureFromServer(),
        WaylandWindow => null,
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Sends synthetic Gpx input to this window only, without sending events to the desktop or other apps.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    internal static DispatchEventResult DispatchSyntheticInput(IPlatformWindow window, PlatformInput input) => window switch
    {
        X11Window x11 => x11.OnInput?.Invoke(input) ?? DispatchEventResult.Unhandled,
        WaylandWindow wayland => wayland.DispatchInput(input),
        _ => throw new ArgumentException("Expected a window opened by LinuxPlatform.", nameof(window)),
    };

    /// <summary>Inserts diagnostic text into the window's focused input handler, if present. Does not use the system IME.</summary>
    /// <exception cref="ArgumentException">The window is not a Linux platform window.</exception>
    internal static void InsertSyntheticText(IPlatformWindow window, string text)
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
