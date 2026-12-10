// Real-window driver: a real NSWindow in background mode, input synthesized into that window
// only (MacWindowSimulation.Simulate*: NSEvents through [NSWindow sendEvent:], text through NSTextInputClient). It never posts CGEvents,
// never activates the app, never captures the screen, never touches the general pasteboard and needs no TCC permission.
using System.Diagnostics;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace Gpx.Testing.Mac;

/// <summary>
/// Drives a real macOS window for <see cref="UiSession"/> (mode <see cref="UiTestMode.RealWindow"/>). Explicit opt-in and
/// background only: the constructor refuses unless GPX_NO_ACTIVATE=1, so the app is never activated and never takes focus from
/// the user. Retry frames pump the app's run loop for at most one frame interval and wait for the window's next frame; timeouts
/// count frames (there is no virtual clock, so results are not byte-for-byte reproducible). The app under test never reaches the
/// user's general pasteboard: <see cref="SharedPlatform"/> uses GPX_PASTEBOARD_NAME, or a unique private pasteboard it names itself
/// when that is unset, and the constructor and <c>Open</c> refuse a platform whose clipboard is the general pasteboard.
/// No captures are taken.
/// <code>
/// // GPX_NO_ACTIVATE=1 (GPX_PASTEBOARD_NAME=dev.myapp.tests is optional)
/// var platform = MacRealWindowDriver.SharedPlatform;
/// using var driver = MacRealWindowDriver.Open&lt;MyView&gt;(platform, (w, c) =&gt; new MyView(w, c), out var view, new Size(900, 600));
/// using var ui = new UiSession(driver, new UiTestOptions { TestName = "real: save" });
/// </code>
/// </summary>
public sealed class MacRealWindowDriver : UiDriver
{
    static MacPlatform? s_platform;
    readonly MacPlatform _platform;
    readonly MacWindow _native;
    readonly Window _window;
    readonly App _app;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly bool _ownsWindow;

    /// <summary>A process-wide background platform for tests (accessory app, background windows, no menus). Refuses unless
    /// GPX_NO_ACTIVATE=1. Its clipboard is always a private named pasteboard, created before the app starts: GPX_PASTEBOARD_NAME
    /// when set, else a unique name (dev.gpx.testing.&lt;process id&gt;.&lt;random&gt;); the Find pasteboard is private too
    /// (GPX_FIND_PASTEBOARD_NAME, else the clipboard name + ".find"). The app's own copy and paste use it, never the general one.</summary>
    public static MacPlatform SharedPlatform
    {
        get
        {
            RequireBackground();
            if (s_platform is null)
            {
                var name = Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") is { Length: > 0 } env && !string.IsNullOrWhiteSpace(env)
                    ? env : GeneratedPasteboardName();
                s_platform = new MacPlatform(new MacPlatformOptions
                {
                    Background = true, ActivationPolicy = MacActivationPolicy.Accessory, InstallDefaultMenus = false, AppName = "Gpx.Testing",
                    PasteboardName = name,
                });
                RequirePrivatePasteboard(s_platform);
            }
            return s_platform;
        }
    }

    static string GeneratedPasteboardName() =>
        $"dev.gpx.testing.{Environment.ProcessId}.{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant()}";
    static void RequireBackground()
    {
        if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1")
            throw new ModeBoundaryException("real-window mode runs only in background mode: set GPX_NO_ACTIVATE=1 (the app is then never " +
                "activated and never takes keyboard focus from the user). Gpx.Testing does not post global input or capture the screen.");
    }

    /// <summary>Drives an already open window (window is the Gpx window, native its platform window from
    /// <see cref="MacPlatform.Windows"/>, app its app). Throws <see cref="ArgumentException"/> when native was not opened by a MacPlatform.</summary>
    public MacRealWindowDriver(MacPlatform platform, App app, Window window, IPlatformWindow native) : this(platform, app, window, native, false) { }

    MacRealWindowDriver(MacPlatform platform, App app, Window window, IPlatformWindow native, bool owns)
    {
        RequireBackground();
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        if (!platform.NoActivate) throw new ModeBoundaryException("the MacPlatform was created without GPX_NO_ACTIVATE=1; real-window tests must not activate the app");
        RequirePrivatePasteboard(platform);
        _native = native as MacWindow ?? throw new ArgumentException("The window was not opened by MacPlatform.", nameof(native));
        _app = app; _window = window; _ownsWindow = owns;
    }

    /// <summary>Opens a background window with a new app on platform (default <see cref="SharedPlatform"/>), runs setup (key bindings),
    /// and returns a driver that closes the window when disposed.</summary>
    public static MacRealWindowDriver Open<V>(MacPlatform? platform, Func<Window, Context<V>, V> build, out Entity<V> view, Size? size = null,
        Action<App>? setup = null, string title = "Gpx.Testing") where V : class, IRender<V>
    {
        var p = platform ?? SharedPlatform;
        if (!p.NoActivate) throw new ModeBoundaryException("the MacPlatform was created without GPX_NO_ACTIVATE=1; real-window tests must not activate the app");
        RequirePrivatePasteboard(p);   // before the app starts: its copy/paste must never reach the general pasteboard
        var app = Application.New(p).App;
        setup?.Invoke(app);
        var s = size ?? new Size(800, 600);
        var handle = app.OpenWindow(new WindowOptions { Title = title, Bounds = new Bounds(120, 120, s.Width, s.Height) },
            (w, cx) => cx.New<V>(c => build(w, c)));
        view = handle.RootView;
        var native = p.NativeWindows[^1];
        var d = new MacRealWindowDriver(p, app, handle.Window, native, true);
        d.Settle();
        return d;
    }

    /// <summary>The platform.</summary>
    public MacPlatform Platform => _platform;
    /// <summary>The native window.</summary>
    public IPlatformWindow NativeWindow => _native;
    /// <inheritdoc/>
    public override UiTestMode Mode => UiTestMode.RealWindow;
    /// <inheritdoc/>
    public override Window Window => _window;
    /// <inheritdoc/>
    public override App App => _app;
    /// <inheritdoc/>
    internal override TimeSpan Now => _clock.Elapsed;

    /// <inheritdoc/>
    internal override void Settle()
    {
        // Run what is queued (posted events, main-thread work) without waiting: at most 64 non-blocking pumps.
        for (int i = 0; i < 64; i++) if (_platform.PumpEvents(0) <= 0) break;
    }

    /// <inheritdoc/>
    internal override void Step(TimeSpan step)
    {
        _platform.PumpEvents(Math.Clamp(step.TotalSeconds, 0, 0.05));
        Settle();
    }

    /// <inheritdoc/>
    internal override void Draw()
    {
        Settle();
        long before = _window.FrameCount;
        _window.Refresh();
        // Wait for the window's next frame: run-loop pumps of at most 16 ms each, bounded (a background window may tick slowly).
        for (int i = 0; i < 120 && _window.FrameCount == before && !_window.IsClosed; i++) _platform.PumpEvents(0.016);
        Settle();
    }

    /// <inheritdoc/>
    internal override void MouseMove(Point position, MouseButton? pressed, Modifiers modifiers) { _native.SimulateMouseMove(position, pressed, modifiers); Settle(); }
    /// <inheritdoc/>
    internal override void MouseDown(Point position, MouseButton button, Modifiers modifiers, int clickCount) { _native.SimulateMouseDown(position, button, modifiers, clickCount); Settle(); }
    /// <inheritdoc/>
    internal override void MouseUp(Point position, MouseButton button, Modifiers modifiers, int clickCount) { _native.SimulateMouseUp(position, button, modifiers, clickCount); Settle(); }
    /// <inheritdoc/>
    internal override void Scroll(Point position, Point pixelDelta, Modifiers modifiers) { _native.SimulateScroll(position, pixelDelta, true, TouchPhase.Moved, modifiers); Settle(); }
    /// <inheritdoc/>
    internal override void Keystrokes(string keystrokes) { _native.SimulateKeystrokes(keystrokes); Settle(); }
    /// <inheritdoc/>
    internal override void TypeText(string text) { _native.SimulateText(text); Settle(); }
    /// <inheritdoc/>
    internal override void CommitText(Utf16Range? range, string text) { _native.SimulateImeInsert(text, range); Settle(); }
    /// <inheritdoc/>
    internal override int? FocusedTextLength()
    {
        if (_window.CurrentInputHandler is not { } h) return null;
        return h.TextForRange(new Utf16Range(0, int.MaxValue / 2), out var adj) is { } s ? s.Length : adj.End - adj.Start;
    }

    /// <summary>Refuses unless the platform's clipboard and Find pasteboard are private named pasteboards. Checks the platform's
    /// actual state (MacPlatform.PasteboardName / FindPasteboardName, set when the platform was created), not the environment.</summary>
    static void RequirePrivatePasteboard(MacPlatform platform)
    {
        _ = platform;
        if (MacPlatform.PasteboardName is null || MacPlatform.FindPasteboardName is null)
            throw new ModeBoundaryException("real-window mode needs a private named pasteboard, so the app under test can never write the user's " +
                "general (or Find) pasteboard: use MacRealWindowDriver.SharedPlatform (it names one itself), or create the MacPlatform with " +
                "MacPlatformOptions.PasteboardName (or GPX_PASTEBOARD_NAME set before it is created).");
    }

    /// <inheritdoc/>
    internal override string? ReadClipboard() { RequirePrivatePasteboard(_platform); return _platform.ReadClipboardText(); }
    /// <inheritdoc/>
    internal override void WriteClipboard(string text) { RequirePrivatePasteboard(_platform); _platform.WriteClipboardText(text); }
    /// <inheritdoc/>
    internal override Func<TimeSpan> RecordingClock => () => _clock.Elapsed;
    /// <inheritdoc/>
    internal override string CaptureUnavailableReason => "Gpx.Testing takes no captures in real-window mode";
    /// <inheritdoc/>
    internal override RealWindowInfo? RealWindowInfo => new(_platform.Name, _native.ScaleFactor, _native.IsActive, _native.IsVisible,
        ((IPlatformWindow)_native).RendererInfo.ToString());

    /// <inheritdoc/>
    public override void Dispose()
    {
        if (_ownsWindow && !_window.IsClosed) { _window.Close(); Settle(); _platform.PumpEvents(0.02); }
    }
}
