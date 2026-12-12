using Gpx;
using Gpx.Examples;

namespace WorkbenchExample;

public static class Program
{
    public static int Main(string[] args) =>
        MacExample.Run("Workbench", args, (cx, selfTest) =>
        {
            Window? native = null;
            var (handle, state) = WorkbenchApp.OpenWorkbench(cx, "Gpx Workbench", () => native?.RendererInfo);
            native = handle.Window;

            if (selfTest is not null) WorkbenchSelfTest.Run(selfTest, cx, state, handle, native);
            else if (WorkbenchPerf.Requested) WorkbenchPerf.Start(cx, handle, state);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
}
