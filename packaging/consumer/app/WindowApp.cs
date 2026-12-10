using Gpx;
using Gpx.ComponentKit;
using Gpx.Renderer.Wgpu;
#if GPX_MAC
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
#elif GPX_WINDOWS
using Gpx.Platform.Windows;
#elif GPX_LINUX
using Gpx.Platform.Linux;
#endif

namespace GpxConsumer;

/// <summary>Real-window mode. The platform package is picked at build time (GPX_MAC / GPX_WINDOWS / GPX_LINUX, set by the csproj from
/// the build host or -p:GpxConsumerOs=mac|windows|linux).</summary>
static class WindowApp
{
    public static int Run(string[] args, SelfTestResult r)
    {
        bool selfTest = args.Contains("--self-test");
        r.Fact("mode", "window");
        r.Fact("requestedRenderer", Environment.GetEnvironmentVariable("GPX_RENDERER") ?? "(auto)");
        Renderers.Register(new WgpuRendererFactory());
#if GPX_MAC
        var mac = new MacPlatform();
        IPlatform platform = mac;
#elif GPX_WINDOWS
        if (!OperatingSystem.IsWindows()) { r.Check("platform", false, "GPX_WINDOWS build running on another OS"); return r.Finish(); }
        IPlatform platform = new WindowsPlatform();
#elif GPX_LINUX
        if (!OperatingSystem.IsLinux()) { r.Check("platform", false, "GPX_LINUX build running on another OS"); return r.Finish(); }
        using var linux = new LinuxPlatform();
        IPlatform platform = linux;
        r.Fact("linuxBackend", linux.Name);
#else
        r.Check("platform", false, "built without GPX_MAC/GPX_WINDOWS/GPX_LINUX");
        return r.Finish();
#endif
        var view = new ConsumerView();
        bool done = false;
        Application.New(platform).Run(cx =>
        {
            var handle = cx.OpenWindow(new WindowOptions { Title = "Gpx consumer", Bounds = new Bounds(160, 160, 480, 320) },
                (window, cx) => cx.New<ConsumerView>(_ => view));
            if (!selfTest)
            {
                if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
                return;
            }
            // Real-time deadline posted back to the main thread: Run's callback runs there.
            var main = SynchronizationContext.Current!;
            _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ => main.Post(_ =>
            {
                if (done) return;
                done = true;
                r.Check("timeout", false, "self-test did not finish within 30 s");
                cx.Quit();
            }, null), TaskScheduler.Default);
            cx.Spawn(async app =>
            {
                try
                {
                    var window = handle.Window;
                    int frames = await Frames(window, 3);
                    r.Check("window:frames-drawn", frames > 0, $"{frames}/3 frames within the timeout");
#if GPX_MAC
                    await MacChecks(r, app, window, view);
#else
                    // Which renderer really drew the window (a failed wgpu start falls back to the labelled software renderer silently).
                    string drawn = window.RendererName;
                    r.Fact("renderer", drawn);
                    string? want = Environment.GetEnvironmentVariable("GPX_RENDERER")?.Trim().ToLowerInvariant();
                    if (want == "wgpu") r.Check("renderer:wgpu", drawn == "wgpu", $"window renderer {drawn}");
                    else if (want == "software") r.Check("renderer:software", drawn.StartsWith("software", StringComparison.Ordinal), $"window renderer {drawn}");
#if GPX_LINUX
                    if (OperatingSystem.IsLinux() && linux.Name == "linux-wayland")
                    {
                        var frame = window.CaptureFrame();
                        r.Check("capture:wayland-window", frame is { Width: > 0, Height: > 0 } && SelfTestResult.DistinctColors(frame) > 1,
                            frame == null ? "no renderer frame" : $"{frame.Width}x{frame.Height}");
                    }
#endif
                    r.Check("window:opened", true, "interaction/pixel checks in window mode are macOS-only; headless mode covers them on every OS");
#endif
                }
                catch (Exception e) { r.Check("exception", false, e.ToString()); }
                finally
                {
                    if (!done) { done = true; app.Quit(); }
                }
            });
        });
        return r.Finish();
    }

    /// <summary>Waits until the window drew n more frames (or ~1 s per frame passes); returns how many arrived.</summary>
    static async Task<int> Frames(Window window, int n)
    {
        int got = 0;
        for (int i = 0; i < n; i++)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.OnNextFrame((_, _) => tcs.TrySetResult());
            window.Refresh();
            if (await Task.WhenAny(tcs.Task, Task.Delay(1000)) == tcs.Task) got++;
        }
        return got;
    }

#if GPX_MAC
    static async Task MacChecks(SelfTestResult r, App app, Window window, ConsumerView view)
    {
        var native = window;
        var info = native.RendererInfo;
        r.Fact("renderer", info.Renderer);
        r.Fact("rendererBackend", info.Backend);
        r.Fact("rendererAdapter", info.Adapter);
        r.Fact("rendererSoftware", info.IsSoftware);
        string? want = Environment.GetEnvironmentVariable("GPX_RENDERER");
        if (want is "wgpu" or "metal")
            r.Check($"renderer:{want}", info.Renderer == want && !info.IsSoftware, $"{info.Renderer} / {info.Backend} / {info.Adapter}");

        bool laidOut = view.ButtonAnchor.Bounds is not null && view.SwitchAnchor.Bounds is not null && view.CheckboxAnchor.Bounds is not null;
        r.Check("layout:kit-components-laid-out", laidOut, $"button {view.ButtonAnchor.Bounds}, switch {view.SwitchAnchor.Bounds}");
        if (!laidOut) return;

        var colors = app.KitTheme().Colors;
        var img = native.CaptureFrame();
        if (r.Check("capture:presented-frame", img is not null && img.Width > 0, img is null ? "null" : $"{img.Width}x{img.Height}, {SelfTestResult.DistinctColors(img)} colours"))
        {
            float s = native.ScaleFactor;
            r.Probe("pixel:background", img!, (int)(4 * s), (int)(4 * s), colors.Background);
            var b = view.ButtonAnchor.Bounds!.Value;
            r.Probe("pixel:primary-button-fill", img!, (int)((b.Left + 5) * s), (int)(b.Center.Y * s), colors.Primary);
        }

        native.SimulateClick(view.ButtonAnchor.Bounds!.Value.Center);
        await Frames(window, 1);
        r.Check("input:button-click", view.Clicks == 1, $"clicks={view.Clicks}");
        native.SimulateClick(view.SwitchAnchor.Bounds!.Value.Center);
        await Frames(window, 1);
        r.Check("input:switch-toggle", view.Notify, $"notify={view.Notify}");
        native.SimulateClick(view.CheckboxAnchor.Bounds!.Value.Center);
        await Frames(window, 1);
        r.Check("input:checkbox-toggle", view.Accepted, $"accepted={view.Accepted}");
    }
#endif
}
