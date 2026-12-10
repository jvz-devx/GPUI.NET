namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    /// <summary>The input-method path in use and its state, e.g. "xim @server=ibus: ready (style 0x402, COMPOUND_TEXT)",
    /// "ibus (private bus, …): ready", "off (GPX_LINUX_IME=off)" or "none: &lt;why&gt;" (then typed text comes from the keymap only).</summary>
    internal string InputMethod => _backend.InputMethod;

    internal void PostToUi(Action action) => _dispatcher.DispatchOnMainThread(action);
}
