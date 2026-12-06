// Lane WG1: the Windows "can present" precondition for the wgpu renderer (IPresentGatedRenderer.PresentPrecondition). The swap-chain
// preflight (SwapChainPreflight, lane W2) protects window creation; this gate protects every later configure and acquire: a desktop
// that goes away while the window lives (RDP disconnect, session switch, the window station becoming invisible) would make DXGI refuse
// the swap chain, and wgpu-native aborts the process when wgpuSurfaceConfigure fails. The checks are cheap (no device creation): window
// handle alive, window station visible, Remote Desktop session connect state (cached 100 ms), plus a forced block for tests. When they
// pass again after a block, one DXGI probe (SwapChainPreflight.Probe, at most once per second) confirms a swap chain can be created
// before the renderer is allowed to reconfigure.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>Facts the Windows present gate decides from (gathered per check; portable so tests can supply them).</summary>
/// <param name="WindowAlive">IsWindow(hwnd): the window handle still exists.</param>
/// <param name="WindowStationVisible">The process's window station is visible (false for OpenSSH, services, session 0).</param>
/// <param name="SessionConnectState">WTS_CONNECTSTATE_CLASS of this process's session (0 Active … 9 Init), null when unknown.</param>
/// <param name="ForcedBlock">Non-null when a test or evidence run forces a block (GPX_WINDOWS_FORCE_PRESENT_BLOCK).</param>
public readonly record struct WindowsPresentFacts(bool WindowAlive, bool WindowStationVisible, int? SessionConnectState, string? ForcedBlock);

/// <summary>The Windows precondition handed to a gated GPU renderer (<see cref="IPresentGatedRenderer"/>): <see cref="Check"/> returns null
/// when the surface may be configured and presented now, otherwise why not. Created by <see cref="WindowsWindow"/> for its wgpu renderer.</summary>
public sealed partial class WindowsPresentGate
{
    /// <summary>Environment variable that forces the gate closed while set to "1"/"true" (read on every check; tests and evidence runs).</summary>
    public const string ForceBlockVariable = "GPX_WINDOWS_FORCE_PRESENT_BLOCK";
    /// <summary>Window message the window posts to itself when the renderer asks for the software fallback (handled outside Draw).</summary>
    internal const uint WM_GPX_RENDERER_FALLBACK = WM.APP + 0x47;
    const long ProbeIntervalMs = 1000;

    readonly Func<WindowsPresentFacts> _facts;
    readonly Func<string?>? _recoveryProbe;
    readonly Func<long> _clockMs;
    bool _blocked;
    string? _reason;
    long _lastProbeMs = long.MinValue;

    /// <summary>A gate over the given fact source. <paramref name="recoveryProbe"/> runs when the facts pass again after a block and returns
    /// null when a swap chain can be created (or it cannot tell), otherwise why not; null skips it. <paramref name="clockMs"/> defaults to
    /// Environment.TickCount64.</summary>
    public WindowsPresentGate(Func<WindowsPresentFacts> facts, Func<string?>? recoveryProbe = null, Func<long>? clockMs = null)
    {
        _facts = facts;
        _recoveryProbe = recoveryProbe;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
    }

    /// <summary>The real gate for a window: Win32 facts and, unless GPX_WINDOWS_SURFACE_PROBE=0, the DXGI swap-chain probe on recovery.</summary>
    [SupportedOSPlatform("windows")]
    public static WindowsPresentGate ForWindow(nint hwnd)
    {
        var session = new SessionStateCache();
        Func<string?>? probe = Environment.GetEnvironmentVariable("GPX_WINDOWS_SURFACE_PROBE") == "0" ? null : ProbeSwapChain;
        return new WindowsPresentGate(() => new WindowsPresentFacts(
            User32.IsWindow(hwnd) != 0,
            WindowsEnvironment.WindowStationVisible,
            session.Get(),
            ForcedBlockFromEnvironment()), probe);
    }

    /// <summary>Times the gate said no.</summary>
    public long Blocks { get; private set; }
    /// <summary>Recovery probes run (cheap checks passed again after a block).</summary>
    public long ProbeRuns { get; private set; }
    /// <summary>Times the gate opened again after a block.</summary>
    public long Reopens { get; private set; }
    /// <summary>The reason of the current block, null while open.</summary>
    public string? Reason => _blocked ? _reason : null;

    /// <summary>Null when the renderer may configure and present now; otherwise the reason. Called by the renderer on the UI thread.</summary>
    public string? Check()
    {
        var reason = Decide(_facts());
        if (reason is not null) { _blocked = true; _reason = reason; Blocks++; return reason; }
        if (!_blocked) return null;
        if (_recoveryProbe is not null)
        {
            long now = _clockMs();
            if (_lastProbeMs != long.MinValue && now - _lastProbeMs < ProbeIntervalMs) { Blocks++; return _reason; }
            _lastProbeMs = now;
            ProbeRuns++;
            if (_recoveryProbe() is { } probeReason) { _reason = probeReason; Blocks++; return probeReason; }
        }
        _blocked = false; _reason = null; _lastProbeMs = long.MinValue;
        Reopens++;
        return null;
    }

    /// <summary>The decision from facts (pure): forced block, destroyed window, invisible window station, or a session that is not
    /// connected (WTSDisconnected and later states) block; WTSActive, Connected, ConnectQuery, Shadow and unknown pass.</summary>
    public static string? Decide(WindowsPresentFacts f)
    {
        if (f.ForcedBlock is { } forced) return forced;
        if (!f.WindowAlive) return "the window handle no longer exists";
        if (!f.WindowStationVisible)
            return "no interactive desktop: this process's window station is not visible (e.g. OpenSSH, a service), where DXGI cannot create swap chains (0x887A0022)";
        if (f.SessionConnectState is { } s and >= 4)
            return $"the Remote Desktop session is {ConnectStateName(s)} (e.g. RDP disconnected or a user switch): DXGI swap chains are unavailable until it is active again";
        return null;
    }

    /// <summary>WTS_CONNECTSTATE_CLASS name.</summary>
    public static string ConnectStateName(int state) => state switch
    {
        0 => "WTSActive", 1 => "WTSConnected", 2 => "WTSConnectQuery", 3 => "WTSShadow", 4 => "WTSDisconnected",
        5 => "WTSIdle", 6 => "WTSListen", 7 => "WTSReset", 8 => "WTSDown", 9 => "WTSInit", _ => "state " + state,
    };

    /// <summary>The forced block from <see cref="ForceBlockVariable"/>, or null.</summary>
    public static string? ForcedBlockFromEnvironment() =>
        Environment.GetEnvironmentVariable(ForceBlockVariable) is { } v && (v.Trim() == "1" || v.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
            ? $"forced by {ForceBlockVariable}" : null;

    [SupportedOSPlatform("windows")]
    static string? ProbeSwapChain()
    {
        var p = SwapChainPreflight.Probe();
        return p.Outcome == DxgiProbeOutcome.SwapChainUnavailable
            ? $"DXGI still cannot create a swap chain after the desktop came back (HRESULT 0x{p.HResult:X8})" : null;
    }

    /// <summary>WTSQuerySessionInformationW(WTSConnectState) for this process's session, cached for 100 ms (it is an RPC to the
    /// Remote Desktop service and the gate runs every frame).</summary>
    [SupportedOSPlatform("windows")]
    sealed unsafe partial class SessionStateCache
    {
        long _at = long.MinValue;
        int? _state;

        public int? Get()
        {
            long now = Environment.TickCount64;
            if (_at != long.MinValue && now - _at < 100) return _state;
            _at = now;
            _state = Query();
            return _state;
        }

        static int? Query()
        {
            try
            {
                nint buffer = 0; uint bytes = 0;
                if (WTSQuerySessionInformationW(0 /* WTS_CURRENT_SERVER_HANDLE */, 0xFFFFFFFF /* WTS_CURRENT_SESSION */, 8 /* WTSConnectState */, &buffer, &bytes) == 0 || buffer == 0)
                    return null;
                try { return bytes >= 4 ? *(int*)buffer : null; }
                finally { WTSFreeMemory(buffer); }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
        }

        [LibraryImport("wtsapi32.dll")] private static partial int WTSQuerySessionInformationW(nint server, uint sessionId, int infoClass, nint* buffer, uint* bytes);
        [LibraryImport("wtsapi32.dll")] private static partial void WTSFreeMemory(nint memory);
    }
}
