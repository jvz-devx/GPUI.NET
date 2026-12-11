// Avalonia entry point for the comparison app. Renderer lists are Avalonia's documented defaults minus the Software fallback,
// so a GPU initialisation failure stops the run instead of measuring CPU rendering by accident.
using Avalonia;
using Compare;

namespace CompareAvalonia;

public static class Program
{
    public static string Backend { get; private set; } = "default";

    [STAThread]
    public static int Main(string[] args)
    {
        Bench.Mark("MAIN", "\"framework\":\"avalonia\"");
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Glx] })
            .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.AngleEgl] })
            .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Metal] });
        Backend = OperatingSystem.IsLinux() ? "x11-glx" : OperatingSystem.IsWindows() ? "win32-angle" : "native-metal";
#if CMP_WAYLAND
        if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("CMP_AVALONIA_WAYLAND") == "1")
        {
            builder = builder.UseWayland();
            Backend = "wayland-egl";
        }
#endif
        return builder.StartWithClassicDesktopLifetime(args);
    }
}
