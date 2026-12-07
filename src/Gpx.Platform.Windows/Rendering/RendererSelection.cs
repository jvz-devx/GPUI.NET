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

/// <summary>Picks the Win32 renderer. Auto and Wgpu require a supported factory and a successful swap-chain preflight;
/// a named external factory is responsible for its own HWND presentation. Built-in software fallback records the reason.</summary>
internal static class RendererSelection
{
    /// <summary>The environment variable that forces a preflight failure (tests and evidence runs): "1" means
    /// DXGI_ERROR_NOT_CURRENTLY_AVAILABLE; "0x887A0022" (any hex HRESULT) names the code. Empty or "0" means no forced failure.</summary>
    public const string ForceFailureVariable = "GPX_WINDOWS_FORCE_SURFACE_FAILURE";

    public static DesktopRendererRequest Choice(string? environmentOverride, RendererPreference preference) =>
        DesktopRendererRequest.Parse(environmentOverride, preference);

    public static IRenderer Create(DesktopRendererRequest request, IRendererFactory? factory, Func<SurfacePreflight> preflight,
        Func<IRendererFactory, IRenderer> create, Func<string?, IRenderer> createFallback, out string? reason) =>
        TryCreateWgpu(request, factory, preflight, create, out reason) ?? request.CreateFallback(reason, createFallback);

    /// <summary>Creates the requested external renderer, or returns null with the built-in fallback reason. For Auto and Wgpu,
    /// <paramref name="preflight"/> must pass before creation and startup errors become fallback reasons.</summary>
    public static IRenderer? TryCreateWgpu(DesktopRendererRequest request, IRendererFactory? factory, Func<SurfacePreflight> preflight,
        Func<IRendererFactory, IRenderer> create, out string? reason)
    {
        var choice = request.Choice;
        if (choice == "d3d11") throw new PlatformNotSupportedException("Direct3D11 is not implemented. Use Wgpu for Direct3D 12 or Auto for the platform default.");
        if (request.UsesCpu) { reason = $"GPX_RENDERER/WindowOptions asked for the CPU renderer ('{choice}')"; return null; }
        if (choice == "metal") { reason = "renderer 'metal' is not available on Windows"; return null; }
        if (!request.UsesWgpu && !string.Equals(factory?.Name, request.FactoryName, StringComparison.OrdinalIgnoreCase))
            factory = Renderers.Find(request.FactoryName);
        factory = request.ResolveFactory(factory, SurfaceKind.Win32Hwnd, out reason);
        if (factory is null) return null;
        if (!request.UsesWgpu) return request.TryCreate(factory, create, out reason, out _);
        var pf = preflight();
        if (!pf.Ok)
        {
            reason = "swap-chain preflight failed: " + (pf.Problem ?? "unknown problem")
                + (pf.HResult != 0 ? $" (HRESULT 0x{pf.HResult:X8})" : "")
                + "; wgpu was not started because a failing wgpuSurfaceConfigure aborts the process";
            return null;
        }
        return request.TryCreate(factory, create, out reason, out _);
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
