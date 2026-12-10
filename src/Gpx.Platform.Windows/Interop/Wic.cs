// Windows Imaging Component (WIC) calls for IPlatformBackend.DecodeImage and the Direct2D SVG rasterizer's target bitmap. Raw vtable calls
// (slots in Vtbl.cs, checked by scripts/windows/abi-check against Microsoft's metadata, like every other interface here).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[SupportedOSPlatform("windows")]
internal static unsafe partial class Wic
{
    public static readonly Guid CLSID_WICImagingFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    public static readonly Guid GUID_WICPixelFormat32bppRGBA = new("f5c7ad2d-6a8d-43dd-a7a8-a29935261ae9");
    public static readonly Guid GUID_WICPixelFormat32bppPBGRA = new("6fddc324-4e03-4bfe-b185-3d77768dc910");
    public static readonly Guid GUID_ContainerFormatGif = new("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5");
    public const int WICDecodeMetadataCacheOnDemand = 0, WICBitmapDitherTypeNone = 0, WICBitmapPaletteTypeCustom = 0, WICBitmapCacheOnLoad = 2;
    public const ushort VT_UI1 = 17, VT_UI2 = 18;

    static void** V(void* p) => *(void***)p;

    /// <summary>A new WIC factory (CoCreateInstance; the calling thread must have COM initialized).</summary>
    public static Unk* CreateFactory()
    {
        Unk* f = null;
        var clsid = CLSID_WICImagingFactory; var iid = Iid.IID_IWICImagingFactory;
        Com.Hr(Ole32.CoCreateInstance(&clsid, null, Ole32.CLSCTX_INPROC_SERVER, &iid, (void**)&f), "CoCreateInstance(WICImagingFactory)");
        return f;
    }

    public static int CreateStream(Unk* factory, Unk** stream)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(factory)[Vt.IWICImagingFactory.CreateStream])(factory, stream);
    public static int InitializeFromMemory(Unk* stream, byte* buffer, uint size)
        => ((delegate* unmanaged[Stdcall]<Unk*, byte*, uint, int>)V(stream)[Vt.IWICStream.InitializeFromMemory])(stream, buffer, size);
    public static int CreateDecoderFromStream(Unk* factory, Unk* stream, Unk** decoder)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, Guid*, int, Unk**, int>)V(factory)[Vt.IWICImagingFactory.CreateDecoderFromStream])(factory, stream, null, WICDecodeMetadataCacheOnDemand, decoder);
    public static int CreateFormatConverter(Unk* factory, Unk** converter)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(factory)[Vt.IWICImagingFactory.CreateFormatConverter])(factory, converter);
    public static int CreateBitmap(Unk* factory, uint w, uint h, Guid* format, Unk** bitmap)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, uint, Guid*, int, Unk**, int>)V(factory)[Vt.IWICImagingFactory.CreateBitmap])(factory, w, h, format, WICBitmapCacheOnLoad, bitmap);
    public static int GetContainerFormat(Unk* decoder, Guid* format)
        => ((delegate* unmanaged[Stdcall]<Unk*, Guid*, int>)V(decoder)[Vt.IWICBitmapDecoder.GetContainerFormat])(decoder, format);
    public static int GetDecoderQueryReader(Unk* decoder, Unk** reader)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(decoder)[Vt.IWICBitmapDecoder.GetMetadataQueryReader])(decoder, reader);
    public static int GetFrameCount(Unk* decoder, uint* count)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint*, int>)V(decoder)[Vt.IWICBitmapDecoder.GetFrameCount])(decoder, count);
    public static int GetFrame(Unk* decoder, uint index, Unk** frame)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, Unk**, int>)V(decoder)[Vt.IWICBitmapDecoder.GetFrame])(decoder, index, frame);
    public static int GetFrameQueryReader(Unk* frame, Unk** reader)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(frame)[Vt.IWICBitmapFrameDecode.GetMetadataQueryReader])(frame, reader);
    public static int GetSize(Unk* source, uint* w, uint* h)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint*, uint*, int>)V(source)[Vt.IWICBitmapSource.GetSize])(source, w, h);
    public static int CopyPixels(Unk* source, uint stride, uint size, byte* buffer)
        => ((delegate* unmanaged[Stdcall]<Unk*, void*, uint, uint, byte*, int>)V(source)[Vt.IWICBitmapSource.CopyPixels])(source, null, stride, size, buffer);
    public static int InitializeConverter(Unk* converter, Unk* source, Guid* format)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, Guid*, int, void*, double, int, int>)V(converter)[Vt.IWICFormatConverter.Initialize])(converter, source, format, WICBitmapDitherTypeNone, null, 0.0, WICBitmapPaletteTypeCustom);
    public static int GetMetadataByName(Unk* reader, char* name, PROPVARIANT* value)
        => ((delegate* unmanaged[Stdcall]<Unk*, char*, PROPVARIANT*, int>)V(reader)[Vt.IWICMetadataQueryReader.GetMetadataByName])(reader, name, value);

    /// <summary>An unsigned integer metadata value (VT_UI1/VT_UI2) by query path, e.g. "/grctlext/Delay"; null when absent.</summary>
    public static int? ReadUInt(Unk* reader, string path)
    {
        if (reader == null) return null;
        PROPVARIANT v = default;
        fixed (char* p = path) if (GetMetadataByName(reader, p, &v) < 0) return null;
        try
        {
            byte* data = (byte*)&v + 8;
            return v.vt switch { VT_UI1 => *data, VT_UI2 => *(ushort*)data, _ => null };
        }
        finally { PropSys.PropVariantClear(&v); }
    }
}
