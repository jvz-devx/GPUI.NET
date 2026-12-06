// CPU fallback renderer for Windows windows when no GPU renderer factory (wgpu) is registered or it failed to start:
// B's SoftwareRaster (src/Gpx.Platform.Headless) rasterizes the Scene on the CPU and GDI StretchDIBits copies it to the window.
// Always reported as software (RendererInfo.IsSoftware = true, Backend "None"); never presented as GPU rendering.
using System.Runtime.Versioning;
using Gpx.Headless;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>CPU fallback renderer used when no GPU renderer (wgpu) is registered or it failed to start: Gpx SoftwareRaster draws the
/// scene into memory and GDI StretchDIBits copies it to the window. Always reports itself as software (<see cref="RendererInfo"/>
/// IsSoftware = true, backend "None"). Created by the window; apps do not construct it.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class SoftwareGdiRenderer : IRenderer
{
    readonly nint _hwnd;
    readonly HeadlessAtlas _atlas = new();
    RgbaImage? _last;
    byte[] _bgra = [];
    /// <summary>Creates the renderer for <paramref name="hwnd"/>. <paramref name="reason"/> says why the GPU renderer is not used; it is
    /// appended to <see cref="Info"/> so evidence files show it.</summary>
    public SoftwareGdiRenderer(nint hwnd, string? reason)
    {
        _hwnd = hwnd;
        Info = new RendererInfo("software-gdi", "None", "CPU: Gpx SoftwareRaster", "Cpu", true,
            "SoftwareRaster + GDI StretchDIBits" + (reason is null ? "" : "; fallback because: " + reason));
    }
    /// <summary>Renderer "software-gdi", backend "None", device type "Cpu", IsSoftware = true, plus the fallback reason.</summary>
    public RendererInfo Info { get; }
    /// <summary>In-memory glyph and image atlas read by the CPU rasterizer.</summary>
    public IPlatformAtlas Atlas => _atlas;
    /// <summary>No-op: the raster is sized from the window's client rectangle on every <see cref="Draw"/>.</summary>
    public void Resize(IntSize devicePixels, float scaleFactor) { }

    /// <summary>Rasterizes <paramref name="scene"/> at the client size in device pixels and blits it to the window with GDI. UI thread only.</summary>
    public void Draw(Scene scene)
    {
        _last = SoftwareRaster.Render(scene, _atlas);
        Present();
    }

    /// <summary>Re-blits the last frame (WM_PAINT without a new scene).</summary>
    public void Present()
    {
        var img = _last;
        if (img is null || _hwnd == 0) return;
        int n = img.Width * img.Height * 4;
        if (_bgra.Length != n) _bgra = new byte[n];
        var src = img.Pixels;
        for (int i = 0; i < n; i += 4) { _bgra[i] = src[i + 2]; _bgra[i + 1] = src[i + 1]; _bgra[i + 2] = src[i]; _bgra[i + 3] = 255; }
        var bmi = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = img.Width, biHeight = -img.Height, biPlanes = 1, biBitCount = 32, biCompression = Gdi32.BI_RGB };
        nint dc = Gdi32.GetDC(_hwnd);
        if (dc == 0) return;
        try { fixed (byte* p = _bgra) Gdi32.StretchDIBits(dc, 0, 0, img.Width, img.Height, 0, 0, img.Width, img.Height, p, &bmi, Gdi32.DIB_RGB_COLORS, Gdi32.SRCCOPY); }
        finally { Gdi32.ReleaseDC(_hwnd, dc); }
    }

    /// <summary>The last frame drawn (RGBA, device pixels), or null before the first draw.</summary>
    public RgbaImage? Capture() => _last;
    /// <summary>Drops the last captured frame. The window owns the HWND, so nothing native is released here.</summary>
    public void Dispose() { _last = null; }
}
