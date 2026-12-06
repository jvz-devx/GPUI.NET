using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Wayland.Windowing;

namespace KitGalleryExample;

[SupportedOSPlatform("linux")]
static class Program
{
    static int Main(string[] args) => DesktopGallery.MainLoop(args, "KitGalleryLinux", () => new LinuxPlatform(), p =>
    {
        var window = ((LinuxPlatform)p).LastOpenedPlatformWindow!;
        if (window is WaylandWindow wl)
            return new CallbackKitDriver(wl, wl.DispatchInput, () => wl.InputHandler, "wayland-platforminput", false);
        var x11 = (X11Window)window;
        return new CallbackKitDriver(window, e => window.OnInput!(e), () => x11.InputHandler, "x11-platforminput", false);
    });
}
