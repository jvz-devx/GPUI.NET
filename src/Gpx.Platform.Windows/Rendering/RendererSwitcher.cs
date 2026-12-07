// Lane C2: the renderer switch of a Win32 window in both directions, as portable logic (no P/Invoke) so tests drive it on every OS.
// Lane WG1 added the first direction: a gated wgpu renderer whose presenting stays blocked (RDP disconnect, session switch, lost
// device) asks for a fallback and the window switches to software-gdi. This file adds the way back: while on that fallback the window
// polls the same present gate on a timer (outside Draw) and switches back to wgpu once the gate has stayed open for a while
// (hysteresis), with exponential backoff after a switch-back that did not last and a bounded number of attempts, so a flapping
// desktop cannot make the window flip between renderers.
namespace Gpx.Platform.Windows.Rendering;

/// <summary>Timing and limits of the automatic switch back to the GPU renderer.</summary>
internal sealed record SwitchBackOptions
{
    /// <summary>Environment variable: milliseconds the gate must stay open before switching back (default 2000); "off" or "0" disables
    /// switching back (the window stays on software-gdi after a fallback, the behaviour before lane C2).</summary>
    public const string AfterVariable = "GPX_WINDOWS_SWITCH_BACK_AFTER_MS";

    /// <summary>False: never switch back.</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>How long the present gate must stay open, without a single closed check, before the first switch back.</summary>
    public TimeSpan StableFor { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>Upper bound of the doubled stable period after failed attempts.</summary>
    public TimeSpan MaxStableFor { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Consecutive failed attempts (wgpu could not be created, or fell back again within <see cref="FailWindow"/>) after which
    /// the window gives up and stays on software-gdi.</summary>
    public int MaxFailedAttempts { get; init; } = 3;
    /// <summary>Most successful switch-backs over the window's lifetime.</summary>
    public int MaxSwitchBacks { get; init; } = 10;
    /// <summary>A fallback this soon after a switch back counts as a failed attempt (flapping); a later one starts a new incident.</summary>
    public TimeSpan FailWindow { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>How often the window checks the gate while waiting.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Defaults, with <see cref="AfterVariable"/> applied (an unparsable value keeps the default).</summary>
    public static SwitchBackOptions FromEnvironment() => Parse(Environment.GetEnvironmentVariable(AfterVariable));

    /// <summary>Defaults with the <see cref="AfterVariable"/> value applied.</summary>
    public static SwitchBackOptions Parse(string? value)
    {
        var o = new SwitchBackOptions();
        if (string.IsNullOrWhiteSpace(value)) return o;
        var v = value.Trim();
        if (v.Equals("off", StringComparison.OrdinalIgnoreCase) || v == "0") return o with { Enabled = false };
        if (long.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var ms) && ms > 0)
        {
            var stable = TimeSpan.FromMilliseconds(ms);
            return o with { StableFor = stable, MaxStableFor = stable > o.MaxStableFor ? stable : o.MaxStableFor };
        }
        return o;
    }
}

/// <summary>Where the switch-back policy stands.</summary>
internal enum SwitchBackState
{
    /// <summary>Not on a gate fallback (on the GPU renderer, or software from the start): nothing to do.</summary>
    Idle,
    /// <summary>On software-gdi after a fallback, waiting for the gate to stay open.</summary>
    Waiting,
    /// <summary>Gave up (attempt limits reached, or switching back is disabled): stays on software-gdi.</summary>
    Exhausted,
}

/// <summary>What <see cref="SwitchBackPolicy.Poll"/> asks the window to do.</summary>
internal enum SwitchBackDecision
{
    /// <summary>Nothing (not waiting).</summary>
    None,
    /// <summary>Keep waiting; poll again later.</summary>
    Wait,
    /// <summary>Create the GPU renderer now.</summary>
    SwitchBack,
}

/// <summary>Pure decision logic of the switch back (clock passed in): hysteresis, backoff and limits.</summary>
internal sealed class SwitchBackPolicy(SwitchBackOptions options)
{
    long _openSinceMs = -1;
    long _lastSwitchBackMs = long.MinValue;

    public SwitchBackOptions Options { get; } = options;
    public SwitchBackState State { get; private set; } = SwitchBackState.Idle;
    /// <summary>Failed attempts in a row (reset by a fallback that comes later than <see cref="SwitchBackOptions.FailWindow"/>).</summary>
    public int ConsecutiveFailures { get; private set; }
    /// <summary>Successful switches back to the GPU renderer.</summary>
    public int SwitchBacks { get; private set; }
    /// <summary>GPU renderer creations tried.</summary>
    public int Attempts { get; private set; }
    /// <summary>Why the last attempt failed or why the policy gave up (null: none).</summary>
    public string? LastProblem { get; private set; }

    /// <summary>The open time the gate needs now: StableFor doubled per consecutive failure, capped.</summary>
    public TimeSpan RequiredStable
    {
        get
        {
            double ms = Options.StableFor.TotalMilliseconds * Math.Pow(2, Math.Min(ConsecutiveFailures, 20));
            return TimeSpan.FromMilliseconds(Math.Min(ms, Math.Max(Options.MaxStableFor.TotalMilliseconds, Options.StableFor.TotalMilliseconds)));
        }
    }

    /// <summary>The window just switched to software-gdi because the GPU renderer asked for a fallback.</summary>
    public void OnFallback(long nowMs)
    {
        _openSinceMs = -1;
        if (_lastSwitchBackMs != long.MinValue && nowMs - _lastSwitchBackMs < Options.FailWindow.TotalMilliseconds)
        { ConsecutiveFailures++; LastProblem = "the GPU renderer fell back again " + (nowMs - _lastSwitchBackMs) + " ms after switching back"; }
        else ConsecutiveFailures = 0;
        State = SwitchBackState.Waiting;
        CheckLimits();
    }

    /// <summary>One gate check while waiting: null reason = open.</summary>
    public SwitchBackDecision Poll(string? gateReason, long nowMs)
    {
        if (State != SwitchBackState.Waiting) return SwitchBackDecision.None;
        if (gateReason is not null) { _openSinceMs = -1; return SwitchBackDecision.Wait; }
        if (_openSinceMs < 0) _openSinceMs = nowMs;
        return nowMs - _openSinceMs >= RequiredStable.TotalMilliseconds ? SwitchBackDecision.SwitchBack : SwitchBackDecision.Wait;
    }

    /// <summary>How long the gate has been open without interruption (0 when closed or not waiting).</summary>
    public long OpenForMs(long nowMs) => State == SwitchBackState.Waiting && _openSinceMs >= 0 ? nowMs - _openSinceMs : 0;

    /// <summary>The GPU renderer is back.</summary>
    public void OnSwitchedBack(long nowMs)
    {
        Attempts++; SwitchBacks++;
        _lastSwitchBackMs = nowMs; _openSinceMs = -1;
        State = SwitchBackState.Idle;
    }

    /// <summary>Creating the GPU renderer failed; wait again (longer) or give up.</summary>
    public void OnSwitchBackFailed(long nowMs, string reason)
    {
        Attempts++; ConsecutiveFailures++;
        LastProblem = reason;
        _openSinceMs = -1;
        State = SwitchBackState.Waiting;
        CheckLimits();
    }

    void CheckLimits()
    {
        if (!Options.Enabled) { State = SwitchBackState.Exhausted; LastProblem = "switching back is disabled (" + SwitchBackOptions.AfterVariable + "=off)"; }
        else if (ConsecutiveFailures >= Options.MaxFailedAttempts)
        { State = SwitchBackState.Exhausted; LastProblem = $"gave up after {ConsecutiveFailures} failed attempts in a row" + (LastProblem is { } p ? "; last: " + p : ""); }
        else if (SwitchBacks >= Options.MaxSwitchBacks)
        { State = SwitchBackState.Exhausted; LastProblem = $"gave up after {SwitchBacks} switch-backs (lifetime limit)"; }
    }
}

/// <summary>What <see cref="RendererSwitcher"/> needs from its window (WindowsWindow, or a fake in tests).</summary>
internal interface IRendererSwitchHost
{
    /// <summary>The window's active renderer.</summary>
    IRenderer? Renderer { get; set; }
    /// <summary>Why the window is not on the GPU renderer (null when it is).</summary>
    string? FallbackReason { get; set; }
    /// <summary>True while the window is inside its renderer's Draw (renderers are never replaced then).</summary>
    bool InDraw { get; }
    /// <summary>True once the window is being destroyed.</summary>
    bool Disposed { get; }
    /// <summary>The CPU renderer for this window.</summary>
    IRenderer CreateSoftware(string reason);
    /// <summary>The GPU renderer (preflight first), or null with the reason.</summary>
    IRenderer? TryCreateGpu(out string? reason);
    /// <summary>Asks for <see cref="RendererSwitcher.HandleFallbackRequest"/> later, from the message loop (never inside Draw).</summary>
    void PostFallbackRequest();
    /// <summary>Starts (interval &gt; 0) or stops the poll timer that calls <see cref="RendererSwitcher.Poll"/>.</summary>
    void SetPollTimer(TimeSpan interval);
    /// <summary>After a switch: full refresh (the atlas changed) and a forced frame.</summary>
    void AfterSwitch();
    /// <summary>A diagnostic line (stderr).</summary>
    void Log(string line);
    /// <summary>An exception that must not escape the message loop.</summary>
    void ReportException(string what, Exception e);
}

/// <summary>
/// Switches a window's renderer between the gated GPU renderer and software-gdi, in both directions, always from the message loop:
/// a fallback request from inside Draw is posted (<see cref="IRendererSwitchHost.PostFallbackRequest"/>) and handled later; the way
/// back is polled on a timer. <see cref="Switches"/> counts both directions.
/// </summary>
internal sealed class RendererSwitcher
{
    readonly IRendererSwitchHost _host;
    readonly Func<long> _clockMs;
    string? _pendingFallback;
    IRenderer? _pendingFrom;
    long _fellBackAtMs;

    /// <summary>A switcher for host; <paramref name="gate"/> is the window's present gate check (null = open).</summary>
    public RendererSwitcher(IRendererSwitchHost host, Func<string?> gate, SwitchBackOptions options, Func<long>? clockMs = null)
    {
        _host = host; Gate = gate;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        Policy = new SwitchBackPolicy(options);
    }

    /// <summary>The present gate check handed to every gated GPU renderer.</summary>
    public Func<string?> Gate { get; }
    /// <summary>The switch-back decisions.</summary>
    public SwitchBackPolicy Policy { get; }
    /// <summary>Renderer switches in both directions (GPU → software-gdi and back).</summary>
    public int Switches { get; private set; }
    /// <summary>True while the poll timer runs.</summary>
    public bool Polling { get; private set; }
    /// <summary>Polls skipped because they arrived inside Draw.</summary>
    public int PollsDeferred { get; private set; }

    /// <summary>Wires a freshly created renderer: a gated one gets the present gate and posts its fallback requests.</summary>
    public void Attach(IRenderer renderer)
    {
        if (renderer is not IPresentGatedRenderer gated) return;
        gated.PresentPrecondition = Gate;
        gated.FallbackRequested += why =>
        {
            if (_pendingFallback is not null) return;
            _pendingFallback = why;
            _pendingFrom = renderer;
            _host.PostFallbackRequest();
        };
    }

    /// <summary>Message loop: replaces a GPU renderer whose presenting stayed blocked with software-gdi, then starts waiting for the
    /// gate to stay open. Stale requests (from a renderer that is no longer active) are dropped.</summary>
    public void HandleFallbackRequest()
    {
        var why = _pendingFallback; var from = _pendingFrom;
        _pendingFallback = null; _pendingFrom = null;
        var current = _host.Renderer;
        if (why is null || current is null || !ReferenceEquals(current, from) || _host.Disposed) return;
        if (_host.InDraw) { _pendingFallback = why; _pendingFrom = from; _host.PostFallbackRequest(); return; }
        var reason = "wgpu presenting stayed blocked: " + why;
        var software = _host.CreateSoftware(reason);
        _host.Renderer = software;
        _host.FallbackReason = reason;
        Switches++;
        _fellBackAtMs = _clockMs();
        _host.Log("renderer switched to software-gdi: " + reason);
        if (!ReferenceEquals(current, software)) DisposeQuietly(current, "wgpu renderer dispose after fallback");
        _host.AfterSwitch();
        Policy.OnFallback(_fellBackAtMs);
        if (Policy.State == SwitchBackState.Waiting)
        {
            _host.Log($"will switch back to wgpu once the present gate stays open for {Policy.RequiredStable.TotalMilliseconds:0} ms");
            StartPolling();
        }
        else _host.Log("staying on software-gdi: " + Policy.LastProblem);
    }

    /// <summary>Timer tick (message loop): checks the gate and switches back to the GPU renderer when it has stayed open long enough.</summary>
    public void Poll()
    {
        if (_host.Disposed || Policy.State != SwitchBackState.Waiting) { StopPolling(); return; }
        if (_host.InDraw) { PollsDeferred++; return; }   // never replace a renderer inside its own Draw
        string? gate;
        try { gate = Gate(); }
        catch (Exception e) { _host.ReportException("present gate", e); gate = "the present gate threw " + e.GetType().Name; }
        long now = _clockMs();
        if (Policy.Poll(gate, now) != SwitchBackDecision.SwitchBack) return;
        StopPolling();
        long openFor = Policy.OpenForMs(now);
        IRenderer? gpu;
        string? reason;
        try { gpu = _host.TryCreateGpu(out reason); }
        catch (Exception e) { gpu = null; reason = e.GetType().Name + ": " + e.Message; }
        if (gpu is null)
        {
            Policy.OnSwitchBackFailed(now, reason ?? "unknown");
            if (Policy.State == SwitchBackState.Waiting)
            {
                _host.Log($"switch back to wgpu failed ({reason}); retrying after the gate stays open for {Policy.RequiredStable.TotalMilliseconds:0} ms");
                StartPolling();
            }
            else _host.Log("staying on software-gdi: " + Policy.LastProblem);
            return;
        }
        var old = _host.Renderer;
        if (!ReferenceEquals(old, gpu)) Attach(gpu);
        _host.Renderer = gpu;
        _host.FallbackReason = null;
        Switches++;
        Policy.OnSwitchedBack(now);
        _host.Log($"renderer switched back to wgpu: the present gate stayed open for {openFor} ms ({now - _fellBackAtMs} ms on software-gdi)");
        if (old is not null && !ReferenceEquals(old, gpu)) DisposeQuietly(old, "software-gdi renderer dispose after switch-back");
        _host.AfterSwitch();
    }

    void StartPolling() { Polling = true; _host.SetPollTimer(Policy.Options.PollInterval); }
    void StopPolling() { if (!Polling) return; Polling = false; _host.SetPollTimer(TimeSpan.Zero); }

    void DisposeQuietly(IRenderer r, string what)
    {
        try { r.Dispose(); }
        catch (Exception e) { _host.ReportException(what, e); }
    }
}
