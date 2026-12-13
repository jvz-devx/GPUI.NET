using Gpx;
using Gpx.Examples;

namespace CanvasExample;

public static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        DesktopExample.Run("Canvas", args, (cx, selfTest) =>
        {
            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Canvas", Bounds = new Bounds(160, 90, 940, 800) },
                (window, cx) => cx.New<CanvasView>(_ => new CanvasView()));
            var native = handle.Window;
            if (selfTest is not null) CanvasSelfTest.Run(selfTest, cx, handle, native);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
}
