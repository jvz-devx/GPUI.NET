using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Rendering.D3D11Device;

namespace Gpx.Platform.Windows.Rendering;

// The render target and its optional CPU-readable twin have identical dimensions and format.
[SupportedOSPlatform("windows")]
internal sealed unsafe class D3D11Target : IDisposable
{
    internal const uint Rgba8 = 28; // DXGI_FORMAT_R8G8B8A8_UNORM
    nint _texture, _view, _staging;

    public IntSize Size { get; }
    public nint View => _view;

    public D3D11Target(nint device, IntSize size)
    {
        Size = size;
        try
        {
            CreateTexture(device, staging: false, ref _texture);
            fixed (nint* view = &_view)
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(device, Vt.ID3D11Device.CreateRenderTargetView))
                    (device, _texture, 0, view), "ID3D11Device.CreateRenderTargetView");
        }
        catch { Dispose(); throw; }
    }

    void CreateTexture(nint device, bool staging, ref nint texture)
    {
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)Size.Width, Height = (uint)Size.Height, MipLevels = 1, ArraySize = 1, Format = Rgba8, SampleCount = 1,
            Usage = staging ? 3u /* D3D11_USAGE_STAGING */ : 0,
            BindFlags = staging ? 0 : 0x20u /* D3D11_BIND_RENDER_TARGET */,
            CPUAccessFlags = staging ? 0x20000u /* D3D11_CPU_ACCESS_READ */ : 0,
        };
        fixed (nint* result = &texture)
            Check(((delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, nint, nint*, int>)
                Slot(device, Vt.ID3D11Device.CreateTexture2D))
                (device, &desc, 0, result), staging ? "ID3D11Device.CreateTexture2D (readback)" : "ID3D11Device.CreateTexture2D (target)");
    }

    public void CopyTo(nint context, nint destination) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)Slot(context, Vt.ID3D11DeviceContext.CopyResource))
            (context, destination, _texture);

    public void CopyRegionTo(nint context, nint destination, IntBounds rect)
    {
        int left = Math.Clamp(rect.X, 0, Size.Width), top = Math.Clamp(rect.Y, 0, Size.Height);
        int right = Math.Clamp(rect.X + rect.Width, left, Size.Width), bottom = Math.Clamp(rect.Y + rect.Height, top, Size.Height);
        if (right <= left || bottom <= top) return;
        uint* box = stackalloc uint[6] { (uint)left, (uint)top, 0, (uint)right, (uint)bottom, 1 };
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, nint, uint, uint*, void>)
            Slot(context, Vt.ID3D11DeviceContext.CopySubresourceRegion))
            (context, destination, 0, (uint)left, (uint)top, 0, _texture, 0, box);
    }

    public RgbaImage Capture(nint device, nint context, IntSize clientSize)
    {
        if (_staging == 0) CreateTexture(device, staging: true, ref _staging);
        int width = Math.Min(clientSize.Width, Size.Width), height = Math.Min(clientSize.Height, Size.Height);
        if (width == Size.Width && height == Size.Height) CopyTo(context, _staging);
        else
        {
            uint* box = stackalloc uint[6] { 0, 0, 0, (uint)width, (uint)height, 1 };
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, nint, uint, uint*, void>)
                Slot(context, Vt.ID3D11DeviceContext.CopySubresourceRegion))(context, _staging, 0, 0, 0, 0, _texture, 0, box);
        }
        return ReadStaging(context, _staging, new(width, height));
    }

    internal static RgbaImage ReadbackTexture(nint device, nint context, nint source, IntSize size)
    {
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)size.Width, Height = (uint)size.Height, MipLevels = 1, ArraySize = 1, Format = Rgba8, SampleCount = 1,
            Usage = 3u /* D3D11_USAGE_STAGING */, CPUAccessFlags = 0x20000u /* D3D11_CPU_ACCESS_READ */,
        };
        nint staging = 0;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, nint, nint*, int>)
                Slot(device, Vt.ID3D11Device.CreateTexture2D))(device, &desc, 0, &staging), "ID3D11Device.CreateTexture2D (test readback)");
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)Slot(context, Vt.ID3D11DeviceContext.CopyResource))
                (context, staging, source);
            return ReadStaging(context, staging, size);
        }
        finally { Release(ref staging); }
    }

    static RgbaImage ReadStaging(nint context, nint staging, IntSize size)
    {
        int stride = checked(size.Width * 4);
        var pixels = new byte[checked(stride * size.Height)];
        D3D11_MAPPED_SUBRESOURCE mapped = default;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)
            Slot(context, Vt.ID3D11DeviceContext.Map))(context, staging, 0, 1 /* D3D11_MAP_READ */, 0, &mapped),
            "ID3D11DeviceContext.Map (readback)");
        try
        {
            for (int y = 0; y < size.Height; y++)
                new ReadOnlySpan<byte>(mapped.Data + (long)y * mapped.RowPitch, stride).CopyTo(pixels.AsSpan(y * stride, stride));
        }
        finally
        {
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)Slot(context, Vt.ID3D11DeviceContext.Unmap))(context, staging, 0);
        }

        // Premultiplied RGBA8 to straight alpha, with the same rounding as Metal and wgpu.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            if (a is 0 or 255) continue;
            for (int c = i; c < i + 3; c++) pixels[c] = (byte)Math.Min(255, (pixels[c] * 255 + a / 2) / a);
        }
        return new RgbaImage(size.Width, size.Height, pixels);
    }

    public void Dispose()
    {
        Release(ref _staging);
        Release(ref _view);
        Release(ref _texture);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_TEXTURE2D_DESC
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality;
        public uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_MAPPED_SUBRESOURCE
    {
        public byte* Data;
        public uint RowPitch, DepthPitch;
    }
}
