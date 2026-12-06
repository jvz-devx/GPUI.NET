using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace ListsExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // wgpu is the default renderer once registered; GPX_RENDERER=metal picks the built-in Metal renderer.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("Lists", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Lists", Bounds = new Bounds(120, 80, 1000, 700) },
                (window, cx) => cx.New<ListsView>(_ => new ListsView()));
            var native = platform.Windows[^1];
            if (selfTest is not null) ListsSelfTest.Run(selfTest, cx, handle, native);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
