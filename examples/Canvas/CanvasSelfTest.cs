using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace CanvasExample;

/// <summary>GPX_SELFTEST=1: reads back the presented frame and checks the pixels of every drawing, plus mouse hover on the chart
/// through real AppKit events.</summary>
static class CanvasSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<CanvasView> handle, Window native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            CanvasView V() => handle.Read(cx);
            async Task F(int n = 2) => await Probe.Frames(window, n);
            await F(3);
            t.Renderer(native);
            for (int i = 0; i < 40 && cx.ImageState(ImageSource.Image(new RgbaImage(1, 1, new byte[4]), "checker-4x4")) == ImageLoadState.Loading; i++) await F(1);
            await SelfTestRunner.Delay(100);
            await F(2);
            float s = native.ScaleFactor;
            RgbaImage Cap() => native.CaptureFrame() ?? new RgbaImage(1, 1, new byte[4]);
            Rgba At(RgbaImage img, Point logical) => img.GetPixel(Math.Clamp((int)(logical.X * s), 0, img.Width - 1), Math.Clamp((int)(logical.Y * s), 0, img.Height - 1));
            static bool Near(Rgba a, Rgba b, float tol = 0.08f) => MathF.Abs(a.R - b.R) <= tol && MathF.Abs(a.G - b.G) <= tol && MathF.Abs(a.B - b.B) <= tol;
            var card = Colors.Rgb(CanvasView.Card);
            var img = Cap();

            // ---- fills: ring with a hole (non-zero winding), lens of two quadratic curves
            var sb = Probe.BoundsOf("shapes") ?? default;
            Point S(float x, float y) => new(sb.Left + x, sb.Top + y);
            var ringPx = At(img, S(40, 100)); var holePx = At(img, S(100, 100)); var outsidePx = At(img, S(195, 100));
            t.Check("path:fill", Near(ringPx, Colors.Rgb(CanvasView.RingColor)), $"ring at (40,100): {CaptureRecord.Hex(ringPx)}, want #{CanvasView.RingColor:x6}");
            t.Check("path:winding-hole", Near(holePx, card) && Near(outsidePx, card), $"hole centre {CaptureRecord.Hex(holePx)}, right of the ring {CaptureRecord.Hex(outsidePx)}, want the card #ffffff");
            var lensIn = At(img, S(275, 105)); var lensOut = At(img, S(275, 78)); var lensLow = At(img, S(275, 160));
            t.Check("path:curve-bulges-past-chord", Near(lensIn, Colors.Rgb(CanvasView.LensColor)) && Near(lensLow, Colors.Rgb(CanvasView.LensColor)) && Near(lensOut, card),
                $"above the chord (y 105) {CaptureRecord.Hex(lensIn)}, below it (y 160) {CaptureRecord.Hex(lensLow)}, past the curve's peak (y 78) {CaptureRecord.Hex(lensOut)}");

            // ---- chart: the stroke passes through every data point; the area fill is a gradient
            var cb = V().ChartBounds;
            var data = V().Data;
            int onLine = 0; var misses = new List<string>();
            for (int i = 0; i < CanvasView.Points; i++)
            {
                var c = At(img, CanvasView.ChartPoint(data, i, cb));
                if (Near(c, Colors.Rgb(CanvasView.LineColor), 0.1f)) onLine++; else misses.Add($"{i}:{CaptureRecord.Hex(c)}");
            }
            t.Check("chart:stroke-through-points", onLine == CanvasView.Points, $"{onLine}/{CanvasView.Points} data points have the line colour #{CanvasView.LineColor:x6}{(misses.Count > 0 ? "; misses " + string.Join(", ", misses) : "")}");
            int lowest = Array.IndexOf(data, data.Min());
            var lp = CanvasView.ChartPoint(data, lowest, cb);
            float baseY = cb.Top + cb.Height - 20;
            int hi = Array.IndexOf(data, data.Max());
            var hp = CanvasView.ChartPoint(data, hi, cb);
            var nearTop = At(img, new Point(hp.X, hp.Y + 12)); var nearBase = At(img, new Point(hp.X, baseY - 6));
            t.Check("chart:gradient-area", !Near(nearTop, card, 0.02f) && nearTop.R < nearBase.R - 0.04f,
                $"under the highest point: 12 px below the line {CaptureRecord.Hex(nearTop)}, 6 px above the baseline {CaptureRecord.Hex(nearBase)} (the fill fades towards the baseline)");
            t.Capture("canvas-initial", native);

            // ---- hover: the mouse over a point draws a marker there and reports the value
            var p5 = CanvasView.ChartPoint(data, 5, cb);
            native.SimulateMouseMove(new Point(p5.X + 3, cb.Top + cb.Height / 2));
            await F(3);
            img = Cap();
            var marker = At(img, p5);
            t.Check("chart:hover-marker", V().Hover == 5 && Near(marker, Colors.Rgb(CanvasView.MarkerColor), 0.1f),
                $"hover {V().Hover}; pixel at point 6 {CaptureRecord.Hex(marker)}, want #{CanvasView.MarkerColor:x6}");
            native.SimulateMouseMove(new Point(cb.Left + cb.Width / 2, cb.Top + cb.Height + 60));
            await F(3);
            t.Check("chart:hover-leaves", V().Hover is null, $"hover after leaving: {V().Hover?.ToString() ?? "none"}");

            // ---- new data repaints the paths
            var before = (float[])data.Clone();
            native.SimulateClick(Probe.CenterOf("new-data"));
            await F(3);
            img = Cap();
            var nd = V().Data;
            int onNew = Enumerable.Range(0, CanvasView.Points).Count(i => Near(At(img, CanvasView.ChartPoint(nd, i, V().ChartBounds)), Colors.Rgb(CanvasView.LineColor), 0.1f));
            t.Check("chart:new-data-repaints", !before.SequenceEqual(nd) && onNew == CanvasView.Points, $"seed {V().Seed}; {onNew}/{CanvasView.Points} new points on the line");

            // ---- image built in memory: 4×4 red/white squares, then grayscale
            var ib = Probe.BoundsOf("image") ?? default;
            float cell = ib.Width / 4;
            Point Cell(int cx2, int cy2) => new(ib.Left + cell * (cx2 + 0.5f), ib.Top + cell * (cy2 + 0.5f));
            var c00 = At(img, Cell(0, 0)); var c10 = At(img, Cell(1, 0)); var c11 = At(img, Cell(1, 1)); var c30 = At(img, Cell(3, 0));
            var red = Colors.Rgb(CanvasView.CheckerRed); var white = new Rgba(1, 1, 1, 1);
            t.Check("image:pixels", Near(c00, red) && Near(c10, white) && Near(c11, red) && Near(c30, white),
                $"cells (0,0) {CaptureRecord.Hex(c00)}, (1,0) {CaptureRecord.Hex(c10)}, (1,1) {CaptureRecord.Hex(c11)}, (3,0) {CaptureRecord.Hex(c30)}; want red #{CanvasView.CheckerRed:x6} / white; image state {cx.ImageState(ImageSource.Image(new RgbaImage(1, 1, new byte[4]), "checker-4x4"))}");
            native.SimulateClick(Probe.CenterOf("grayscale"));
            await F(3);
            img = Cap();
            var g00 = At(img, Cell(0, 0)); var g10 = At(img, Cell(1, 0));
            bool grey = MathF.Abs(g00.R - g00.G) < 0.04f && MathF.Abs(g00.G - g00.B) < 0.04f && g00.R < 0.7f;
            t.Check("image:grayscale", V().Gray && grey && Near(g10, white), $"red cell now {CaptureRecord.Hex(g00)} (r≈g≈b), white cell {CaptureRecord.Hex(g10)}");

            // ---- SVG: tinted with the text colour; rotation moves the corners out of the square
            var icon = Colors.Rgb(CanvasView.IconColor);
            var cir = Probe.BoundsOf("svg-circle") ?? default; var sq = Probe.BoundsOf("svg-square") ?? default; var rot = Probe.BoundsOf("svg-rotated") ?? default;
            Point Rel(Bounds b, float fx, float fy) => new(b.Left + b.Width * fx, b.Top + b.Height * fy);
            var cirC = At(img, Rel(cir, 0.5f, 0.5f)); var cirCorner = At(img, Rel(cir, 0.1f, 0.1f));
            t.Check("svg:tinted-with-text-colour", Near(cirC, icon, 0.1f) && Near(cirCorner, card, 0.1f),
                $"circle centre {CaptureRecord.Hex(cirC)} (want #{CanvasView.IconColor:x6}), corner {CaptureRecord.Hex(cirCorner)} (want the card)");
            var sqCorner = At(img, Rel(sq, 0.12f, 0.12f)); var rotCorner = At(img, Rel(rot, 0.12f, 0.12f)); var rotC = At(img, Rel(rot, 0.5f, 0.5f)); var rotEdge = At(img, Rel(rot, 0.2f, 0.5f));
            t.Check("svg:rotated", Near(sqCorner, icon, 0.1f) && Near(rotCorner, card, 0.1f) && Near(rotC, icon, 0.1f) && Near(rotEdge, icon, 0.1f),
                $"square corner {CaptureRecord.Hex(sqCorner)}; rotated: corner {CaptureRecord.Hex(rotCorner)} (want the card), centre {CaptureRecord.Hex(rotC)}, left middle {CaptureRecord.Hex(rotEdge)}");
            t.Capture("canvas-final", native);
        }, TimeSpan.FromSeconds(60));
    }
}
