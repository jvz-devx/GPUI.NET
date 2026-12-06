using System.Diagnostics;
using System.Text.Json;
using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;

namespace ShowcaseExample;

/// <summary>
/// GPX_BENCH=scroll: scrolls the 10,000-row list programmatically by GPX_BENCH_PX_PER_FRAME logical px per frame and records
/// per-frame CPU and GPU times. Output format agreed with agent E in coord/issues/D-bench.md (+ E-trace-format.md).
/// CPU per frame = managed frame time (from the frame's start, i.e. the OnNextFrame callback at the top of Window.Draw, to the
/// end of the root element's paint) + the native encode time reported by the renderer for that frame (FrameStats.CpuEncodeMs).
/// GPU per frame = MTLCommandBuffer GPUEndTime − GPUStartTime as reported by FrameStats (sampled when a new value appears; null
/// when the renderer reports none). Nothing is estimated.
/// </summary>
static class ShowcaseBench
{
    static int Env(string name, int def) => int.TryParse(Environment.GetEnvironmentVariable(name), out var v) && v > 0 ? v : def;

    public static void RunScroll(App cx, WindowHandle<ShowcaseView> handle, MacWindow native, Action<int> setExit)
    {
        int frames = Env("GPX_BENCH_FRAMES", 600), warmup = Env("GPX_BENCH_WARMUP", 60), pxPerFrame = Env("GPX_BENCH_PX_PER_FRAME", 24);
        bool raw = Environment.GetEnvironmentVariable("GPX_BENCH_RAW") == "1";
        string? outPath = Environment.GetEnvironmentVariable("GPX_BENCH_OUT");

        cx.Spawn(async app =>
        {
            int code = 1;
            try
            {
                var window = handle.Window;
                var rows = handle.Read(app).Rows.Read(app);
                await SelfTestRunner.Frames(window, 3);
                var cpu = new List<double>(); var gpu = new List<double>();
                var started = DateTime.UtcNow; var wall = Stopwatch.StartNew();
                ulong presented0 = native.FrameStats.FramesPresented;
                double lastGpuStart = native.FrameStats.GpuStart;
                float maxScroll = ShowcaseState.RowCount * RowsPanel.RowHeight;
                float pos = 0, total = 0;
                for (int i = 0; i < warmup + frames; i++)
                {
                    pos += pxPerFrame; total += pxPerFrame;
                    if (pos > maxScroll - 2000) pos = 0;
                    rows.Scroll.Offset = new Point(0, -pos);
                    long t0 = 0;
                    var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    window.OnNextFrame((_, _) => { t0 = Stopwatch.GetTimestamp(); tcs.TrySetResult(); });
                    window.Refresh();
                    await Task.WhenAny(tcs.Task, Task.Delay(2000));
                    if (!tcs.Task.IsCompleted) throw new TimeoutException($"frame {i} was not drawn within 2 s");
                    long t1 = Probe.PaintEndTimestamp("root");
                    var fs = native.FrameStats;
                    if (i < warmup) { lastGpuStart = fs.GpuStart; continue; }
                    double managed = t1 > t0 ? Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds : double.NaN;
                    cpu.Add(managed + fs.CpuEncodeMs);
                    if (fs.GpuStart != lastGpuStart && fs.GpuEnd > fs.GpuStart) { gpu.Add(fs.GpuMs); lastGpuStart = fs.GpuStart; }
                }
                wall.Stop();
                var stats = native.FrameStats;
                using var ms = new MemoryStream();
                using (var w = new Utf8JsonWriter(ms))
                {
                    var info = ((IPlatformWindow)native).RendererInfo;
                    w.WriteStartObject();
                    w.WriteString("bench", "scroll"); w.WriteString("app", "Showcase"); w.WriteString("version", "0.1.0");
                    w.WriteString("renderer", info.Renderer); w.WriteString("platform", "macos-appkit");
                    w.WriteStartObject("renderer_info");
                    w.WriteString("backend", info.Backend); w.WriteString("adapter", info.Adapter); w.WriteString("device_type", info.DeviceType); w.WriteBoolean("software", info.IsSoftware);
                    w.WriteEndObject();
                    w.WriteStartObject("window");
                    w.WriteNumber("width", window.ViewportSize.Width); w.WriteNumber("height", window.ViewportSize.Height); w.WriteNumber("scale", window.ScaleFactor);
                    w.WriteEndObject();
                    w.WriteNumber("rows", ShowcaseState.RowCount); w.WriteNumber("frames", frames); w.WriteNumber("warmup", warmup); w.WriteNumber("px_per_frame", pxPerFrame);
                    WriteSummary(w, "cpu_frame_ms", cpu);
                    if (gpu.Count > 0) WriteSummary(w, "gpu_frame_ms", gpu); else w.WriteNull("gpu_frame_ms");
                    w.WriteNumber("gpu_samples", gpu.Count);
                    w.WriteString("cpu_definition", "managed Window.Draw from frame start (OnNextFrame) to end of root paint + native encode (FrameStats.CpuEncodeMs), per frame, Stopwatch");
                    w.WriteString("gpu_definition", "MTLCommandBuffer GPUEndTime-GPUStartTime via FrameStats, one sample per newly completed command buffer (null when unavailable)");
                    w.WriteNumber("first_row_end", rows.Scroll.VisibleRange.Start);
                    w.WriteNumber("scroll_px_total", total);
                    w.WriteNumber("frames_presented", (double)(stats.FramesPresented - presented0));
                    w.WriteNumber("wall_s", Math.Round(wall.Elapsed.TotalSeconds, 3));
                    w.WriteString("started_utc", started.ToString("O"));
                    if (raw)
                    {
                        w.WriteStartArray("cpu_samples_ms"); foreach (var v in cpu) w.WriteNumberValue(Math.Round(v, 4)); w.WriteEndArray();
                        w.WriteStartArray("gpu_samples_ms"); foreach (var v in gpu) w.WriteNumberValue(Math.Round(v, 4)); w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }
                var json = System.Text.Encoding.UTF8.GetString(ms.ToArray());
                Console.Out.WriteLine("GPX_BENCH_RESULT " + json);
                Console.Out.Flush();
                if (!string.IsNullOrEmpty(outPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
                    File.WriteAllText(outPath, json);
                }
                code = cpu.Count == frames && !cpu.Any(double.IsNaN) ? 0 : 1;
            }
            catch (Exception e) { Console.Error.WriteLine($"[bench] failed: {e}"); code = 1; }
            finally { setExit(code); app.Quit(); }
        });
    }

    static void WriteSummary(Utf8JsonWriter w, string name, List<double> samples)
    {
        var s = Summary.Of(samples);
        w.WriteStartObject(name);
        w.WriteNumber("mean", Math.Round(s.Mean, 4)); w.WriteNumber("p50", Math.Round(s.P50, 4)); w.WriteNumber("p95", Math.Round(s.P95, 4));
        w.WriteNumber("p99", Math.Round(s.P99, 4)); w.WriteNumber("max", Math.Round(s.Max, 4)); w.WriteNumber("min", Math.Round(s.Min, 4));
        w.WriteEndObject();
    }
}
