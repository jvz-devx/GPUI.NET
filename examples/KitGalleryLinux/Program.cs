using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Testing;

namespace KitGalleryExample;

[SupportedOSPlatform("linux")]
static class Program
{
    static int Main(string[] args) => DesktopGallery.MainLoop(args, "KitGalleryLinux", () => new LinuxPlatform(), p =>
    {
        var window = ((LinuxPlatform)p).LastOpenedPlatformWindow!;
        var name = window.Surface.Kind == SurfaceKind.WaylandSurface ? "wayland-platforminput" : "x11-platforminput";
        return new CallbackKitDriver(window, input => LinuxWindowSimulation.DispatchSyntheticInput(window, input),
            text => LinuxWindowSimulation.InsertSyntheticText(window, text), name, false);
    });
}
