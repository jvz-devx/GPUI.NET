// GPUI.NET clean-consumer app (lane N packaging). packaging/verify-consumer.cs copies this folder into a fresh "dotnet new console"
// project outside the source tree that references ONLY the local Gpx NuGet packages, then builds (JIT), runs, Native AOT publishes and
// runs it again. Self-test modes (exit code 0 only when every check passed; JSON evidence with --out <file>):
//   --self-test --headless   Gpx.Platform.Headless: layout, Kit components, simulated input, CPU-raster pixel probes. Any OS.
//   --self-test              a real window (macOS: background window with GPX_NO_ACTIVATE=1, renderer from GPX_RENDERER=metal|wgpu).
// Without --self-test it opens the window and runs until closed.
using Gpx;

namespace GpxConsumer;

public static class Program
{
    // Match the published template. Windows OLE drag and drop needs an STA UI thread.
    [STAThread]
    public static int Main(string[] args)
    {
        var result = new SelfTestResult(args);
        result.Fact("os", OsName());
        // Native AOT publish output has no managed GpxConsumer.dll next to the executable; a JIT build does. (IsDynamicCodeSupported is
        // no indicator: PublishAot=true turns it off in JIT runs too.)
        result.Fact("nativeAot", !File.Exists(Path.Combine(AppContext.BaseDirectory, "GpxConsumer.dll")));
        result.Fact("isDynamicCodeSupported", System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported);
        result.Fact("gpxAssemblyVersion", typeof(Application).Assembly.GetName().Version?.ToString() ?? "?");
        if (args.Contains("--headless")) return HeadlessSelfTest.Run(result);
        return WindowApp.Run(args, result);
    }

    static string OsName() => OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "other";
}
