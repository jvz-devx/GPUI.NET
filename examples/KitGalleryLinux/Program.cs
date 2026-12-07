using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;

namespace KitGalleryExample;

[SupportedOSPlatform("linux")]
static class Program
{
    static int Main(string[] args) => DesktopGallery.MainLoop(args, "KitGalleryLinux", () => new LinuxPlatform(), p =>
    {
        var window = ((LinuxPlatform)p).LastOpenedPlatformWindow!;
        var name = window.Surface.Kind == SurfaceKind.WaylandSurface ? "wayland-platforminput" : "x11-platforminput";
        return new CallbackKitDriver(window, input => LinuxWindowDiagnostics.DispatchSyntheticInput(window, input),
            text => LinuxWindowDiagnostics.InsertSyntheticText(window, text), name, false);
    });
}
