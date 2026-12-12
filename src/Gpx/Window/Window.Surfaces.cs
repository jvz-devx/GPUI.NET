// Surface painting: see Surface/SurfaceSource.cs.
namespace Gpx;

public sealed partial class Window
{
    HashSet<SurfaceSource> _paintedSurfaces = new(), _nextPaintedSurfaces = new();

    /// <summary>
    /// Paints the surface's current frame into bounds (logical px), clipped to the current content mask and cornerRadii,
    /// with the current element opacity. Call from paint. Hands the newest frame to the renderer first.
    /// </summary>
    /// <param name="bounds">Where to draw, in window coordinates (logical pixels).</param>
    /// <param name="cornerRadii">Corner radii in logical pixels.</param>
    /// <param name="source">The surface; a disposed one, or a closed window, paints nothing.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside the paint phase.</exception>
    /// <remarks>The source's Resized and NativeHostChanged handlers can run during this call, and their exceptions
    /// propagate.</remarks>
    public void PaintSurface(Bounds bounds, Corners cornerRadii, SurfaceSource source)
    {
        _core.CheckThread("Window.PaintSurface");
        if (_phase != FramePhase.Paint)
            throw new InvalidOperationException($"Window.PaintSurface was called during {_phase}. Fix: call it from an element's Paint (Ui.Surface(source) does this for you).");
        if (IsClosed || source.IsDisposed) return;
        var device = bounds.Scale(_scale);
        var size = new IntSize(Math.Max(0, (int)MathF.Round(device.Width)), Math.Max(0, (int)MathF.Round(device.Height)));
        _nextPaintedSurfaces.Add(source);
        Replay.SurfacePainted();
        if (source.PrepareForPaint(this, size) is not { } gen) return;
        _scene.Insert(new SurfaceSprite
        {
            Bounds = device,
            ContentMask = DeviceMask,
            CornerRadii = cornerRadii.Scale(_scale),
            Opacity = ElementOpacity,
            SurfaceId = source.Id,
            Generation = gen,
        });
    }

    /// <summary>Surfaces painted in the last frame (tests, inspector).</summary>
    internal IReadOnlyCollection<SurfaceSource> PaintedSurfaces => _paintedSurfaces;

    void SurfacesEndPaint()
    {
        DetachSurfaces(_paintedSurfaces, _nextPaintedSurfaces);
        (_paintedSurfaces, _nextPaintedSurfaces) = (_nextPaintedSurfaces, _paintedSurfaces);
        _nextPaintedSurfaces.Clear();
    }

    void SurfacesAbortPaint()
    {
        try { DetachSurfaces(_nextPaintedSurfaces, _paintedSurfaces); }
        finally { _nextPaintedSurfaces.Clear(); }
    }

    void SurfacesClose()
    {
        var errors = new CallbackErrors();
        errors.Run(() => DetachSurfaces(_nextPaintedSurfaces, _paintedSurfaces));
        _nextPaintedSurfaces.Clear();
        errors.Run(() => DetachSurfaces(_paintedSurfaces, except: null));
        errors.ThrowPrimary();
    }

    void DetachSurfaces(HashSet<SurfaceSource> sources, HashSet<SurfaceSource>? except)
    {
        var errors = new CallbackErrors();
        foreach (var source in sources.ToArray())
            if (except?.Contains(source) != true && sources.Remove(source))
                errors.Run(() => source.Detach(this));
        errors.ThrowPrimary();
    }

    internal void ForgetSurface(SurfaceSource s) { _paintedSurfaces.Remove(s); _nextPaintedSurfaces.Remove(s); }
}
