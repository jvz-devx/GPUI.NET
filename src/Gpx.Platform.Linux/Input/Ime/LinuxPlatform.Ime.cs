// Lane L3 (IME5): input-method part of LinuxPlatform (see X11Ime.cs; GPX_LINUX_IME=xim|ibus|off|auto).
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Input.Ime;

namespace Gpx.Platform.Linux;

public sealed partial class LinuxPlatform
{
    /// <summary>Input-method bridge of this display connection (null only if creating it threw).</summary>
    internal X11ImeManager? Ime { get; private set; }

    /// <summary>The input-method path in use and its state, e.g. "xim @server=ibus: ready (style 0x402, COMPOUND_TEXT)",
    /// "ibus (private bus, …): ready", "off (GPX_LINUX_IME=off)" or "none: &lt;why&gt;" (then typed text comes from the keymap only).</summary>
    public string InputMethod => Wayland != null ? (Wayland.Connection.Globals.HasTextInputV3 ? "zwp_text_input_v3" : "keymap") : Ime?.Description ?? "none: input method setup failed";
    /// <summary>The GPX_LINUX_IME mode this platform was created with.</summary>
    public LinuxImeMode InputMethodMode => Ime?.Mode ?? LinuxImeMode.Off;

    [SupportedOSPlatform("linux")]
    void InitInputMethod()
    {
        try
        {
            Ime = X11ImeManager.Create(this);
            if (Ime.Warning is { } w) Console.Error.WriteLine("[gpx-linux] " + w);
        }
        catch (Exception e) { ReportException("input method setup", e); }
    }

    internal void PostToUi(Action action) => _dispatcher.DispatchOnMainThread(action);
}
