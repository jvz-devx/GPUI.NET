// Portable (no P/Invoke) so tests can run it. On device loss or persistent blocking the window switches to software-gdi, then
// polls the present gate on a timer (outside Draw) and switches back once it stayed open for a while (hysteresis), with
// exponential backoff and bounded attempts so a flapping desktop cannot make the window flip between renderers.
using System.Collections.Concurrent;

namespace Gpx.Platform.Windows.Rendering;

internal sealed record SwitchBackOptions
{
    // Milliseconds the gate must stay open before switching back (default 2000); "off" or "0" disables switching back.
    public const string AfterVariable = "GPX_WINDOWS_SWITCH_BACK_AFTER_MS";

    public bool Enabled { get; init; } = true;
    // The gate must stay open this long, without a single closed check, before the first switch back.
    public TimeSpan StableFor { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan MaxStableFor { get; init; } = TimeSpan.FromSeconds(60);
    // Failed attempts in a row (GPU creation failed, or fell back again within FailWindow) before staying on software-gdi.
    public int MaxFailedAttempts { get; init; } = 3;
    public int MaxSwitchBacks { get; init; } = 10;
    // A fallback this soon after a switch back is a failed attempt (flapping); a later one starts a new incident.
    public TimeSpan FailWindow { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    // An unparsable AfterVariable value keeps the default.
    public static SwitchBackOptions FromEnvironment() => Parse(Environment.GetEnvironmentVariable(AfterVariable));

    public static SwitchBackOptions Parse(string? value)
    {
        var o = new SwitchBackOptions();
        if (string.IsNullOrWhiteSpace(value)) return o;
        var v = value.Trim();
        if (v.Equals("off", StringComparison.OrdinalIgnoreCase) || v == "0") return o with { Enabled = false };
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (!long.TryParse(v, System.Globalization.NumberStyles.Integer, invariant, out var ms) || ms <= 0) return o;
        var stable = TimeSpan.FromMilliseconds(ms);
        return o with { StableFor = stable, MaxStableFor = stable > o.MaxStableFor ? stable : o.MaxStableFor };
    }
}

internal enum SwitchBackState { Idle, Waiting, Exhausted }

internal enum SwitchBackDecision { None, Wait, SwitchBack }

// Pure decision logic (clock passed in): hysteresis, backoff and limits.
internal sealed class SwitchBackPolicy(SwitchBackOptions options)
{
    long _openSinceMs = -1;
    long _lastSwitchBackMs = long.MinValue;

    public SwitchBackOptions Options { get; } = options;
    public SwitchBackState State { get; private set; } = SwitchBackState.Idle;
    // Reset by a fallback that comes later than FailWindow.
    public int ConsecutiveFailures { get; private set; }
    public int SwitchBacks { get; private set; }
    public int Attempts { get; private set; }
    public string? LastProblem { get; private set; }

    // StableFor doubled per consecutive failure, capped.
    public TimeSpan RequiredStable => TimeSpan.FromMilliseconds(Math.Min(
        Options.StableFor.TotalMilliseconds * Math.Pow(2, Math.Min(ConsecutiveFailures, 20)),
        Math.Max(Options.MaxStableFor.TotalMilliseconds, Options.StableFor.TotalMilliseconds)));

    public void OnFallback(long nowMs)
    {
        _openSinceMs = -1;
        if (_lastSwitchBackMs != long.MinValue && nowMs - _lastSwitchBackMs < Options.FailWindow.TotalMilliseconds)
        { ConsecutiveFailures++; LastProblem = "the GPU renderer fell back again " + (nowMs - _lastSwitchBackMs) + " ms after switching back"; }
        else ConsecutiveFailures = 0;
        State = SwitchBackState.Waiting;
        CheckLimits();
    }

    // reason null = gate open.
    public SwitchBackDecision Poll(string? gateReason, long nowMs)
    {
        if (State != SwitchBackState.Waiting) return SwitchBackDecision.None;
        if (gateReason is not null) { _openSinceMs = -1; return SwitchBackDecision.Wait; }
        if (_openSinceMs < 0) _openSinceMs = nowMs;
        return nowMs - _openSinceMs >= RequiredStable.TotalMilliseconds ? SwitchBackDecision.SwitchBack : SwitchBackDecision.Wait;
    }

    public long OpenForMs(long nowMs) => State == SwitchBackState.Waiting && _openSinceMs >= 0 ? nowMs - _openSinceMs : 0;

    public void OnSwitchedBack(long nowMs)
    {
        Attempts++; SwitchBacks++; _lastSwitchBackMs = nowMs; _openSinceMs = -1;
        State = SwitchBackState.Idle;
    }

    public void OnSwitchBackFailed(long nowMs, string reason)
    {
        Attempts++; ConsecutiveFailures++; LastProblem = reason; _openSinceMs = -1;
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

internal interface IRendererSwitchHost
{
    string? FallbackReason { get; set; }
    // Renderers are never replaced while inside Draw.
    bool InDraw { get; }
    bool Disposed { get; }
    IRenderer CreateSoftware(string reason);
    void Close();
    IRenderer? TryCreateGpu(out string? reason);
    // Handled later from the message loop, never inside Draw.
    void PostFallbackRequest();
    void SetPollTimer(TimeSpan interval);
    // The atlas changed: full refresh and a forced frame.
    void AfterSwitch();
    void Log(string line);
    void ReportException(string what, Exception e);
}

// Switches between the gated GPU renderer and software-gdi, always from the message loop: a fallback request from inside
// Draw is posted and handled later; the way back is polled on a timer.
internal sealed class RendererSwitcher
{
    readonly IRendererSwitchHost _host;
    readonly GatedRendererLifetime _rendering;
    readonly Func<long> _clockMs;
    readonly ConcurrentQueue<Action> _fallbacks = new();
    string _gpuName = "";
    long _fellBackAtMs;

    public RendererSwitcher(IRendererSwitchHost host, GatedRendererLifetime rendering, Func<string?> gate,
        SwitchBackOptions options, Func<long>? clockMs = null)
    {
        _host = host; _rendering = rendering; Gate = gate;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        Policy = new SwitchBackPolicy(options);
    }

    public Func<string?> Gate { get; }
    public SwitchBackPolicy Policy { get; }
    public int Switches { get; private set; }
    public bool Polling { get; private set; }
    public int PollsDeferred { get; private set; }

    public void Attach()
    {
        if (_rendering.Current is not IPresentGatedRenderer gated) return;
        _gpuName = _rendering.Current.Info.Renderer;
        string prefix = _gpuName == "wgpu" ? "wgpu presenting stayed blocked: " : _gpuName + ": ";
        gated.PresentPrecondition = Gate;
        _rendering.Watch(PostFallback, why =>
        {
            var reason = prefix + why;
            _host.FallbackReason = reason;
            return _host.CreateSoftware(reason);
        }, _ => AfterFallback(), (why, error) =>
        {
            _host.FallbackReason ??= prefix + why;
            _host.ReportException($"renderer fallback ({why}); closing window", error);
        }, _host.Close);
    }

    void PostFallback(Action transition) { _fallbacks.Enqueue(transition); _host.PostFallbackRequest(); }

    // Defers again if a native call reentered Draw.
    public void HandleFallbackRequest()
    {
        if (!_fallbacks.TryDequeue(out var transition) || _host.Disposed) return;
        if (_host.InDraw) PostFallback(transition);
        else transition();
    }

    void AfterFallback()
    {
        Switches++;
        _fellBackAtMs = _clockMs();
        _host.Log("renderer switched to software-gdi: " + _host.FallbackReason);
        _host.AfterSwitch();
        Policy.OnFallback(_fellBackAtMs);
        if (Policy.State == SwitchBackState.Waiting)
        {
            _host.Log($"will switch back to {_gpuName} once the present gate stays open for {Policy.RequiredStable.TotalMilliseconds:0} ms");
            StartPolling();
        }
        else _host.Log("staying on software-gdi: " + Policy.LastProblem);
    }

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
        IRenderer? gpu; string? reason;
        try { gpu = _host.TryCreateGpu(out reason); }
        catch (Exception e) { gpu = null; reason = e.GetType().Name + ": " + e.Message; }
        if (gpu is null)
        {
            Policy.OnSwitchBackFailed(now, reason ?? "unknown");
            if (Policy.State == SwitchBackState.Waiting)
            {
                _host.Log($"switch back to {_gpuName} failed ({reason}); retrying after the gate stays open for {Policy.RequiredStable.TotalMilliseconds:0} ms");
                StartPolling();
            }
            else _host.Log("staying on software-gdi: " + Policy.LastProblem);
            return;
        }
        var old = _rendering.Current;
        try { _rendering.Replace(gpu); }
        catch (Exception error) { _host.ReportException("software-gdi renderer dispose after switch-back", error); }
        if (!ReferenceEquals(old, gpu)) Attach();
        _host.FallbackReason = null;
        Switches++;
        Policy.OnSwitchedBack(now);
        _host.Log($"renderer switched back to {_gpuName}: the present gate stayed open for {openFor} ms ({now - _fellBackAtMs} ms on software-gdi)");
        _host.AfterSwitch();
    }

    void StartPolling() { Polling = true; _host.SetPollTimer(Policy.Options.PollInterval); }
    void StopPolling() { if (!Polling) return; Polling = false; _host.SetPollTimer(TimeSpan.Zero); }
}
