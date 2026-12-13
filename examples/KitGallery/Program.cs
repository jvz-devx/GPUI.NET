using Gpx;
using Gpx.Examples;

namespace KitGalleryExample;

public static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        DesktopExample.Run("KitGallery", args, (cx, selfTest) =>
        {
            var handle = GalleryView.Open(cx);
            if (selfTest is not null) KitGallerySelfTest.Run(selfTest, cx, handle, handle.Window);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
}
