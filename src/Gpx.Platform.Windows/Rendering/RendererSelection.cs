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

// Both built-in D3D11 and registered wgpu need a passing preflight. Named external factories own their HWND presentation.
internal static class RendererSelection
{
    // "1" = DXGI_ERROR_NOT_CURRENTLY_AVAILABLE, "0x887A0022" (any hex HRESULT) names the code; empty or "0" = no forced failure.
    public const string ForceFailureVariable = "GPX_WINDOWS_FORCE_SURFACE_FAILURE";

    public static DesktopRendererRequest Choice(string? environmentOverride, RendererPreference preference) =>
        DesktopRendererRequest.Parse(environmentOverride, preference);

    // Keep the original request for retries, but read the current HWND size and scale each time we create a renderer.
    internal sealed class Startup(DesktopRendererRequest request, Func<SurfacePreflight> preflight,
        Func<IRendererFactoryBackend, IRenderer> create, Func<IRenderer> createDirect3D11,
        Func<string, IRendererFactoryBackend?>? find = null)
    {
        public IRenderer Create(Func<string?, IRenderer> createFallback, out string? reason)
        {
            if (TryCreateGpu(out reason) is { } renderer) return renderer;
            var fallback = createFallback(reason);
            request.ReportFallback(reason, fallback.Info.Renderer);
            return fallback;
        }

        /// <summary>Why Auto did not use Direct3D 11 the last time it created a renderer (null when it did, or for other choices).</summary>
        public string? Direct3D11Skipped { get; private set; }

        public IRenderer? TryCreateGpu(out string? reason)
        {
            if (request.IsAutomatic) return TryCreateAutomatic(out reason);
            try
            {
                var selection = request.Select(SurfaceKind.Win32Hwnd, "renderer 'metal' is not available on Windows",
                    find: find ?? Renderers.FindBackend, preflight: () => PreflightProblem(preflight(), request.UsesWgpu));
                if (!request.UsesDirect3D11) return selection.TryCreate(create, out reason, out _);
                reason = selection.Reason;
                return reason is null ? createDirect3D11() : null;
            }
            catch (Exception error) when (request.UsesDirect3D11)
            {
                reason = $"d3d11 startup failed: {error.Message}";
                return null;
            }
        }

        // Auto: the built-in Direct3D 11 renderer on a hardware FL11_0 device first (precompiled shaders, so no compile on the
        // first frame), then the registered wgpu factory (DX12, or WARP where it picks it), then the caller's software-gdi. Both
        // GPU renderers need a DXGI swap chain on the HWND, so one preflight covers both.
        IRenderer? TryCreateAutomatic(out string? reason)
        {
            Direct3D11Skipped = null;
            reason = PreflightProblem(preflight(), wgpu: true);
            if (reason is not null) return null;
            try { return createDirect3D11(); }
            catch (Exception error) { Direct3D11Skipped = $"d3d11 startup failed: {error.Message}"; }
            var selection = request.Select(SurfaceKind.Win32Hwnd, "renderer 'metal' is not available on Windows",
                find: find ?? Renderers.FindBackend);
            var renderer = selection.TryCreate(create, out reason, out _);
            if (renderer is null) reason = Direct3D11Skipped + "; " + reason;
            return renderer;
        }
    }

    static string? PreflightProblem(SurfacePreflight result, bool wgpu) => result.Ok ? null
        : (wgpu ? "" : "d3d11 ") + "swap-chain preflight failed: " + (result.Problem ?? "unknown problem")
            + (result.HResult != 0 ? $" (HRESULT 0x{result.HResult:X8})" : "")
            + (wgpu ? "; wgpu was not started because a failing wgpuSurfaceConfigure aborts the process" : "");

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
            _ => SurfacePreflight.Passed($"window station visible; DXGI probe inconclusive ({p.Detail})"),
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
