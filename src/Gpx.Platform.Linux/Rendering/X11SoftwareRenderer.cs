// CPU fallback renderer for X11 windows when no GPU renderer factory (wgpu) is registered or it failed to start:
// SoftwareRaster rasterizes the Scene on the CPU and XPutImage copies it into the window.
// Always reported as software (RendererInfo.IsSoftware = true, Backend "None"); never presented as GPU rendering.
// Visual fidelity is SoftwareRaster's (coarse: no blur, no anti-aliased corners) — the wgpu lane is the real Linux renderer.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;
using Gpx.Rendering;

namespace Gpx.Platform.Linux.Rendering;

/// <summary>SoftwareRaster + XPutImage presenter (labelled CPU fallback).</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11SoftwareRenderer : IRenderer
{
    readonly nint _display, _window, _gc, _visual;
    readonly int _depth;
    readonly SoftwareAtlas _atlas = new();
    readonly SoftwareFrame _frame = new(); // reused while the window keeps its size
    RgbaImage? _capture;
    nint _image;
    byte* _pixels;
    int _imgW, _imgH;

    /// <summary>Creates the presenter for the window using the screen's default visual and depth.</summary>
    public X11SoftwareRenderer(nint display, nint window, int screen)
    {
        _display = display; _window = window;
        _visual = X.XDefaultVisual(display, screen);
        _depth = X.XDefaultDepth(display, screen);
        _gc = X.XCreateGC(display, window, 0, null);
        Info = new RendererInfo("software-x11", "None", "CPU: Gpx SoftwareRaster", "Cpu", true,
            "SoftwareRaster + XPutImage");
    }

    /// <summary>Always reported as software: renderer "software-x11", backend "None", IsSoftware = true.</summary>
    public RendererInfo Info { get; }
    /// <summary>In-memory sprite atlas that SoftwareRaster samples glyphs and images from.</summary>
    public IPlatformAtlas Atlas => _atlas;
    /// <summary>No-op: every frame is rasterized at the scene's own device-pixel size, so nothing is sized in advance.</summary>
    public void Resize(IntSize devicePixels, float scaleFactor) { }

    /// <summary>Rasterizes scene on the CPU (SoftwareRaster) and copies it into the window with XPutImage. Only 24/32-bit TrueColor visuals are
    /// presented; on others the frame is kept for <see cref="Capture"/> but not shown.</summary>
    public void Draw(Scene scene)
    {
        SoftwareRaster.Render(scene, _atlas, _frame);
        _capture = null;
        Present();
    }

    /// <summary>Re-puts the last frame (Expose without a new scene).</summary>
    public void Present()
    {
        if (_frame.Width == 0 || _window == 0) return;
        if (_depth < 24) return; // only TrueColor 24/32-bit visuals are supported (Xvfb default: 24)
        if (_image == 0 || _imgW != _frame.Width || _imgH != _frame.Height)
        {
            if (_image != 0) X.XDestroyImage(_image); // frees _pixels too (allocated with malloc)
            _imgW = _frame.Width; _imgH = _frame.Height;
            _pixels = (byte*)LibC.malloc((nuint)(_imgW * _imgH * 4));
            _image = X.XCreateImage(_display, _visual, (uint)_depth, X.ZPixmap, 0, _pixels, (uint)_imgW, (uint)_imgH, 32, 0);
            if (_image == 0) { LibC.free(_pixels); _pixels = null; return; }
        }
        var src = _frame.Pixels;
        uint* dst = (uint*)_pixels;
        for (int i = 0, n = _imgW * _imgH; i < n; i++)
        {
            int k = i * 4;
            dst[i] = (uint)(src[k] << 16 | src[k + 1] << 8 | src[k + 2]); // xRGB, little-endian ZPixmap
        }
        X.XPutImage(_display, _window, _gc, _image, 0, 0, 0, 0, (uint)_imgW, (uint)_imgH);
    }

    /// <summary>A copy of the last rasterized frame (RGBA, device pixels), made once per frame on first request, or null before the first
    /// <see cref="Draw"/>. Later frames reuse the renderer's pixels, so the copy keeps a capture unchanged.</summary>
    public RgbaImage? Capture() => _frame.Width == 0 ? null : _capture ??= _frame.Snapshot();

    /// <summary>Frees the XImage and the graphics context. The X window itself belongs to <see cref="X11Window"/>.</summary>
    public void Dispose()
    {
        if (_image != 0) { X.XDestroyImage(_image); _image = 0; _pixels = null; }
        if (_gc != 0) X.XFreeGC(_display, _gc);
        _frame.Release();
        _capture = null;
    }
}
