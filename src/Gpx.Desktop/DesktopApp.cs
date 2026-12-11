using System.Runtime.InteropServices;
using Gpx.Platform.Linux;
using Gpx.Platform.Mac;
using Gpx.Platform.Windows;
using Gpx.Renderer.Wgpu;

namespace Gpx.Desktop;

/// <summary>Runs a Gpx app on the desktop platform of the OS it starts on: Win32 on Windows, AppKit on macOS, Wayland or X11 on Linux.
/// One project and one <c>Main</c> serve all three: <c>DesktopApp.Run(app =&gt; app.OpenWindow(...))</c>.</summary>
public static class DesktopApp
{
    /// <summary>Creates the platform for this OS (<see cref="CreatePlatform"/>), runs the app on it and disposes the platform after the
    /// app quits. Call it from <c>Main</c> on the main thread. On Windows, mark <c>Main</c> with <c>[STAThread]</c> so OLE drag and drop
    /// works.</summary>
    /// <param name="onFinishLaunching">Called on the main thread once the run loop started: open the first window here.</param>
    /// <exception cref="PlatformNotSupportedException">This OS or CPU has no Gpx desktop backend.</exception>
    public static void Run(Action<App> onFinishLaunching)
    {
        ArgumentNullException.ThrowIfNull(onFinishLaunching);
        var platform = CreatePlatform();
        try { Application.New(platform).Run(onFinishLaunching); }
        finally { (platform as IDisposable)?.Dispose(); }
    }

    /// <summary>Registers the wgpu renderer and creates this OS's platform: <c>WindowsPlatform</c>, <c>MacPlatform</c> or
    /// <c>LinuxPlatform</c>. Pass it to <c>Application.New</c>, and dispose it after <c>Run</c> returns when it is
    /// <see cref="IDisposable"/> (the Linux platform is). Windows draw with wgpu where it starts (Direct3D 12, Metal, Vulkan) and with
    /// the platform's own renderer otherwise; <c>GPX_RENDERER</c> overrides the choice.</summary>
    /// <exception cref="PlatformNotSupportedException">This OS or CPU has no Gpx desktop backend.</exception>
    public static IPlatform CreatePlatform()
    {
        Renderers.Register(new WgpuRendererFactory());
        if (OperatingSystem.IsWindows()) return new WindowsPlatform();
        if (OperatingSystem.IsMacOS())
        {
            var arch = RuntimeInformation.ProcessArchitecture;
            if (arch != Architecture.Arm64) throw new PlatformNotSupportedException(MacArchitectureMessage(arch));
            return new MacPlatform();
        }
        if (OperatingSystem.IsLinux()) return new LinuxPlatform();
        throw new PlatformNotSupportedException(
            $"Gpx has desktop backends for Windows, macOS and Linux; this OS is {RuntimeInformation.OSDescription}.");
    }

    internal static string MacArchitectureMessage(Architecture arch) =>
        $"Gpx.Platform.Mac ships its native shim for Apple silicon (arm64) only, and this process runs as {arch}. " +
        "Run the app with an arm64 .NET SDK, not an x64 one under Rosetta.";
}
