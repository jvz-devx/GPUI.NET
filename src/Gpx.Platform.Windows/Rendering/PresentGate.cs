// The wgpu renderer's "can present" precondition. SwapChainPreflight protects window creation; this gate protects every later
// configure and acquire: a desktop that goes away (RDP disconnect, session switch, invisible window station) makes DXGI refuse the
// swap chain, and wgpu-native aborts the process when wgpuSurfaceConfigure fails. The checks are cheap (no device creation); when
// they pass again after a block, one DXGI probe (at most once per second) must confirm a swap chain before reconfiguring.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Rendering;

// SessionConnectState is WTS_CONNECTSTATE_CLASS (null = unknown); ForcedBlock comes from GPX_WINDOWS_FORCE_PRESENT_BLOCK.
internal readonly record struct WindowsPresentFacts(bool WindowAlive, bool WindowStationVisible, int? SessionConnectState, string? ForcedBlock);

// Check() returns null when the surface may be configured and presented now, otherwise why not.
internal sealed partial class WindowsPresentGate
{
    // "1"/"true" forces the gate closed; read on every check.
    public const string ForceBlockVariable = "GPX_WINDOWS_FORCE_PRESENT_BLOCK";
    // Posted by the window to itself; handled outside Draw.
    internal const uint WM_GPX_RENDERER_FALLBACK = WM.APP + 0x47;
    const long ProbeIntervalMs = 1000;

    readonly Func<WindowsPresentFacts> _facts;
    readonly Func<string?>? _recoveryProbe;
    readonly Func<long> _clockMs;
    bool _blocked; string? _reason;
    long _lastProbeMs = long.MinValue;

    // recoveryProbe runs when the facts pass again after a block: null when a swap chain can be created (or it cannot tell).
    public WindowsPresentGate(Func<WindowsPresentFacts> facts, Func<string?>? recoveryProbe = null, Func<long>? clockMs = null)
    { _facts = facts; _recoveryProbe = recoveryProbe; _clockMs = clockMs ?? (() => Environment.TickCount64); }

    [SupportedOSPlatform("windows")]
    public static WindowsPresentGate ForWindow(nint hwnd)
    {
        var session = new SessionStateCache();
        Func<string?>? probe = Environment.GetEnvironmentVariable("GPX_WINDOWS_SURFACE_PROBE") == "0" ? null : ProbeSwapChain;
        return new WindowsPresentGate(() => new WindowsPresentFacts(
            User32.IsWindow(hwnd) != 0, WindowsEnvironment.WindowStationVisible, session.Get(), ForcedBlockFromEnvironment()), probe);
    }

    public long Blocks { get; private set; }
    public long ProbeRuns { get; private set; }
    public long Reopens { get; private set; }
    public string? Reason => _blocked ? _reason : null;

    // Called by the renderer on the UI thread.
    public string? Check()
    {
        var reason = Decide(_facts());
        if (reason is not null) { _blocked = true; _reason = reason; Blocks++; return reason; }
        if (!_blocked) return null;
        if (_recoveryProbe is not null)
        {
            long now = _clockMs();
            if (_lastProbeMs != long.MinValue && now - _lastProbeMs < ProbeIntervalMs) { Blocks++; return _reason; }
            _lastProbeMs = now; ProbeRuns++;
            if (_recoveryProbe() is { } probeReason) { _reason = probeReason; Blocks++; return probeReason; }
        }
        _blocked = false; _reason = null; _lastProbeMs = long.MinValue; Reopens++;
        return null;
    }

    // WTSDisconnected and later states block; WTSActive, Connected, ConnectQuery, Shadow and unknown pass.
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

    public static string ConnectStateName(int state) => state switch
    {
        0 => "WTSActive", 1 => "WTSConnected", 2 => "WTSConnectQuery", 3 => "WTSShadow", 4 => "WTSDisconnected",
        5 => "WTSIdle", 6 => "WTSListen", 7 => "WTSReset", 8 => "WTSDown", 9 => "WTSInit", _ => "state " + state,
    };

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

    // Fast path on the active physical console session (single KUSER_SHARED_DATA read via WTSGetActiveConsoleSessionId,
    // zero RPC/ALPC); only falls back to WTSQuerySessionInformationW (cached 100 ms) on RDP, user switches, or session 0.
    internal sealed unsafe partial class SessionStateCache
    {
        readonly Func<uint> _currentSessionId;
        readonly Func<uint> _activeConsoleSessionId;
        readonly Func<int?> _queryWts;
        readonly Func<long> _clockMs;
        uint _sessionId;
        bool _hasSessionId;
        long _at = long.MinValue;
        int? _state;

        [SupportedOSPlatform("windows")]
        public SessionStateCache() : this(
            () => WindowsEnvironment.SessionId,
            () => WindowsEnvironment.ActiveConsoleSessionId,
            Query,
            () => Environment.TickCount64) { }

        internal SessionStateCache(Func<uint> currentSessionId, Func<uint> activeConsoleSessionId, Func<int?> queryWts, Func<long> clockMs)
        {
            _currentSessionId = currentSessionId;
            _activeConsoleSessionId = activeConsoleSessionId;
            _queryWts = queryWts;
            _clockMs = clockMs;
        }

        public int? Get()
        {
            if (!_hasSessionId) { _sessionId = _currentSessionId(); _hasSessionId = true; }
            if (_sessionId != 0 && _sessionId != 0xFFFFFFFFu && _activeConsoleSessionId() == _sessionId)
            {
                _at = long.MinValue;
                return 0; // WTSActive
            }
            long now = _clockMs();
            if (_at != long.MinValue && now - _at < 100) return _state;
            _at = now;
            return _state = _queryWts();
        }

        [SupportedOSPlatform("windows")]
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
