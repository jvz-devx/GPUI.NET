// GPUI: anchored() in gpui/src/elements/anchored.rs (placement/fit behavior mirrored, code written fresh).
namespace Gpx;

/// <summary>A corner or edge midpoint of a box (GPUI: Anchor).</summary>
public enum Anchor { /** <summary>Top-left corner.</summary> */ TopLeft, /** <summary>Top-right corner.</summary> */ TopRight, /** <summary>Bottom-left corner.</summary> */ BottomLeft, /** <summary>Bottom-right corner.</summary> */ BottomRight, /** <summary>Middle of the top edge.</summary> */ TopCenter, /** <summary>Middle of the bottom edge.</summary> */ BottomCenter, /** <summary>Middle of the left edge.</summary> */ LeftCenter, /** <summary>Middle of the right edge.</summary> */ RightCenter }

/// <summary>How anchored positions are interpreted (GPUI: AnchoredPositionMode).</summary>
public enum AnchoredPositionMode
{
    /// <summary>Position and attach targets are window coordinates.</summary>
    Window,
    /// <summary>Position and attach targets are relative to where the anchored element would be laid out.</summary>
    Local,
}

/// <summary>How an anchored element is kept inside the window (GPUI: AnchoredFitMode).</summary>
internal enum AnchoredFitMode
{
    /// <summary>Move to the window edge.</summary>
    SnapToWindow,
    /// <summary>Move to the window edge, keeping a margin (see Anchored.SnapToWindowWithMargin).</summary>
    SnapToWindowWithMargin,
    /// <summary>Flip to the other side of the anchor point when that fits; then snap (default).</summary>
    SwitchAnchor,
}

/// <summary>Anchor helpers.</summary>
public static class AnchorExtensions
{
    static int Side(Anchor a, bool horizontal) => horizontal
        ? a switch { Anchor.TopLeft or Anchor.BottomLeft or Anchor.LeftCenter => -1, Anchor.TopCenter or Anchor.BottomCenter => 0, _ => 1 }
        : a switch { Anchor.TopLeft or Anchor.TopRight or Anchor.TopCenter => -1, Anchor.LeftCenter or Anchor.RightCenter => 0, _ => 1 };

    /// <summary>-1 (left/top), 0 (center) or 1 (right/bottom) along the axis.</summary>
    public static int SideAlong(this Anchor a, bool horizontal) => Side(a, horizontal);

    /// <summary>The mirrored anchor along an axis (GPUI: other_side_along).</summary>
    public static Anchor OtherSideAlong(this Anchor a, bool horizontal) => horizontal
        ? a switch
        {
            Anchor.TopLeft => Anchor.TopRight, Anchor.TopRight => Anchor.TopLeft,
            Anchor.BottomLeft => Anchor.BottomRight, Anchor.BottomRight => Anchor.BottomLeft,
            Anchor.LeftCenter => Anchor.RightCenter, Anchor.RightCenter => Anchor.LeftCenter,
            _ => a,
        }
        : a switch
        {
            Anchor.TopLeft => Anchor.BottomLeft, Anchor.BottomLeft => Anchor.TopLeft,
            Anchor.TopRight => Anchor.BottomRight, Anchor.BottomRight => Anchor.TopRight,
            Anchor.TopCenter => Anchor.BottomCenter, Anchor.BottomCenter => Anchor.TopCenter,
            _ => a,
        };

    /// <summary>The point of b at anchor a (GPUI: Bounds::corner).</summary>
    public static Point PointOf(this Bounds b, Anchor a)
    {
        float x = Side(a, true) switch { -1 => b.Left, 0 => b.Left + b.Width / 2, _ => b.Right };
        float y = Side(a, false) switch { -1 => b.Top, 0 => b.Top + b.Height / 2, _ => b.Bottom };
        return new Point(x, y);
    }

    /// <summary>Bounds of the given size whose anchor a lies at p (GPUI: Bounds::from_anchor_and_size).</summary>
    public static Bounds BoundsAt(this Anchor a, Point p, Size size)
    {
        float x = Side(a, true) switch { -1 => p.X, 0 => p.X - size.Width / 2, _ => p.X - size.Width };
        float y = Side(a, false) switch { -1 => p.Y, 0 => p.Y - size.Height / 2, _ => p.Y - size.Height };
        return new Bounds(new Point(x, y), size);
    }
}

/// <summary>
/// Positions its children at a point or next to a target rectangle and keeps them inside the window (GPUI: Anchored).
/// It is absolutely positioned, so it does not take space in its parent. Wrap it in <see cref="Deferred"/> to draw it on
/// top: <c>Ui.Deferred(Ui.Anchored().Attach(buttonBounds, Anchor.BottomLeft).Child(menu))</c>.
/// Children should have no margins (they are measured by their layout size).
/// </summary>
public sealed class Anchored : Element<List<LayoutId>, bool>, IParentElement
{
    enum Placement { InPlace, At, Attached }
    // Never written to: resolving it gives every anchored element of a window one absolute flex style.
    static readonly StyleRefinement s_absoluteFlex = new() { Position = Gpx.Position.Absolute, Display = Display.Flex };
    readonly List<AnyElement> _children = new();
    Gpx.Anchor _anchor = Gpx.Anchor.TopLeft;
    AnchoredFitMode _fit = AnchoredFitMode.SwitchAnchor;
    Edges _margin;
    Placement _placement = Placement.InPlace;
    Point _position;
    Bounds _target;
    Gpx.Anchor _corner;
    AnchoredPositionMode _mode = AnchoredPositionMode.Window;
    Point? _offset;

    /// <inheritdoc/>
    public void AddChild(AnyElement child) => _children.Add(child);
    /// <summary>Which corner of this element sits on the position (GPUI: anchor). Default TopLeft.</summary>
    public Anchored Anchor(Gpx.Anchor anchor) { _anchor = anchor; return this; }
    /// <summary>Places the anchor corner at position (window coordinates, or local with PositionMode(Local)) (GPUI: position).</summary>
    public Anchored Position(Point position) { _placement = Placement.At; _position = position; return this; }
    /// <summary>Places this element's anchor corner on corner of target; flips to the other side of target along an axis
    /// when that overflows the window less (GPUI: attach). The offset flips with it.</summary>
    public Anchored Attach(Bounds target, Gpx.Anchor corner) { _placement = Placement.Attached; _target = target; _corner = corner; return this; }
    /// <summary>Moves the final position by offset (GPUI: offset).</summary>
    public Anchored Offset(Point offset) { _offset = offset; return this; }
    /// <summary>Window (default) or Local coordinates for Position/Attach (GPUI: position_mode).</summary>
    public Anchored PositionMode(AnchoredPositionMode mode) { _mode = mode; return this; }
    /// <summary>Snap to the window edge instead of switching anchors (GPUI: snap_to_window).</summary>
    public Anchored SnapToWindow() { _fit = AnchoredFitMode.SnapToWindow; return this; }
    /// <summary>Snap to the window edge, keeping margin (GPUI: snap_to_window_with_margin).</summary>
    public Anchored SnapToWindowWithMargin(Edges margin) { _fit = AnchoredFitMode.SnapToWindowWithMargin; _margin = margin; return this; }

    /// <inheritdoc/>
    public override (LayoutId, List<LayoutId>) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var ids = new List<LayoutId>(_children.Count);
        foreach (var c in _children) ids.Add(c.RequestLayout(window, cx));
        return (window.RequestLayout(window.ResolveDivBaseStyle(s_absoluteFlex, null), ids, cx), ids);
    }

    // Origin is the anchor point in window coordinates, which the anchor switch below places from (GPUI anchored.rs
    // get_position_and_bounds: Local mode is bounds.origin + position).
    (Point Origin, Bounds Desired) Place(Point? anchorPos, Gpx.Anchor anchor, Size size, Bounds bounds, Point offset)
    {
        var p = _mode == AnchoredPositionMode.Window ? anchorPos ?? bounds.Origin : bounds.Origin + (anchorPos ?? Point.Zero);
        return (p, anchor.BoundsAt(p + offset, size));
    }

    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref List<LayoutId> ids, Window window, App cx)
    {
        if (ids.Count == 0) return true;
        var union = window.LayoutBounds(ids[0]);
        for (int i = 1; i < ids.Count; i++)
        {
            var b = window.LayoutBounds(ids[i]);
            union = Bounds.FromCorners(new Point(MathF.Min(union.Left, b.Left), MathF.Min(union.Top, b.Top)), new Point(MathF.Max(union.Right, b.Right), MathF.Max(union.Bottom, b.Bottom)));
        }
        var size = union.Size;
        Point? anchorPos = _placement switch { Placement.At => _position, Placement.Attached => _target.PointOf(_corner), _ => null };
        var (origin, desired) = Place(anchorPos, _anchor, size, bounds, _offset ?? Point.Zero);
        var limits = new Bounds(Point.Zero, window.ViewportSize);

        if (_placement == Placement.Attached)
        {
            float Overflow(Bounds b, bool h) => h
                ? MathF.Max(0, limits.Left - b.Left) + MathF.Max(0, b.Right - limits.Right)
                : MathF.Max(0, limits.Top - b.Top) + MathF.Max(0, b.Bottom - limits.Bottom);
            var anchor = _anchor; var corner = _corner; var offset = _offset ?? Point.Zero;
            for (int axis = 0; axis < 2; axis++)
            {
                bool h = axis == 0;
                int cs = corner.SideAlong(h);
                bool outside = cs != 0 && anchor.SideAlong(h) == -cs;
                float over = Overflow(desired, h);
                if (!outside || over == 0) continue;
                var fc = corner.OtherSideAlong(h); var fa = anchor.OtherSideAlong(h);
                var fo = h ? new Point(-offset.X, offset.Y) : new Point(offset.X, -offset.Y);
                var (_, flipped) = Place(_target.PointOf(fc), fa, size, bounds, fo);
                if (Overflow(flipped, h) < over) { corner = fc; anchor = fa; offset = fo; desired = flipped; }
            }
        }
        else if (_fit == AnchoredFitMode.SwitchAnchor)
        {
            var anchor = _anchor;
            if (desired.Left < limits.Left || desired.Right > limits.Right)
            {
                var sw = anchor.OtherSideAlong(true).BoundsAt(origin, size);
                if (!(sw.Left < limits.Left || sw.Right > limits.Right)) { anchor = anchor.OtherSideAlong(true); desired = sw; }
            }
            if (desired.Top < limits.Top || desired.Bottom > limits.Bottom)
            {
                var sw = anchor.OtherSideAlong(false).BoundsAt(origin, size);
                if (!(sw.Top < limits.Top || sw.Bottom > limits.Bottom)) desired = sw;
            }
        }

        var m = _fit == AnchoredFitMode.SnapToWindowWithMargin ? _margin : default;
        float x = desired.Left, y = desired.Top;
        if (x + size.Width > limits.Right) x -= x + size.Width - limits.Right + m.Right;
        if (x < limits.Left) x = limits.Left + m.Left;
        if (y + size.Height > limits.Bottom) y -= y + size.Height - limits.Bottom + m.Bottom;
        if (y < limits.Top) y = limits.Top + m.Top;

        var shift = new Point(MathF.Round(x - bounds.Left), MathF.Round(y - bounds.Top));
        cx.Core.CheckThread("Window.WithElementOffset");
        using var moved = window.PushElementOffsetScope(shift);
        foreach (var c in _children) c.Prepaint(window, cx);
        return true;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref List<LayoutId> ids, ref bool prepaint, Window window, App cx)
    {
        foreach (var c in _children) c.Paint(window, cx);
    }
}
