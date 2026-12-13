using Gpx.Desktop;
using Gpx.Platform.Mac;

namespace Gpx.Examples;

static class DesktopExample
{
    public static int Run(string name, string[] args, Action<App, SelfTestRunner?> open)
    {
        if (!SelfTestRunner.Requested(args))
        {
            DesktopApp.Run(cx => open(cx, null));
            return 0;
        }
        // These self-tests inject AppKit events. The interactive examples need no simulation API.
        if (!OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine($"{name}: --self-test requires macOS.");
            return 2;
        }
        var platform = (MacPlatform)DesktopApp.CreatePlatform();
        var test = new SelfTestRunner(name, platform, args);
        Application.New(platform).Run(cx => open(cx, test));
        return test.ExitCode;
    }
}
