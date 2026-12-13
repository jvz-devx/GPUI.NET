// Overlay scrollbars of scroll containers: the painted thumb and its pointer input. Upstream div paints no scrollbar; the
// behavior follows a desktop scrollbar (and the scrollbar of Zed's ui crate): dragging the thumb scrolls proportionally and
// keeps tracking outside the container and the window until the button is released, a press on the track pages one viewport
// toward the pointer, and presses on a scrollbar never reach the content under it. Code written fresh.
namespace Gpx;

public sealed partial class Interactivity
{
    // Idle thumb: 6 px, 2 px from the edge. Hovered or dragged it widens and darkens. The hit strip along the edge is wider
    // than the thumb.
    const float ScrollbarThickness = 6, ScrollbarActiveThickness = 10, ScrollbarInset = 2, ScrollbarMinThumb = 16, ScrollbarHitWidth = 14;
    static readonly Rgba s_scrollbarColor = new(0, 0, 0, 0.35f), s_scrollbarActiveColor = new(0, 0, 0, 0.55f);

    /// <summary>One axis of a scrollbar: the track (window px along the axis), the thumb length and the scroll range.</summary>
    readonly record struct ScrollbarTrack(float Start, float Length, float Thumb, float Max)
    {
        /// <summary>How far the thumb can move.</summary>
        public float Travel => Length - Thumb;
        /// <summary>Start of the thumb when the content is scrolled by <paramref name="scrolled"/> (0..Max).</summary>
        public float ThumbStart(float scrolled) => Start + Travel * (scrolled / Max);
        /// <summary>The scroll distance that puts the thumb's start at <paramref name="thumbStart"/>; the inverse of ThumbStart,
        /// clamped to 0..Max. Thumb has a minimum size, so this maps over Travel, not over the track.</summary>
        public float ScrolledAt(float thumbStart)
        {
            float f = Math.Clamp((thumbStart - Start) / Travel, 0, 1);
            return f >= 1 ? Max : f * Max;
        }
    }

    static ScrollbarTrack? Track(Bounds bounds, Size max, bool vertical)
    {
        float range = vertical ? max.Height : max.Width;
        if (range <= 0) return null;
        float extent = vertical ? bounds.Height : bounds.Width;
        float length = extent - 2 * ScrollbarInset;
        return new ScrollbarTrack((vertical ? bounds.Top : bounds.Left) + ScrollbarInset, length,
            MathF.Max(ScrollbarMinThumb, length * extent / (extent + range)), range);
    }

    static float Scrolled(ScrollHandle scroll, bool vertical) => vertical ? -scroll.Offset.Y : -scroll.Offset.X;

    static void ScrollTo(ScrollHandle scroll, bool vertical, float scrolled)
    {
        var o = scroll.Offset;
        scroll.Offset = vertical ? o with { Y = -scrolled } : o with { X = -scrolled }; // clamps, schedules a paint-only frame
    }

    // Prepaint, after the children: a strip along the edge of each scrolling axis whose thumb can move. It blocks the hitboxes
    // behind it (content, the container itself) except for wheel scrolling, so they don't see presses, hover or set the cursor there.
    internal void InsertScrollbarHitboxes(ScrollHandle? scroll, Style style, Window window, bool variableList = false)
    {
        Hitbox? x = null, y = null;
        if (scroll is not null)
        {
            var b = scroll.Bounds;
            var max = scroll.MaxOffset;
            if (style.OverflowX == Overflow.Scroll && Track(b, max, vertical: false) is { Travel: > 0 })
                x = window.InsertHitbox(new Bounds(b.Left, b.Bottom - ScrollbarHitWidth, b.Width, ScrollbarHitWidth), HitboxBehavior.BlockMouseExceptScroll);
            if ((variableList || style.OverflowY == Overflow.Scroll) && Track(b, max, vertical: true) is { Travel: > 0 })
                y = window.InsertHitbox(new Bounds(b.Right - ScrollbarHitWidth, b.Top, ScrollbarHitWidth, b.Height), HitboxBehavior.BlockMouseExceptScroll);
        }
        if (x is null && y is null && _rare is null) return;
        Rare.ScrollbarX = x;
        Rare.ScrollbarY = y;
    }

    // Paint, after the children: the thumbs, the arrow cursor over the strips, and the press, drag and release listeners.
    internal void PaintScrollbars(ScrollHandle scroll, Bounds bounds, Style style, Window window, ListState? list = null)
    {
        var max = scroll.MaxOffset;
        var drag = scroll.ScrollbarDrag;
        Hitbox? stripX = _rare?.ScrollbarX, stripY = _rare?.ScrollbarY;
        if ((list is not null || style.OverflowY == Overflow.Scroll) && Track(bounds, max, vertical: true) is { } ty)
        {
            bool active = drag?.Vertical == true || stripY is not null && stripY.IsHovered(window);
            float t = active ? ScrollbarActiveThickness : ScrollbarThickness;
            float top = ty.ThumbStart(Scrolled(scroll, vertical: true));
            window.PaintQuad(new PaintQuad(new Bounds(bounds.Right - t - ScrollbarInset, top, t, ty.Thumb), Corners.All(t / 2),
                active ? s_scrollbarActiveColor : s_scrollbarColor, Edges.Zero, Rgba.Transparent));
        }
        if (style.OverflowX == Overflow.Scroll && Track(bounds, max, vertical: false) is { } tx)
        {
            bool active = drag?.Vertical == false || stripX is not null && stripX.IsHovered(window);
            float t = active ? ScrollbarActiveThickness : ScrollbarThickness;
            float left = tx.ThumbStart(Scrolled(scroll, vertical: false));
            window.PaintQuad(new PaintQuad(new Bounds(left, bounds.Bottom - t - ScrollbarInset, tx.Thumb, t), Corners.All(t / 2),
                active ? s_scrollbarActiveColor : s_scrollbarColor, Edges.Zero, Rgba.Transparent));
        }
        if (stripX is null && stripY is null) return;
        if (stripX is not null) window.SetCursorStyle(CursorStyle.Arrow, stripX);
        if (stripY is not null) window.SetCursorStyle(CursorStyle.Arrow, stripY);
        if (drag is not null) window.SetWindowCursorStyle(CursorStyle.Arrow);
        // Registered after the children: the press listener runs first in the bubble phase and stops it there.
        var input = new ScrollbarInput(scroll, stripX, stripY, list);
        window.RegisterMouseHandler(input, ScrollbarInput.Press);
        window.RegisterMouseHandler(input, ScrollbarInput.Drag);
        window.RegisterMouseHandler(input, ScrollbarInput.Release);
    }

    // Per-paint state of the scrollbar listeners: the handle and this frame's strips. The drag itself lives on the handle, so
    // it survives the frames it causes.
    sealed class ScrollbarInput(ScrollHandle scroll, Hitbox? stripX, Hitbox? stripY, ListState? list)
    {
        readonly ListState? _list = list;
        readonly ScrollHandle _scroll = scroll;
        readonly Hitbox? _x = stripX, _y = stripY;

        // Any button on a strip is the scrollbar's: nothing under it sees the press (no focus change, selection, row press
        // or drag start). The left button grabs the thumb, or pages one viewport toward the pointer on the track.
        public static readonly MouseHandler<MouseDownEvent, ScrollbarInput> Press = new(static (s, e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble) return;
            bool vertical;
            if (s._y is { } y && y.IsHovered(w)) vertical = true;
            else if (s._x is { } x && x.IsHovered(w)) vertical = false;
            else return;
            app.StopPropagation();
            var scroll = s._scroll;
            if (e.Button != MouseButton.Left || Track(scroll.Bounds, scroll.MaxOffset, vertical) is not { Travel: > 0 } track) return;
            float pos = vertical ? e.Position.Y : e.Position.X;
            float scrolled = Scrolled(scroll, vertical);
            float start = track.ThumbStart(scrolled);
            if (pos >= start && pos <= start + track.Thumb)
                scroll.SetScrollbarDrag(new ScrollHandle.ThumbDrag(vertical, pos - start));
            else
            {
                float page = vertical ? scroll.Bounds.Height : scroll.Bounds.Width;
                float delta = pos < start ? -page : page;
                if (s._list is { } list) list.ScrollBy(delta);
                else ScrollTo(scroll, vertical, scrolled + delta);
            }
        });

        // Capture phase, not gated on hover: the drag follows the pointer anywhere, also outside the window.
        public static readonly MouseHandler<MouseMoveEvent, ScrollbarInput> Drag = new(static (s, e, phase, w, app) =>
        {
            var scroll = s._scroll;
            if (phase != DispatchPhase.Capture || scroll.ScrollbarDrag is not { } drag) return;
            // A release the window never saw (outside it, or while another window had the pointer) ends the drag here.
            if (e.PressedButton != MouseButton.Left) { scroll.SetScrollbarDrag(null); return; }
            app.StopPropagation();
            if (Track(scroll.Bounds, scroll.MaxOffset, drag.Vertical) is not { Travel: > 0 } track) return;
            float pos = drag.Vertical ? e.Position.Y : e.Position.X;
            float target = track.ScrolledAt(pos - drag.Grab);
            if (s._list is { } list) list.DragTo(target);
            else ScrollTo(scroll, drag.Vertical, target);
        });

        public static readonly MouseHandler<MouseUpEvent, ScrollbarInput> Release = new(static (s, e, phase, w, app) =>
        {
            if (phase == DispatchPhase.Capture && s._scroll.ScrollbarDrag is not null) s._scroll.SetScrollbarDrag(null);
        });
    }
}
