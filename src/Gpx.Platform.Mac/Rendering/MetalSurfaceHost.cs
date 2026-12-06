using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// DX13 surfaces on the built-in lanes (agent A): keeps the newest upload per <see cref="SurfaceId"/> as an MTLTexture
/// (Metal lane, sampled by the surface pipeline) plus a CPU copy (CoreGraphics lane). Every upload goes into a fresh texture,
/// so frames still in flight keep sampling the previous one (no tearing). Main thread only, like the rest of ISurfaceHost.
/// </summary>
public sealed unsafe class MetalSurfaceHost : ISurfaceHost, IDisposable
{
    nint _host;

    /// <summary>context null = CPU copies only (CoreGraphics lane without a Metal device).</summary>
    public MetalSurfaceHost(MetalContext? context)
    {
        Callbacks.EnsureInstalled();
        _host = N.gpx_surface_host_create(context?.Handle ?? 0);
    }

    internal nint Handle => _host;
    /// <summary>Surfaces currently held.</summary>
    public int Count => _host == 0 ? 0 : N.gpx_surface_count(_host);

    /// <inheritdoc/>
    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        ObjectDisposedException.ThrowIf(_host == 0, this);
        if (size.Width <= 0 || size.Height <= 0) return;
        long need = (long)size.Width * size.Height * 4;
        if (rgba.Length < need) throw new ArgumentException($"surface {id.Value}: {rgba.Length} bytes for {size.Width}x{size.Height} (need {need})", nameof(rgba));
        fixed (byte* p = rgba) N.gpx_surface_upload(_host, id.Value, generation, size.Width, size.Height, p);
    }

    /// <inheritdoc/>
    public void DestroySurface(SurfaceId id) { if (_host != 0) N.gpx_surface_destroy(_host, id.Value); }

    /// <inheritdoc/>
    public void Dispose()
    {
        var h = _host; _host = 0;
        if (h != 0) N.gpx_surface_host_destroy(h);
    }
}
