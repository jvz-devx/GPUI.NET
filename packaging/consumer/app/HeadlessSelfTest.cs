using Gpx;
using Gpx.ComponentKit;
using Gpx.Headless;

namespace GpxConsumer;

/// <summary>Runs the consumer view on Gpx.Platform.Headless (no window server, no GPU): layout, pixels, input, state.</summary>
static class HeadlessSelfTest
{
    public static int Run(SelfTestResult r)
    {
        r.Fact("mode", "headless");
        try
        {
            using var cx = TestAppContext.New(new Size(480, 320));
            var view = new ConsumerView();
            cx.OpenWindow(() => view);
            cx.SimulateWindowActivation(true);
            cx.RunUntilParked();
            cx.Draw();

            bool laidOut = view.ButtonAnchor.Bounds is not null && view.SwitchAnchor.Bounds is not null && view.CheckboxAnchor.Bounds is not null;
            r.Check("layout:kit-components-laid-out", laidOut, $"button {view.ButtonAnchor.Bounds}, switch {view.SwitchAnchor.Bounds}, checkbox {view.CheckboxAnchor.Bounds}");
            if (!laidOut) return r.Finish();

            var colors = cx.App.KitTheme().Colors;
            var img = cx.Capture();
            if (r.Check("capture:headless-raster", img is not null && img.Width > 0, img is null ? "null" : $"{img.Width}x{img.Height}, {SelfTestResult.DistinctColors(img)} colours"))
            {
                float s = cx.Window!.ScaleFactor;
                r.Probe("pixel:background", img!, 4, 4, colors.Background);
                var b = view.ButtonAnchor.Bounds!.Value;
                r.Probe("pixel:primary-button-fill", img!, (int)((b.Left + 5) * s), (int)(b.Center.Y * s), colors.Primary);
            }

            cx.SimulateClick(view.ButtonAnchor.Bounds!.Value.Center);
            cx.RunUntilParked();
            r.Check("input:button-click", view.Clicks == 1, $"clicks={view.Clicks}");
            cx.SimulateClick(view.SwitchAnchor.Bounds!.Value.Center);
            cx.RunUntilParked();
            r.Check("input:switch-toggle", view.Notify, $"notify={view.Notify}");
            cx.SimulateClick(view.CheckboxAnchor.Bounds!.Value.Center);
            cx.RunUntilParked();
            r.Check("input:checkbox-toggle", view.Accepted, $"accepted={view.Accepted}");
        }
        catch (Exception e) { r.Check("exception", false, e.ToString()); }
        return r.Finish();
    }
}
