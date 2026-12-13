using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Rendering.D3D11Device;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>
/// Manages CPU-uploaded surfaces (<see cref="ISurfaceHost"/>) and native D3D11 GPU targets (<see cref="INativeSurfaceHost"/>).
/// Generations increase strictly per <see cref="SurfaceId"/> across both paths; the newest generation wins.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class D3D11Surfaces(D3D11Device gpu) : ISurfaceHost, INativeSurfaceHost, IDisposable
{
    internal sealed class Entry
    {
        internal SurfaceId Id;
        internal ulong Generation;
        internal bool HasContent;

        // CPU upload state (straight alpha RGBA8)
        internal IntSize CpuSize;
        internal byte[] CpuPixels = [];
        internal bool CpuDirty;
        internal D3D11Texture? CpuTexture;
        internal bool CpuActive;

        // Native GPU target state (premultiplied RGBA8Unorm)
        internal D3D11SurfaceTarget? Target;
        internal nint NativeTexture, NativeRtv, NativeSrv;
    }

    readonly Dictionary<SurfaceId, Entry> _entries = new();
    readonly object _gate = new();
    bool _disposed;
    bool _contextStateDirty;

    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (size.Width <= 0 || size.Height <= 0) return;
            if (_entries.TryGetValue(id, out var entry) && entry.HasContent && generation <= entry.Generation) return;
            if ((long)size.Width * size.Height > rgba.Length / 4)
                throw new ArgumentException($"Surface {id.Value} needs {size.Width}x{size.Height} RGBA8 pixels.", nameof(rgba));
            int bytes = size.Width * size.Height * 4;
            if (entry is null) _entries.Add(id, entry = new() { Id = id });
            if (entry.CpuPixels.Length != bytes) entry.CpuPixels = new byte[bytes];
            rgba[..bytes].CopyTo(entry.CpuPixels);
            entry.Generation = generation;
            entry.HasContent = true;
            entry.CpuSize = size;
            entry.CpuDirty = true;
            entry.CpuActive = true;
        }
    }

    public INativeSurfaceTarget? CreateNativeTarget(SurfaceId id, IntSize size)
    {
        lock (_gate)
        {
            if (_disposed || size.Width <= 0 || size.Height <= 0 || gpu.Device == 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, int>)Slot(gpu.Device, Vt.ID3D11Device.GetDeviceRemovedReason))(gpu.Device) < 0)
                return null;

            size = D3D11Presentation.TargetSize(size);
            if (_entries.Remove(id, out var old)) ReleaseEntry(old);

            var desc = new Texture2DDesc
            {
                Width = (uint)size.Width, Height = (uint)size.Height, MipLevels = 1, ArraySize = 1,
                Format = D3D11Target.Rgba8, SampleCount = 1,
                BindFlags = 0x28u, // D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET
            };
            nint tex = 0, rtv = 0, srv = 0;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<nint, Texture2DDesc*, nint, nint*, int>)
                    Slot(gpu.Device, Vt.ID3D11Device.CreateTexture2D))(gpu.Device, &desc, 0, &tex),
                    "ID3D11Device.CreateTexture2D (native surface)");
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)
                    Slot(gpu.Device, Vt.ID3D11Device.CreateRenderTargetView))(gpu.Device, tex, 0, &rtv),
                    "ID3D11Device.CreateRenderTargetView (native surface)");
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)
                    Slot(gpu.Device, Vt.ID3D11Device.CreateShaderResourceView))(gpu.Device, tex, 0, &srv),
                    "ID3D11Device.CreateShaderResourceView (native surface)");
            }
            catch
            {
                Release(ref srv); Release(ref rtv); Release(ref tex);
                return null;
            }

            var entry = new Entry { Id = id, NativeTexture = tex, NativeRtv = rtv, NativeSrv = srv };
            entry.Target = new D3D11SurfaceTarget(this, entry, id, size, gpu.Device, gpu.Context, tex, rtv);
            _entries.Add(id, entry);
            _contextStateDirty = true;
            return entry.Target;
        }
    }

    internal bool TryPresent(Entry entry, ulong generation)
    {
        lock (_gate)
        {
            if (_disposed || !OwnsLocked(entry) || (entry.HasContent && generation <= entry.Generation)) return false;
            if (gpu.Device == 0 || ((delegate* unmanaged[Stdcall]<nint, int>)Slot(gpu.Device, Vt.ID3D11Device.GetDeviceRemovedReason))(gpu.Device) < 0)
                return false;
            entry.Generation = generation;
            entry.HasContent = true;
            entry.CpuActive = false;
            _contextStateDirty = true;
            return true;
        }
    }

    internal bool Owns(Entry entry) { lock (_gate) return OwnsLocked(entry); }

    bool OwnsLocked(Entry entry) =>
        !_disposed && _entries.TryGetValue(entry.Id, out var cur) && ReferenceEquals(cur, entry);

    internal bool IsPremultiplied(SurfaceId id)
    {
        lock (_gate) return _entries.TryGetValue(id, out var e) && e.HasContent && !e.CpuActive && e.Target is not null;
    }

    internal bool ConsumeContextStateDirty()
    {
        lock (_gate)
        {
            if (!_contextStateDirty) return false;
            _contextStateDirty = false;
            return true;
        }
    }

    internal nint View(SurfaceId id, ulong generation)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(id, out var entry) || !entry.HasContent || entry.Generation > generation) return 0;
            if (!entry.CpuActive && entry.NativeSrv != 0) return entry.NativeSrv;

            var size = entry.CpuSize;
            if (entry.CpuTexture is null || entry.CpuTexture.Size != size)
            {
                var next = new D3D11Texture(gpu, size, D3D11Texture.Format.Rgba8Unorm, entry.CpuPixels);
                entry.CpuTexture?.Dispose();
                entry.CpuTexture = next;
            }
            else if (entry.CpuDirty)
                entry.CpuTexture.Upload(gpu.Context, new(0, 0, size.Width, size.Height), entry.CpuPixels);
            entry.CpuDirty = false;
            return entry.CpuTexture.View;
        }
    }

    internal void DestroyIfOwned(Entry entry)
    {
        lock (_gate) if (OwnsLocked(entry)) { _entries.Remove(entry.Id); ReleaseEntry(entry); }
    }

    public void DestroySurface(SurfaceId id)
    {
        lock (_gate)
        {
            if (_entries.Remove(id, out var entry)) ReleaseEntry(entry);
        }
    }

    static void ReleaseEntry(Entry entry)
    {
        entry.Target?.Invalidate();
        entry.Target = null;
        entry.CpuTexture?.Dispose();
        entry.CpuTexture = null;
        Release(ref entry.NativeSrv);
        Release(ref entry.NativeRtv);
        Release(ref entry.NativeTexture);
        entry.HasContent = false;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var entry in _entries.Values) ReleaseEntry(entry);
            _entries.Clear();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Texture2DDesc
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality;
        public uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }
}
