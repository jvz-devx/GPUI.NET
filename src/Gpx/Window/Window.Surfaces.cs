// Surface painting (DX13): see Surface/SurfaceSource.cs.
namespace Gpx;

public sealed partial class Window
{
    HashSet<SurfaceSource> _paintedSurfaces = new(), _nextPaintedSurfaces = new();

    /// <summary>
    /// Paints the surface's current frame into bounds (logical px), clipped to the current content mask and cornerRadii,
    /// with the current element opacity (DX13). Call from paint. Hands the newest frame to the renderer first.
    /// </summary>
    public void PaintSurface(Bounds bounds, Corners cornerRadii, SurfaceSource source)
    {
        if (_phase != FramePhase.Paint)
            throw new InvalidOperationException($"Window.PaintSurface was called during {_phase}. Fix: call it from an element's Paint (Ui.Surface(source) does this for you).");
        var device = bounds.Scale(_scale);
        var size = new IntSize(Math.Max(0, (int)MathF.Round(device.Width)), Math.Max(0, (int)MathF.Round(device.Height)));
        _nextPaintedSurfaces.Add(source);
        _surfacePaints++;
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
    public IReadOnlyCollection<SurfaceSource> PaintedSurfaces => _paintedSurfaces;

    void SurfacesBeginPaint() => _nextPaintedSurfaces.Clear();

    void SurfacesEndPaint()
    {
        foreach (var s in _paintedSurfaces) if (!_nextPaintedSurfaces.Contains(s)) s.Detach(this, destroyInHost: true);
        (_paintedSurfaces, _nextPaintedSurfaces) = (_nextPaintedSurfaces, _paintedSurfaces);
        _nextPaintedSurfaces.Clear();
    }

    void SurfacesClose()
    {
        foreach (var s in _paintedSurfaces) s.Detach(this, destroyInHost: false);
        _paintedSurfaces.Clear();
    }

    internal void ForgetSurface(SurfaceSource s) { _paintedSurfaces.Remove(s); _nextPaintedSurfaces.Remove(s); }
}
