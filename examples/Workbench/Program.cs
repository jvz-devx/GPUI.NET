using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace WorkbenchExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // With wgpu registered windows use it; GPX_RENDERER=metal picks the built-in Metal renderer instead.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("Workbench", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            Window? native = null;
            var (handle, state) = WorkbenchApp.OpenWorkbench(cx, "Gpx Workbench", () => native?.RendererInfo);
            native = handle.Window;

            if (selfTest is not null) WorkbenchSelfTest.Run(selfTest, cx, state, handle, native);
            else if (WorkbenchPerf.Requested) WorkbenchPerf.Start(cx, handle, state);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
