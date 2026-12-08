// WorkbenchLinux evidence mode (lane LX1; from the settled a Linux desktop host lanes 2dbc2d94/edad3d75). Records what one Linux run of the
// Workbench actually got, as JSON + PNGs in one directory.
//   --evidence <dir> (or GPX_EVIDENCE=1 + GPX_EVIDENCE_DIR) turns it on; nothing is written outside <dir>.
//   Steps: (1) renderer/adapter as wgpu reports it + the Vulkan/GL driver libraries actually mapped into this process
//          (/proc/self/maps) + display-server facts; (2) renderer readback and X-server readback (XGetImage) of the window;
//          (3) the Live surface tab: CPU frames, then "Render on the GPU" switched on through app state (WGSL on the renderer's device),
//              pixel change over time for both, a window resize while the shader runs (target follows), then GPU off.
//   No synthetic keyboard, pointer, IME or accessibility input is sent: those are NOT checked by this run.
//   Hard bound: a watchdog writes the partial JSON and exits (code 4) after --timeout seconds (default 60).
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Gpx;
using Gpx.Examples;
using Gpx.Platform.Linux;

namespace WorkbenchExample;

[SupportedOSPlatform("linux")]
sealed class LinuxEvidence
{
    internal const int FatalExitCode = 3;

    readonly object _gate = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly List<(string Key, string Value)> _facts = [];
    readonly List<(string Name, bool Ok, string Detail)> _checks = [];
    readonly List<string> _log = [];
    string? _fatal;
    bool _finished;
    public bool Enabled { get; }
    public string? Dir { get; }
    public double HoldSeconds { get; } = 3;
    public int ExitCode { get; private set; }

    public LinuxEvidence(string[] args)
    {
        string? dir = Environment.GetEnvironmentVariable("GPX_EVIDENCE") == "1" ? Environment.GetEnvironmentVariable("GPX_EVIDENCE_DIR") : null;
        double timeout = 60;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--evidence" && i + 1 < args.Length) dir = args[++i];
            else if (args[i] == "--timeout" && i + 1 < args.Length && double.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out var t)) timeout = Math.Clamp(t, 15, 300);
            else if (args[i] == "--hold" && i + 1 < args.Length && double.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out var h)) HoldSeconds = Math.Clamp(h, 0, 120);
        }
        if (dir is null) return;
        Enabled = true;
        Dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(Dir);
        Fact("pid", Environment.ProcessId.ToString());
        Fact("environment", LinuxEnvironment.Json(), raw: true);
        foreach (var k in new[] { "XDG_CURRENT_DESKTOP", "XDG_SESSION_DESKTOP", "XAUTHORITY", "LD_LIBRARY_PATH", "NIX_LD", "VK_ICD_FILENAMES", "VK_DRIVER_FILES", "GPX_WGPU_BACKEND" })
            Fact("env_" + k, Environment.GetEnvironmentVariable(k) ?? "");
        Write(failOnError: true);
        var w = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(timeout));
            lock (_gate) { if (_finished) return; _fatal ??= $"hard watchdog: run did not finish within {timeout:F0} s"; }
            Write(); Environment.Exit(4);
        }) { IsBackground = true, Name = "evidence-watchdog" };
        w.Start();
    }

    public void Log(string s) { lock (_gate) _log.Add($"{_clock.Elapsed.TotalMilliseconds,9:F1} ms  {s}"); Console.Error.WriteLine("[evidence] " + s); }
    public void Fact(string key, string value, bool raw = false) { lock (_gate) _facts.Add((key, raw ? value : JsonSerializer.Serialize(value, EvidenceJson.Default.String))); }
    public void Check(string name, bool ok, string detail) { lock (_gate) _checks.Add((name, ok, detail)); Log($"{(ok ? "PASS" : "FAIL")} {name}: {detail}"); }
    public void Fatal(string where, Exception? e) { lock (_gate) _fatal = $"{where}: {e?.GetType().Name}: {e?.Message}"; Log("FATAL " + _fatal + "\n" + e); Write(); }

    public void Platform(LinuxPlatform p)
    {
        if (!Enabled) return;
        Fact("platform", p.Name);
        Fact("pointer_backend", p.PointerBackend);
        Fact("scale_factor", p.ScaleFactor.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Fact("text_shaping_hint", Environment.GetEnvironmentVariable("GPX_HARFBUZZ_LIB") is { Length: > 0 } ? "GPX_HARFBUZZ_LIB set" : "default (HarfBuzz only if libharfbuzz.so.0 loads)");
    }

    public int Finish(string why)
    {
        lock (_gate)
        {
            if (_finished) return ExitCode;
            _finished = true;
            ExitCode = _fatal is not null ? FatalExitCode : Enabled && _checks.Any(c => !c.Ok) ? 1 : 0;
        }
        if (!Enabled) return ExitCode;
        Log($"finish: {why}; exit {ExitCode}");
        Write();
        return ExitCode;
    }

    void Write(bool failOnError = false)
    {
        if (Dir is null) return;
        try
        {
            var sb = new StringBuilder("{\n");
            lock (_gate)
            {
                sb.Append("  \"launcher\": \"examples/WorkbenchLinux (LX1)\",\n");
                sb.Append("  \"not_checked\": \"keyboard, IME, accessibility, pointer input: no synthetic input is sent by this run\",\n");
                sb.Append("  \"elapsed_ms\": ").Append(_clock.Elapsed.TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"fatal\": ").Append(_fatal is null ? "null" : JsonSerializer.Serialize(_fatal, EvidenceJson.Default.String)).Append(",\n");
                sb.Append("  \"facts\": {\n");
                for (int i = 0; i < _facts.Count; i++) sb.Append("    ").Append(JsonSerializer.Serialize(_facts[i].Key, EvidenceJson.Default.String)).Append(": ").Append(_facts[i].Value).Append(i + 1 < _facts.Count ? ",\n" : "\n");
                sb.Append("  },\n  \"checks\": [\n");
                for (int i = 0; i < _checks.Count; i++)
                    sb.Append("    {\"name\": ").Append(JsonSerializer.Serialize(_checks[i].Name, EvidenceJson.Default.String)).Append(", \"ok\": ").Append(_checks[i].Ok ? "true" : "false")
                      .Append(", \"detail\": ").Append(JsonSerializer.Serialize(_checks[i].Detail, EvidenceJson.Default.String)).Append(i + 1 < _checks.Count ? "},\n" : "}\n");
                sb.Append("  ],\n  \"log\": [\n");
                for (int i = 0; i < _log.Count; i++) sb.Append("    ").Append(JsonSerializer.Serialize(_log[i], EvidenceJson.Default.String)).Append(i + 1 < _log.Count ? ",\n" : "\n");
                sb.Append("  ]\n}\n");
            }
            File.WriteAllText(Path.Combine(Dir, "workbench-evidence.json"), sb.ToString());
        }
        catch (Exception e) when (!failOnError) { Console.Error.WriteLine("[evidence] write failed: " + e.Message); }
    }

    static async Task Frames(Window window, int n)
    {
        for (int i = 0; i < n; i++)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.OnNextFrame((_, _) => tcs.TrySetResult());
            await Task.WhenAny(tcs.Task, Task.Delay(1000));
        }
    }

    public static void Start(LinuxEvidence ev, App cx, WindowHandle<WorkbenchView> handle, Entity<WorkbenchState> state, IPlatformWindow native)
    {
        cx.Spawn(async app =>
        {
            try { await Run(ev, app, handle, state, native); }
            catch (Exception e) { ev.Fatal("evidence run", e); }
            finally { ev.Finish("evidence done"); app.Quit(); }
        });
    }

    static async Task Run(LinuxEvidence ev, App cx, WindowHandle<WorkbenchView> handle, Entity<WorkbenchState> state, IPlatformWindow native)
    {
        var w = handle.Window;
        long DrawCount() => LinuxWindowDiagnostics.GetFrameMetrics(native).DrawCount;
        IntSize DevicePixels() => LinuxWindowDiagnostics.GetFrameMetrics(native).DevicePixelSize;
        for (int i = 0; i < 40 && DrawCount() == 0; i++) await Frames(w, 1);
        await Frames(w, 3);

        if (native.Surface is { Kind: SurfaceKind.XlibWindow, Handle0: var display })
        {
            ev.Fact("x_server_vendor", Xlib.Vendor(display));
            ev.Fact("x_vendor_release", Xlib.XVendorRelease(display).ToString());
        }

        // 1. renderer + driver
        var ri = native.RendererInfo;
        ev.Fact("renderer", ri.ToString());
        ev.Fact("renderer_backend", ri.Backend); ev.Fact("renderer_adapter", ri.Adapter); ev.Fact("renderer_device_type", ri.DeviceType);
        ev.Fact("renderer_is_software", ri.IsSoftware ? "true" : "false", raw: true);
        ev.Fact("renderer_driver", ri.Driver);
        string? fallback = native is X11Window x ? x.RendererFallbackReason : ri.Renderer == "software-wayland" ? ri.Driver : null;
        ev.Fact("renderer_fallback_reason", fallback ?? "");
        var maps = MappedDriverLibraries();
        ev.Fact("mapped_driver_libraries", string.Join("; ", maps));
        ev.Check("wgpu renderer in use (no fallback)", ri.Renderer == "wgpu" && fallback is null, ri + (fallback is { } r ? " — fallback: " + r : ""));
        ev.Check("Vulkan backend", ri.Backend == "Vulkan", "backend=" + ri.Backend);
        bool swDriverMapped = maps.Any(m => m.Contains("lvp", StringComparison.OrdinalIgnoreCase) || m.Contains("swrast", StringComparison.OrdinalIgnoreCase) || m.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase));
        ev.Check("hardware adapter (not CPU/lavapipe/llvmpipe)", !ri.IsSoftware && ri.DeviceType is "IntegratedGpu" or "DiscreteGpu",
            $"device type {ri.DeviceType}, software={ri.IsSoftware}; software ICD also mapped: {swDriverMapped} (loader maps every ICD; the adapter above is the one in use)");
        ev.Fact("key_labels", $"palette {WorkbenchKeys.Label(cx, new OpenPalette())}; orders {WorkbenchKeys.Label(cx, new ShowOrders())}; surface {WorkbenchKeys.Label(cx, new ShowSurface())}; sidebar {WorkbenchKeys.Label(cx, new ToggleSidebar())}; filter {WorkbenchKeys.Label(cx, new FocusFilter())}");
        ev.Check("frames drawn", DrawCount() > 0, native is X11Window timing ? $"DrawCount={DrawCount()}, first draw {timing.FirstDrawAt:O}, last draw {timing.LastDrawMs:F2} ms" : $"DrawCount={DrawCount()}");
        Capture(ev, native, "workbench-initial");

        // 2. Live surface (through app state, not synthetic input). First the CPU producer (ISurfaceHost.UploadSurface), then the
        //    WGSL shader on the renderer's device (INativeSurfaceHost), then a real window resize while the shader runs.
        ev.Fact("surface_host", ((IPlatformWindow)native).SurfaceHost is { } sh ? sh.GetType().Name + (sh is INativeSurfaceHost ? " (+INativeSurfaceHost)" : "") : "null");
        state.Update(cx, (s, c) => s.SetTab("surface", c));
        var panel = handle.Read(cx).Surface;
        var src = panel.Read(cx).Producer.Source;
        for (int i = 0; i < 40 && src.Status != SurfaceStatus.Active && src.LastError is null; i++) { await Task.Delay(50); await Frames(w, 1); }
        await Frames(w, 2);
        ev.Fact("surface_cpu", $"status {src.Status}, size {src.Size.Width}x{src.Size.Height} device px, presented gen {src.PresentedGeneration}, produced {panel.Read(cx).Producer.Produced}, LastError {src.LastError ?? "-"}");
        ev.Check("Live surface CPU frames draw (ISurfaceHost forwarded by the Linux window)", src.Status == SurfaceStatus.Active && src.LastError is null,
            $"status {src.Status}; LastError {src.LastError ?? "-"}");
        await PixelChange(ev, native, w, "cpu", src.Size, null);

        state.Update(cx, (s, c) => s.SetGpuSurface(true, c));
        for (int i = 0; i < 40 && (panel.Read(cx).Gpu?.Frames ?? 0) < 10 && panel.Read(cx).GpuReason is null; i++) { await Task.Delay(50); await Frames(w, 1); }
        await Task.Delay(500); await Frames(w, 2);
        var sp = panel.Read(cx);
        ev.Fact("gpu_surface", sp.Gpu is { } g ? $"{g.Name}: {g.Frames} frames at {g.Size.Width}x{g.Size.Height} device px" : "not running: " + (sp.GpuReason ?? "no reason"));
        ev.Check("Live surface renders WGSL on the renderer's GPU device", sp.Gpu is { Frames: > 0 }, sp.Gpu is { } g2 ? $"{g2.Name}, {g2.Frames} frames" : sp.GpuReason ?? "no GPU renderer");
        Capture(ev, native, "workbench-surface-gpu");
        if (sp.Gpu is { } gpu)
        {
            await PixelChange(ev, native, w, "gpu", gpu.Size, () => gpu.Frames);

            // Resize the window (our own window, through the WM like a user drag would) and check the GPU target follows it.
            var winBefore = DevicePixels(); var tgtBefore = gpu.Size; long framesBefore = gpu.Frames;
            native.Resize(new Size(1040, 700));
            for (int i = 0; i < 60 && (DevicePixels() == winBefore || gpu.Size == tgtBefore || src.Size != gpu.Size); i++) { await Task.Delay(50); await Frames(w, 1); }
            await Task.Delay(400); await Frames(w, 2);
            var sp2 = panel.Read(cx);
            bool same = ReferenceEquals(sp2.Gpu, gpu);
            ev.Fact("resize", $"window {winBefore.Width}x{winBefore.Height} -> {DevicePixels().Width}x{DevicePixels().Height}; GPU target {tgtBefore.Width}x{tgtBefore.Height} -> {gpu.Size.Width}x{gpu.Size.Height}; source {src.Size.Width}x{src.Size.Height}; frames {framesBefore} -> {gpu.Frames}; renderer kept: {same}; GpuReason {sp2.GpuReason ?? "-"}");
            ev.Check("resize: window and GPU target follow (Retarget), shader keeps running", DevicePixels() != winBefore && gpu.Size != tgtBefore && gpu.Size == src.Size && same && gpu.IsValid && gpu.Frames > framesBefore,
                $"window {DevicePixels().Width}x{DevicePixels().Height}, target {gpu.Size.Width}x{gpu.Size.Height} = source {src.Size.Width}x{src.Size.Height}, frames +{gpu.Frames - framesBefore}, valid {gpu.IsValid}");
            Capture(ev, native, "workbench-surface-gpu-resized");
            await PixelChange(ev, native, w, "gpu-resized", gpu.Size, () => gpu.Frames);
            native.Resize(new Size(1280, 820));
            for (int i = 0; i < 40 && DevicePixels() == new IntSize(1040, 700); i++) { await Task.Delay(50); await Frames(w, 1); }
        }
        state.Update(cx, (s, c) => s.SetGpuSurface(false, c));
        state.Update(cx, (s, c) => s.SetTab("orders", c));
        await Frames(w, 3);
        ev.Fact("draw_count_end", DrawCount().ToString());
        if (ev.HoldSeconds > 0) await Task.Delay(TimeSpan.FromSeconds(ev.HoldSeconds));
        Capture(ev, native, "workbench-final");
    }

    /// <summary>Two renderer readbacks ~400 ms apart: how many pixels changed, against the surface's own area. An animating surface
    /// changes most of its area; the rest of the Workbench UI (stats text) changes far less. Saves both frames as PNGs.</summary>
    static async Task PixelChange(LinuxEvidence ev, IPlatformWindow native, Window w, string tag, IntSize surface, Func<long>? frames)
    {
        long f0 = frames?.Invoke() ?? 0;
        var a = Safe(() => native.CaptureFrame());
        await Task.Delay(400); await Frames(w, 2);
        var b = Safe(() => native.CaptureFrame());
        long f1 = frames?.Invoke() ?? 0;
        if (a is null || b is null || a.Width != b.Width || a.Height != b.Height) { ev.Check($"{tag} surface pixels change over time", false, "readback unavailable or size changed between captures"); return; }
        int changed = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
            {
                int i = (y * a.Width + x) * 4;
                if (Math.Abs(a.Pixels[i] - b.Pixels[i]) + Math.Abs(a.Pixels[i + 1] - b.Pixels[i + 1]) + Math.Abs(a.Pixels[i + 2] - b.Pixels[i + 2]) <= 6) continue;
                changed++; minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
            }
        long area = (long)surface.Width * surface.Height;
        foreach (var (n, img) in new[] { ("a", a), ("b", b) }) { try { PngWriter.Write(Path.Combine(ev.Dir!, $"surface-{tag}-{n}-renderer.png"), img); } catch (Exception e) { ev.Log("png write failed: " + e.Message); } }
        string bbox = maxX < 0 ? "none" : $"{minX},{minY} {maxX - minX + 1}x{maxY - minY + 1}";
        ev.Fact($"pixel_change_{tag}", $"{changed} of {a.Width * a.Height} px changed in ~400 ms; changed bbox {bbox}; surface {surface.Width}x{surface.Height} = {area} px" + (frames is null ? "" : $"; shader frames {f0} -> {f1}"));
        ev.Check($"{tag} surface pixels change over time", area > 0 && changed >= area * 3 / 10 && (frames is null || f1 > f0),
            $"{changed} px changed ({(area > 0 ? 100.0 * changed / area : 0):F0}% of the surface area), bbox {bbox}" + (frames is null ? "" : $", frames +{f1 - f0}"));
    }

    static void Capture(LinuxEvidence ev, IPlatformWindow native, string name)
    {
        var captures = new List<(string, RgbaImage?)> { ("renderer", Safe(native.CaptureFrame)) };
        if (native is X11Window x11) captures.Add(("xserver", Safe(x11.CaptureFromServer)));
        foreach (var (kind, img) in captures)
        {
            if (img is null) { ev.Log($"capture {name} {kind}: null"); continue; }
            var colors = new HashSet<uint>();
            for (int i = 0; i + 3 < img.Pixels.Length && colors.Count < 4096; i += 4 * 97)
                colors.Add((uint)(img.Pixels[i] << 16 | img.Pixels[i + 1] << 8 | img.Pixels[i + 2]));
            string file = Path.Combine(ev.Dir!, $"{name}-{kind}.png");
            try { PngWriter.Write(file, img); } catch (Exception e) { ev.Log("png write failed: " + e.Message); }
            ev.Check($"capture {name} ({kind} readback) is not blank", colors.Count > 8, $"{img.Width}x{img.Height} px, ~{colors.Count} distinct sampled colours, {Path.GetFileName(file)}");
        }
    }

    static RgbaImage? Safe(Func<RgbaImage?> f) { try { return f(); } catch (Exception e) { Console.Error.WriteLine("[evidence] capture: " + e.Message); return null; } }

    static List<string> MappedDriverLibraries()
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var line in File.ReadLines("/proc/self/maps"))
            {
                int p = line.IndexOf('/');
                if (p < 0) continue;
                var path = line[p..];
                var name = Path.GetFileName(path);
                if (name.Contains("vulkan", StringComparison.OrdinalIgnoreCase) || name.Contains("wgpu", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("lvp", StringComparison.OrdinalIgnoreCase) || name.Contains("radeon", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("nvidia", StringComparison.OrdinalIgnoreCase) || name.Contains("intel", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("dri", StringComparison.OrdinalIgnoreCase) || name.Contains("gallium", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("EGL", StringComparison.Ordinal) || name.Contains("GLX", StringComparison.Ordinal) || name.Contains("harfbuzz", StringComparison.Ordinal))
                    set.Add(path);
            }
        }
        catch (Exception e) { set.Add("maps unreadable: " + e.Message); }
        return [.. set];
    }
}

static partial class Xlib
{
    [DllImport("libX11.so.6")] static extern nint XServerVendor(nint display);
    [DllImport("libX11.so.6")] public static extern int XVendorRelease(nint display);
    public static string Vendor(nint d) { try { return Marshal.PtrToStringUTF8(XServerVendor(d)) ?? ""; } catch (Exception e) { return "unavailable: " + e.Message; } }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
partial class EvidenceJson : System.Text.Json.Serialization.JsonSerializerContext { }
