using Gpx.Platform.Linux.Input.Ime;

namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    /// <summary>The input-method path in use and its state, e.g. "xim @server=ibus: ready (style 0x402, COMPOUND_TEXT)",
    /// "ibus (private bus, …): ready", "off (GPX_LINUX_IME=off)" or "none: &lt;why&gt;" (then typed text comes from the keymap only).</summary>
    public string InputMethod => _backend.InputMethod;
    /// <summary>The GPX_LINUX_IME mode this X11 platform was created with. Off on Wayland; see <see cref="InputMethod"/> for the Wayland path.</summary>
    internal LinuxImeMode InputMethodMode => _x11?.Ime?.Mode ?? LinuxImeMode.Off;

    internal void PostToUi(Action action) => _dispatcher.DispatchOnMainThread(action);
}
