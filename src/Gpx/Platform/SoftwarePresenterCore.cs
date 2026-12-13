// The part every CPU presenter shares (X11 XPutImage, Wayland wl_shm, Windows GDI): the atlas SoftwareRaster samples, the frames
// it rasterizes into and reuses while the size holds, the capture copy, and the RendererInfo that labels the lane as software.
// Each platform only moves the shown frame to the screen.
namespace Gpx.Rendering;

/// <summary>Atlas, reused frames and capture for a software presenter. Owned by one renderer and used on its window thread.</summary>
internal sealed class SoftwarePresenterCore
{
    readonly SoftwareFrame[] _frames;
    int _shown = -1, _back;
    RgbaImage? _capture;

    /// <summary>With <paramref name="doubleBuffered"/>, <see cref="Render"/> draws into the frame that is not shown, so a present that
    /// fails before <see cref="Show"/> leaves the shown frame for <see cref="Capture"/>. Otherwise there is one frame.</summary>
    internal SoftwarePresenterCore(string renderer, string presenter, bool doubleBuffered = false)
    {
        _frames = doubleBuffered ? [new(), new()] : [new()];
        Info = new RendererInfo(renderer, "None", "CPU: Gpx SoftwareRaster", "Cpu", true, presenter);
    }

    /// <summary>Renderer <c>software-*</c>, backend "None", device type "Cpu", IsSoftware = true.</summary>
    internal RendererInfo Info { get; }
    /// <summary>In-memory sprite atlas that SoftwareRaster samples glyphs and images from.</summary>
    internal SoftwareAtlas Atlas { get; } = new();
    /// <summary>The frame last passed to <see cref="Show"/>, or null before the first one and after <see cref="Release"/>.</summary>
    internal SoftwareFrame? Shown => _shown < 0 ? null : _frames[_shown];

    /// <summary>Rasterizes <paramref name="scene"/> at its viewport size into the back frame (the only frame when single-buffered),
    /// reusing its pixels while the size stays the same, and returns it.</summary>
    internal SoftwareFrame Render(Scene scene, Func<SurfaceId, (IntSize Size, byte[] Pixels)?>? surfacePixels = null)
    {
        _back = _shown == 0 && _frames.Length == 2 ? 1 : 0;
        var frame = _frames[_back];
        SoftwareRaster.Render(scene, Atlas, frame, surfacePixels);
        return frame;
    }

    /// <summary>Marks the frame of the last <see cref="Render"/> as shown; the next capture copies it.</summary>
    internal void Show()
    {
        _shown = _back;
        _capture = null;
    }

    /// <summary>A copy of the shown frame (RGBA, device pixels), made once per frame on first request, or null before the first
    /// <see cref="Show"/>. Later frames reuse the presenter's pixels, so the copy keeps a capture unchanged.</summary>
    internal RgbaImage? Capture() => _shown < 0 ? null : _capture ??= _frames[_shown].Snapshot();

    /// <summary>Drops the frames and the capture (renderer disposed).</summary>
    internal void Release()
    {
        foreach (var frame in _frames) frame.Release();
        _shown = -1;
        _capture = null;
    }
}
