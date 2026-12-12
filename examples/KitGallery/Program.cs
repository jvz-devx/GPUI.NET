using Gpx;
using Gpx.Examples;

namespace KitGalleryExample;

public static class Program
{
    public static int Main(string[] args) =>
        MacExample.Run("KitGallery", args, (cx, selfTest) =>
        {
            var handle = GalleryView.Open(cx);
            if (selfTest is not null) KitGallerySelfTest.Run(selfTest, cx, handle, handle.Window);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
}
