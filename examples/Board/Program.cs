using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace BoardExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // wgpu is the default renderer once registered; GPX_RENDERER=metal picks the built-in Metal renderer.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("Board", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            cx.BindKeys(
                new KeyBinding("secondary-right", new MoveCardRight(), "Board"),
                new KeyBinding("secondary-left", new MoveCardLeft(), "Board"));
            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Board", Bounds = new Bounds(160, 120, 820, 560) },
                (window, cx) => cx.New<BoardView>(c => new BoardView(window, c)));
            var native = platform.Windows[^1];
            if (selfTest is not null) BoardSelfTest.Run(selfTest, cx, handle, native);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
