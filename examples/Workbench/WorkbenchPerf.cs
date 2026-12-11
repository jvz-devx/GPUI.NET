using Gpx;
using Gpx.Examples;

namespace WorkbenchExample;

/// <summary>
/// Workbench workloads for <see cref="PerfProbe"/> (GPX_PERF=animate|scroll|resize|soak|idle|latency|latency-scroll), platform-neutral so the macOS,
/// Linux and Windows launchers share them. Every step changes what the next frame shows:
/// animate moves the sidebar edge on a 2 s sine (relayout and repaint of the whole view), scroll moves the 100,000-row grid 8 px a
/// frame, resize sweeps the content size between 70% and 100% of where it started, and soak cycles grid scrolling with cell
/// edits, filter text changes (TextInput.SetText, not OS key events), opening and closing a second window, and the sidebar
/// animation.
/// </summary>
static class WorkbenchPerf
{
    public static bool Requested => PerfProbe.Workload is not null;

    public static void Start(App app, WindowHandle<WorkbenchView> handle, Entity<WorkbenchState> state)
    {
        var window = handle.Window;
        string workload = PerfProbe.Workload!;
        if (workload == "idle") { PerfProbe.StartIdle(window, app); return; }
        if (workload == "latency") { PerfProbe.StartLatencyIdle(window, app); return; }
        if (workload == "latency-scroll") PerfProbe.StartInjection(app, () => true);
        Action<long, Window, App> step = workload switch
        {
            "animate" => (n, _, a) => Animate(state, a, n),
            "scroll" or "latency-scroll" => (n, _, a) => Scroll(handle, a, n),
            "resize" => Resize(window.ViewportSize),
            "soak" => Soak(handle, state),
            _ => throw new ArgumentException($"GPX_PERF={workload}: expected animate, scroll, resize, soak, idle, latency or latency-scroll"),
        };
        PerfProbe.Start(workload, window, step);
    }

    static void Animate(Entity<WorkbenchState> state, App app, long n) =>
        state.Update(app, (s, cx) => s.SetSidebarWidth(300 + 80 * MathF.Sin(n * MathF.Tau / 120), cx));

    static void Scroll(WindowHandle<WorkbenchView> handle, App app, long n) => handle.Update(app, (view, _, cx) =>
    {
        var scroll = view.Grid.ScrollHandle;
        float y = scroll.Offset.Y - 8;
        if (scroll.ItemHeight > 0 && -y > scroll.ItemHeight * 50_000) y = 0;
        scroll.Offset = new Point(scroll.Offset.X, y);
        cx.Notify();
        return 0;
    });

    // Sweeps between 70% and 100% of the starting content size on a 4 s cycle. Growing past the start could be clamped by a
    // small desktop (the Windows VM's), which would leave the size unchanged.
    static Action<long, Window, App> Resize(Size start) => (n, window, _) =>
    {
        float k = 0.85f + 0.15f * MathF.Sin(n * MathF.Tau / 240);
        window.Resize(new Size(MathF.Round(start.Width * k), MathF.Round(start.Height * k)));
    };

    // Ten-second phases in a fixed order; each phase keeps every frame busy.
    static Action<long, Window, App> Soak(WindowHandle<WorkbenchView> handle, Entity<WorkbenchState> state)
    {
        WindowHandle<SoakPopup>? popup = null;
        long phaseStart = 0;
        int phase = -1;
        const string Typed = "acme ltd";
        return (n, window, app) =>
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (phase < 0 || System.Diagnostics.Stopwatch.GetElapsedTime(phaseStart, now).TotalSeconds >= 10)
            {
                phase = (phase + 1) % 4;
                phaseStart = now;
            }
            switch (phase)
            {
                case 0:
                    Scroll(handle, app, n);
                    if (n % 60 == 0) state.Update(app, (s, cx) => s.EditQty((int)(n / 60 % 1000), ((n / 60) % 97 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), cx));
                    break;
                case 1:
                    if (n % 6 == 0) handle.Update(app, (view, _, cx) =>
                    {
                        var input = view.FilterInput;
                        string text = input.Read(cx).Text;
                        input.Update(cx, (t, c) => t.SetText(text.Length >= Typed.Length ? "" : Typed[..(text.Length + 1)], c));
                        return 0;
                    });
                    break;
                case 2:
                    if (popup is null && n % 30 == 0)
                        popup = app.OpenWindow(new WindowOptions { Title = "soak", Bounds = new Bounds(140, 120, 320, 200) },
                            (_, c) => c.New<SoakPopup>(_ => new SoakPopup()));
                    else if (popup is not null && n % 30 == 15) { popup.Window.Close(); popup = null; }
                    Animate(state, app, n);
                    break;
                default:
                    if (popup is not null) { popup.Window.Close(); popup = null; }
                    Animate(state, app, n);
                    break;
            }
        };
    }

    sealed class SoakPopup : IRender<SoakPopup>
    {
        public IIntoElement Render(Window window, Context<SoakPopup> cx) =>
            Ui.Div().Size(Length.Full).Flex().ItemsCenter().JustifyCenter().Bg(new Rgba(0.95f, 0.96f, 0.98f, 1)).Child("soak window");
    }
}
