using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>ISurfaceHost runs on the main thread. Copy its short-lived span and upload only the newest frame at draw time.</summary>
[SupportedOSPlatform("windows")]
internal sealed class D3D11Surfaces(D3D11Device gpu) : ISurfaceHost, IDisposable
{
    sealed class Entry
    {
        internal ulong Generation;
        internal IntSize Size;
        internal byte[] Pixels = [];
        internal bool Dirty;
        internal D3D11Texture? Texture;
    }

    readonly Dictionary<SurfaceId, Entry> _entries = new();
    bool _disposed;

    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (size.Width <= 0 || size.Height <= 0) return;
        if (_entries.TryGetValue(id, out var entry) && generation <= entry.Generation) return;
        if ((long)size.Width * size.Height > rgba.Length / 4)
            throw new ArgumentException($"Surface {id.Value} needs {size.Width}x{size.Height} RGBA8 pixels.", nameof(rgba));
        int bytes = size.Width * size.Height * 4;
        if (entry is null) _entries.Add(id, entry = new());
        if (entry.Pixels.Length != bytes) entry.Pixels = new byte[bytes];
        rgba[..bytes].CopyTo(entry.Pixels);
        entry.Generation = generation;
        entry.Size = size;
        entry.Dirty = true;
    }

    internal nint View(SurfaceId id, ulong generation)
    {
        if (!_entries.TryGetValue(id, out var entry) || entry.Generation > generation) return 0;
        var size = entry.Size;
        if (entry.Texture is null || entry.Texture.Size != size)
        {
            var next = new D3D11Texture(gpu, size, D3D11Texture.Format.Rgba8Unorm, entry.Pixels);
            entry.Texture?.Dispose();
            entry.Texture = next;
        }
        else if (entry.Dirty)
            entry.Texture.Upload(gpu.Context, new(0, 0, size.Width, size.Height), entry.Pixels);
        entry.Dirty = false;
        return entry.Texture.View;
    }

    public void DestroySurface(SurfaceId id)
    {
        if (_entries.Remove(id, out var entry)) entry.Texture?.Dispose();
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var entry in _entries.Values) entry.Texture?.Dispose();
        _entries.Clear();
    }
}
