using System.Text.Json;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace Gpx.Examples;

/// <summary>
/// In-app self-test harness used by the example apps (GPX_SELFTEST=1 or --self-test).
/// Input is injected with Gpx.Platform.Mac's Simulate* methods, which build real NSEvents and send them through
/// [NSWindow sendEvent:] / the NSTextInputClient methods (no Accessibility permission, in-process only).
/// Evidence: &lt;out&gt;/selftest.json + PNG captures read back from the presented Metal frame (Window.CaptureFrame).
/// Exit code 0 only when every step passed.
/// </summary>
public sealed class SelfTestRunner : SelfTestSession
{
    internal override bool Portable => false;
    public MacPlatform Platform { get; }
    readonly List<(string Key, string? Str, double? Num, bool? Bool)> _facts = [];

    public SelfTestRunner(string app, MacPlatform platform, string[] args) : base(app, args)
    {
        Platform = platform;
        _nativeStart = MacTestDiagnostics.Counters();
    }

    // Counters from the layers that did the work: the Objective-C shim's
    // AppKit handler counters and live native objects (MacTestDiagnostics.Counters) and the app core's diagnostics (App.Diagnostics).
    readonly MacCounterSnapshot _nativeStart;
    MacCounterSnapshot? _nativeEnd;
    AppDiagnostics? _appStart, _appEnd;

    RendererInfo? _renderer;
    /// <summary>Records the window's RendererInfo (renderer, backend, adapter, device type, software?) in the evidence.</summary>
    public void Renderer(Window window)
    {
        _renderer = window.RendererInfo;
        Fact("renderer", _renderer.Renderer);
        Fact("scaleFactor", window.ScaleFactor);
        Fact("contentSize", $"{window.ViewportSize.Width}x{window.ViewportSize.Height}");
    }

    public void Fact(string key, string? value) => _facts.Add((key, value, null, null));
    public void Fact(string key, double value) => _facts.Add((key, null, value, null));
    public void Fact(string key, bool value) => _facts.Add((key, null, null, value));

    /// <summary>
    /// Records a step that could not run because something it depends on is missing (for example a renderer without surface
    /// support). Not a pass: it is listed under "blocked" in the JSON, "complete" becomes false and the summary line names it.
    /// </summary>
    public void Blocked(string name, string reason) => Unavailable(name, reason);

    /// <summary>Runs body on the main thread (continuations resume there), then writes evidence and quits the app.</summary>
    public void Start(App cx, Func<App, Task> body, TimeSpan timeout)
    {
        _appStart = cx.Diagnostics;
        Run(cx, body, timeout, fire => _ = Task.Delay(timeout).ContinueWith(_ => fire(), TaskScheduler.Default));
    }

    /// <summary>Simple delay that resumes on the main thread.</summary>
    public static Task Delay(int ms) => Task.Delay(ms);

    protected override void BeforeWrite(App cx)
    {
        _nativeEnd = MacTestDiagnostics.Counters();
        _appEnd = cx.Diagnostics;
    }

    protected override void WriteHeader(Utf8JsonWriter w)
    {
        w.WriteBoolean("complete", Complete);
        w.WriteString("platform", Platform.Name);
        w.WriteString("injection", "MacWindowSimulation.Simulate*: synthesized NSEvents via [NSWindow sendEvent:]; text/IME via the view's NSTextInputClient methods");
        w.WriteString("pasteboard", Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") ?? "(none: clipboard steps skipped)");
        w.WriteNumber("elapsedMs", Math.Round(Clock.Elapsed.TotalMilliseconds, 1));
        w.WriteString("startedUtc", DateTime.UtcNow.AddMilliseconds(-Clock.Elapsed.TotalMilliseconds).ToString("O"));
        foreach (var (k, s, n, b) in _facts)
        {
            if (s is not null) w.WriteString(k, s);
            else if (n is { } d) w.WriteNumber(k, d);
            else if (b is { } bb) w.WriteBoolean(k, bb);
            else w.WriteNull(k);
        }
        if (_renderer is { } ri)
        {
            w.WriteStartObject("rendererInfo");
            w.WriteString("renderer", ri.Renderer); w.WriteString("backend", ri.Backend); w.WriteString("adapter", ri.Adapter);
            w.WriteString("deviceType", ri.DeviceType); w.WriteBoolean("software", ri.IsSoftware); w.WriteString("driver", ri.Driver);
            w.WriteEndObject();
        }
        WriteCounters(w);
    }

    void WriteCounters(Utf8JsonWriter w)
    {
        if (_nativeEnd is not { } e) return;
        var s = _nativeStart;
        // nativeInput: how many times each AppKit handler in the shim ran during the self-test (end minus start).
        w.WriteStartObject("nativeInput");
        w.WriteString("source", "gpx_debug_counters (native/src, incremented inside the NSView/NSTextInputClient handlers); end minus start");
        void D(string k, long a, long b) => w.WriteNumber(k, b - a);
        D("keyDown", s.KeyDown, e.KeyDown); D("keyUp", s.KeyUp, e.KeyUp); D("flagsChanged", s.FlagsChanged, e.FlagsChanged);
        D("mouseDown", s.MouseDown, e.MouseDown); D("mouseUp", s.MouseUp, e.MouseUp); D("mouseMoved", s.MouseMoved, e.MouseMoved);
        D("mouseDragged", s.MouseDragged, e.MouseDragged); D("mouseExited", s.MouseExited, e.MouseExited); D("scrollWheel", s.ScrollWheel, e.ScrollWheel);
        D("performKeyEquivalent", s.PerformKeyEquivalent, e.PerformKeyEquivalent); D("interpretKeyEvents", s.InterpretKeyEvents, e.InterpretKeyEvents);
        D("insertText", s.InsertText, e.InsertText); D("setMarkedText", s.SetMarkedText, e.SetMarkedText); D("unmarkText", s.UnmarkText, e.UnmarkText);
        D("syntheticPosted", s.SyntheticPosted, e.SyntheticPosted); D("framesPresented", s.FramesPresented, e.FramesPresented);
        D("displayLinkCallbacks", s.DisplayLinkCallbacks, e.DisplayLinkCallbacks);
        w.WriteEndObject();
        // lifecycle: live objects when the runner was created (before any window) and when it finished (main window still open).
        w.WriteStartObject("lifecycle");
        void N(string name, MacCounterSnapshot c)
        {
            w.WriteStartObject(name);
            w.WriteNumber("windowsLive", c.WindowsLive); w.WriteNumber("viewsLive", c.ViewsLive); w.WriteNumber("metalLayersLive", c.MetalLayersLive);
            w.WriteNumber("gpuContextsLive", c.GpuContextsLive); w.WriteNumber("textSystemsLive", c.TextSystemsLive);
            w.WriteNumber("atlasTexturesLive", c.AtlasTexturesLive); w.WriteNumber("surfacesLive", c.SurfacesLive);
            w.WriteNumber("windowsCreated", c.WindowsCreated); w.WriteNumber("windowsDestroyed", c.WindowsDestroyed);
            w.WriteNumber("managedHandles", c.ManagedHandles);
            w.WriteEndObject();
        }
        void A(string name, AppDiagnostics? d)
        {
            if (d is not { } a) return;
            w.WriteStartObject(name);
            w.WriteNumber("liveEntities", a.LiveEntities); w.WriteNumber("openWindows", a.OpenWindows);
            w.WriteNumber("activeSubscriptions", a.ActiveSubscriptions); w.WriteNumber("pendingEffects", a.PendingEffects);
            w.WriteNumber("pendingBackgroundWork", a.PendingBackgroundWork);
            w.WriteEndObject();
        }
        N("nativeAtStart", s); N("nativeAtEnd", e);
        A("appAtStart", _appStart); A("appAtEnd", _appEnd);
        w.WriteEndObject();
    }
}
