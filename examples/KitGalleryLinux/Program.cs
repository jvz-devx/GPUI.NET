using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Testing;

namespace KitGalleryExample;

[SupportedOSPlatform("linux")]
static class Program
{
    static int Main(string[] args) => DesktopGallery.MainLoop(args, "KitGalleryLinux", () => new LinuxPlatform(), (_, window) =>
    {
        var name = LinuxWindowSimulation.IsWayland(window) ? "wayland-platforminput" : "x11-platforminput";
        return new CallbackKitDriver(input => LinuxWindowSimulation.DispatchSyntheticInput(window, input),
            text => LinuxWindowSimulation.InsertSyntheticText(window, text), name, false);
    });
}
