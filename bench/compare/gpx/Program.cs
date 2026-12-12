// Gpx entry point for the comparison app, one source for Linux (Wayland or X11), Windows and macOS. The renderer is wgpu, as in
// the Workbench launchers (Vulkan, DX12, Metal); the run scripts check GPX_DIAG so a software fallback never gets measured.
using Compare;
using Gpx;
using Gpx.Renderer.Wgpu;
using Gpx.Styling;

namespace CompareGpx;

public static class Program
{
#if CMP_LINUX
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
#endif
    [STAThread]
    public static int Main(string[] args)
    {
        Bench.Mark("MAIN", "\"framework\":\"gpx\"");
        Renderers.Register(new WgpuRendererFactory());
#if CMP_LINUX
        using var platform = new Gpx.Platform.Linux.LinuxPlatform();
#elif CMP_WINDOWS
        var platform = new Gpx.Platform.Windows.WindowsPlatform();
#else
        var platform = new Gpx.Platform.Mac.MacPlatform();
#endif
        Application.New(platform).Run(cx =>
        {
            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Compare (Gpx)", Bounds = new Bounds(80, 60, Bench.WindowWidth, Bench.WindowHeight), BackgroundColor = Theme.Light.Colors.Surface },
                (window, c) => c.New<CompareView>(vc => new CompareView(window, vc)));
            if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
            Driver.Start(cx, handle);
        });
        return 0;
    }
}

/// <summary>Runs the CMP_WORKLOAD script (shared/CompareCore.cs) inside the app.</summary>
sealed class Driver : IWindowInspector
{
    readonly WindowHandle<CompareView> _handle;
    int _frames;

    readonly App _app;
    Phases? _phases;

    Driver(App app, WindowHandle<CompareView> handle) { _app = app; _handle = handle; }

    public static void Start(App app, WindowHandle<CompareView> handle)
    {
        Bench.Mark("OPENED", "\"backend\":\"" + PlatformName() + "\"");
        // The inspector's OnFrame runs after the window's first frame has been drawn and handed to the renderer.
        handle.Window.Inspector = new Driver(app, handle);
    }

    static string PlatformName() =>
        OperatingSystem.IsLinux() ? (Environment.GetEnvironmentVariable("GPX_LINUX_BACKEND") ?? "auto") : OperatingSystem.IsWindows() ? "win32" : "mac";

    public bool CaptureNodes => false;

    public void OnFrame(Window window, FrameReport report)
    {
        window.Inspector = null;
        Bench.MarkFirstFrame("gpx", PlatformName() + "-" + window.RendererName);
        _app.Defer(AfterFirstFrame);
    }

    void AfterFirstFrame(App app)
    {
        if (Bench.ExitAfterFirstFrame) { app.Quit(); return; }
        if (!Bench.Scripted) return;
        app.Spawn(async app =>
        {
            await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(Bench.SettleSeconds));
            Bench.StartWorkload();
            if (Phases.Enabled) _handle.Window.Inspector = _phases = new Phases();
            if (Bench.Workload == "idle")
            {
                await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(Bench.Seconds));
                Finish(app);
            }
            else _handle.Window.OnNextFrame(Step);
        });
    }

    void Step(Window window, App app)
    {
        long now = Bench.NowNs();
        double t = Bench.WorkloadSeconds(now);
        _frames++;
        Bench.NoteSample(now);
        switch (Bench.Workload)
        {
            case "scroll":
                // Same path as a wheel event: setting the offset schedules a paint-only frame. No Notify, so no view renders
                // again because of the scroll.
                _handle.Update(app, (view, _, cx) =>
                {
                    var scroll = view.Pane.Read(cx).Grid.ScrollHandle;
                    scroll.Offset = new Point(scroll.Offset.X, -(float)Bench.ScrollY(t));
                    return 0;
                });
                break;
            case "type":
                string text = Bench.TypedText(t);
                _handle.Update(app, (view, _, cx) =>
                {
                    var input = view.FilterInput;
                    if (input.Read(cx).Text != text) input.Update(cx, (ti, c) => ti.SetText(text, c));
                    return 0;
                });
                break;
            case "resize":
                var (w, h) = Bench.SizeAt(t);
                if (window.ViewportSize.Width != w || window.ViewportSize.Height != h) window.Resize(new Size(w, h));
                break;
            default:
                Bench.Mark("ERROR", "\"what\":\"unknown workload " + Bench.Workload + "\"");
                app.Quit();
                return;
        }
        if (Bench.WorkloadFinished(now)) Finish(app);
        else window.OnNextFrame(Step);
    }

    void Finish(App app)
    {
        var window = _handle.Window;
        var (rows, filter, offset) = _handle.Update(app, (view, _, cx) =>
        {
            var pane = view.Pane.Read(cx);
            return (pane.Rows.Count, view.Filter, pane.Grid.ScrollHandle.Offset.Y);
        });
        int firstRow = (int)(-offset / Bench.RowHeight);
        _phases?.Mark();
        Bench.MarkDone(Bench.Inv($"\"framework\":\"gpx\",\"cached_grid\":{(CompareView.CachedGrid ? "true" : "false")},\"frames_requested\":{_frames},\"first_visible_row\":{firstRow},\"rows\":{rows},\"filter\":\"{filter}\",\"width\":{window.ViewportSize.Width:F0},\"height\":{window.ViewportSize.Height:F0}"));
        app.Quit();
    }
}

/// <summary>CMP_GPX_PHASES=1: keeps an inspector attached during the workload and sums Gpx's own frame phases (it allocates a
/// FrameReport per frame, so phase runs are separate from the measured runs).</summary>
sealed class Phases : IWindowInspector
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("CMP_GPX_PHASES") == "1";
    int _n, _full;
    double _layout, _paint, _platform, _total;
    long _nodes, _prims, _textMiss;

    public bool CaptureNodes => false;

    public void OnFrame(Window window, FrameReport r)
    {
        _n++;
        if (!r.PaintOnly) _full++;
        _layout += r.LayoutMs; _paint += r.PaintMs; _platform += r.PlatformDrawMs; _total += r.TotalMs;
        _nodes += r.LayoutNodes; _prims += r.Primitives; _textMiss += r.TextCacheMisses;
    }

    public void Mark()
    {
        double n = Math.Max(1, _n);
        Bench.Mark("PHASES", Bench.Inv($"\"frames\":{_n},\"full_frames\":{_full},\"layout_ms\":{_layout / n:F3},\"paint_ms\":{_paint / n:F3},\"platform_draw_ms\":{_platform / n:F3},\"total_ms\":{_total / n:F3}") +
            Bench.Inv($",\"layout_nodes\":{_nodes / n:F1},\"primitives\":{_prims / n:F1},\"text_cache_misses\":{_textMiss / n:F2}"));
    }
}
