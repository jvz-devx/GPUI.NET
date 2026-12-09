// CPU fallback renderer for Windows windows when no GPU renderer factory (wgpu) is registered or it failed to start:
// SoftwareRaster rasterizes the Scene on the CPU and GDI StretchDIBits copies it to the window.
// Always reported as software (RendererInfo.IsSoftware = true, Backend "None"); never presented as GPU rendering.
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using Gpx.Rendering;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>CPU fallback renderer used when no GPU renderer (wgpu) is registered or it failed to start: Gpx SoftwareRaster draws the
/// scene into memory and GDI StretchDIBits copies it to the window. Always reports itself as software (<see cref="RendererInfo"/>
/// IsSoftware = true, backend "None"). Created by the window; apps do not construct it.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class SoftwareGdiRenderer : IRenderer
{
    readonly nint _hwnd;
    readonly SoftwarePresenterCore _core = new("software-gdi", "SoftwareRaster + GDI StretchDIBits");
    uint[] _bgrx = [];
    /// <summary>Creates the software renderer for <paramref name="hwnd"/>.</summary>
    public SoftwareGdiRenderer(nint hwnd) => _hwnd = hwnd;
    /// <summary>Renderer "software-gdi", backend "None", device type "Cpu", IsSoftware = true.</summary>
    public RendererInfo Info => _core.Info;
    /// <summary>In-memory glyph and image atlas read by the CPU rasterizer.</summary>
    public IPlatformAtlas Atlas => _core.Atlas;
    /// <summary>No-op: the raster is sized from the window's client rectangle on every <see cref="Draw"/>.</summary>
    public void Resize(IntSize devicePixels, float scaleFactor) { }

    /// <summary>Rasterizes <paramref name="scene"/> at the client size in device pixels and blits it to the window with GDI. The frame's
    /// pixels are reused while the size stays the same. UI thread only.</summary>
    public void Draw(Scene scene)
    {
        _core.Render(scene);
        _core.Show();
        Present();
    }

    /// <summary>Re-blits the last frame (WM_PAINT without a new scene).</summary>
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

    /// <summary>A copy of the last frame drawn (RGBA, device pixels), made once per frame on first request, or null before the first
    /// draw. Call it on the UI thread, because the next <see cref="Draw"/> reuses the pixels it copies.</summary>
    public RgbaImage? Capture() => _core.Capture();
    /// <summary>Drops the frame and its capture. The window owns the HWND, so nothing native is released here.</summary>
    public void Dispose() => _core.Release();
}
