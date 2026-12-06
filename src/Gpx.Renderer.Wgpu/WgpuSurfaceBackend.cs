using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

// Lane WG1: the native-surface calls of WgpuRenderer behind one small seam, so the configure/acquire state machine can be tested
// with a fake surface (tests/Gpx.Wgpu.Tests/SurfaceGateTests.cs) and never reaches wgpuSurfaceConfigure in a state where wgpu-native
// would panic. Pinned wgpu-native v29.0.1.1 (src/lib.rs, wgpuSurfaceConfigure → handle_error_fatal) turns every
// ConfigureSurfaceError into a Rust panic inside an extern "C" function, which aborts the process; there is no error-returning
// variant and the error never reaches the device's error sink, so error scopes do not help (docs/WGPU.md section 5a).

/// <summary>Surface capabilities copied out of WGPUSurfaceCapabilities (the native arrays are freed right away).</summary>
internal sealed record SurfaceCaps(WGPUTextureFormat[] Formats, WGPUCompositeAlphaMode[] AlphaModes, WGPUPresentMode[] PresentModes, ulong Usages);

/// <summary>The native surface operations the renderer needs. The native implementation calls wgpu-native directly;
/// <see cref="Configure"/> there aborts the process on any error, so callers validate first (WgpuRenderer.TryConfigure).</summary>
internal unsafe interface ISurfaceBackend : IDisposable
{
    /// <summary>Current capabilities for the adapter, or null when wgpu reports an error. Never aborts.</summary>
    SurfaceCaps? GetCapabilities(nint adapter);
    /// <summary>wgpuSurfaceConfigure. Aborts the process (native) on any configure error.</summary>
    void Configure(WGPUSurfaceConfiguration* config);
    /// <summary>wgpuSurfaceGetCurrentTexture: status and texture (0 when none). Aborts (native) when the surface is not configured.</summary>
    WGPUSurfaceGetCurrentTextureStatus GetCurrentTexture(out nint texture);
    /// <summary>wgpuSurfacePresent.</summary>
    WGPUStatus Present();
}

/// <summary>ISurfaceBackend over a real WGPUSurface (CAMetalLayer, HWND, Wayland, Xlib). Owns the surface handle.</summary>
internal sealed unsafe class NativeSurfaceBackend(nint surface) : ISurfaceBackend
{
    nint _surface = surface;
    bool _configured;

    public SurfaceCaps? GetCapabilities(nint adapter)
    {
        if (_surface == 0) return null;
        WGPUSurfaceCapabilities caps = default;
        if (wgpuSurfaceGetCapabilities(_surface, adapter, &caps) != WGPUStatus.Success) return null;
        try
        {
            if (caps.AlphaModeCount > int.MaxValue || (caps.AlphaModeCount != 0 && caps.AlphaModes == null)) return null;
            return new SurfaceCaps(
                new Span<WGPUTextureFormat>(caps.Formats, (int)caps.FormatCount).ToArray(),
                new Span<WGPUCompositeAlphaMode>(caps.AlphaModes, (int)caps.AlphaModeCount).ToArray(),
                new Span<WGPUPresentMode>(caps.PresentModes, (int)caps.PresentModeCount).ToArray(),
                caps.Usages);
        }
        finally { wgpuSurfaceCapabilitiesFreeMembers(caps); }
    }

    public void Configure(WGPUSurfaceConfiguration* config)
    {
        wgpuSurfaceConfigure(_surface, config);
        _configured = true;
    }

    public WGPUSurfaceGetCurrentTextureStatus GetCurrentTexture(out nint texture)
    {
        WGPUSurfaceTexture st = default;
        wgpuSurfaceGetCurrentTexture(_surface, &st);
        texture = st.Texture;
        return st.Status;
    }

    public WGPUStatus Present() => wgpuSurfacePresent(_surface);

    public void Dispose()
    {
        if (_surface == 0) return;
        if (_configured) wgpuSurfaceUnconfigure(_surface);
        wgpuSurfaceRelease(_surface);
        _surface = 0; _configured = false;
    }
}
