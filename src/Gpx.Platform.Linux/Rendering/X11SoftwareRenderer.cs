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
    readonly SoftwarePresenterCore _core = new("software-x11", "SoftwareRaster + XPutImage");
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
    }

    /// <summary>Always reported as software: renderer "software-x11", backend "None", IsSoftware = true.</summary>
    public RendererInfo Info => _core.Info;
    /// <summary>In-memory sprite atlas that SoftwareRaster samples glyphs and images from.</summary>
    public IPlatformAtlas Atlas => _core.Atlas;
    /// <summary>No-op: every frame is rasterized at the scene's own device-pixel size, so nothing is sized in advance.</summary>
    public void Resize(IntSize devicePixels, float scaleFactor) { }

    /// <summary>Rasterizes scene on the CPU (SoftwareRaster) and copies it into the window with XPutImage. Only 24/32-bit TrueColor visuals are
    /// presented; on others the frame is kept for <see cref="Capture"/> but not shown.</summary>
    public void Draw(Scene scene)
    {
        _core.Render(scene);
        _core.Show();
        Present();
    }

    /// <summary>Re-puts the last frame (Expose without a new scene).</summary>
    public void Present()
    {
        var frame = _core.Shown;
        if (frame is null || _window == 0) return;
        if (_depth < 24) return; // only TrueColor 24/32-bit visuals are supported (Xvfb default: 24)
        if (_image == 0 || _imgW != frame.Width || _imgH != frame.Height)
        {
            if (_image != 0) X.XDestroyImage(_image); // frees _pixels too (allocated with malloc)
            _imgW = frame.Width; _imgH = frame.Height;
            _pixels = (byte*)LibC.malloc((nuint)(_imgW * _imgH * 4));
            _image = X.XCreateImage(_display, _visual, (uint)_depth, X.ZPixmap, 0, _pixels, (uint)_imgW, (uint)_imgH, 32, 0);
            if (_image == 0) { LibC.free(_pixels); _pixels = null; return; }
        }
        // 32-bit xRGB words of a little-endian ZPixmap: bytes B, G, R, 0.
        SoftwarePixels.PackBgrx(frame.Pixels, new Span<uint>(_pixels, _imgW * _imgH), 0);
        X.XPutImage(_display, _window, _gc, _image, 0, 0, 0, 0, (uint)_imgW, (uint)_imgH);
    }

    /// <summary>A copy of the last rasterized frame (RGBA, device pixels), made once per frame on first request, or null before the first
    /// <see cref="Draw"/>. Later frames reuse the renderer's pixels, so the copy keeps a capture unchanged. Call it on the window
    /// thread, because the next <see cref="Draw"/> overwrites the pixels it copies.</summary>
    public RgbaImage? Capture() => _core.Capture();

    /// <summary>Frees the XImage and the graphics context. The X window itself belongs to <see cref="X11Window"/>.</summary>
    public void Dispose()
    {
        if (_image != 0) { X.XDestroyImage(_image); _image = 0; _pixels = null; }
        if (_gc != 0) X.XFreeGC(_display, _gc);
        _core.Release();
    }
}
