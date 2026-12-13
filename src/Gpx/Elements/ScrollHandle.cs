// Shared scroll state (GPUI: ScrollHandle in div.rs). Offset follows GPUI's convention: content moves by Offset, so
// scrolling down makes Offset.Y negative; valid range is [-MaxOffset, 0].
namespace Gpx;

/// <summary>A handle to an element's scroll position, shareable between view code and the element (GPUI: ScrollHandle).</summary>
public sealed partial class ScrollHandle
{
    Point _offset;
    readonly ThreadAffinity _affinity = new(null);
    readonly PaintInput _paintInput = new();
    /// <summary>Current scroll offset (≤ 0 on each axis when scrolled).</summary>
    public Point Offset
    {
        get { Gpx.Window.TrackPaintInput(_paintInput); return _offset; }
        set
        {
            CheckThread("ScrollHandle.Offset");
            var v = ClampOffset(value);
            if (v == _offset) return;
            _offset = v;
            RefreshScroll();
        }
    }
    /// <summary>Sets the offset without scheduling a frame (used by elements during prepaint).</summary>
    public void SetOffsetDuringPrepaint(Point offset)
    {
        CheckThread("ScrollHandle.SetOffsetDuringPrepaint");
        SetOffsetDuringPrepaintCore(offset);
    }

    void SetOffsetDuringPrepaintCore(Point offset)
    {
        var clamped = ClampOffset(offset);
        if (_offset == clamped) return;
        _offset = clamped;
        _paintInput.Invalidate();
    }

    internal void RefreshScroll()
    {
        _paintInput.Invalidate();
        Window?.RefreshTrackedPaint(scroll: true);
    }

    /// <summary>Window that last laid out the scroll container; offset changes schedule a paint-only frame there.</summary>
    public Window? Window
    {
        get;
        set
        {
            const string operation = "ScrollHandle.Window";
            CheckThread(operation);
            if (ReferenceEquals(value, field)) return;
            value?.ScrollThreadAffinity.Check(operation);
            field = value;
        }
    }

    internal void CheckThread(string operation) => (Window?.ScrollThreadAffinity ?? _affinity).Check(operation);

    /// <summary>Bounds of the scroll container from the last prepaint (window coordinates).</summary>
    public Bounds Bounds { get; internal set; }
    /// <summary>Content size from the last prepaint.</summary>
    public Size ContentSize { get; internal set; }
    /// <summary>Largest scroll distance per axis (content minus viewport, ≥ 0).</summary>
    public Size MaxOffset => new(MathF.Max(0, ContentSize.Width - Bounds.Width), MathF.Max(0, ContentSize.Height - Bounds.Height));

    Point ClampOffset(Point p)
    {
        if (ContentSize == default) return p;
        var max = MaxOffset;
        return new Point(Math.Clamp(p.X, -max.Width, 0), Math.Clamp(p.Y, -max.Height, 0));
    }

    /// <summary>Records layout results (called by elements during prepaint) and re-clamps the offset.</summary>
    public void SetLayout(Bounds bounds, Size contentSize)
    {
        CheckThread("ScrollHandle.SetLayout");
        Bounds = bounds;
        ContentSize = contentSize;
        SetOffsetDuringPrepaintCore(_offset);
    }

    /// <summary>Scrolls by a pixel delta (positive Y delta moves content down, like a wheel delta), clamped.</summary>
    public void ScrollBy(Point delta) => Offset = _offset + delta;
    /// <summary>Scrolls to the top.</summary>
    public void ScrollToTop() => Offset = _offset with { Y = 0 };
    /// <summary>Scrolls to the bottom.</summary>
    public void ScrollToBottom() => Offset = _offset with { Y = -MaxOffset.Height };

    /// <summary>A drag of the overlay scrollbar's thumb: its axis and the pointer's distance from the thumb's start.</summary>
    internal readonly record struct ThumbDrag(bool Vertical, float Grab);

    /// <summary>The thumb drag in progress (Interactivity's scrollbars), or null. Kept here so it outlives the frames it causes.</summary>
    internal ThumbDrag? ScrollbarDrag { get; private set; }

    /// <summary>Starts or ends a thumb drag and repaints, so the thumb shows it.</summary>
    internal void SetScrollbarDrag(ThumbDrag? drag)
    {
        if (ScrollbarDrag == drag) return;
        ScrollbarDrag = drag;
        RefreshScroll();
    }
}

public partial class Window
{
    internal ThreadAffinity ScrollThreadAffinity => _core.Affinity;
}
