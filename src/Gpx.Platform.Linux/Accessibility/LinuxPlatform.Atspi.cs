// Connects the Linux platform to the AT-SPI2 bridge.
// The bridge is created when the first window hands over its accessibility tree (IWindowAccessibility.Accessibility); it reuses the
// session bus of the desktop services (LinuxPlatform.Desktop.cs) and opens its own connection to the accessibility bus.
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    AtspiBridge? _atspi;

    /// <summary>AT-SPI2 bridge state: "not started", "off: …" (no session bus, no assistive technology, disabled by GPX_LINUX_A11Y=0 /
    /// NO_AT_BRIDGE=1) or "on (…): embedded as :1.N under …". See docs/ACCESSIBILITY.md, Linux section.</summary>
    internal string AccessibilityState => _atspi?.State ?? "not started (no window has handed over an accessibility tree)";

    internal AtspiBridge A11yBridge => _atspi ??= new AtspiBridge(AtspiBridgeOptions.FromEnvironment(
        SessionBus,
        address => DBusConnection.Connect(address, _dispatcher.DispatchOnMainThread, TimeSpan.FromSeconds(2)),
        _dispatcher.DispatchOnMainThread));
}
