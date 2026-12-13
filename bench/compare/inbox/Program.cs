// Live Inbox scroll on Linux. Use the same paint-only path as a wheel event. OnNextFrame would force full frames.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;
using Gpx.Renderer.Wgpu;
using InboxExample;

[SupportedOSPlatform("linux")]
static partial class Program
{
    [StructLayout(LayoutKind.Sequential)]
    struct Timespec { public long Seconds, Nanoseconds; }

    [LibraryImport("libc")]
    private static partial int clock_gettime(int clock, out Timespec time);

    static long CpuNs()
    {
        if (clock_gettime(3, out var time) != 0) throw new InvalidOperationException("CLOCK_THREAD_CPUTIME_ID");
        return time.Seconds * 1_000_000_000 + time.Nanoseconds;
    }

    static void Main()
    {
        Renderers.Register(new WgpuRendererFactory());
        using var platform = new LinuxPlatform();
        Application.New(platform).Run(cx =>
        {
            InboxApp.Bind(cx);
            var handle = InboxApp.Open(cx);
            var window = handle.Window;
            window.Diagnostics.ProfileFrames = true;
            var list = handle.Read(cx).List;
            cx.Spawn(async app =>
            {
                await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                Console.Error.WriteLine($"{window.RendererName} {window.ViewportSize} scale {window.ScaleFactor}");
                const int steps = 60;
                var samples = new (FrameProfile Profile, long Cpu, int First)[steps * 2];
                for (int i = 0; i < steps * 4; i++)
                {
                    long frame = window.FrameCount;
                    long start = CpuNs();
                    list.ScrollBy(i / steps % 2 == 0 ? 90 : -90);
                    do { await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(20)); }
                    while (window.FrameCount == frame);
                    long ns = CpuNs() - start;
                    if (i >= samples.Length)
                        samples[i - samples.Length] = (window.Diagnostics.LastProfile!, ns, list.VisibleRange.Start);
                }
                Console.WriteLine("frame,first,paint_only,bytes,layout_visits,cpu_ns");
                foreach (var (p, cpu, first) in samples)
                    Console.WriteLine($"{p.Frame},{first},{p.PaintOnly},{p.AllocatedBytes},{p.LayoutVisits},{cpu}");
                app.Quit();
            });
        });
    }
}
