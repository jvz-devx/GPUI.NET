using System.Text.Json;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>
/// GPU frame timing (agent W2): TIMESTAMP_QUERY pass timestamps per frame, read back by the renderer's timing thread, reported as
/// WgpuFrameTiming and in E's GPX_FRAME trace line. Timing is opt-in (GPX_WGPU_TIMESTAMPS=1, which Program sets for this suite). Also
/// the no-timestamp paths (variable unset, GPX_WGPU_TIMESTAMPS=0): gpu_ms null with a reason.
/// </summary>
static class TimingTests
{
    static Scene Busy(int w, int h, int shadows)
    {
        var s = NewScene(w, h, Rgba.White);
        for (int i = 0; i < shadows; i++)
            s.Insert(new Shadow { Bounds = new Bounds(10 + i % 7, 10 + i % 5, w - 20, h - 20), ContentMask = Everything, CornerRadii = Corners.All(12), BlurRadius = 24, Color = new Rgba(0, 0, 0, 0.02f) });
        s.Insert(Quad(new Bounds(4, 4, 40, 40), Red, radius: 6));
        return s;
    }

    static List<WgpuFrameTiming> Frames(WgpuRenderer r, Scene s, int n)
    {
        var sink = new List<WgpuFrameTiming>();
        Assert.True(r.WaitForFrameTimings(TimeSpan.FromSeconds(5)), "earlier timings resolved");
        r.DrainFrameTimings(sink);
        sink.Clear();
        // Paced: a GPU-bound scene must not run more frames ahead than the renderer has timing slots (8), or BeginTiming gives up
        // after 100 ms and the frame has no gpu_ms by design ("all timing slots busy"). On the R14 VM's Intel GPU under Vulkan the
        // 1,500-shadow frames hit that in about one run in three.
        for (int i = 0; i < n; i++)
        {
            if (r.PendingFrameTimings >= 4) Assert.True(r.WaitForFrameTimings(TimeSpan.FromSeconds(10)), $"timings resolved ({r.PendingFrameTimings} pending)");
            r.Draw(s);
        }
        Assert.True(r.WaitForFrameTimings(TimeSpan.FromSeconds(10)), $"timings resolved ({r.PendingFrameTimings} pending)");
        r.DrainFrameTimings(sink);
        return sink;
    }

    static double Median(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? double.NaN : a[a.Length / 2]; }

    public static void Register(TestRegistry t) => t.Group("timing", t =>
    {
        t.Test("GPU timestamps: every frame gets gpu_ms from pass timestamps; frame numbers and submit times are monotonic", () =>
        {
            var r = WR;
            Assert.True(r.Context.TimestampsSupported, $"adapter has no TIMESTAMP_QUERY: {r.Context.TimestampsUnavailableReason}");
            Assert.True(r.GpuTimingSupported);
            Assert.Equal(null, r.GpuTimingUnavailableReason);
            Assert.True(r.Context.TimestampPeriodNs > 0, $"timestamp period {r.Context.TimestampPeriodNs}");
            var frames = Frames(r, Busy(256, 256, 40), 30);
            Assert.Equal(30, frames.Count);
            int nulls = frames.Count(f => f.GpuMs is null);
            Console.WriteLine($"    {nulls}/30 frames without gpu_ms; first reasons: {string.Join(" | ", frames.Where(f => f.GpuMs is null).Take(3).Select(f => f.GpuMsUnavailableReason))}; values: {string.Join(", ", frames.Take(8).Select(f => f.GpuMs?.ToString("F4") ?? "null"))}");
            for (int i = 0; i < frames.Count; i++)
            {
                var f = frames[i];
                Assert.True(f.GpuMs is > 0 and < 1000, $"frame {f.Frame}: gpu_ms {f.GpuMs?.ToString() ?? "null"} ({f.GpuMsUnavailableReason})");
                Assert.Equal(null, f.GpuMsUnavailableReason);
                Assert.True(f.CpuMs > 0, "cpu_ms > 0");
                Assert.False(f.Presented, "offscreen frames are not presented");
                Assert.True(f.GpuDoneUptimeNs >= f.SubmitUptimeNs, "GPU done after submit");
                if (i > 0)
                {
                    Assert.True(f.Frame > frames[i - 1].Frame, $"frame numbers increase ({frames[i - 1].Frame} → {f.Frame})");
                    Assert.True(f.SubmitUptimeNs >= frames[i - 1].SubmitUptimeNs, "submit times are monotonic");
                    Assert.True(f.GpuDoneUptimeNs >= frames[i - 1].GpuDoneUptimeNs, "GPU completion times are monotonic");
                }
            }
            Assert.Equal(frames[^1].GpuMs, r.LastGpuMs);
            Console.WriteLine($"    period {r.Context.TimestampPeriodNs} ns/tick; gpu_ms median {Median(frames.Select(f => f.GpuMs!.Value)):F4}, cpu_ms median {Median(frames.Select(f => f.CpuMs)):F4}");
        });

        t.Test("GPU time grows with GPU work (1,500 blurred full-size shadows vs a clear-only frame)", () =>
        {
            var r = WR;
            // Full frames: with partial redraw, the repeats of an unchanged scene would draw nothing.
            bool partial = r.PartialRedraw;
            r.PartialRedraw = false;
            try
            {
                double empty = Median(Frames(r, NewScene(1024, 1024, Rgba.White), 12).Select(f => f.GpuMs!.Value));
                double heavy = Median(Frames(r, Busy(1024, 1024, 1500), 12).Select(f => f.GpuMs!.Value));
                Console.WriteLine($"    clear-only {empty:F4} ms, 1500 shadows {heavy:F4} ms (1024x1024)");
                Assert.True(heavy > empty * 2 && heavy > 0.2, $"heavy {heavy:F4} ms vs empty {empty:F4} ms");
            }
            finally { r.PartialRedraw = partial; }
        });

        t.Test("GPX_FRAME payload is single-line JSON with E's fields (and a JSON-safe reason when gpu_ms is null)", () =>
        {
            var f = Frames(WR, NewScene(32, 32), 1)[0];
            var json = f.ToTraceJson(8_333_333);
            Assert.False(json.Contains('\n'), "single line");
            using (var d = JsonDocument.Parse(json))
            {
                var e = d.RootElement;
                Assert.Equal(f.Frame, e.GetProperty("n").GetInt64());
                Assert.Equal(f.SubmitUptimeNs, e.GetProperty("uptime_ns").GetUInt64());
                Assert.Equal(JsonValueKind.Null, e.GetProperty("presented_ns").ValueKind);
                Assert.True(e.GetProperty("gpu_ms").GetDouble() > 0, "gpu_ms number");
                Assert.True(e.GetProperty("cpu_ms").GetDouble() > 0, "cpu_ms number");
                Assert.Equal(8_333_333ul, e.GetProperty("interval_ns").GetUInt64());
                Assert.Equal("wgpu", e.GetProperty("renderer").GetString());
                Assert.True(e.GetProperty("redraw").GetString() is "partial" or "retained", "offscreen frames draw into the retained target");
                Assert.False(e.TryGetProperty("gpu_ms_reason", out _), "no reason when gpu_ms is present");
            }
            var nul = new WgpuFrameTiming(7, 0.5, null, "adapter \"X\\Y\" has no TIMESTAMP_QUERY", 100, 120, null, true);
            using (var d = JsonDocument.Parse(nul.ToTraceJson(0)))
            {
                var e = d.RootElement;
                Assert.Equal(JsonValueKind.Null, e.GetProperty("gpu_ms").ValueKind);
                Assert.Equal("adapter \"X\\Y\" has no TIMESTAMP_QUERY", e.GetProperty("gpu_ms_reason").GetString());
                Assert.Equal(120ul, e.GetProperty("present_call_ns").GetUInt64());
                Assert.False(e.TryGetProperty("interval_ns", out _), "interval omitted when unknown");
            }
        });

        t.Test("without TIMESTAMP_QUERY (GPX_WGPU_TIMESTAMPS=0): gpu_ms is null with the reason; frames still numbered in order", () =>
            WithoutTimestamps("0", "disabled by GPX_WGPU_TIMESTAMPS=0"));

        t.Test("GPU timestamps are off unless GPX_WGPU_TIMESTAMPS=1: unset, gpu_ms is null with the reason; frames still numbered in order", () =>
            WithoutTimestamps(null, "off by default (set GPX_WGPU_TIMESTAMPS=1)"));
    });

    static void WithoutTimestamps(string? setting, string reason)
    {
        ResetWgpu();
        Assert.Equal(0, WgpuContext.References, "no other wgpu renderer alive (the context is recreated with the env set)");
        string? previous = Environment.GetEnvironmentVariable("GPX_WGPU_TIMESTAMPS");
        Environment.SetEnvironmentVariable("GPX_WGPU_TIMESTAMPS", setting);
        try
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(32, 32), 1);
            Assert.False(r.Context.TimestampsSupported);
            Assert.Equal(reason, r.Context.TimestampsUnavailableReason);
            Assert.False(r.GpuTimingSupported);
            Assert.Equal(reason, r.GpuTimingUnavailableReason);
            var frames = Frames(r, NewScene(32, 32, Red), 5);
            Assert.Equal(5, frames.Count);
            for (int i = 0; i < frames.Count; i++)
            {
                Assert.Equal(null, frames[i].GpuMs);
                Assert.Equal(reason, frames[i].GpuMsUnavailableReason);
                if (i > 0) Assert.True(frames[i].Frame > frames[i - 1].Frame && frames[i].SubmitUptimeNs >= frames[i - 1].SubmitUptimeNs, "monotonic");
            }
            Assert.Equal(null, r.LastGpuMs);
            Color(r.Render(NewScene(32, 32, Red)), 16, 16, 255, 0, 0, what: "renders normally without timestamps");
        }
        finally { Environment.SetEnvironmentVariable("GPX_WGPU_TIMESTAMPS", previous); }
        Assert.Equal(0, WgpuContext.References);
        Assert.True(WR.GpuTimingSupported, "a fresh context with GPX_WGPU_TIMESTAMPS=1 has timestamps again");
    }
}
