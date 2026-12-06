using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// One Metal device + command queue + pipelines + the shared sprite atlas (agent A). Windows and offscreen renderers in a
/// process share it, so glyph tiles are rasterized and uploaded once (as GPUI shares its atlas per renderer).
/// </summary>
public sealed unsafe class MetalContext
{
    static MetalContext? s_shared;
    static readonly object s_lock = new();

    internal nint Handle { get; }
    /// <summary>The atlas whose MTLTextures every Gpx Metal renderer samples.</summary>
    public MetalAtlas Atlas { get; }
    /// <summary>MTLDevice name (suffix notes runtime-compiled shaders if the embedded metallib failed to load).</summary>
    public string DeviceName { get; }

    MetalContext(nint handle)
    {
        Handle = handle;
        Atlas = new MetalAtlas(this);
        char* buf = stackalloc char[256];
        DeviceName = new string(buf, 0, N.gpx_gpu_device_name(handle, buf, 256));
    }

    /// <summary>RendererInfo of the built-in Metal lane.</summary>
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

    /// <summary>The process-wide context, or null when this machine has no Metal device.</summary>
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

    /// <summary>The process-wide context; throws when Metal is unavailable.</summary>
    public static MetalContext Require() => Shared ?? throw new PlatformNotSupportedException("Metal is not available on this machine");
}
