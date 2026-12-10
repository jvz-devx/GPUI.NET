// Win32 renderer choice as pure logic (portable tests drive it on every OS). The swap-chain preflight must pass BEFORE a wgpu
// surface exists: wgpu-native aborts the process when wgpuSurfaceConfigure fails (a Rust panic in an extern "C" function cannot
// unwind into .NET), so a failure must be predicted up front and answered with the labelled software fallback.
namespace Gpx.Platform.Windows.Rendering;

internal readonly record struct SurfacePreflight(bool Ok, string? Problem, int HResult = 0, string? Note = null)
{
    // What CreateSwapChain returns without an interactive desktop (session 0).
    public const int DxgiNotCurrentlyAvailable = unchecked((int)0x887A0022);
    public static SurfacePreflight Passed(string? note = null) => new(true, null, 0, note);
    public static SurfacePreflight Fail(string problem, int hresult = 0, string? note = null) => new(false, problem, hresult, note);
}

// Auto and Wgpu need a supported factory and a passing preflight; a named external factory owns its HWND presentation.
internal static class RendererSelection
{
    // "1" = DXGI_ERROR_NOT_CURRENTLY_AVAILABLE, "0x887A0022" (any hex HRESULT) names the code; empty or "0" = no forced failure.
    public const string ForceFailureVariable = "GPX_WINDOWS_FORCE_SURFACE_FAILURE";

    public static DesktopRendererRequest Choice(string? environmentOverride, RendererPreference preference) =>
        DesktopRendererRequest.Parse(environmentOverride, preference);

    public static IRenderer Create(DesktopRendererRequest request, IRendererFactoryBackend? factory, Func<SurfacePreflight> preflight,
        Func<IRendererFactoryBackend, IRenderer> create, Func<string?, IRenderer> createFallback, out string? reason) =>
        Select(request, factory, preflight).Create(create, createFallback, out reason);

    // Null = built-in fallback with the reason. For Auto and Wgpu the preflight must pass and startup errors become fallback reasons.
    public static IRenderer? TryCreateWgpu(DesktopRendererRequest request, IRendererFactoryBackend? factory, Func<SurfacePreflight> preflight,
        Func<IRendererFactoryBackend, IRenderer> create, out string? reason) =>
        Select(request, factory, preflight).TryCreate(create, out reason, out _);

    static DesktopRendererRequest.Selection Select(DesktopRendererRequest request, IRendererFactoryBackend? factory, Func<SurfacePreflight> preflight) =>
        request.Select(SurfaceKind.Win32Hwnd, "renderer 'metal' is not available on Windows", factory,
            preflight: () => PreflightProblem(preflight()));

    static string? PreflightProblem(SurfacePreflight result) => result.Ok ? null
        : "swap-chain preflight failed: " + (result.Problem ?? "unknown problem")
            + (result.HResult != 0 ? $" (HRESULT 0x{result.HResult:X8})" : "")
            + "; wgpu was not started because a failing wgpuSurfaceConfigure aborts the process";

    // Unset, empty or "0": null; "1"/"true": the DXGI code; hex or decimal: that HRESULT; anything else: the DXGI code.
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

    // A forced failure wins; an invisible window station (session 0, OpenSSH, services) fails; otherwise the probe decides
    // (null = skipped) and an inconclusive probe passes.
    public static SurfacePreflight Decide(int? forcedFailure, bool windowStationVisible, uint sessionId, DxgiProbeResult? probe)
    {
        if (forcedFailure is { } hr) return SurfacePreflight.Fail($"forced by {ForceFailureVariable}", hr);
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

    // "No swap chain is possible in this session" (fall back), not "the probe itself could not run" (inconclusive).
    public static bool IsSwapChainUnavailable(int hresult) => hresult == SurfacePreflight.DxgiNotCurrentlyAvailable;
}

internal enum DxgiProbeOutcome { SwapChainCreated, SwapChainUnavailable, Inconclusive }

internal readonly record struct DxgiProbeResult(DxgiProbeOutcome Outcome, int HResult, string Detail)
{
    public static DxgiProbeResult FromHResult(int hr) =>
        hr >= 0 ? new(DxgiProbeOutcome.SwapChainCreated, hr, "S_OK")
        : RendererSelection.IsSwapChainUnavailable(hr) ? new(DxgiProbeOutcome.SwapChainUnavailable, hr, $"0x{hr:X8}")
        : new(DxgiProbeOutcome.Inconclusive, hr, $"D3D11CreateDeviceAndSwapChain 0x{hr:X8}");
}
