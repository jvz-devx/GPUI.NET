using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using Gpx.Platform.Windows.Rendering;
using static Gpx.Platform.Windows.Rendering.D3D11Device;

namespace Gpx.Platform.Windows;

/// <summary>
/// A renderer-owned Direct3D 11 texture (<c>ID3D11Texture2D</c>) that a GPU producer renders into on the renderer's
/// device and immediate context, avoiding CPU readback and upload. Obtain one from
/// <see cref="SurfaceSource.TryCreateNativeTarget"/> and cast the result.
/// <para>Contract: render premultiplied-alpha RGBA8Unorm (<see cref="DxgiFormat"/> = 28) content into
/// <see cref="RenderTargetView"/> using <see cref="Context"/> on the UI thread, then call <see cref="Present"/> (or
/// <see cref="SurfaceSource.PresentNative"/>). The renderer samples the texture on the same immediate context in later
/// frames, so no cross-queue fence is needed. Accessors throw once invalidated or disposed; handles remain AddRef'd until
/// <see cref="Dispose"/> so native calls never see a dangling COM pointer.</para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class D3D11SurfaceTarget : INativeSurfaceTarget
{
    readonly D3D11Surfaces _store;
    readonly D3D11Surfaces.Entry _entry;
    readonly object _gate = new();
    nint _device, _context, _texture, _rtv;
    volatile bool _valid = true;

    internal D3D11SurfaceTarget(D3D11Surfaces store, D3D11Surfaces.Entry entry, SurfaceId id, IntSize size,
        nint device, nint context, nint texture, nint rtv)
    {
        _store = store;
        _entry = entry;
        Id = id;
        Size = size;
        // Retain every COM object until Dispose so producers never dereference a released pointer.
        Com.AddRef((void*)device);
        Com.AddRef((void*)context);
        Com.AddRef((void*)texture);
        Com.AddRef((void*)rtv);
        _device = device;
        _context = context;
        _texture = texture;
        _rtv = rtv;
    }

    /// <inheritdoc/>
    public SurfaceId Id { get; }
    /// <inheritdoc/>
    public IntSize Size { get; }
    /// <inheritdoc/>
    public string Backend => "d3d11";
    /// <summary>DXGI format of <see cref="Texture"/> (<c>DXGI_FORMAT_R8G8B8A8_UNORM</c> = 28).</summary>
    public uint DxgiFormat => D3D11Target.Rgba8;
    /// <summary>Content is premultiplied alpha (matching the wgpu and Metal targets).</summary>
    public bool Premultiplied => true;

    /// <inheritdoc/>
    public bool IsValid => _valid && _store.Owns(_entry);

    /// <summary><c>ID3D11Device*</c> of the renderer (borrowed; do not release). Throws once invalid.</summary>
    public nint Device => Checked(_device);
    /// <summary><c>ID3D11DeviceContext*</c> immediate context of the renderer (borrowed; do not release). Throws once invalid.</summary>
    public nint Context => Checked(_context);
    /// <summary><c>ID3D11Texture2D*</c> to render into (<c>RGBA8Unorm</c>, render target + shader resource). Throws once invalid.</summary>
    public nint Texture => Checked(_texture);
    /// <summary><c>ID3D11RenderTargetView*</c> for <see cref="Texture"/>. Throws once invalid.</summary>
    public nint RenderTargetView => Checked(_rtv);

    /// <inheritdoc/>
    public bool Present(ulong generation) => _valid && _store.TryPresent(_entry, generation);

    /// <summary>Test/diagnostic producer: clears <see cref="RenderTargetView"/> to a premultiplied colour on <see cref="Context"/>.</summary>
    internal bool DebugClear(Rgba premultiplied)
    {
        lock (_gate)
        {
            if (!IsValid || _context == 0 || _rtv == 0) return false;
            float* color = stackalloc float[4] { premultiplied.R, premultiplied.G, premultiplied.B, premultiplied.A };
            ((delegate* unmanaged[Stdcall]<nint, nint, float*, void>)Slot(_context, Vt.ID3D11DeviceContext.ClearRenderTargetView))
                (_context, _rtv, color);
            return true;
        }
    }

    nint Checked(nint value)
    {
        lock (_gate)
        {
            if (!_valid || value == 0 || !_store.Owns(_entry))
                throw new ObjectDisposedException(nameof(D3D11SurfaceTarget), $"surface {Id.Value} target is no longer valid");
            return value;
        }
    }

    internal void Invalidate() => _valid = false;

    /// <summary>Invalidates and detaches the target (if still owned) and releases its retained COM references. Idempotent and thread-safe.</summary>
    public void Dispose()
    {
        if (_valid) { _valid = false; _store.DestroyIfOwned(_entry); }
        nint rtv, tex, ctx, dev;
        lock (_gate)
        {
            rtv = _rtv; _rtv = 0;
            tex = _texture; _texture = 0;
            ctx = _context; _context = 0;
            dev = _device; _device = 0;
        }
        Release(ref rtv);
        Release(ref tex);
        Release(ref ctx);
        Release(ref dev);
    }
}
