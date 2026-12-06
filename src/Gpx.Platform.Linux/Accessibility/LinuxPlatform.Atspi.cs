// Linux platform ↔ AT-SPI2 bridge glue (lane L2; lives in Accessibility/ so the shared LinuxPlatform*.cs files stay untouched).
// The bridge is created when the first window hands over its accessibility tree (IPlatformWindow.Accessibility); it reuses the
// session bus of the desktop services (LinuxPlatform.Desktop.cs, lane L1) and opens its own connection to the accessibility bus.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    AtspiBridge? _atspi;

    /// <summary>AT-SPI2 bridge state: "not started", "off: …" (no session bus, no assistive technology, disabled by GPX_LINUX_A11Y=0 /
    /// NO_AT_BRIDGE=1) or "on (…): embedded as :1.N under …". See docs/ACCESSIBILITY.md, Linux section.</summary>
    public string AccessibilityState => _atspi?.State ?? "not started (no window has handed over an accessibility tree)";

    internal AtspiBridge A11yBridge => _atspi ??= new AtspiBridge(AtspiBridgeOptions.FromEnvironment(
        SessionBus,
        address => DBusConnection.Connect(address, _dispatcher.DispatchOnMainThread, TimeSpan.FromSeconds(2)),
        _dispatcher.DispatchOnMainThread));

    internal AtspiWindow AttachAtspi(X11Window window, IPlatformAccessibility source) => new(A11yBridge, new X11AtspiHost(window), source);
}

/// <summary>IAtspiWindowHost over an X11Window.</summary>
[SupportedOSPlatform("linux")]
internal sealed class X11AtspiHost(X11Window w) : IAtspiWindowHost
{
    public string Title => w.Title;
    public bool IsActive => w.IsActive;
    public float ScaleFactor => w.ScaleFactor;
    public (int X, int Y) ClientOriginOnScreen()
    {
        if (w.XWindow == 0) return (0, 0);
        var b = w.ScreenBounds;
        return ((int)MathF.Round(b.Left * w.ScaleFactor), (int)MathF.Round(b.Top * w.ScaleFactor));
    }
    public Size ContentSize => w.ContentSize;
    public IPlatformInputHandler? InputHandler => w.InputHandler;
    public string? ReadClipboardText() => w.Platform.ReadClipboardText();
    public bool TryWriteClipboardText(string text)
    {
        w.Platform.WriteClipboardText(text);
        return w.Platform.Clipboard.Owned(w.Platform.Atoms.CLIPBOARD) == text;
    }
    public bool IsUiThread => w.Platform.Dispatcher.IsMainThread;
}
