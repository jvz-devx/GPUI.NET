using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Wgpu.Tests;

/// <summary>
/// Lane WG1: an ISurfaceBackend that behaves like a wgpu surface without a window. Configure applies wgpu-core 29's configure_surface
/// rules (device valid, capabilities available, format/alpha/present mode listed, usage subset, non-zero size, no acquired texture
/// outstanding, hal configure succeeds) and records a violation wherever wgpu-native would panic and abort the process. Acquire on an
/// unconfigured surface is a violation too. Surface textures are real wgpu textures on the shared device, so the renderer encodes,
/// presents and reads back through its normal path.
/// </summary>
sealed unsafe class FakeSurface : ISurfaceBackend
{
    public static readonly SurfaceCaps DefaultCaps = new(
        [WGPUTextureFormat.BGRA8Unorm, WGPUTextureFormat.BGRA8UnormSrgb],
        [WGPUCompositeAlphaMode.Opaque],
        [WGPUPresentMode.Fifo],
        Usage.TextureRenderAttachment | Usage.TextureCopySrc);

    /// <summary>What GetCapabilities returns (null: wgpu reports an error).</summary>
    public SurfaceCaps? Caps = DefaultCaps;
    /// <summary>False: the hal-level configure fails (e.g. DXGI 0x887A0022), which wgpu-native turns into an abort.</summary>
    public bool HalConfigureWorks = true;
    /// <summary>Statuses returned by the next acquires (then SuccessOptimal).</summary>
    public readonly Queue<WGPUSurfaceGetCurrentTextureStatus> NextStatuses = new();
    public readonly List<string> Violations = new();
    public int Configures, Acquires, Presents, CapabilityQueries;
    public (uint Width, uint Height, WGPUTextureFormat Format, WGPUCompositeAlphaMode Alpha, ulong Usage) LastConfig;
    public bool Configured, Disposed;
    bool _outstanding;

    public SurfaceCaps? GetCapabilities(nint adapter) { CapabilityQueries++; return Caps; }

    public void Configure(WGPUSurfaceConfiguration* c)
    {
        Configures++;
        var why = WouldAbort(c);
        if (why is not null) { Violations.Add($"configure #{Configures}: {why}"); Configured = false; return; }
        LastConfig = (c->Width, c->Height, c->Format, c->AlphaMode, c->Usage);
        Configured = true;
    }

    string? WouldAbort(WGPUSurfaceConfiguration* c)
    {
        if (WgpuContext.Current is not { } ctx || ctx.DeviceLost) return "device invalid";
        if (Caps is not { } caps || caps.Formats.Length == 0) return "UnsupportedQueueFamily (no capabilities)";
        if (!caps.PresentModes.Contains(c->PresentMode)) return $"UnsupportedPresentMode {c->PresentMode}";
        if (!caps.Formats.Contains(c->Format)) return $"UnsupportedFormat {c->Format}";
        if (c->AlphaMode == WGPUCompositeAlphaMode.Auto
            ? !(caps.AlphaModes.Contains(WGPUCompositeAlphaMode.Opaque) || caps.AlphaModes.Contains(WGPUCompositeAlphaMode.Inherit))
            : !caps.AlphaModes.Contains(c->AlphaMode)) return $"UnsupportedAlphaMode {c->AlphaMode}";
        if ((c->Usage & ~caps.Usages) != 0) return $"UnsupportedUsage 0x{c->Usage:X}";
        if (c->Width == 0 || c->Height == 0) return "ZeroArea";
        if (_outstanding) return "PreviousOutputExists";
        if (!HalConfigureWorks) return "hal configure failed (DXGI 0x887A0022 → InvalidSurface)";
        return null;
    }

    public WGPUSurfaceGetCurrentTextureStatus GetCurrentTexture(out nint texture)
    {
        texture = 0;
        Acquires++;
        if (!Configured) { Violations.Add($"acquire #{Acquires} on an unconfigured surface (wgpuSurfaceGetCurrentTexture aborts)"); return WGPUSurfaceGetCurrentTextureStatus.Error; }
        if (_outstanding) { Violations.Add($"acquire #{Acquires} while a texture is outstanding (AlreadyAcquired)"); return WGPUSurfaceGetCurrentTextureStatus.Error; }
        if (NextStatuses.TryDequeue(out var s) && s is not (WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal or WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal))
            return s;
        var d = new WGPUTextureDescriptor
        {
            Label = WGPUStringView.Null, Usage = Usage.TextureRenderAttachment | Usage.TextureCopySrc, Dimension = WGPUTextureDimension.D2,
            Size = new WGPUExtent3D { Width = LastConfig.Width, Height = LastConfig.Height, DepthOrArrayLayers = 1 },
            Format = LastConfig.Format, MipLevelCount = 1, SampleCount = 1,
        };
        texture = wgpuDeviceCreateTexture(WgpuContext.Current!.Device, &d);
        _outstanding = texture != 0;
        return WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal;
    }

    public WGPUStatus Present()
    {
        if (!_outstanding) { Violations.Add("present without an acquired texture"); return WGPUStatus.Error; }
        _outstanding = false;
        Presents++;
        return WGPUStatus.Success;
    }

    public void Dispose() => Disposed = true;

    public void AssertClean(string what) =>
        Gpx.Testing.Assert.True(Violations.Count == 0, $"{what}: wgpu-native would have aborted: {string.Join(" | ", Violations)}");
}
