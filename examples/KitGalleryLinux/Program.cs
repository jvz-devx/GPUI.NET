using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;

namespace KitGalleryExample;

[SupportedOSPlatform("linux")]
static class Program
{
    static int Main(string[] args) => DesktopGallery.MainLoop(args, "KitGalleryLinux", () => new LinuxPlatform(), p =>
    {
        var window = ((LinuxPlatform)p).OpenX11Windows[^1];
        return new CallbackKitDriver(window, e => window.OnInput!(e), () => window.InputHandler, "x11-platforminput", false);
    });
}
