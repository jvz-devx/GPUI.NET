using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace CounterExample;

/// <summary>GPX_SELFTEST=1 / --self-test: drives the real window through AppKit events and checks the state + pixels.</summary>
static class CounterSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<Counter> handle, IPlatformWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            int Count() => handle.Read(cx).Count;
            await SelfTestRunner.Frames(window, 2);
            t.Renderer(native);

            var plus = Probe.BoundsOf("increment") ?? default;
            t.Check("layout:buttons-painted", Probe.BoundsOf("increment") is not null && Probe.BoundsOf("decrement") is not null,
                $"+ at {Probe.BoundsOf("increment")}, − at {Probe.BoundsOf("decrement")}");

            native.SimulateClick(Probe.CenterOf("increment"));
            native.SimulateClick(Probe.CenterOf("increment"));
            await SelfTestRunner.Frames(window);
            t.Check("click:increment-twice", Count() == 2, $"count={Count()} (expected 2)");

            native.SimulateKeystrokes("up");
            await SelfTestRunner.Frames(window);
            t.Check("key:up→Increment", Count() == 3, $"count={Count()} (expected 3)");

            native.SimulateKeystrokes("down down");
            await SelfTestRunner.Frames(window);
            t.Check("key:down→Decrement", Count() == 1, $"count={Count()} (expected 1)");

            native.SimulateClick(Probe.CenterOf("decrement"));
            native.SimulateClick(Probe.CenterOf("decrement"));
            await SelfTestRunner.Frames(window);
            t.Check("click:decrement-twice", Count() == -1, $"count={Count()} (expected -1)");

            native.SimulateKeystrokes("secondary-0");
            await SelfTestRunner.Frames(window);
            t.Check("key:cmd-0→Reset", Count() == 0, $"count={Count()} (expected 0)");

            // Hover the + button and check its background in the presented Metal frame.
            plus = Probe.BoundsOf("increment") ?? plus;
            native.SimulateMouseMove(plus.Center);
            await SelfTestRunner.Frames(window, 2);
            float s = native.ScaleFactor;
            int hx = (int)((plus.Left + 3) * s), hy = (int)(plus.Center.Y * s);
            var minus = Probe.BoundsOf("decrement") ?? default;
            int mx = (int)((minus.Left + 3) * s), my = (int)(minus.Center.Y * s);
            t.Capture("counter-hover", native,
                new SelfTestRunner.PixelProbe("window-background", 4, 4, 0x1e1e2e, 3),
                new SelfTestRunner.PixelProbe("plus-hovered", hx, hy, 0x45475a, 6),
                new SelfTestRunner.PixelProbe("minus-not-hovered", mx, my, 0x313244, 6));
        }, TimeSpan.FromSeconds(30));
    }
}
