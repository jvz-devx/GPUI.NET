// Linux entry point for the Workbench sample.
// Uses the shared Workbench composition ("secondary-" = ctrl on Linux).
// --evidence <dir> (or GPX_EVIDENCE=1 + GPX_EVIDENCE_DIR) records what this run actually got
// (LinuxEvidence.cs) and exits by itself; it sends no synthetic input. GPX_NO_ACTIVATE=1 opens the window without asking for focus.
using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;
using Gpx.Renderer.Wgpu;

namespace WorkbenchExample;

[SupportedOSPlatform("linux")]
public static class Program
{
    public static int Main(string[] args)
    {
        LinuxEvidence ev;
        try { ev = new LinuxEvidence(args); }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[evidence] FATAL LinuxEvidence(): {error}");
            return LinuxEvidence.FatalExitCode;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ev.Fatal("unhandled exception", e.ExceptionObject as Exception);
        try
        {
            // wgpu (Vulkan) when it initialises; the labelled software-x11 fallback otherwise. GPX_RENDERER=software forces the CPU path.
            Renderers.Register(new WgpuRendererFactory());
            LinuxPlatform platform;
            try { platform = new LinuxPlatform(); }
            catch (Exception e) { ev.Fatal("LinuxPlatform()", e); return ev.Finish("platform failed"); }
            using var ownedPlatform = platform;
            ev.Platform(platform);

            Application.New(platform).Run(cx =>
            {
                Window? window = null;
                var (handle, state) = WorkbenchApp.OpenWorkbench(cx, $"Gpx Workbench ({platform.Name})", () => window?.RendererInfo);
                window = handle.Window;
                if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
                if (ev.Enabled) LinuxEvidence.Start(ev, cx, handle, state);
                else if (WorkbenchPerf.Requested)
                {
                    Gpx.Examples.PerfProbe.Injector = input => Gpx.Platform.Linux.Testing.LinuxWindowSimulation.DispatchSyntheticInput(window!, input);
                    WorkbenchPerf.Start(cx, handle, state);
                }
            });
        }
        catch (Exception e) { ev.Fatal("Main", e); }
        return ev.Finish("app exited");
    }
}
