// Lane C2: the Win32 timer that drives RendererSwitcher.Poll while a window waits to switch back to wgpu (WM_TIMER is dispatched by the
// window's message loop, never from inside Draw).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Rendering;

[SupportedOSPlatform("windows")]
internal static partial class SwitchBackTimer
{
    /// <summary>WM_TIMER.</summary>
    public const uint WM_TIMER = 0x0113;
    /// <summary>The timer id on the window (any value unique per window; "GPXS").</summary>
    public const nuint TimerId = 0x47505853;

    /// <summary>Starts (interval &gt; 0) or stops the window's switch-back poll timer.</summary>
    public static void Set(nint hwnd, TimeSpan interval)
    {
        if (hwnd == 0) return;
        if (interval > TimeSpan.Zero) SetTimer(hwnd, TimerId, (uint)Math.Clamp(interval.TotalMilliseconds, 10, int.MaxValue), 0);
        else KillTimer(hwnd, TimerId);
    }

    [LibraryImport("user32.dll")] private static partial nuint SetTimer(nint hwnd, nuint id, uint elapseMs, nint timerProc);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool KillTimer(nint hwnd, nuint id);
}
