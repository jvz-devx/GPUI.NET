using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace TextExample;

/// <summary>GPX_SELFTEST=1: checks laid-out text against its container and clicks link ranges with synthesized NSEvents.</summary>
static class TextSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<TextView> handle, MacWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            TextView V() => handle.Read(cx);
            async Task F(int n = 1) => await SelfTestRunner.Frames(window, n);
            Bounds B(string p) => Probe.BoundsOf(p) ?? throw new InvalidOperationException($"{p} not painted");
            await F(3);
            t.Renderer(native);

            // ---- wrapping follows the container width
            var para = V().ParagraphText!.Layout;
            float lh = para.LineHeight;
            int wideLines = (int)MathF.Round(B("para").Height / lh);
            native.SimulateClick(B("toggle").Center);
            await F(2);
            int narrowLines = (int)MathF.Round(B("para").Height / lh);
            t.Check("wrap:lines-fit-width", wideLines >= 2 && B("para").Width == 260 && V().ParagraphText!.Layout.Size.Width <= 260 + 0.5f,
                $"wide (520 px): {wideLines} lines; narrow (260 px): {narrowLines} lines; laid-out width {V().ParagraphText!.Layout.Size.Width:0.0} px; line height {lh:0.0} px");
            t.Check("wrap:narrower-means-more-lines", narrowLines > wideLines, $"{wideLines} → {narrowLines} lines");
            native.SimulateClick(B("toggle").Center);
            await F(2);
            t.Check("wrap:rewraps-back", (int)MathF.Round(B("para").Height / lh) == wideLines, $"back to {(int)MathF.Round(B("para").Height / lh)} lines");

            // ---- truncation and clamp
            string[] tr = ["trunc-end", "trunc-start", "trunc-middle"];
            var heights = tr.Select(p => B(p).Height).ToArray();
            t.Check("truncate:single-line", heights.All(h => h <= lh + 1) && tr.All(p => B(p).Width == 240),
                $"heights {string.Join(", ", heights.Select(h => h.ToString("0.0")))} px (line {lh:0.0}); widths {string.Join(", ", tr.Select(p => B(p).Width))}");
            float clampH = B("clamp").Height;
            t.Check("clamp:two-lines", MathF.Abs(clampH - 2 * lh) <= 1, $"height {clampH:0.0} px = {clampH / lh:0.00} lines");

            // ---- clickable ranges: press and release inside one range fires it; outside a range nothing
            var layout = V().LinksText!.Layout;
            Point At(int index) { var p = layout.PositionForIndex(index) ?? throw new InvalidOperationException($"no position for {index}"); return new Point(p.X + 2, p.Y + layout.LineHeight / 2); }
            native.SimulateMouseMove(At(5));
            await F();
            int? hovered = V().HoveredIndex;
            native.SimulateClick(At(5));            // inside "Read the docs"
            await F();
            native.SimulateClick(At(22));           // inside "open settings"
            await F();
            native.SimulateClick(At(14));           // inside " or "
            await F();
            native.SimulateMouseDown(At(3));        // press in range 0, release in range 1: no click
            native.SimulateMouseUp(At(20));
            await F(2);
            t.Check("links:hover-reports-index", hovered == 5, $"hover at index 5 → {hovered?.ToString() ?? "null"}");
            t.Check("links:click-ranges", V().Clicked.SequenceEqual([0, 1]), $"clicked ranges [{string.Join(", ", V().Clicked)}] (expected [0, 1]: docs, settings; the click on \" or \" and the cross-range drag fire nothing)");
            t.Capture("text", native);
        }, TimeSpan.FromSeconds(60));
    }
}
