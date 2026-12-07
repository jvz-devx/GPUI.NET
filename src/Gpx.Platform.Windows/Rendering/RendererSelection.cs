// Renderer choice for a Win32 window, as pure logic (lane W2): which renderer the window asked for, whether the wgpu factory may be
// used, and the swap-chain preflight that must pass BEFORE a wgpu surface is created. wgpu-native aborts the process when
// wgpuSurfaceConfigure fails (a Rust panic in an extern "C" function cannot unwind into .NET), so a failure must be predicted up front
// and answered with the labelled software fallback instead. No P/Invoke here: the portable tests drive this on every OS.
namespace Gpx.Platform.Windows.Rendering;

/// <summary>Outcome of the swap-chain preflight run before a wgpu surface is created on a window.</summary>
/// <param name="Ok">True when a GPU swap chain is expected to work here.</param>
/// <param name="Problem">Why it will not work (null when <paramref name="Ok"/>).</param>
/// <param name="HResult">The HRESULT the failure maps to (0 when unknown or Ok), e.g. DXGI_ERROR_NOT_CURRENTLY_AVAILABLE.</param>
/// <param name="Note">Extra evidence (which checks ran, an inconclusive probe result), for diagnostics.</param>
internal readonly record struct SurfacePreflight(bool Ok, string? Problem, int HResult = 0, string? Note = null)
{
    /// <summary>DXGI_ERROR_NOT_CURRENTLY_AVAILABLE: what CreateSwapChain returns without an interactive desktop (Windows evidence: session 0).</summary>
    public const int DxgiNotCurrentlyAvailable = unchecked((int)0x887A0022);
    /// <summary>A passed preflight.</summary>
    public static SurfacePreflight Passed(string? note = null) => new(true, null, 0, note);
    /// <summary>A failed preflight.</summary>
    public static SurfacePreflight Fail(string problem, int hresult = 0, string? note = null) => new(false, problem, hresult, note);
}

/// <summary>Picks the renderer of a Win32 window: the registered "wgpu" factory when it is asked for (Auto or Wgpu), supports HWND
/// surfaces and the swap-chain preflight passes; otherwise the caller uses the software-gdi fallback with <c>reason</c> as its
/// RendererFallbackReason.</summary>
internal static class RendererSelection
{
    /// <summary>The environment variable that forces a preflight failure (tests and evidence runs): "1" means
    /// DXGI_ERROR_NOT_CURRENTLY_AVAILABLE; "0x887A0022" (any hex HRESULT) names the code. Empty or "0" means no forced failure.</summary>
    public const string ForceFailureVariable = "GPX_WINDOWS_FORCE_SURFACE_FAILURE";

    /// <summary>The renderer asked for: GPX_RENDERER (lower-cased) when set, else the window option ("auto", "wgpu", "d3d11", "metal", "software").</summary>
    public static string Choice(string? environmentOverride, RendererPreference preference) =>
        environmentOverride?.ToLowerInvariant() ?? preference switch
        {
            RendererPreference.Wgpu => "wgpu", RendererPreference.Direct3D11 => "d3d11", RendererPreference.Metal => "metal",
            RendererPreference.CoreGraphics => "software", _ => "auto",
        };

    /// <summary>Creates the wgpu renderer, or returns null with the fallback reason. <paramref name="preflight"/> runs only when wgpu is
    /// asked for and the factory supports HWND surfaces; <paramref name="create"/> runs only after the preflight passed, so a predicted
    /// swap-chain failure never reaches wgpu-native. Exceptions from <paramref name="create"/> become the reason (and go to
    /// <paramref name="report"/> when wgpu was asked for explicitly).</summary>
    public static IRenderer? TryCreateWgpu(string choice, IRendererFactory? factory, Func<SurfacePreflight> preflight,
        Func<IRendererFactory, IRenderer> create, out string? reason, Action<Exception>? report = null)
    {
        reason = null;
        if (choice == "d3d11") throw new PlatformNotSupportedException("Direct3D11 is not implemented. Use Wgpu for Direct3D 12 or Auto for the platform default.");
        if (choice is "software" or "cpu") { reason = $"GPX_RENDERER/WindowOptions asked for the CPU renderer ('{choice}')"; return null; }
        if (choice is not ("auto" or "wgpu")) { reason = $"renderer '{choice}' is not available on Windows (wgpu or software only)"; return null; }
        if (factory is null) { reason = "no \"wgpu\" IRendererFactory registered (Renderers.Register)"; return null; }
        if (!factory.Supports(SurfaceKind.Win32Hwnd)) { reason = "wgpu factory does not support Win32Hwnd surfaces"; return null; }
        var pf = preflight();
        if (!pf.Ok)
        {
            reason = "swap-chain preflight failed: " + (pf.Problem ?? "unknown problem")
                + (pf.HResult != 0 ? $" (HRESULT 0x{pf.HResult:X8})" : "")
                + "; wgpu was not started because a failing wgpuSurfaceConfigure aborts the process";
            return null;
        }
        try { return create(factory); }
        catch (Exception e)
        {
            reason = "wgpu CreateForSurface failed: " + e.Message;
            if (choice == "wgpu") report?.Invoke(e);
            return null;
        }
    }

    /// <summary>Parses <see cref="ForceFailureVariable"/>: null when unset, empty or "0"; "1"/"true" map to
    /// <see cref="SurfacePreflight.DxgiNotCurrentlyAvailable"/>; "0x…" or decimal give that HRESULT; anything else maps to the DXGI code.</summary>
    public static int? ParseForcedFailure(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v == "0") return null;
        if (v.Equals("1", StringComparison.Ordinal) || v.Equals("true", StringComparison.OrdinalIgnoreCase)) return SurfacePreflight.DxgiNotCurrentlyAvailable;
        if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(v.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex))
            return hex == 0 ? null : unchecked((int)hex);
        if (int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var dec)) return dec == 0 ? null : dec;
        return SurfacePreflight.DxgiNotCurrentlyAvailable;
    }

    /// <summary>The preflight decision from environment facts (pure): a forced failure wins; a window station that is not visible
    /// (session 0, OpenSSH, services) fails with DXGI_ERROR_NOT_CURRENTLY_AVAILABLE, as on the Windows VM; otherwise
    /// <paramref name="probe"/> (the DXGI swap-chain probe, or null when it was skipped) decides, and an inconclusive probe passes.</summary>
    public static SurfacePreflight Decide(int? forcedFailure, bool windowStationVisible, uint sessionId, DxgiProbeResult? probe)
    {
        if (forcedFailure is { } hr)
            return SurfacePreflight.Fail($"forced by {ForceFailureVariable}", hr);
        if (!windowStationVisible)
            return SurfacePreflight.Fail($"no interactive desktop: this process's window station is not visible (session {sessionId}, e.g. "
                + "OpenSSH or a service), where DXGI cannot create swap chains", SurfacePreflight.DxgiNotCurrentlyAvailable);
        if (probe is not { } p) return SurfacePreflight.Passed("window station visible; DXGI probe skipped");
        return p.Outcome switch
        {
            DxgiProbeOutcome.SwapChainCreated => SurfacePreflight.Passed("window station visible; DXGI flip-model swap chain created on a probe window"),
            DxgiProbeOutcome.SwapChainUnavailable => SurfacePreflight.Fail("DXGI could not create a swap chain on a probe window", p.HResult),
            _ => SurfacePreflight.Passed($"window station visible; DXGI probe inconclusive ({p.Detail}), wgpu is tried"),
        };
    }

    /// <summary>True for the HRESULTs that mean "no swap chain is possible in this session" (fall back) rather than "the probe itself
    /// could not run" (inconclusive): DXGI_ERROR_NOT_CURRENTLY_AVAILABLE.</summary>
    public static bool IsSwapChainUnavailable(int hresult) => hresult == SurfacePreflight.DxgiNotCurrentlyAvailable;
}

/// <summary>What the DXGI swap-chain probe found.</summary>
internal enum DxgiProbeOutcome
{
    /// <summary>A D3D11 device and a flip-model swap chain were created (and released).</summary>
    SwapChainCreated,
    /// <summary>Swap-chain creation failed with an HRESULT that means no swap chain is possible here.</summary>
    SwapChainUnavailable,
    /// <summary>The probe could not decide (d3d11 missing, no hardware device, unexpected HRESULT).</summary>
    Inconclusive,
}

/// <summary>Result of the DXGI swap-chain probe.</summary>
internal readonly record struct DxgiProbeResult(DxgiProbeOutcome Outcome, int HResult, string Detail)
{
    /// <summary>Classifies the HRESULT of D3D11CreateDeviceAndSwapChain.</summary>
    public static DxgiProbeResult FromHResult(int hr) =>
        hr >= 0 ? new(DxgiProbeOutcome.SwapChainCreated, hr, "S_OK")
        : RendererSelection.IsSwapChainUnavailable(hr) ? new(DxgiProbeOutcome.SwapChainUnavailable, hr, $"0x{hr:X8}")
        : new(DxgiProbeOutcome.Inconclusive, hr, $"D3D11CreateDeviceAndSwapChain 0x{hr:X8}");
}
