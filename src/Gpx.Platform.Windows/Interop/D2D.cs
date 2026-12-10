// Direct2D calls for the SVG rasterizer: a software WIC-bitmap render target queried for ID2D1DeviceContext5 (Windows 10 1703+).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_PIXEL_FORMAT { public uint format; public int alphaMode; }

// 28 bytes.
[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_RENDER_TARGET_PROPERTIES
{ public int type; public D2D1_PIXEL_FORMAT pixelFormat; public float dpiX, dpiY; public int usage, minLevel; }

// Passed by value to CreateSvgDocument.
[StructLayout(LayoutKind.Sequential)]
internal struct D2D_SIZE_F { public float width, height; }

[SupportedOSPlatform("windows")]
internal static unsafe partial class D2D
{
    public const int D2D1_FACTORY_TYPE_SINGLE_THREADED = 0, D2D1_RENDER_TARGET_TYPE_SOFTWARE = 1, D2D1_ALPHA_MODE_PREMULTIPLIED = 1;
    public const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;

    [LibraryImport("d2d1.dll")] public static partial int D2D1CreateFactory(int factoryType, Guid* riid, void* options, void** factory);

    static void** V(void* p) => *(void***)p;

    public static int CreateWicBitmapRenderTarget(Unk* factory, Unk* bitmap, D2D1_RENDER_TARGET_PROPERTIES* props, Unk** target)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, D2D1_RENDER_TARGET_PROPERTIES*, Unk**, int>)V(factory)[Vt.ID2D1Factory1.CreateWicBitmapRenderTarget])(factory, bitmap, props, target);
    // m: D2D 3x2 matrix (_11, _12, _21, _22, _31, _32).
    public static void SetTransform(Unk* target, float* m)
        => ((delegate* unmanaged[Stdcall]<Unk*, float*, void>)V(target)[Vt.ID2D1RenderTarget.SetTransform])(target, m);
    // rgba: premultiplied, 4 floats.
    public static void Clear(Unk* target, float* rgba)
        => ((delegate* unmanaged[Stdcall]<Unk*, float*, void>)V(target)[Vt.ID2D1RenderTarget.Clear])(target, rgba);
    public static void BeginDraw(Unk* target)
        => ((delegate* unmanaged[Stdcall]<Unk*, void>)V(target)[Vt.ID2D1RenderTarget.BeginDraw])(target);
    public static int EndDraw(Unk* target)
        => ((delegate* unmanaged[Stdcall]<Unk*, ulong*, ulong*, int>)V(target)[Vt.ID2D1RenderTarget.EndDraw])(target, null, null);
    public static int CreateSvgDocument(Unk* context, Unk* stream, D2D_SIZE_F viewport, Unk** document)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, D2D_SIZE_F, Unk**, int>)V(context)[Vt.ID2D1DeviceContext5.CreateSvgDocument])(context, stream, viewport, document);
    public static void DrawSvgDocument(Unk* context, Unk* document)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, void>)V(context)[Vt.ID2D1DeviceContext5.DrawSvgDocument])(context, document);
}
