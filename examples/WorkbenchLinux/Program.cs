// WorkbenchLinux (lane LX1): Linux entry point for the Workbench sample (see WorkbenchLinux.csproj for provenance).
// Mirrors examples/Workbench/Program.cs with LinuxPlatform instead of MacPlatform. Key bindings come from WorkbenchKeys ("secondary-":
// ctrl on Linux), labels from the keymap. --evidence <dir> (or GPX_EVIDENCE=1 + GPX_EVIDENCE_DIR) records what this run actually got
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
        var ev = new LinuxEvidence(args);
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
                cx.BindKeys(WorkbenchKeys.Bindings());

                var state = cx.New<WorkbenchState>(() => new WorkbenchState());
                IPlatformWindow? native = null;
                string RendererLabel()
                {
                    if (native is null) return "";
                    var ri = native.RendererInfo;
                    return $"{ri.Renderer} · {ri.Backend} · {ri.Adapter}";
                }

                var handle = cx.OpenWindow(
                    new WindowOptions { Title = $"Gpx Workbench ({platform.Name})", Bounds = new Bounds(80, 60, 1280, 820), BackgroundColor = Gpx.Styling.Theme.Light.Colors.Surface },
                    (window, cx) => cx.New<WorkbenchView>(c => new WorkbenchView(state, RendererLabel, window, c)));
                native = platform.LastOpenedPlatformWindow!;
                if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
                if (ev.Enabled) LinuxEvidence.Start(ev, cx, handle, state, native);
            });
        }
        catch (Exception e) { ev.Fatal("Main", e); }
        return ev.Finish("app exited");
    }
}
