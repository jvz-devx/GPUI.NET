// Overlay scrollbars of scroll containers: the painted thumb, pointer input, platform settings (auto-hide and
// track-click behavior) and keyboard scrolling (Page Up/Down, Home/End). Upstream div paints no scrollbar; the
// behavior follows desktop overlay scrollbars (macOS NSScroller / Windows DynamicScrollbars / GTK overlay-scrolling):
// - When content does not overflow, nothing is painted and no hitbox is inserted.
// - In auto-hide mode, idle scrollbars paint nothing and insert no hitbox, so controls at the right/bottom edge stay
//   clickable; scrolling reveals the bar for ScrollbarAutoHideDelay (paused while hovered or dragged).
// - When visible, the idle hit strip is narrow (10 px, matching the 6 px thumb plus 2 px margin on each side) and
//   widens to 14 px while hovered or dragged, so adjacent edge controls stay reachable until the bar is hovered.
// - Dragging the thumb scrolls proportionally over its travel and tracks outside the container/window until release.
// - Clicking the track pages one viewport or jumps to the clicked spot according to platform ScrollbarSettings;
//   holding Alt/Option inverts that mode (as on macOS).
namespace Gpx;

public sealed partial class Interactivity
{
    // Idle thumb: 6 px, 2 px from the edge (10 px idle hit strip). Hovered or dragged: 10 px thumb (14 px hit strip).
    const float ScrollbarThickness = 6, ScrollbarActiveThickness = 10, ScrollbarInset = 2, ScrollbarMinThumb = 16;
    const float ScrollbarIdleHitWidth = 10, ScrollbarActiveHitWidth = 14;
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

    static ScrollbarTrack? Track(Bounds bounds, Size max, bool vertical, float cornerInset = 0)
    {
        float range = vertical ? max.Height : max.Width;
        if (range <= 0) return null;
        float extent = vertical ? bounds.Height : bounds.Width;
        float length = extent - cornerInset - 2 * ScrollbarInset;
        if (length <= 0) return null;
        return new ScrollbarTrack((vertical ? bounds.Top : bounds.Left) + ScrollbarInset, length,
            MathF.Max(ScrollbarMinThumb, length * extent / (extent + range)), range);
    }

    static float Scrolled(ScrollHandle scroll, bool vertical) => vertical ? -scroll.Offset.Y : -scroll.Offset.X;

    static void ScrollTo(ScrollHandle scroll, bool vertical, float scrolled)
    {
        var o = scroll.Offset;
        scroll.Offset = vertical ? o with { Y = -scrolled } : o with { X = -scrolled }; // clamps, schedules a paint-only frame
    }

    static bool HasCorner(Bounds bounds, Size max, Style style, bool variableList) =>
        style.OverflowX == Overflow.Scroll && (variableList || style.OverflowY == Overflow.Scroll)
        && Track(bounds, max, vertical: false) is { Travel: > 0 }
        && Track(bounds, max, vertical: true) is { Travel: > 0 };

    // Prepaint, after the children: a strip along the edge of each scrolling axis whose scrollbar is visible and can move.
    // It blocks hitboxes behind it (content, the container itself) except for wheel scrolling. Idle auto-hidden scrollbars
    // insert no hitbox at all; visible unhovered bars use a tight 10 px strip that widens to 14 px once hovered or dragged.
    internal void InsertScrollbarHitboxes(ScrollHandle? scroll, Style style, Window window, bool variableList = false)
    {
        Hitbox? x = null, y = null;
        if (scroll is not null)
        {
            Window.TrackPaintInput(window.ScrollbarSettingsInput);
            bool autoHide = window.ScrollbarSettings.AutoHide;
            if (scroll.IsScrollbarVisible(autoHide))
            {
                var b = scroll.Bounds;
                var max = scroll.MaxOffset;
                float corner = HasCorner(b, max, style, variableList) ? ScrollbarActiveHitWidth : 0;
                if (style.OverflowX == Overflow.Scroll && Track(b, max, vertical: false, corner) is { Travel: > 0 })
                {
                    float hitX = scroll.ScrollbarDrag?.Vertical == false || scroll.ScrollbarHoverX ? ScrollbarActiveHitWidth : ScrollbarIdleHitWidth;
                    x = window.InsertHitbox(new Bounds(b.Left, b.Bottom - hitX, MathF.Max(0, b.Width - corner), hitX), HitboxBehavior.BlockMouseExceptScroll);
                }
                if ((variableList || style.OverflowY == Overflow.Scroll) && Track(b, max, vertical: true, corner) is { Travel: > 0 })
                {
                    float hitY = scroll.ScrollbarDrag?.Vertical == true || scroll.ScrollbarHoverY ? ScrollbarActiveHitWidth : ScrollbarIdleHitWidth;
                    y = window.InsertHitbox(new Bounds(b.Right - hitY, b.Top, hitY, MathF.Max(0, b.Height - corner)), HitboxBehavior.BlockMouseExceptScroll);
                }
            }
        }
        if (x is null && y is null && _rare is null) return;
        Rare.ScrollbarX = x;
        Rare.ScrollbarY = y;
    }

    // Paint, after the children: the thumbs, the arrow cursor over the strips, and the press, drag, hover and release listeners.
    internal void PaintScrollbars(ScrollHandle scroll, Bounds bounds, Style style, Window window, ListState? list = null)
    {
        Window.TrackPaintInput(window.ScrollbarSettingsInput);
        bool autoHide = window.ScrollbarSettings.AutoHide;
        if (!scroll.IsScrollbarVisible(autoHide))
        {
            scroll.SyncScrollbarHover(false, false, window, autoHide);
            return;
        }

        var max = scroll.MaxOffset;
        var drag = scroll.ScrollbarDrag;
        Hitbox? stripX = _rare?.ScrollbarX, stripY = _rare?.ScrollbarY;
        bool hoverX = stripX is not null && stripX.IsHovered(window);
        bool hoverY = stripY is not null && stripY.IsHovered(window);
        scroll.SyncScrollbarHover(hoverX, hoverY, window, autoHide);
        scroll.EnsureAutoHideTimer(window, autoHide);

        float corner = HasCorner(bounds, max, style, list is not null) ? ScrollbarActiveHitWidth : 0;
        if ((list is not null || style.OverflowY == Overflow.Scroll) && Track(bounds, max, vertical: true, corner) is { Travel: > 0 } ty)
        {
            bool active = drag?.Vertical == true || hoverY;
            float t = active ? ScrollbarActiveThickness : ScrollbarThickness;
            float top = ty.ThumbStart(Scrolled(scroll, vertical: true));
            window.PaintQuad(new PaintQuad(new Bounds(bounds.Right - t - ScrollbarInset, top, t, ty.Thumb), Corners.All(t / 2),
                active ? s_scrollbarActiveColor : s_scrollbarColor, Edges.Zero, Rgba.Transparent));
        }
        if (style.OverflowX == Overflow.Scroll && Track(bounds, max, vertical: false, corner) is { Travel: > 0 } tx)
        {
            bool active = drag?.Vertical == false || hoverX;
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
        var input = new ScrollbarInput(scroll, stripX, stripY, list, corner);
        window.RegisterMouseHandler(input, ScrollbarInput.Press);
        window.RegisterMouseHandler(input, ScrollbarInput.Drag);
        window.RegisterMouseHandler(input, ScrollbarInput.Release);
        window.RegisterMouseHandler(input, ScrollbarInput.Exit);
    }

    // Keyboard scrolling (Page Up / Page Down / Home / End) on focused scroll containers (Div, UniformList, Ui.List).
    // Runs in Bubble phase after descendant handlers and the container's own OnKeyDown listeners, and only consumes keys
    // when the scroll position actually changes (so nested containers fall through to an outer container at their limits).
    internal static void PaintScrollKeyboard(ScrollHandle scroll, Style style, Window window, ListState? list = null)
    {
        bool canY = list is not null || style.OverflowY == Overflow.Scroll;
        bool canX = list is null && style.OverflowX == Overflow.Scroll;
        if (!canY && !canX) return;
        window.OnKeyEvent<KeyDownEvent>((e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble || w.DefaultPrevented || e.Keystroke.Modifiers.Any) return;
            string key = e.Keystroke.Key;
            if (key is not ("pageup" or "pagedown" or "home" or "end")) return;

            if (list is not null)
            {
                if (list.ItemCount == 0 || list.Scrollbar.MaxOffset.Height <= 0) return;
                var before = list.LogicalScrollTop;
                int beforeEnd = list.VisibleRange.End;
                float page = list.Scrollbar.Bounds.Height;
                switch (key)
                {
                    case "pagedown": list.ScrollBy(page); break;
                    case "pageup": list.ScrollBy(-page); break;
                    case "home": list.ScrollTo(default); break;
                    case "end": list.ScrollToEnd(); break;
                }
                if (list.LogicalScrollTop != before || key == "end" && beforeEnd < list.ItemCount) app.StopPropagation();
                return;
            }

            bool vertical = canY && scroll.MaxOffset.Height > 0;
            if (!vertical && !(canX && scroll.MaxOffset.Width > 0)) return;
            var old = scroll.Offset;
            float cur = Scrolled(scroll, vertical);
            float pageSize = vertical ? scroll.Bounds.Height : scroll.Bounds.Width;
            float max = vertical ? scroll.MaxOffset.Height : scroll.MaxOffset.Width;
            float target = key switch
            {
                "pagedown" => cur + pageSize,
                "pageup" => cur - pageSize,
                "home" => 0,
                "end" => max,
                _ => cur,
            };
            ScrollTo(scroll, vertical, target);
            if (scroll.Offset != old) app.StopPropagation();
        });
    }

    // Per-paint state of the scrollbar listeners: the handle and this frame's strips. The drag itself lives on the handle, so
    // it survives the frames it causes.
    sealed class ScrollbarInput(ScrollHandle scroll, Hitbox? stripX, Hitbox? stripY, ListState? list, float corner)
    {
        readonly ListState? _list = list;
        readonly ScrollHandle _scroll = scroll;
        readonly Hitbox? _x = stripX, _y = stripY;
        readonly float _corner = corner;

        // Any button on a strip is the scrollbar's: nothing under it sees the press (no focus change, selection, row press
        // or drag start). Left button on the thumb starts a drag; on the track, pages one viewport or jumps to the clicked
        // spot according to platform ScrollbarSettings (Alt/Option inverts).
        public static readonly MouseHandler<MouseDownEvent, ScrollbarInput> Press = new(static (s, e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble) return;
            bool vertical;
            if (s._y is { } y && y.IsHovered(w)) vertical = true;
            else if (s._x is { } x && x.IsHovered(w)) vertical = false;
            else return;
            app.StopPropagation();
            var scroll = s._scroll;
            if (e.Button != MouseButton.Left || Track(scroll.Bounds, scroll.MaxOffset, vertical, s._corner) is not { Travel: > 0 } track) return;
            float pos = vertical ? e.Position.Y : e.Position.X;
            float scrolled = Scrolled(scroll, vertical);
            float start = track.ThumbStart(scrolled);
            if (pos >= start && pos <= start + track.Thumb)
            {
                scroll.SetScrollbarDrag(new ScrollHandle.ThumbDrag(vertical, pos - start));
                return;
            }
            bool jump = w.ScrollbarSettings.TrackClick == ScrollbarTrackClick.JumpToClick;
            if (e.Modifiers.Alt) jump = !jump;
            if (jump)
            {
                float target = track.ScrolledAt(pos - track.Thumb / 2);
                scroll.SetScrollbarDrag(new ScrollHandle.ThumbDrag(vertical, pos - track.ThumbStart(target)));
                if (s._list is { } list) list.DragTo(target);
                else ScrollTo(scroll, vertical, target);
            }
            else
            {
                float page = vertical ? scroll.Bounds.Height : scroll.Bounds.Width;
                float delta = pos < start ? -page : page;
                if (s._list is { } list) list.ScrollBy(delta);
                else ScrollTo(scroll, vertical, scrolled + delta);
            }
        });

        // Capture phase: updates strip hover (even if a child later stops propagation) and tracks an active thumb drag
        // anywhere, including outside the container and the window.
        public static readonly MouseHandler<MouseMoveEvent, ScrollbarInput> Drag = new(static (s, e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Capture) return;
            var scroll = s._scroll;
            scroll.SetScrollbarHover(s._x is { } x && x.IsHovered(w), s._y is { } y && y.IsHovered(w));
            if (scroll.ScrollbarDrag is not { } drag) return;
            // A release the window never saw (outside it, or while another window had the pointer) ends the drag here.
            if (e.PressedButton != MouseButton.Left) { scroll.SetScrollbarDrag(null); return; }
            app.StopPropagation();
            if (Track(scroll.Bounds, scroll.MaxOffset, drag.Vertical, s._corner) is not { Travel: > 0 } track) return;
            float pos = drag.Vertical ? e.Position.Y : e.Position.X;
            float target = track.ScrolledAt(pos - drag.Grab);
            if (s._list is { } list) list.DragTo(target);
            else ScrollTo(scroll, drag.Vertical, target);
        });

        public static readonly MouseHandler<MouseUpEvent, ScrollbarInput> Release = new(static (s, e, phase, w, app) =>
        {
            if (phase == DispatchPhase.Capture && s._scroll.ScrollbarDrag is not null) s._scroll.SetScrollbarDrag(null);
        });

        public static readonly MouseHandler<MouseExitEvent, ScrollbarInput> Exit = new(static (s, e, phase, w, app) =>
        {
            if (phase == DispatchPhase.Capture) s._scroll.SetScrollbarHover(false, false);
        });
    }
}
