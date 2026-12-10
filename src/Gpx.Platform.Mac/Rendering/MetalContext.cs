using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>Shared by all windows and offscreen renderers in a process, so glyph tiles are rasterized and uploaded once.</summary>
internal sealed unsafe class MetalContext
{
    static MetalContext? s_shared;
    static readonly object s_lock = new();

    internal nint Handle { get; }
    public MetalAtlas Atlas { get; }
    /// <summary>Suffix notes runtime-compiled shaders if the embedded metallib failed to load.</summary>
    public string DeviceName { get; }

    MetalContext(nint handle)
    {
        Handle = handle;
        Atlas = new MetalAtlas(this);
        char* buf = stackalloc char[256];
        DeviceName = new string(buf, 0, N.gpx_gpu_device_name(handle, buf, 256));
    }

    public RendererInfo Info => _info ??= MakeInfo();
    RendererInfo? _info;
    RendererInfo MakeInfo()
    {
        GpxSystemInfo si;
        N.gpx_system_info(Handle, &si);
        string type = si.LowPower != 0 || si.UnifiedMemory != 0 ? "IntegratedGpu" : "DiscreteGpu";
        string lib = si.ShadersFromSource == 1 ? "runtime-compiled shaders" : "offline metallib";
        return new RendererInfo("metal", "Metal", DeviceName, type, false, $"Gpx native Metal renderer (libgpx_native ABI {si.AbiVersion}, {lib}, Apple GPU family {si.GpuFamilyApple}; surfaces: ISurfaceHost, MTLTexture per id, CPU upload)");
    }

    public static MetalContext? Shared
    {
        get
        {
            if (s_shared is not null) return s_shared;
            lock (s_lock)
            {
                if (s_shared is not null) return s_shared;
                Callbacks.EnsureInstalled();
                var h = N.gpx_gpu_create();
                if (h != 0) s_shared = new MetalContext(h);
                return s_shared;
            }
        }
    }

    public static MetalContext Require() => Shared ?? throw new PlatformNotSupportedException("Metal is not available on this machine");
}
