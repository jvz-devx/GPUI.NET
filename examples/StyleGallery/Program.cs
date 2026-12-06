using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace StyleGalleryExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // Same renderer selection as the other examples: wgpu registered, GPX_RENDERER=metal picks the built-in Metal renderer.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("StyleGallery", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            cx.BindKeys(
                new KeyBinding("secondary-t", new ToggleThemeAction(), "Gallery"),
                new KeyBinding("secondary-d", new ToggleDirection(), "Gallery"),
                new KeyBinding("secondary-j", new NextJustify(), "Gallery"));

            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Style Gallery", Bounds = new Bounds(80, 60, 1240, 800), BackgroundColor = Gpx.Styling.Theme.Light.Colors.Background },
                (window, cx) => cx.New<Gallery>(cx => new Gallery(window, cx)));

            if (selfTest is not null) StyleGallerySelfTest.Run(selfTest, cx, handle, platform.Windows[^1]);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
