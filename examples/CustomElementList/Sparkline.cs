using Gpx;

namespace CustomElementListExample;

/// <summary>
/// A custom low-level element: a bar chart painted imperatively.
/// GPUI equivalent: `impl Element for Sparkline { type RequestLayoutState = ..; type PrepaintState = ..; ... }`
/// (lifecycle per gpui/src/element.rs: request_layout → prepaint → paint).
///  - RequestLayout: asks the layout engine for a node with a fixed height and full width (no children).
///  - Prepaint: knows its bounds; inserts a hitbox and works out which bar is under the mouse.
///  - Paint: emits quads + one shaped text line, and registers a mouse-move listener that reports hover changes.
/// </summary>
public sealed class Sparkline : Element<Sparkline.LayoutState, Sparkline.PrepaintState>
{
    public readonly record struct LayoutState(LayoutId Id);
    public sealed record PrepaintState(Hitbox Hitbox, int? Hovered, Bounds[] Bars);

    readonly float[] _values;
    readonly float _height;
    readonly Action<int?, Window, App> _onHover;
    readonly int? _hoveredFromModel;

    public static readonly Rgba Background = Colors.Rgb(0x181825);
    public static readonly Rgba BarColor = Colors.Rgb(0x89b4fa);
    public static readonly Rgba HoverColor = Colors.Rgb(0xf9e2af);
    public static readonly Rgba Axis = Colors.Rgb(0x45475a);

    /// <param name="values">Samples in [0, 1].</param>
    /// <param name="hovered">Index the owning view currently considers hovered (drawn highlighted).</param>
    /// <param name="onHover">Called when the bar under the mouse changes (null = none).</param>
    public Sparkline(float[] values, int? hovered, Action<int?, Window, App> onHover, float height = 140)
    {
        _values = values; _hoveredFromModel = hovered; _onHover = onHover; _height = height;
    }

    public override (LayoutId LayoutId, LayoutState State) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var style = new Style { Width = Length.Full, Height = Length.Px(_height), FlexShrink = 0 };
        var layoutId = window.RequestLayout(style, [], cx);
        return (layoutId, new LayoutState(layoutId));
    }

    public override PrepaintState Prepaint(GlobalElementId? id, Bounds bounds, ref LayoutState layout, Window window, App cx)
    {
        var hitbox = window.InsertHitbox(bounds, HitboxBehavior.Normal);
        var inner = bounds.Inset(new Edges(24, 8, 8, 8));
        int n = _values.Length;
        var bars = new Bounds[n];
        float slot = inner.Width / Math.Max(1, n);
        for (int i = 0; i < n; i++)
        {
            float h = MathF.Max(6, _values[i] * inner.Height);
            bars[i] = new Bounds(inner.Left + i * slot + 1, inner.Bottom - h, MathF.Max(1, slot - 2), h);
        }
        return new PrepaintState(hitbox, BarIndexAt(window.MousePosition, inner, n, hitbox, window), bars);
    }

    static int? BarIndexAt(Point p, Bounds inner, int n, Hitbox hitbox, Window window)
    {
        if (!hitbox.IsHovered(window) || p.X < inner.Left || p.X >= inner.Right) return null;
        return Math.Clamp((int)((p.X - inner.Left) / (inner.Width / n)), 0, n - 1);
    }

    public override void Paint(GlobalElementId? id, Bounds bounds, ref LayoutState layout, ref PrepaintState prepaint, Window window, App cx)
    {
        window.PaintQuad(Ui.Quad(bounds, Corners.All(8), Background, Edges.Zero, Rgba.Transparent));
        var inner = bounds.Inset(new Edges(24, 8, 8, 8));
        window.PaintQuad(Ui.Fill(new Bounds(inner.Left, inner.Bottom, inner.Width, 1), Axis));

        int? hovered = _hoveredFromModel;
        for (int i = 0; i < prepaint.Bars.Length; i++)
            window.PaintQuad(Ui.Quad(prepaint.Bars[i], Corners.All(2), i == hovered ? HoverColor : BarColor, Edges.Zero, Rgba.Transparent));

        // A label drawn with the text system directly (what a Text element does internally).
        var label = hovered is { } h ? $"sample {h}: {_values[h]:0.000}" : $"{_values.Length} samples · hover a bar";
        var ts = window.TextStyle();
        float fontSize = ts.FontSizePx(window.RemSize) * 0.85f;
        var line = window.TextSystem.ShapeLine(label, fontSize, [ts.ToRun(label.Length) with { Color = Colors.Rgb(0xcdd6f4) }]);
        line.Paint(new Point(bounds.Left + 10, bounds.Top + 4), fontSize * 1.4f, window, cx);

        // Hover tracking: a window-level mouse listener registered during paint (GPUI: window.on_mouse_event).
        var hitbox = prepaint.Hitbox;
        var bars = _values.Length;
        var onHover = _onHover;
        int? last = hovered;
        window.OnMouseEvent<MouseMoveEvent>((e, phase, w, app) =>
        {
            if (phase != DispatchPhase.Bubble) return;
            var now = BarIndexAt(e.Position, inner, bars, hitbox, w);
            if (now != last) { last = now; onHover(now, w, app); }
        });
        window.SetCursorStyle(CursorStyle.PointingHand, hitbox);
    }
}
