using Gpx;
using Gpx.ComponentKit;
using Gpx.Renderer.Wgpu;
#if GPX_MAC
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
#elif GPX_WINDOWS
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Testing;
#elif GPX_LINUX
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Testing;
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
                    r.Check("window:frames-drawn", frames == 3, $"{frames}/3 frames within the timeout");
                    await WindowChecks(r, app, window, view);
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

    static void Click(Window window, Point point)
    {
#if GPX_LINUX
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        LinuxWindowSimulation.DispatchSyntheticInput(window, new MouseMoveEvent(point, null, Modifiers.None));
        LinuxWindowSimulation.DispatchSyntheticInput(window, new MouseDownEvent(MouseButton.Left, point, Modifiers.None));
        LinuxWindowSimulation.DispatchSyntheticInput(window, new MouseUpEvent(MouseButton.Left, point, Modifiers.None));
#elif GPX_WINDOWS
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        window.SimulateClick(point);
#elif GPX_MAC
        window.SimulateClick(point);
#else
        throw new PlatformNotSupportedException();
#endif
    }

    static async Task WindowChecks(SelfTestResult r, App app, Window window, ConsumerView view)
    {
        var info = window.RendererInfo;
        r.Fact("renderer", info.Renderer);
        r.Fact("rendererBackend", info.Backend);
        r.Fact("rendererAdapter", info.Adapter);
        r.Fact("rendererSoftware", info.IsSoftware);
        string? want = Environment.GetEnvironmentVariable("GPX_RENDERER")?.Trim().ToLowerInvariant();
        if (want is "wgpu" or "metal" or "d3d11" or "software")
        {
            // Vulkan on a CPU adapter is valid for a VM smoke test. Never accept a silent switch to GDI/X11 software.
            bool matches = want == "software" ? info.IsSoftware && info.Renderer.StartsWith("software", StringComparison.Ordinal)
                : info.Renderer == want && (!info.IsSoftware || (want == "wgpu" && !OperatingSystem.IsMacOS()));
            r.Check($"renderer:{want}", matches, $"{info.Renderer} / {info.Backend} / {info.Adapter}");
        }

        bool laidOut = view.ButtonAnchor.Bounds is not null && view.SwitchAnchor.Bounds is not null && view.CheckboxAnchor.Bounds is not null;
        r.Check("layout:kit-components-laid-out", laidOut, $"button {view.ButtonAnchor.Bounds}, switch {view.SwitchAnchor.Bounds}");
        if (!laidOut) return;

        var colors = app.KitTheme().Colors;
        var img = window.CaptureFrame();
        int colorsSeen = img == null ? 0 : SelfTestResult.DistinctColors(img);
        if (r.Check("capture:window-frame", colorsSeen > 1, img is null ? "null" : $"{img.Width}x{img.Height}, {colorsSeen} colours"))
        {
            float s = window.ScaleFactor;
            r.Probe("pixel:background", img!, (int)(4 * s), (int)(4 * s), colors.Background);
            var b = view.ButtonAnchor.Bounds!.Value;
            r.Probe("pixel:primary-button-fill", img!, (int)((b.Left + 5) * s), (int)(b.Center.Y * s), colors.Primary);
        }

        Click(window, view.ButtonAnchor.Bounds!.Value.Center);
        await Frames(window, 1);
        r.Check("input:button-click", view.Clicks == 1, $"clicks={view.Clicks}");
        Click(window, view.SwitchAnchor.Bounds!.Value.Center);
        await Frames(window, 1);
        r.Check("input:switch-toggle", view.Notify, $"notify={view.Notify}");
        Click(window, view.CheckboxAnchor.Bounds!.Value.Center);
        await Frames(window, 1);
        r.Check("input:checkbox-toggle", view.Accepted, $"accepted={view.Accepted}");
    }
}
