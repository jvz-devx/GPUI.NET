using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Rendering.D3D11Device;

namespace Gpx.Platform.Windows.Rendering;

[SupportedOSPlatform("windows")]
internal unsafe struct D3D11Instances : IDisposable
{
    nint _buffer, _view;
    uint _capacity;
    internal readonly nint View => _view;

    internal void Upload<T>(D3D11Device gpu, ReadOnlySpan<T> data) where T : unmanaged
    {
        if (data.IsEmpty) return;
        uint length = checked((uint)data.Length * (uint)sizeof(T));
        EnsureCapacity(gpu, length);
        WriteBytes(gpu, MemoryMarshal.AsBytes(data), 0, (int)length);
    }

    internal bool EnsureCapacity(D3D11Device gpu, uint length)
    {
        if (length == 0 || length <= _capacity) return false;
        uint capacity = BitOperations.RoundUpToPowerOf2(Math.Max(4096u, length));
        if (capacity == 0) throw new ArgumentOutOfRangeException(nameof(length));
        nint next = D3D11Pipeline.Buffer(gpu.Device, capacity, constant: false), view = 0;
        // D3D11_SHADER_RESOURCE_VIEW_DESC: R32_TYPELESS, BUFFEREX, first word, word count, RAW.
        uint* desc = stackalloc uint[6] { 39, 11, 0, capacity / 4, 1, 0 };
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, uint*, nint*, int>)
                Slot(gpu.Device, Vt.ID3D11Device.CreateShaderResourceView))
                (gpu.Device, next, desc, &view), "CreateShaderResourceView (instances)");
        }
        catch { Release(ref next); throw; }
        Dispose();
        _buffer = next;
        _view = view;
        _capacity = capacity;
        return true;
    }

    internal void WriteBytes(D3D11Device gpu, ReadOnlySpan<byte> bytes, int offset, int count)
    {
        if (count <= 0) return;
        // Update only the changed byte range, not the spare capacity of the GPU buffer.
        uint* box = stackalloc uint[6] { (uint)offset, 0, 0, (uint)(offset + count), 1, 1 };
        fixed (byte* p = bytes)
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint*, void*, uint, uint, void>)
                Slot(gpu.Context, Vt.ID3D11DeviceContext.UpdateSubresource))
                (gpu.Context, _buffer, 0, box, p + offset, 0, 0);
    }

    public void Dispose()
    {
        Release(ref _view);
        Release(ref _buffer);
        _capacity = 0;
    }
}

[SupportedOSPlatform("windows")]
internal sealed unsafe class D3D11Coverage : IDisposable
{
    nint _texture, _target, _view;
    internal nint View => _view;
    internal nint Target => _target;
    internal IntSize Size { get; private set; }

    internal void Ensure(nint device, IntSize required)
    {
        if (Size.Width >= required.Width && Size.Height >= required.Height) return;
        int w = Math.Max(Size.Width, required.Width);
        int h = Math.Max(Size.Height, (int)BitOperations.RoundUpToPowerOf2((uint)required.Height));
        Dispose();
        // D3D11_TEXTURE2D_DESC: R16_FLOAT, four samples, shader resource and render target.
        uint* desc = stackalloc uint[11] { (uint)w, (uint)h, 1, 1, 54, 4, 0, 0, 0x28, 0, 0 };
        try
        {
            fixed (nint* tex = &_texture, target = &_target, view = &_view)
            {
                Check(((delegate* unmanaged[Stdcall]<nint, uint*, nint, nint*, int>)Slot(device, Vt.ID3D11Device.CreateTexture2D))
                    (device, desc, 0, tex), "CreateTexture2D (path coverage)");
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(device, Vt.ID3D11Device.CreateRenderTargetView))
                    (device, _texture, 0, target), "CreateRenderTargetView (path coverage)");
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(device, Vt.ID3D11Device.CreateShaderResourceView))
                    (device, _texture, 0, view), "CreateShaderResourceView (path coverage)");
            }
            Size = new(w, h);
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        Release(ref _view);
        Release(ref _target);
        Release(ref _texture);
        Size = default;
    }
}
