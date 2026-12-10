using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>One WindowsPlatform (one UI thread, one window class, one message-only window) and one Gpx Application over it,
/// shared by every Windows test group in this process.</summary>
#pragma warning disable CA1416 // only touched from Windows-only test bodies
static class Shared
{
    static WindowsPlatform? s_platform;
    static Application? s_app;
    public static WindowsPlatform Platform => s_platform ??= new WindowsPlatform();
    /// <summary>The shared app keeps running when a test closes its last window: QuitMode.Explicit, as upstream's own platform tests do
    /// (gpui_linux platform.rs tests use with_quit_mode(QuitMode::Explicit)); Default would quit on Windows.</summary>
    public static Application Application => s_app ??= NewApp();

    static Application NewApp()
    {
        var app = Application.New(Platform);
        app.App.SetQuitMode(QuitMode.Explicit);
        return app;
    }

    /// <summary>GPX_RENDERER when it forces a renderer other than wgpu (e.g. "software" in the CPU lane), else null. Tests that assert a
    /// wgpu window skip under it with <see cref="ForcedRendererSkipReason"/>.</summary>
    public static string? NonWgpuRendererForced =>
        Gpx.Renderers.EnvironmentOverride is { } o && o.ToLowerInvariant() is not ("auto" or "wgpu") ? o : null;

    public static string ForcedRendererSkipReason =>
        $"GPX_RENDERER={NonWgpuRendererForced} forces a non-wgpu renderer for every window; this test needs the wgpu window path (run it in the default lane)";

    /// <summary>Clears GPX_RENDERER until disposed (restores the previous value), for a test that must see the window's own renderer choice.</summary>
    public static IDisposable WithoutRendererOverride()
    {
        var previous = Environment.GetEnvironmentVariable("GPX_RENDERER");
        Environment.SetEnvironmentVariable("GPX_RENDERER", null);
        return new Restore(() => Environment.SetEnvironmentVariable("GPX_RENDERER", previous));
    }

    sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    /// <summary>Drains posted dispatcher work and window messages a few times (deferred effects post more work).</summary>
    public static void Pump(int rounds = 4) { for (int i = 0; i < rounds; i++) Platform.PumpMessages(); }

    /// <summary>Registers body as a test on Windows and as a skip with reason elsewhere, under the same id, so Windows-only tests
    /// still list (as skips) on the Linux PR lane.</summary>
    public static void WindowsOnly(this TestRegistry t, string name, string reason, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, reason);
    }

    /// <summary>Registers body only where a window starts on wgpu: Windows, an interactive desktop, no forced non-wgpu renderer.</summary>
    public static void WgpuDesktop(this TestRegistry t, string name, Action body)
    {
        if (!OperatingSystem.IsWindows()) t.Skip(name, "Windows only (HWND surface, DXGI)");
        else if (!WindowsEnvironment.WindowStationVisible) t.Skip(name, "no interactive desktop: windows start on software-gdi (W2 preflight)");
        else if (NonWgpuRendererForced is not null) t.Skip(name, ForcedRendererSkipReason);
        else t.Test(name, body);
    }
}
#pragma warning restore CA1416
