// CPU fallback when no GPU renderer factory (wgpu) is registered or it failed to start: SoftwareRaster rasterizes the Scene and
// GDI StretchDIBits copies it to the window. Always reported as software (IsSoftware = true, Backend "None").
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using Gpx.Rendering;

namespace Gpx.Platform.Windows.Rendering;

[SupportedOSPlatform("windows")]
internal sealed unsafe class SoftwareGdiRenderer : IRenderer
{
    readonly nint _hwnd;
    readonly SoftwarePresenterCore _core = new("software-gdi", "SoftwareRaster + GDI StretchDIBits");
    uint[] _bgrx = [];
    public SoftwareGdiRenderer(nint hwnd) => _hwnd = hwnd;
    public RendererInfo Info => _core.Info;
    public IPlatformAtlas Atlas => _core.Atlas;
    // The raster is sized from the client rectangle on every Draw.
    public void Resize(IntSize devicePixels, float scaleFactor) { }

    // The frame's pixels are reused while the size stays the same. UI thread only.
    public void Draw(Scene scene) { _core.Render(scene); _core.Show(); Present(); }

    // WM_PAINT without a new scene.
    public void Present()
    {
        var frame = _core.Shown;
        if (frame is null || _hwnd == 0) return;
        int w = frame.Width, h = frame.Height;
        if (_bgrx.Length != w * h) _bgrx = new uint[w * h];
        // The rows of a 32-bit BI_RGB DIB: bytes B, G, R, X.
        SoftwarePixels.PackBgrx(frame.Pixels, _bgrx, 0xFF);
        var bmi = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32, biCompression = Gdi32.BI_RGB };
        nint dc = Gdi32.GetDC(_hwnd);
        if (dc == 0) return;
        try { fixed (uint* p = _bgrx) Gdi32.StretchDIBits(dc, 0, 0, w, h, 0, 0, w, h, p, &bmi, Gdi32.DIB_RGB_COLORS, Gdi32.SRCCOPY); }
        finally { Gdi32.ReleaseDC(_hwnd, dc); }
    }

    // UI thread only: the next Draw reuses the pixels this copies.
    public RgbaImage? Capture() => _core.Capture();
    // The window owns the HWND, so nothing native is released here.
    public void Dispose() => _core.Release();
}
