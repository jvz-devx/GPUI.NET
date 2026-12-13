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
    /// works.
    /// <para>When the platform cannot start (no display to connect to, a missing native library, or an OS or CPU without a Gpx desktop
    /// backend), it writes the reason to standard error and ends the process with exit code 1 instead of letting the exception
    /// abort it. Call <see cref="CreatePlatform"/> yourself to handle that case in code.</para></summary>
    /// <param name="onFinishLaunching">Called on the main thread once the run loop started: open the first window here.</param>
    public static void Run(Action<App> onFinishLaunching)
    {
        ArgumentNullException.ThrowIfNull(onFinishLaunching);
        var platform = CreatePlatformOrReport(CreatePlatform, Console.Error);
        if (platform is null) { Environment.Exit(1); return; }
        try { Application.New(platform).Run(onFinishLaunching); }
        finally { (platform as IDisposable)?.Dispose(); }
    }

    /// <summary>Calls <paramref name="create"/>; when it fails the way a platform does that cannot start here (no display, a missing
    /// native library, an unsupported OS or CPU), writes the exception's message to <paramref name="error"/> and returns null. Other
    /// exceptions are bugs and propagate with their stack.</summary>
    internal static IPlatform? CreatePlatformOrReport(Func<IPlatform> create, TextWriter error)
    {
        try { return create(); }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException or DllNotFoundException)
        {
            error.WriteLine(e.Message);
            return null;
        }
    }

    /// <summary>Registers the wgpu renderer and creates this OS's platform: <c>WindowsPlatform</c>, <c>MacPlatform</c> or
    /// <c>LinuxPlatform</c>. Pass it to <c>Application.New</c>, and dispose it after <c>Run</c> returns when it is
    /// <see cref="IDisposable"/> (the Linux platform is). Windows draw with the platform's built-in GPU renderer where
    /// available (Metal on macOS, Direct3D 11 on Windows when a hardware device exists), falling back to wgpu (Metal,
    /// Direct3D 12, Vulkan) and then software rendering; on Linux, wgpu comes first.
    /// <c>GPX_RENDERER</c> overrides the choice.</summary>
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
