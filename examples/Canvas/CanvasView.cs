using System.Text;
using Gpx;
using Gpx.Examples;

namespace CanvasExample;

/// <summary>
/// Drawing with paths, images and SVG (PARITY 2.13). GPUI equivalents: canvas(), PathBuilder and window.paint_path
/// (gpui/src/path_builder.rs, gpui/src/window.rs), img() and svg() (gpui/src/elements/img.rs, svg.rs), examples/painting.rs.
/// The bar chart at the bottom is <see cref="Sparkline"/>, a hand-written Element with its own layout, prepaint and paint.
/// </summary>
public sealed class CanvasView : IRender<CanvasView>
{
    public const uint Page = 0xf1f5f9, Card = 0xffffff, Ink = 0x0f172a, Muted = 0x64748b;
    public const uint RingColor = 0x2563eb, LensColor = 0xf59e0b, LineColor = 0x0f766e, MarkerColor = 0xdc2626, IconColor = 0x7c3aed;
    public const uint CheckerRed = 0xdc2626;
    public const int Points = 12;
    public const float ShapesW = 360, ShapesH = 200, ImageSize = 128, IconSize = 64;

    public float[] Data { get; private set; } = NewData(1);
    public int Seed { get; private set; } = 1;
    public int? Hover { get; private set; }
    /// <summary>The sparkline bar under the mouse, reported by the Sparkline element.</summary>
    public int? SparkHover { get; private set; }
    public bool Gray { get; private set; }
    /// <summary>The chart's bounds from its last prepaint (window coordinates), for mouse hit testing.</summary>
    public Bounds ChartBounds { get; private set; }

    static readonly float[] SparkValues = [.. Enumerable.Range(0, 32).Select(i => 0.5f + 0.4f * MathF.Sin(i * 0.45f))];
    static readonly ImageSource Checker = ImageSource.Image(MakeChecker(), "checker-4x4");
    static readonly byte[] CircleSvg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><circle cx=\"12\" cy=\"12\" r=\"10\" fill=\"#000\"/></svg>");
    static readonly byte[] SquareSvg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><rect x=\"2\" y=\"2\" width=\"20\" height=\"20\" fill=\"#000\"/></svg>");

    public static float[] NewData(int seed)
    {
        var d = new float[Points];
        uint s = (uint)seed * 2654435761u + 12345;
        for (int i = 0; i < Points; i++) { s = s * 1664525 + 1013904223; d[i] = 12 + (s >> 8) % 77; }   // 12..88
        return d;
    }

    /// <summary>A 64×64 image of 16 px red/white squares, built in memory (ImageSource.Image).</summary>
    static RgbaImage MakeChecker()
    {
        var px = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                bool red = ((x / 16) + (y / 16)) % 2 == 0;
                int o = (y * 64 + x) * 4;
                px[o] = red ? (byte)0xdc : (byte)255; px[o + 1] = red ? (byte)0x26 : (byte)255; px[o + 2] = red ? (byte)0x26 : (byte)255; px[o + 3] = 255;
            }
        return new RgbaImage(64, 64, px);
    }

    /// <summary>Where data point i is drawn inside the chart bounds (shared with the self-test).</summary>
    public static Point ChartPoint(float[] data, int i, Bounds b)
    {
        const float pad = 20;
        float x = b.Left + pad + i * (b.Width - 2 * pad) / (Points - 1);
        float y = b.Top + pad + (1 - data[i] / 100f) * (b.Height - 2 * pad);
        return new Point(x, y);
    }

    /// <summary>The nearest data point to a window x inside the chart, or null outside it.</summary>
    public int? PointAt(Point p)
    {
        var b = ChartBounds;
        if (b.Width <= 0 || p.X < b.Left || p.X > b.Left + b.Width || p.Y < b.Top || p.Y > b.Top + b.Height) return null;
        int best = 0; float bestD = float.MaxValue;
        for (int i = 0; i < Points; i++) { float d = MathF.Abs(ChartPoint(Data, i, b).X - p.X); if (d < bestD) { bestD = d; best = i; } }
        return best;
    }

    // Shapes canvas geometry, relative to its top-left corner (shared with the self-test).
    public static readonly Bounds RingOuter = new(20, 20, 160, 160), RingInner = new(70, 70, 60, 60);
    public static readonly Point LensFrom = new(210, 150), LensTo = new(340, 150), LensTopControl = new(275, 30), LensBottomControl = new(275, 190);

    static PathBuilder Circle(Point c, float r, int segments = 24)
    {
        var p = new PathBuilder(new Point(c.X + r, c.Y));
        for (int k = 1; k < segments; k++)
        {
            float a = k * MathF.Tau / segments;
            p.LineTo(new Point(c.X + r * MathF.Cos(a), c.Y + r * MathF.Sin(a)));
        }
        return p.Close();
    }

    public IIntoElement Render(Window window, Context<CanvasView> cx)
    {
        var self = cx.Entity;
        void Do(App app, Action<CanvasView> f) => self.Update(app, (v, c) => { f(v); c.Notify(); });
        var data = Data;
        int? hover = Hover;

        // A line chart: gradient area under the line, a 4 px line with round joins, a dashed baseline, a marker on the hovered point.
        var chart = Ui.Canvas(
            (bounds, w, app) => { ChartBounds = bounds; return bounds; },
            (bounds, _, w, app) =>
            {
                var pts = new Point[Points];
                for (int i = 0; i < Points; i++) pts[i] = ChartPoint(data, i, bounds);
                float baseY = bounds.Top + bounds.Height - 20;
                var area = new PathBuilder(new Point(pts[0].X, baseY));
                foreach (var p in pts) area.LineTo(p);
                area.LineTo(new Point(pts[^1].X, baseY)).Close();
                w.PaintPath(area, Background.LinearGradient(180, Colors.Rgb(LineColor) with { A = 0.35f }, Colors.Rgb(LineColor) with { A = 0.03f }));
                w.PaintPath(PathBuilder.Stroke([new Point(pts[0].X, baseY), new Point(pts[^1].X, baseY)],
                    new StrokeOptions { Width = 1, DashArray = [6, 4] }), Colors.Rgb(Muted));
                w.PaintPath(PathBuilder.Stroke(pts, new StrokeOptions { Width = 4, Join = LineJoin.Round, Cap = LineCap.Round }), Colors.Rgb(LineColor));
                if (hover is int h) w.PaintPath(Circle(pts[h], 7), Colors.Rgb(MarkerColor));
            });

        // Fills: a square ring (outer contour clockwise, inner counter-clockwise: non-zero winding leaves a hole) and a lens of two
        // quadratic curves.
        var shapes = Ui.Canvas(
            (bounds, w, app) => 0,
            (bounds, _, w, app) =>
            {
                Point P(float x, float y) => new(bounds.Left + x, bounds.Top + y);
                var o = RingOuter; var n = RingInner;
                var ring = new PathBuilder(P(o.Left, o.Top))
                    .LineTo(P(o.Left + o.Width, o.Top)).LineTo(P(o.Left + o.Width, o.Top + o.Height)).LineTo(P(o.Left, o.Top + o.Height)).Close()
                    .MoveTo(P(n.Left, n.Top))
                    .LineTo(P(n.Left, n.Top + n.Height)).LineTo(P(n.Left + n.Width, n.Top + n.Height)).LineTo(P(n.Left + n.Width, n.Top)).Close();
                w.PaintPath(ring, Colors.Rgb(RingColor));
                var lens = new PathBuilder(P(LensFrom.X, LensFrom.Y))
                    .CurveTo(P(LensTo.X, LensTo.Y), P(LensTopControl.X, LensTopControl.Y))
                    .CurveTo(P(LensFrom.X, LensFrom.Y), P(LensBottomControl.X, LensBottomControl.Y))
                    .Close();
                w.PaintPath(lens, Colors.Rgb(LensColor));
            });

        string hoverText = hover is int hi ? $"Point {hi + 1}: {data[hi]:0}" : "Move the mouse over the chart";
        return Ui.Div().Id("root").SizeFull().Flex().FlexCol().Gap(16).P(20).Bg(Colors.Rgb(Page)).TextColor(Colors.Rgb(Ink))
            .Child(Ui.Div().Flex().FlexRow().ItemsCenter().Gap(12)
                .Child(Ui.Div().TextXl().FontWeight(FontWeight.Semibold).Child("Canvas, paths, images and SVG"))
                .Child(Ui.Div().Flex1())
                .Child(Probe.Wrap("new-data", Ui.Div().Id("new-data").Px3().Py1().RoundedMd().Bg(Colors.Rgb(Card)).Border(1).BorderColor(Colors.Rgb(0xcbd5e1))
                    .Cursor(CursorStyle.PointingHand).Child("New data").OnClick((_, _, app) => Do(app, v => { v.Seed++; v.Data = NewData(v.Seed); }))))
                .Child(Probe.Wrap("grayscale", Ui.Div().Id("grayscale").Px3().Py1().RoundedMd().Bg(Colors.Rgb(Card)).Border(1).BorderColor(Colors.Rgb(0xcbd5e1))
                    .Cursor(CursorStyle.PointingHand).Child(Gray ? "Colour" : "Grayscale").OnClick((_, _, app) => Do(app, v => v.Gray = !v.Gray)))))
            .Child(Probe.Wrap("chart", Ui.Div().Id("chart").H(Length.Px(260)).WFull().RoundedLg().Bg(Colors.Rgb(Card)).OverflowHidden()
                .OnAnyMouseMove((e, w, app) =>        // any move in the window, so leaving the chart clears the hover
                {
                    var ix = self.Read(app).PointAt(e.Position);
                    if (ix != self.Read(app).Hover) Do(app, v => v.Hover = ix);
                })
                .Child(chart.SizeFull())))
            .Child(Ui.Div().TextSm().TextColor(Colors.Rgb(Muted)).Child(hoverText))
            .Child(Ui.Div().Flex().FlexRow().Gap(16)
                .Child(Probe.Wrap("shapes", Ui.Div().Id("shapes").W(Length.Px(ShapesW)).H(Length.Px(ShapesH)).RoundedLg().Bg(Colors.Rgb(Card))
                    .Child(shapes.SizeFull())))
                .Child(Ui.Div().Flex().FlexCol().Gap(8).P(12).RoundedLg().Bg(Colors.Rgb(Card))
                    .Child(Probe.Wrap("image", Ui.Img(Checker).Id("image").W(Length.Px(ImageSize)).H(Length.Px(ImageSize)).ObjectFit(ObjectFit.Fill).Grayscale(Gray)))
                    .Child(Ui.Div().TextXs().TextColor(Colors.Rgb(Muted)).Child("ImageSource.Image")))
                .Child(Ui.Div().Flex().FlexCol().Gap(8).P(12).RoundedLg().Bg(Colors.Rgb(Card)).TextColor(Colors.Rgb(IconColor))
                    .Child(Ui.Div().Flex().FlexRow().Gap(12)
                        .Child(Probe.Wrap("svg-circle", Ui.Svg().Source("circle", CircleSvg).Id("svg-circle").Size(IconSize)))
                        .Child(Probe.Wrap("svg-square", Ui.Svg().Source("square", SquareSvg).Id("svg-square").Size(IconSize)))
                        .Child(Probe.Wrap("svg-rotated", Ui.Svg().Source("square", SquareSvg).Id("svg-rotated").Size(IconSize).WithTransformation(Transformation.Rotated(MathF.PI / 4)))))
                    .Child(Ui.Div().TextXs().TextColor(Colors.Rgb(Muted)).Child("SVG, tinted with the text colour; the last one rotated 45°"))))
            .Child(Probe.Wrap("sparkline", new Sparkline(SparkValues, SparkHover, (ix, _, app) => Do(app, v => v.SparkHover = ix), height: 80)));
    }
}
