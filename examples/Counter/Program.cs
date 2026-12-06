using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace CounterExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // Register the wgpu renderer (agent W). With it registered, windows use wgpu; GPX_RENDERER=metal picks the built-in
        // Metal renderer instead. Without this line every window uses Metal.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("Counter", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            // GPUI: cx.bind_keys([KeyBinding::new("up", Increment, Some("Counter")), ...])
            cx.BindKeys(
                new KeyBinding("up", new Increment(), "Counter"),
                new KeyBinding("down", new Decrement(), "Counter"),
                new KeyBinding("secondary-0", new Reset(), "Counter"));

            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Counter", Bounds = new Bounds(200, 200, 360, 240), BackgroundColor = Theme.Background },
                (window, cx) => cx.New<Counter>(cx => new Counter(window, cx)));

            if (selfTest is not null) CounterSelfTest.Run(selfTest, cx, handle, platform.Windows[^1]);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
