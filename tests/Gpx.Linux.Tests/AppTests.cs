using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

public sealed record LinuxInc : IAction;

/// <summary>A small GPUI-style view: entity state, Render, OnClick via cx.Listener, an action bound to "up" in a key context.</summary>
public sealed class LinuxCounterView : IRender<LinuxCounterView>
{
    public static readonly Rgba Even = Colors.Rgb(0x2050d0), Odd = Colors.Rgb(0x20b040), Background = Colors.Rgb(0x181818);
    readonly FocusHandle _focus;
    public int Count { get; private set; }
    public LinuxCounterView(Window window, Context<LinuxCounterView> cx) { _focus = cx.FocusHandle(); window.Focus(_focus); }
    void Add(Context<LinuxCounterView> cx) { Count++; cx.Notify(); }
    public IIntoElement Render(Window window, Context<LinuxCounterView> cx) =>
        Ui.Div().Id("root").KeyContext("LinuxCounter").TrackFocus(_focus)
            .OnAction(cx.Listener<LinuxInc>((self, _, _, cx) => self.Add(cx)))
            .Flex().FlexCol().P4().Gap2().SizeFull().Bg(Background).TextColor(Colors.Rgb(0xffffff))
            .Child(Ui.Div().Id("button").W(120).H(40).Bg(Count % 2 == 0 ? Even : Odd)
                .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => self.Add(cx))))
            .Child(Ui.Div().TextXl().Child($"Count {Count}"));
}

/// <summary>A full Gpx Application on LinuxPlatform: real X11 window, frame loop, layout, text through FreeType + the renderer's
/// atlas, xdotool (XTEST) click and key changing entity state, pixels read back from the X server, resize.</summary>
static class AppTests
{
    public static void Register(TestRegistry t)
    {
        if (!OperatingSystem.IsLinux()) { t.Skip("app/*", "Linux only"); return; }
        if (!Env.HasDisplay) { t.Skip("app/*", "no DISPLAY (run under xvfb-run)"); return; }
        if (!Env.HasXdotool) { t.Skip("app/*", "xdotool not on PATH"); return; }
        t.Test("app/counter through the real X11 path", Run);
    }

    [SupportedOSPlatform("linux")]
    static void Run()
    {
        var failures = new List<string>();
        var notes = new List<string>();
        var platform = new LinuxPlatform();
        var processStart = Process.GetCurrentProcess().StartTime;
        var runStart = DateTime.Now;
        var sw = Stopwatch.StartNew();
        Application.New(platform).Run(cx =>
        {
            cx.BindKeys(new KeyBinding("up", new LinuxInc(), "LinuxCounter"));
            var handle = cx.OpenWindow(new WindowOptions { Title = "Gpx Linux counter", Bounds = new Bounds(60, 60, 360, 220), BackgroundColor = LinuxCounterView.Background },
                (window, cx) => cx.New<LinuxCounterView>(c => new LinuxCounterView(window, c)));
            var xw = (X11Window)platform.LastOpenedPlatformWindow!;
            platform.Dispatcher.DispatchAfter(TimeSpan.FromSeconds(45), () => { failures.Add("watchdog: app test did not finish in 45 s"); cx.Quit(); });
            _ = Drive();

            async Task Drive()
            {
                try
                {
                    await Until(platform, () => xw.DrawCount >= 1 && xw.IsMapped, 5000, failures, "first frame");
                    var first = xw.FirstDrawAt!.Value;
                    Report.Add("app.first_frame_ms_since_run", (first - runStart).TotalMilliseconds.ToString("F1"));
                    // Process uptime at the first presented frame. Equals launch-to-first-frame only when the app test runs alone
                    // (remote.sh does that with --filter app/); in a full-suite run it includes the suites that ran before.
                    Report.Add("app.process_uptime_at_first_frame_ms", (first - processStart).TotalMilliseconds.ToString("F1"));
                    Report.Add("app.renderer", xw.RendererInfo.ToString());
                    Report.Add("app.renderer_fallback_reason", xw.FallbackReason ?? "-");
                    Report.Add("app.first_draw_ms", xw.LastDrawMs.ToString("F2"));
                    await Delay(platform, 100);
                    int S(float v) => (int)MathF.Round(v * xw.ScaleFactor);
                    Report.Add("app.scale_factor", xw.ScaleFactor);
                    Report.Add("app.device_pixels", xw.DevicePixelSize);
                    Check(failures, xw.DevicePixelSize == new IntSize(S(360), S(220)), $"device size {xw.DevicePixelSize} = logical 360x220 × {xw.ScaleFactor}");
                    var img = xw.CaptureFromServer()!;
                    Check(failures, Pixels.Near(Pixels.At(img, S(76), S(36)), LinuxCounterView.Even), "button starts blue: " + Pixels.Hex(Pixels.At(img, S(76), S(36))));
                    Check(failures, Pixels.Near(Pixels.At(img, S(300), S(200)), LinuxCounterView.Background), "background: " + Pixels.Hex(Pixels.At(img, S(300), S(200))));
                    int bright = Pixels.Bright(img, S(16), S(62), S(220), S(34));
                    Report.Add("app.text_bright_pixels", bright);
                    Check(failures, bright > 40, $"'Count 0' text drawn (bright pixels {bright})");

                    long draws = xw.DrawCount;
                    Xdo.Click(xw, 76, 36);
                    await Until(platform, () => handle.Read(cx).Count == 1 && xw.DrawCount > draws, 3000, failures, "click → count 1 + redraw");
                    await Delay(platform, 50);
                    img = xw.CaptureFromServer()!;
                    Check(failures, Pixels.Near(Pixels.At(img, S(76), S(36)), LinuxCounterView.Odd), "after click button is green: " + Pixels.Hex(Pixels.At(img, S(76), S(36))));

                    draws = xw.DrawCount;
                    Xdo.Key(xw, "Up");
                    await Until(platform, () => handle.Read(cx).Count == 2 && xw.DrawCount > draws, 3000, failures, "key up → Inc action → count 2");
                    await Delay(platform, 50);
                    img = xw.CaptureFromServer()!;
                    Check(failures, Pixels.Near(Pixels.At(img, S(76), S(36)), LinuxCounterView.Even), "after key button is blue again: " + Pixels.Hex(Pixels.At(img, S(76), S(36))));

                    draws = xw.DrawCount;
                    xw.Resize(new Size(420, 260));
                    await Until(platform, () => xw.DevicePixelSize == new IntSize(S(420), S(260)) && xw.DrawCount > draws, 3000, failures, "resize redraw");
                    await Delay(platform, 50);
                    img = xw.CaptureFromServer()!;
                    Check(failures, img.Width == S(420) && Pixels.Near(Pixels.At(img, S(400), S(240)), LinuxCounterView.Background), $"resized frame {img.Width}x{img.Height} " + Pixels.Hex(Pixels.At(img, S(400), S(240))));

                    // Idle: no frames without changes.
                    await Delay(platform, 150);
                    long idle0 = xw.DrawCount;
                    await Delay(platform, 500);
                    Report.Add("app.idle_draws_in_500ms", xw.DrawCount - idle0);
                    Check(failures, xw.DrawCount == idle0, $"idle: {xw.DrawCount - idle0} draws in 500 ms");
                    Report.Add("app.x_events", string.Join(" ", xw.EventCounts.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
                    Report.Add("app.total_ms", sw.Elapsed.TotalMilliseconds.ToString("F0"));
                }
                catch (Exception e) { failures.Add("exception: " + e); }
                finally { cx.Quit(); }
            }
        });
        platform.Dispose();
        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    }

    static void Check(List<string> failures, bool ok, string what) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failures.Add(what); }

    [SupportedOSPlatform("linux")]
    static Task Delay(LinuxPlatform p, int ms)
    {
        var tcs = new TaskCompletionSource();
        p.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(ms), () => tcs.TrySetResult());
        return tcs.Task;
    }

    [SupportedOSPlatform("linux")]
    static async Task Until(LinuxPlatform p, Func<bool> cond, int timeoutMs, List<string> failures, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!cond())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) { failures.Add("timeout: " + what); throw new TimeoutException(what); }
            await Delay(p, 15);
        }
        Console.WriteLine($"  ok   {what} ({sw.ElapsedMilliseconds} ms)");
    }
}
