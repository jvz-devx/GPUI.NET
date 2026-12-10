// Windows side of the swap-chain preflight, run before any wgpu surface exists. On a Windows VM a window opened from OpenSSH
// (session 0, invisible window station) made CreateSwapChain return 0x887A0022 and wgpu-native aborted inside wgpuSurfaceConfigure.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Rendering;

// The environment part runs every time; the DXGI probe at most once per process, and only outside the interactive console
// session or when GPX_WINDOWS_SURFACE_PROBE=1 asks for it. GPX_WINDOWS_SURFACE_PROBE=0 skips it.
[SupportedOSPlatform("windows")]
internal static unsafe class SwapChainPreflight
{
    static DxgiProbeResult? s_probe;
    // Tests replace the whole preflight with this (null = the real one).
    internal static Func<SurfacePreflight>? Override { get; set; }
    internal static SurfacePreflight? Last { get; private set; }

    public static SurfacePreflight Run()
    {
        if (Override is { } o) return Remember(o());
        int? forced = RendererSelection.ParseForcedFailure(Environment.GetEnvironmentVariable(RendererSelection.ForceFailureVariable));
        bool visible = WindowsEnvironment.WindowStationVisible;
        DxgiProbeResult? probe = null;
        if (forced is null && visible && ShouldProbe()) probe = s_probe ??= Probe();
        return Remember(RendererSelection.Decide(forced, visible, WindowsEnvironment.SessionId, probe));
    }

    static SurfacePreflight Remember(SurfacePreflight result) { Last = result; return result; }

    static bool ShouldProbe() => Environment.GetEnvironmentVariable("GPX_WINDOWS_SURFACE_PROBE") switch
    { "1" => true, "0" => false, _ => WindowsEnvironment.SessionKind != "interactive-console" };

    // Hidden, never shown 8x8 popup. Any HRESULT other than DXGI_ERROR_NOT_CURRENTLY_AVAILABLE is inconclusive (wgpu is still tried).
    internal static DxgiProbeResult Probe()
    {
        nint hwnd = 0;
        try
        {
            fixed (char* cls = "STATIC")
                hwnd = User32.CreateWindowExW(0, cls, null, 0x80000000 /* WS_POPUP */, 0, 0, 8, 8, 0, 0, Kernel32.GetModuleHandleW(null), null);
            if (hwnd == 0) return new(DxgiProbeOutcome.Inconclusive, 0, $"probe window: CreateWindowExW error {Marshal.GetLastPInvokeError()}");
            var desc = new DXGI_SWAP_CHAIN_DESC
            {
                Width = 8, Height = 8, Format = 87 /* DXGI_FORMAT_B8G8R8A8_UNORM */, SampleCount = 1, SampleQuality = 0,
                BufferUsage = 0x20 /* DXGI_USAGE_RENDER_TARGET_OUTPUT */, BufferCount = 2, OutputWindow = hwnd, Windowed = 1,
                SwapEffect = 4 /* DXGI_SWAP_EFFECT_FLIP_DISCARD */,
            };
            nint swapChain = 0, device = 0, context = 0; int level = 0;
            int hr = D3D11.D3D11CreateDeviceAndSwapChain(0, 1 /* D3D_DRIVER_TYPE_HARDWARE */, 0, 0x20 /* BGRA_SUPPORT */, null, 0, 7 /* D3D11_SDK_VERSION */,
                &desc, &swapChain, &device, &level, &context);
            Com.Release((void*)swapChain); Com.Release((void*)context); Com.Release((void*)device);
            return DxgiProbeResult.FromHResult(hr);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        { return new(DxgiProbeOutcome.Inconclusive, 0, "d3d11.dll: " + e.GetType().Name); }
        finally { if (hwnd != 0) User32.DestroyWindow(hwnd); }
    }
}
