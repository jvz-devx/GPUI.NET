using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace WorkbenchExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // Register the wgpu renderer (agent W). With it registered, windows use wgpu; GPX_RENDERER=metal picks the built-in
        // Metal renderer instead. Without this line every window uses Metal.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("Workbench", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            MacWindow? native = null;
            var (handle, state) = WorkbenchApp.OpenWorkbench(cx, "Gpx Workbench", () => native?.RendererInfo);
            native = platform.Windows[^1];

            if (selfTest is not null) WorkbenchSelfTest.Run(selfTest, cx, state, handle, native);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
