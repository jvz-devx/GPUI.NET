// Windows entry point of the Workbench sample (lane W3; launcher from the settled Windows lead "lane2" plus WV1's [STAThread] and
// WorkbenchKeys, provenance in coord/status/W3.md). Mirrors examples/Workbench/Program.cs with WindowsPlatform instead of MacPlatform:
// the same shared view/state sources and key bindings (WorkbenchKeys: "secondary-" = ctrl on Windows).
// Self-test like the Mac app: GPX_SELFTEST=1 or --self-test (also --diag-smoke / GPX_DIAG_SMOKE=1) runs WorkbenchAutomation unattended,
// writes workbench-diag.json and exits with 0 only when every non-informational check passed (hard watchdog: WorkbenchDiagnostics).
// [STAThread]: OLE drag and drop needs an STA UI thread (lane W2); Native AOT honours it on Main.
using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Windows;
using Gpx.Renderer.Wgpu;

namespace WorkbenchExample;

[SupportedOSPlatform("windows")]
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var diag = new WorkbenchDiagnostics(args);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => diag.Fatal("unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => diag.Exception("unobserved task exception", e.Exception);
        try
        {
            // Same as the Mac app: with the wgpu factory registered, windows use wgpu (DX12 on Windows). GPX_RENDERER=software forces
            // the labelled CPU fallback (software-gdi); a failing wgpu factory also falls back and says why (RendererFallbackReason).
            Renderers.Register(new WgpuRendererFactory());
            diag.Log("renderer factory registered: wgpu; GPX_RENDERER=" + (Renderers.EnvironmentOverride ?? "-"));
            WindowsPlatform platform;
            try { platform = new WindowsPlatform(); }
            catch (Exception e) { diag.Fatal("WindowsPlatform()", e); return diag.ExitCode; }
            diag.Platform(platform);

            Application.New(platform).Run(cx =>
            {
                cx.BindKeys(WorkbenchKeys.Bindings());

                var state = cx.New<WorkbenchState>(() => new WorkbenchState());
                WindowsWindow? native = null;
                string RendererLabel()
                {
                    if (native is null) return "";
                    var ri = native.RendererInfo;
                    return $"{ri.Renderer} · {ri.Backend} · {ri.Adapter}";
                }

                var handle = cx.OpenWindow(
                    new WindowOptions { Title = "Gpx Workbench", Bounds = new Bounds(80, 60, 1280, 820), BackgroundColor = Gpx.Styling.Theme.Light.Colors.Surface },
                    (window, cx) => cx.New<WorkbenchView>(c => new WorkbenchView(state, RendererLabel, window, c)));
                native = platform.LastOpenedWindow!;
                diag.Attach(cx, handle.Window, native);
                if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
                if (diag.Smoke) WorkbenchAutomation.Start(diag, cx, platform, handle, state, native);
            });
        }
        catch (Exception e) { diag.Fatal("Main", e); return diag.ExitCode; }
        diag.Finish("app exited");
        return diag.ExitCode;
    }
}
