// Lane L3 (IME5): Linux input methods. Shared types of the X11 IME bridge. Behaviour follows upstream gpui_linux (x11/client.rs +
// xim_handler.rs: on-the-spot preedit → marked text, commit → replace, spot location from the input handler's caret bounds, IME reset
// and marked-text removal on focus loss, unmark on mouse down) — not its code. Engines: XIM (XimClient + X11 transport) and IBus over
// D-Bus (IBusEngine). Portable: everything in this folder except X11Ime.cs compiles and is tested on every OS.
namespace Gpx.Platform.Linux.Input.Ime;

/// <summary>Which input-method path the X11 backend uses (environment variable GPX_LINUX_IME).</summary>
public enum LinuxImeMode
{
    /// <summary>Default: XIM when an XIM server is running (as upstream), else IBus over D-Bus when reachable, else none.</summary>
    Auto,
    /// <summary>XIM only (IBus and Fcitx5 both serve XIM; XMODIFIERS=@im=… selects the server).</summary>
    Xim,
    /// <summary>IBus InputContext over D-Bus only (private IBus bus, else org.freedesktop.portal.IBus; Fcitx5 serves it too).</summary>
    IBus,
    /// <summary>No input method: text of unhandled key presses goes straight to the input handler.</summary>
    Off,
}

/// <summary>Parsing of GPX_LINUX_IME.</summary>
public static class LinuxImeModes
{
    /// <summary>Environment variable that selects the input-method path.</summary>
    public const string EnvironmentVariable = "GPX_LINUX_IME";

    /// <summary>"name" of "@im=name" in XMODIFIERS (null when absent).</summary>
    internal static string? XimNameFromModifiers(string? xmodifiers)
    {
        if (string.IsNullOrEmpty(xmodifiers)) return null;
        foreach (var part in xmodifiers.Split('@', StringSplitOptions.RemoveEmptyEntries))
            if (part.StartsWith("im=", StringComparison.Ordinal)) return part[3..].Trim();
        return null;
    }

    /// <summary>Parses xim|ibus|off|auto (case-insensitive, also none/0/false = off). Unknown values give Auto and a warning.</summary>
    public static LinuxImeMode Parse(string? value, out string? warning)
    {
        warning = null;
        switch (value?.Trim().ToLowerInvariant())
        {
            case null or "" or "auto": return LinuxImeMode.Auto;
            case "xim": return LinuxImeMode.Xim;
            case "ibus": return LinuxImeMode.IBus;
            case "off" or "none" or "0" or "false": return LinuxImeMode.Off;
            default: warning = $"{EnvironmentVariable}={value} is not one of xim|ibus|off|auto; using auto"; return LinuxImeMode.Auto;
        }
    }
}

/// <summary>A key event as the input method sees it (the fields of an X KeyPress/KeyRelease plus the keysym). Window/root/child are XIDs.</summary>
internal readonly record struct ImeKey(bool Press, uint Keycode, uint State, uint Keysym, uint Time, nint Window, nint Root = 0, nint Child = 0,
    short X = 0, short Y = 0, short RootX = 0, short RootY = 0, bool SameScreen = true, ulong Serial = 0);

/// <summary>Integer rectangle in device pixels.</summary>
internal readonly record struct ImeRect(int X, int Y, int Width, int Height)
{
    public int Bottom => Y + Height;
}

/// <summary>An input-method engine (one connection to an IM server); creates one context per X11 window.</summary>
internal interface IImeEngine : IDisposable
{
    /// <summary>"xim @server=ibus", "ibus (private bus unix:…)", … (diagnostics).</summary>
    string Name { get; }
    /// <summary>Current state for diagnostics ("ready", "connecting", "failed: …").</summary>
    string Status { get; }
    /// <summary>False after the server went away or the handshake failed; contexts then report not ready.</summary>
    bool IsAlive { get; }
    /// <summary>Creates the input context for a window (asynchronous: the context becomes ready when the server answers).</summary>
    IImeContext CreateContext(nint window, IImeContextSink sink);
}

/// <summary>One input context (XIM IC / IBus InputContext) bound to a window.</summary>
internal interface IImeContext : IDisposable
{
    /// <summary>True once the server created the context and the engine is alive.</summary>
    bool IsReady { get; }
    /// <summary>Raised on the UI thread when IsReady changes (server created the context, or the server went away).</summary>
    event Action? ReadyChanged;
    void FocusIn();
    void FocusOut();
    /// <summary>Offers a key. True: the engine owns it now (it is consumed, or comes back later through
    /// <see cref="IImeContextSink.Passthrough"/>). False: not ready or not interested — the caller handles the key itself.</summary>
    bool ProcessKey(in ImeKey key);
    /// <summary>Caret / composition rectangle: window-relative and root-relative, device pixels.</summary>
    void SetCursorLocation(ImeRect window, ImeRect root);
    /// <summary>Drops the current composition in the IM (XIM_RESET_IC / IBus Reset).</summary>
    void Reset();
}

/// <summary>What an input context reports back (always on the UI thread).</summary>
internal interface IImeContextSink
{
    /// <summary>Preedit text with the caret as a character (code point) index into it; empty text ends the composition.
    /// commitOnFocusLoss: the IM asked that this preedit be committed (not dropped) when focus leaves (IBus preedit mode COMMIT).</summary>
    void Preedit(string text, int caretChars, bool commitOnFocusLoss = false);
    /// <summary>Committed text.</summary>
    void Commit(string text);
    /// <summary>The IM did not consume this key: handle it like a key without an input method.</summary>
    void Passthrough(in ImeKey key);
}

/// <summary>The window side of the bridge (X11Window in production, a fake in tests).</summary>
internal interface IImeTarget
{
    Gpx.IPlatformInputHandler? InputHandler { get; }
    float ScaleFactor { get; }
    /// <summary>Position of the window's content origin on the root window, device pixels.</summary>
    (int X, int Y) RootOrigin();
    /// <summary>Handles a key the IM did not consume, exactly like a key press/release without an input method.</summary>
    void DispatchKey(in ImeKey key);
    void RequestFrame();
    void Count(string what);
}
