using Gpx;
using Gpx.Examples;

namespace StyleGalleryExample;

public static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        DesktopExample.Run("StyleGallery", args, (cx, selfTest) =>
        {
            cx.BindKeys(
                new KeyBinding("secondary-t", new ToggleThemeAction(), "Gallery"),
                new KeyBinding("secondary-d", new ToggleDirection(), "Gallery"),
                new KeyBinding("secondary-j", new NextJustify(), "Gallery"));

            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Style Gallery", Bounds = new Bounds(80, 60, 1240, 800), BackgroundColor = Gpx.Styling.Theme.Light.Colors.Background },
                (window, cx) => cx.New<Gallery>(cx => new Gallery(window, cx)));

            if (selfTest is not null) StyleGallerySelfTest.Run(selfTest, cx, handle, handle.Window);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
}
