using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Rendering.D3D11Device;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>One default-usage, single-mip texture and its shader resource view. The renderer borrows the view.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class D3D11Texture : IDisposable
{
    internal enum Format : uint { Rgba8Unorm = D3D11Target.Rgba8, R8Unorm = 61, Bgra8Unorm = 87 }

    [StructLayout(LayoutKind.Sequential)]
    struct Texture2DDesc
    {
        public uint Width, Height, MipLevels, ArraySize;
        public Format Format;
        public uint SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SubresourceData { public byte* Data; public uint Pitch, SlicePitch; }

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

    readonly int _bytesPerPixel;
    nint _texture, _view;
    internal nint View => _view;
    internal IntSize Size { get; }

    internal D3D11Texture(D3D11Device gpu, IntSize size, Format format, ReadOnlySpan<byte> pixels)
    {
        Size = size;
        _bytesPerPixel = format == Format.R8Unorm ? 1 : 4;
        var desc = new Texture2DDesc
        {
            Width = (uint)size.Width, Height = (uint)size.Height, MipLevels = 1, ArraySize = 1,
            Format = format, SampleCount = 1, BindFlags = 8, // D3D11_BIND_SHADER_RESOURCE
        };
        nint device = gpu.Device, texture = 0, view = 0;
        try
        {
            fixed (byte* data = pixels)
            {
                var initial = new SubresourceData { Data = data, Pitch = Pitch(size.Width, size.Height, pixels) };
                Check(((delegate* unmanaged[Stdcall]<nint, Texture2DDesc*, SubresourceData*, nint*, int>)
                    Slot(device, Vt.ID3D11Device.CreateTexture2D))
                    (device, &desc, &initial, &texture), "ID3D11Device.CreateTexture2D (sprite)");
            }
            Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)Slot(device, Vt.ID3D11Device.CreateShaderResourceView))
                (device, texture, null, &view), "ID3D11Device.CreateShaderResourceView");
            _texture = texture;
            _view = view;
        }
        catch
        {
            Release(ref view);
            Release(ref texture);
            throw;
        }
    }

    uint Pitch(int width, int height, ReadOnlySpan<byte> pixels)
    {
        if (width <= 0 || height <= 0 || (long)width * height > pixels.Length / _bytesPerPixel)
            throw new ArgumentException("Invalid texture dimensions or insufficient pixel data.", nameof(pixels));
        return (uint)(width * _bytesPerPixel);
    }

    // Immediate context: render thread only. UpdateSubresource snapshots the source before returning.
    internal void Upload(nint context, IntBounds bounds, ReadOnlySpan<byte> pixels)
    {
        uint pitch = Pitch(bounds.Width, bounds.Height, pixels);
        if (bounds.X < 0 || bounds.Y < 0 || bounds.X > Size.Width - bounds.Width || bounds.Y > Size.Height - bounds.Height)
            throw new ArgumentOutOfRangeException(nameof(bounds));
        var box = new Box
        {
            Left = (uint)bounds.X, Top = (uint)bounds.Y, Right = (uint)(bounds.X + bounds.Width),
            Bottom = (uint)(bounds.Y + bounds.Height), Back = 1,
        };
        fixed (byte* data = pixels)
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, Box*, byte*, uint, uint, void>)
                Slot(context, Vt.ID3D11DeviceContext.UpdateSubresource))
                (context, _texture, 0, &box, data, pitch, 0);
    }

    public void Dispose()
    {
        Release(ref _view);
        Release(ref _texture);
    }
}
