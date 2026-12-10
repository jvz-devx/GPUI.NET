// Windows entry point of the shared Workbench ("secondary-" = ctrl). --self-test / GPX_SELFTEST=1 runs WorkbenchAutomation and
// exits 0 only when every non-informational check passed. [STAThread]: OLE drag and drop needs an STA UI thread (AOT honours it).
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
            // wgpu (DX12) as on the Mac; GPX_RENDERER=software or a failing factory gives the labelled software-gdi fallback.
            Renderers.Register(new WgpuRendererFactory());
            diag.Log("renderer factory registered: wgpu; GPX_RENDERER=" + (Renderers.EnvironmentOverride ?? "-"));
            WindowsPlatform platform;
            try { platform = new WindowsPlatform(); }
            catch (Exception e) { diag.Fatal("WindowsPlatform()", e); return diag.ExitCode; }
            diag.Platform(platform);

            Application.New(platform).Run(cx =>
            {
                Window? window = null;
                var (handle, state) = WorkbenchApp.OpenWorkbench(cx, "Gpx Workbench", () => window?.RendererInfo);
                window = handle.Window;
                diag.Attach(cx, window);
                if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
                if (diag.Smoke) WorkbenchAutomation.Start(diag, cx, handle, state);
                else if (WorkbenchPerf.Requested) WorkbenchPerf.Start(cx, handle, state);
            });
        }
        catch (Exception e) { diag.Fatal("Main", e); return diag.ExitCode; }
        diag.Finish("app exited");
        return diag.ExitCode;
    }
}
