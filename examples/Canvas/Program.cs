using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace CanvasExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // wgpu is the default renderer once registered; GPX_RENDERER=metal picks the built-in Metal renderer.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("Canvas", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Canvas", Bounds = new Bounds(160, 90, 940, 800) },
                (window, cx) => cx.New<CanvasView>(_ => new CanvasView()));
            var native = platform.Windows[^1];
            if (selfTest is not null) CanvasSelfTest.Run(selfTest, cx, handle, native);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
