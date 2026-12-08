using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace CustomElementListExample;

static class CustomElementListSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<DataView> handle, MacWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            DataView V() => handle.Read(cx);
            await SelfTestRunner.Frames(window, 2);
            t.Renderer(native);

            var range0 = V().Scroll.VisibleRange;
            t.Check("list:virtualized", range0.Start == 0 && range0.Count > 0 && range0.Count < 100,
                $"visible range {range0} of {DataView.RowCount} rows (only visible rows are built)");

            native.SimulateClick(Probe.CenterOf("row-3"));
            await SelfTestRunner.Frames(window);
            t.Check("click:row-3", V().Selected == 3, $"selected={V().Selected}");

            native.SimulateKeystrokes("down down");
            await SelfTestRunner.Frames(window);
            t.Check("key:down×2", V().Selected == 5, $"selected={V().Selected}");

            native.SimulateKeystrokes("end");
            await SelfTestRunner.Frames(window, 2);
            t.Check("key:end scrolls to last row", V().Selected == DataView.RowCount - 1 && V().Scroll.VisibleRange.Contains(DataView.RowCount - 1),
                $"selected={V().Selected}, visible={V().Scroll.VisibleRange}");

            native.SimulateKeystrokes("home");
            await SelfTestRunner.Frames(window, 2);
            t.Check("key:home", V().Selected == 0 && V().Scroll.VisibleRange.Start == 0, $"selected={V().Selected}, visible={V().Scroll.VisibleRange}");

            var list = Probe.BoundsOf("list") ?? default;
            native.SimulateScroll(list.Center, new Point(0, -280));
            await SelfTestRunner.Frames(window, 2);
            var after = V().Scroll.VisibleRange;
            t.Check("scroll:wheel", after.Start >= 5, $"after a 280px wheel scroll visible={after}, offset={V().Scroll.Offset}");

            // Hover the custom element at 25% of its plot width.
            var spark = Probe.BoundsOf("sparkline") ?? default;
            float plotLeft = spark.Left + 8, plotWidth = spark.Width - 16;
            int expected = (int)(0.25f * DataView.Samples) ;
            var hoverPoint = new Point(plotLeft + plotWidth * (expected + 0.5f) / DataView.Samples, spark.Bottom - 12);
            native.SimulateMouseMove(hoverPoint);
            await SelfTestRunner.Frames(window, 2);
            t.Check("hover:custom-element", V().HoveredSample == expected, $"hovered sample={V().HoveredSample?.ToString() ?? "none"} (expected {expected})");

            float s = native.ScaleFactor;
            float slot = (spark.Width - 16) / DataView.Samples;
            int px(float v) => (int)(v * s);
            int baseY = px(spark.Bottom - 8 - 3);
            t.Capture("custom-element-hover", native,
                new SelfTestRunner.PixelProbe("hovered-bar", px(plotLeft + slot * (expected + 0.5f)), baseY, 0xf9e2af, 8),
                new SelfTestRunner.PixelProbe("other-bar", px(plotLeft + slot * (expected + 10.5f)), baseY, 0x89b4fa, 8),
                new SelfTestRunner.PixelProbe("window-background", 3, 3, 0x1e1e2e, 3));

            native.SimulateMouseMove(new Point(spark.Left + 2, spark.Top - 6));
            await SelfTestRunner.Frames(window, 2);
            t.Check("hover:leaves", V().HoveredSample is null, $"hovered after leaving={V().HoveredSample?.ToString() ?? "none"}");
        }, TimeSpan.FromSeconds(30));
    }
}
