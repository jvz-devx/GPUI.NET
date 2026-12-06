using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace KitGalleryExample;

public static class Program
{
    public static int Main(string[] args)
    {
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("KitGallery", platform, args) : null;
        var bench = Environment.GetEnvironmentVariable("GPX_BENCH");
        int exitCode = 0;

        Application.New(platform).Run(cx =>
        {
            cx.BindKeys(new KeyBinding("secondary-k", new OpenPalette(), "KitGallery"));
            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Kit Gallery", Bounds = new Bounds(100, 70, 1120, 820), BackgroundColor = Gpx.Styling.Theme.Light.Colors.Surface },
                (window, cx) => cx.New<GalleryView>(cx => new GalleryView(window, cx)));
            if (selfTest is not null) KitGallerySelfTest.Run(selfTest, cx, handle, platform.Windows[^1]);
            else if (bench == "datagrid-scroll") KitGalleryBench.RunScroll(cx, handle, platform.Windows[^1], code => exitCode = code);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? exitCode;
    }
}
