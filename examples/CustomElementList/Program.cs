using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace CustomElementListExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // Register the wgpu renderer (agent W). With it registered, windows use wgpu; GPX_RENDERER=metal picks the built-in
        // Metal renderer instead. Without this line every window uses Metal.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = SelfTestRunner.Requested(args) ? new SelfTestRunner("CustomElementList", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            cx.BindKeys(
                new KeyBinding("down", new SelectNext(), "DataView"),
                new KeyBinding("up", new SelectPrev(), "DataView"),
                new KeyBinding("home", new SelectFirst(), "DataView"),
                new KeyBinding("end", new SelectLast(), "DataView"));

            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx custom element + 10,000-row list", Bounds = new Bounds(160, 120, 720, 640), BackgroundColor = Colors.Rgb(0x1e1e2e) },
                (window, cx) => cx.New<DataView>(cx => new DataView(window, cx)));

            if (selfTest is not null) CustomElementListSelfTest.Run(selfTest, cx, handle, platform.Windows[^1]);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
