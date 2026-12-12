namespace Gpx;

public sealed partial class Window
{
    internal readonly WindowViewReplay Replay;

    // The input buffers swap at frame commit. Replay always writes to the current frame.
    internal InputFrame ReplayInput => _nextInput;
    internal ulong GroupOrder => _groupOrder;
    internal void InvalidateHitTest() => _input.Pointer.InvalidateHitTest();

    /// <summary>
    /// Cached-view replay (default on): on a cache hit, a cached view copies the scene primitives, hitboxes, mouse listeners,
    /// cursors, dispatch nodes and tab stops its subtree registered when it was last painted, without layout, prepaint or paint
    /// of the subtree (GPUI: reuse_prepaint/reuse_paint). Off: a cache hit still skips Render but lays out and paints the kept
    /// element tree. Replay is skipped automatically while an inspector or input-node collection is on, and for subtrees that
    /// defer draws or paint surfaces. In a frame after an explicit RefreshPaint, only views whose subtree holds nothing but divs,
    /// text and empty elements replay (outside a drag): other elements may paint state the window does not track. Changes made
    /// directly to a replayed view's kept element objects show once the view renders again (notify it). With accessibility on,
    /// the subtree's accessibility nodes, actions and focus are replayed too. When a scroll moves a cached view of divs and empty
    /// elements by whole device pixels, its recorded quads and hitboxes are replayed moved, as long as that gives exactly what
    /// painting it again gives (no text, shadows, scroll containers, mouse, key or focus listeners, accessibility nodes, hovered
    /// hitbox or clip edge crossing the view's content mask, on a geometry where the float math is exact); otherwise the view
    /// paints again.
    /// </summary>
    internal bool CachedViewReplay { get => Replay.Enabled; set { _core.CheckThread("Window.CachedViewReplay"); Replay.SetEnabled(value); } }
    internal int CachedViewReplays => Replay.CachedViewReplays;
    internal int CachedViewTranslations => Replay.CachedViewTranslations;

    internal void TrackGroupHover() => Replay.TrackGroupHover();
    internal void TrackGroupBinding(ulong order) => Replay.TrackGroupBinding(order);

    // Low-level capture hooks used by the buffer ownership tests.
    internal PaintMark MarkPaint(PaintRecord? previous = null) => Replay.MarkPaint(previous);
    internal PaintRecord CapturePaint(PaintMark mark, PaintRecord? previous) => Replay.CapturePaint(mark, previous);
    internal void EndPaintCapture(PaintMark mark) => Replay.EndPaintCapture(mark);

    internal void RefreshTrackedPaint(bool scroll = false)
    {
        _core.CheckThread("Window.RefreshTrackedPaint");
        if (IsClosed) return;
        if (scroll) Replay.RequestScroll();
        RequestPaint();
    }
}
