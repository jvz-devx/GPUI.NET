using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Rendering;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>C2: after the fallback to software-gdi the window switches back to wgpu once the present gate stayed open (RDP
/// reconnect), with hysteresis, backoff and bounded attempts. Portable tests drive the real RendererSwitcher and WindowsPresentGate
/// with fake facts, probe and clock.</summary>
#pragma warning disable CA1416 // Windows-only bodies are guarded by WgpuDesktop()
static class SwitchBackTests
{
    sealed class FakeGpu(string name = "wgpu") : IRenderer, IPresentGatedRenderer
    {
        public RendererInfo Info { get; } = new(name, name == "wgpu" ? "Dx12" : "Dx11", "fake", "IntegratedGpu", false, "fake");
        public IPlatformAtlas Atlas => throw new NotSupportedException();
        public Func<string?>? PresentPrecondition { get; set; }
        public string? PresentBlockedReason => PresentPrecondition?.Invoke();
        public event Action<string>? FallbackRequested;
        public bool Disposed;
        public void Raise(string why) => FallbackRequested?.Invoke(why);
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public void Draw(Scene scene) { }
        public RgbaImage? Capture() => null;
        public void Dispose() => Disposed = true;
    }

    sealed class FakeSoftware(string reason) : IRenderer
    {
        public string Reason = reason;
        public bool Disposed;
        public RendererInfo Info { get; } = new("software-gdi", "Gdi", "cpu", "Cpu", true, reason);
        public IPlatformAtlas Atlas => throw new NotSupportedException();
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public void Draw(Scene scene) { }
        public RgbaImage? Capture() => null;
        public void Dispose() => Disposed = true;
    }

    sealed class FakeHost(GatedRendererLifetime rendering, RendererSelection.Startup? startup = null) : IRendererSwitchHost
    {
        public IRenderer? Renderer => rendering.Current;
        public string? FallbackReason { get; set; }
        public bool InDraw { get; set; }
        public bool Disposed { get; set; }
        public int Posted, AfterSwitches, GpuCreates, FailGpuCreates, Closes;
        public bool FailSoftwareCreate;
        public TimeSpan Timer = TimeSpan.Zero;
        public readonly List<string> Log = [];
        public readonly List<FakeGpu> Gpus = [];
        public IRenderer CreateSoftware(string reason) => FailSoftwareCreate
            ? throw new InvalidOperationException("no GDI renderer") : new FakeSoftware(reason);
        public void Close() { Closes++; Disposed = true; rendering.Dispose(); }
        public IRenderer? TryCreateGpu(out string? reason)
        {
            GpuCreates++;
            if (startup is not null) return startup.TryCreateGpu(out reason);
            if (FailGpuCreates > 0) { FailGpuCreates--; reason = "swap-chain preflight failed (fake)"; return null; }
            reason = null;
            var g = new FakeGpu(); Gpus.Add(g); return g;
        }
        public void PostFallbackRequest() => Posted++;
        public void SetPollTimer(TimeSpan interval) => Timer = interval;
        public void AfterSwitch() => AfterSwitches++;
        void IRendererSwitchHost.Log(string line) => Log.Add(line);
        public void ReportException(string what, Exception e) => Log.Add("exception " + what + ": " + e.Message);
    }

    /// <summary>A simulated window: fake host, real switcher and gate over mutable facts, a fake DXGI probe and a virtual clock.</summary>
    sealed class Sim
    {
        public long Now = 1_000_000;
        public int? Session = 0;                 // WTS connect state: 0 active, 4 disconnected
        public string? ProbeProblem;             // non-null: the DXGI probe still fails
        public int Probes;
        public readonly FakeHost Host;
        public readonly WindowsPresentGate Gate;
        public readonly RendererSwitcher Switcher;

        public Sim(SwitchBackOptions? options = null)
        {
            Gate = new WindowsPresentGate(() => new WindowsPresentFacts(true, true, Session, null), () => { Probes++; return ProbeProblem; }, () => Now);
            var rendering = new GatedRendererLifetime();
            Host = new FakeHost(rendering);
            Switcher = new RendererSwitcher(Host, rendering, Gate.Check, options ?? new SwitchBackOptions(), () => Now);
            var gpu = new FakeGpu(); Host.Gpus.Add(gpu);
            rendering.Replace(gpu);
            Switcher.Attach();
        }

        public FakeGpu Gpu => (FakeGpu)Host.Renderer!;
        public string Name => Host.Renderer!.Info.Renderer;

        /// <summary>The GPU renderer asks for the fallback from inside its Draw, then the posted message is handled.</summary>
        public void FallBack(string why = "the Remote Desktop session is WTSDisconnected")
        {
            var g = Gpu;
            Host.InDraw = true;
            g.Raise(why);
            Host.InDraw = false;
            Assert.True(ReferenceEquals(g, Host.Renderer), "never switched inside Draw");
            Switcher.HandleFallbackRequest();
        }

        /// <summary>Advances the clock by ms, firing the poll timer at its interval; returns when it switched back (from now) or -1.</summary>
        public long Run(long ms)
        {
            long start = Now, end = Now + ms, switchedAt = -1;
            while (Now < end)
            {
                long step = Host.Timer > TimeSpan.Zero ? (long)Host.Timer.TotalMilliseconds : end - Now;
                Now = Math.Min(end, Now + step);
                if (Host.Timer > TimeSpan.Zero)
                {
                    var before = Host.Renderer;
                    Switcher.Poll();
                    if (switchedAt < 0 && !ReferenceEquals(before, Host.Renderer) && Name == "wgpu") switchedAt = Now - start;
                }
            }
            return switchedAt;
        }
    }

    public static void Register(TestRegistry t)
    {
        t.Group("portable/switch-back", t =>
        {
            t.Test("Direct3D11 device loss retries only Direct3D11 after a fresh preflight", () =>
            {
                int preflights = 0, creates = 0;
                var startup = new RendererSelection.Startup(RendererSelection.Choice(null, RendererPreference.Direct3D11),
                    () => ++preflights == 2 ? SurfacePreflight.Fail("still unavailable") : SurfacePreflight.Passed(),
                    _ => throw new Exception("unexpected factory creation"), () => { creates++; return new FakeGpu("d3d11"); },
                    _ => throw new Exception("unexpected factory lookup"));
                using var rendering = new GatedRendererLifetime();
                var host = new FakeHost(rendering, startup);
                rendering.Replace(startup.Create(reason => throw new Exception(reason), out _));
                long now = 0;
                var switcher = new RendererSwitcher(host, rendering, () => null, new SwitchBackOptions(), () => now);
                switcher.Attach();
                var first = (FakeGpu)host.Renderer!;
                first.Raise("device removed (HRESULT 0x887A0005)");
                Assert.False(first.Disposed);
                switcher.HandleFallbackRequest();
                Assert.True(first.Disposed);
                Assert.Equal("d3d11: device removed (HRESULT 0x887A0005)", host.FallbackReason);
                switcher.Poll();
                now += 2000;
                switcher.Poll();
                Assert.Equal("software-gdi", host.Renderer!.Info.Renderer);
                Assert.Equal((2, 1), (preflights, creates));
                switcher.Poll();
                now += 4000;
                switcher.Poll();
                Assert.Equal((3, 2), (preflights, creates));
                Assert.Equal("d3d11", host.Renderer!.Info.Renderer);
                Assert.True(((FakeGpu)host.Renderer).PresentPrecondition is not null);
                Assert.Null(host.FallbackReason);
                Assert.False(host.Log.Any(line => line.Contains("wgpu")), string.Join(" | ", host.Log));
            });

            t.Test("throwing software fallback closes once without switch-back", () =>
            {
                var sim = new Sim();
                var renderer = sim.Gpu;
                sim.Host.FailSoftwareCreate = true;
                renderer.Raise("test device loss");
                renderer.Raise("test device loss");
                Assert.False(renderer.Disposed);
                Assert.Equal(0, sim.Host.Closes);
                sim.Switcher.HandleFallbackRequest();
                renderer.Raise("test device loss");
                sim.Switcher.HandleFallbackRequest();

                Assert.Equal(1, sim.Host.Closes);
                Assert.True(renderer.Disposed);
                Assert.Null(sim.Host.Renderer);
                Assert.Equal(0, sim.Switcher.Switches);
                Assert.False(sim.Switcher.Polling);
                Assert.True(sim.Host.FallbackReason?.Contains("test device loss", StringComparison.Ordinal) == true);
                Assert.True(sim.Host.Log.Any(line => line.Contains("no GDI renderer", StringComparison.Ordinal)));
            });

            t.Test("RDP disconnect then reconnect: fallback posted from Draw, waits while disconnected, switches back after 2 s of open gate; switches count both ways", () =>
            {
                var s = new Sim();
                var gpu0 = s.Gpu;
                s.Session = 4;
                s.FallBack();
                Assert.Equal(1, s.Host.Posted);
                Assert.Equal("software-gdi", s.Name);
                Assert.Equal(1, s.Switcher.Switches);
                Assert.True(gpu0.Disposed, "old wgpu renderer released");
                Assert.True(s.Host.FallbackReason?.Contains("presenting stayed blocked") == true, s.Host.FallbackReason ?? "-");
                Assert.Equal(SwitchBackState.Waiting, s.Switcher.Policy.State);
                Assert.True(s.Switcher.Polling && s.Host.Timer == TimeSpan.FromMilliseconds(250), "poll timer started");

                Assert.Equal(-1L, s.Run(10_000), "no switch while disconnected");
                Assert.Equal(0, s.Host.GpuCreates, "wgpu is not touched while the gate is closed");
                Assert.Equal(0, s.Probes, "no DXGI probe while the cheap checks fail");

                s.Session = 0;   // reconnect
                long at = s.Run(5_000);
                Assert.True(at >= 2_000 && at <= 2_500, $"switched back {at} ms after reconnect (needs 2000 ms open)");
                Assert.Equal("wgpu", s.Name);
                Assert.Equal(2, s.Switcher.Switches, "both directions counted");
                Assert.Equal(1, s.Host.GpuCreates);
                Assert.Null(s.Host.FallbackReason);
                Assert.True(s.Gpu.PresentPrecondition is not null, "the new renderer is gated again");
                Assert.False(s.Switcher.Polling, "timer stopped");
                Assert.Equal(TimeSpan.Zero, s.Host.Timer);
                Assert.Equal(2, s.Host.AfterSwitches, "full refresh after each switch");
                Assert.Equal(SwitchBackState.Idle, s.Switcher.Policy.State);
                Assert.Equal(1, s.Probes, "one DXGI probe confirmed the desktop");
            });

            t.Test("hysteresis: one closed check restarts the stable period", () =>
            {
                var s = new Sim();
                s.FallBack();
                Assert.Equal(-1L, s.Run(1_500), "open 1.5 s: not yet");
                s.Session = 4;
                s.Run(250);   // one closed check
                s.Session = 0;
                long at = s.Run(5_000);
                Assert.True(at >= 2_000, $"the clock restarted at the reopen ({at} ms)");
                Assert.Equal("wgpu", s.Name);
            });

            t.Test("no flapping: each quick re-fallback doubles the stable period; three in a row and the window stays on software-gdi", () =>
            {
                var s = new Sim();
                var waits = new List<long>();
                s.FallBack();
                for (int i = 0; i < 3; i++)
                {
                    waits.Add(s.Run(60_000));
                    Assert.Equal("wgpu", s.Name);
                    s.Now += 500;      // falls back again half a second later
                    s.FallBack();
                }
                Assert.True(waits[0] is >= 2_000 and < 2_500 && waits[1] is >= 4_000 and < 4_500 && waits[2] is >= 8_000 and < 8_500,
                    "stable periods 2 s, 4 s, 8 s: " + string.Join(", ", waits));
                Assert.Equal(SwitchBackState.Exhausted, s.Switcher.Policy.State);
                Assert.Equal("software-gdi", s.Name);
                Assert.False(s.Switcher.Polling, "no more polling once exhausted");
                Assert.Equal(7, s.Switcher.Switches, "4 fallbacks + 3 switch-backs");
                Assert.Equal(-1L, s.Run(600_000), "stays on software-gdi for good");
                Assert.Equal(3, s.Host.GpuCreates);
                Assert.True(s.Host.Log.Any(l => l.Contains("gave up", StringComparison.Ordinal)), string.Join(" | ", s.Host.Log));
            });

            t.Test("a fallback long after a switch-back starts a new incident (no backoff)", () =>
            {
                var s = new Sim();
                s.FallBack();
                s.Run(5_000);
                Assert.Equal("wgpu", s.Name);
                s.Now += 120_000;   // two minutes on wgpu
                s.FallBack();
                Assert.Equal(0, s.Switcher.Policy.ConsecutiveFailures);
                Assert.Equal(TimeSpan.FromSeconds(2), s.Switcher.Policy.RequiredStable);
                Assert.True(s.Run(5_000) is >= 2_000 and < 2_500, "2 s again");
            });

            t.Test("wgpu creation failing on the way back is a failed attempt: backoff, then give up after three", () =>
            {
                var s = new Sim();
                s.Host.FailGpuCreates = int.MaxValue;
                s.FallBack();
                s.Run(600_000);
                Assert.Equal(3, s.Host.GpuCreates, "bounded attempts");
                Assert.Equal(3, s.Switcher.Policy.Attempts);
                Assert.Equal(SwitchBackState.Exhausted, s.Switcher.Policy.State);
                Assert.Equal("software-gdi", s.Name);
                Assert.Equal(1, s.Switcher.Switches, "only the fallback");
                Assert.True(s.Switcher.Policy.LastProblem?.Contains("preflight failed") == true, s.Switcher.Policy.LastProblem ?? "-");
            });

            t.Test("one failed creation, then success: the second try waits the doubled period", () =>
            {
                var s = new Sim();
                s.Host.FailGpuCreates = 1;
                s.FallBack();
                long first = s.Run(2_250);
                Assert.Equal(-1L, first);
                Assert.Equal(1, s.Host.GpuCreates);
                long at = s.Run(10_000);
                Assert.True(at is >= 4_000 and < 4_500, $"second try after 4 s ({at})");
                Assert.Equal("wgpu", s.Name);
                Assert.Equal(2, s.Switcher.Switches);
            });

            t.Test("lifetime limit: after MaxSwitchBacks the next fallback stays on software-gdi", () =>
            {
                var s = new Sim(new SwitchBackOptions { MaxSwitchBacks = 2 });
                for (int i = 0; i < 2; i++) { s.FallBack(); s.Run(5_000); Assert.Equal("wgpu", s.Name); s.Now += 300_000; }
                s.FallBack();
                Assert.Equal(SwitchBackState.Exhausted, s.Switcher.Policy.State);
                Assert.Equal(-1L, s.Run(60_000));
                Assert.Equal(5, s.Switcher.Switches);
            });

            t.Test("timer ticks inside Draw are deferred; stale or repeated fallback requests are ignored", () =>
            {
                var s = new Sim();
                var gpu0 = s.Gpu;
                s.FallBack();
                s.Now += 3_000;
                s.Switcher.Poll();                 // gate opens now (stable period starts)
                s.Now += 3_000;
                s.Host.InDraw = true;
                s.Switcher.Poll();
                s.Host.InDraw = false;
                Assert.Equal("software-gdi", s.Name, "never switched inside Draw");
                Assert.Equal(1, s.Switcher.PollsDeferred);
                s.Switcher.Poll();
                Assert.Equal("wgpu", s.Name);
                int switches = s.Switcher.Switches;
                gpu0.Raise("late request from the disposed renderer");
                s.Switcher.HandleFallbackRequest();
                Assert.Equal("wgpu", s.Name, "stale request dropped");
                Assert.Equal(switches, s.Switcher.Switches);
                var g = s.Gpu;
                g.Raise("blocked"); g.Raise("blocked again");
                Assert.Equal(2, s.Host.Posted, "one post per active renderer; none from the retired renderer");
                s.Host.InDraw = true;
                s.Switcher.HandleFallbackRequest();   // handled while drawing: re-posted
                s.Host.InDraw = false;
                Assert.Equal(3, s.Host.Posted);
                Assert.Equal("wgpu", s.Name);
                s.Switcher.HandleFallbackRequest();
                Assert.Equal("software-gdi", s.Name);
            });

            t.Test("the gate's DXGI probe runs at most once per second while the window polls every 250 ms", () =>
            {
                var s = new Sim();
                s.Session = 4;
                s.FallBack();
                s.Run(2_000);
                s.Session = 0;
                s.ProbeProblem = "DXGI still cannot create a swap chain (fake)";
                s.Run(3_000);
                Assert.True(s.Probes is >= 3 and <= 4, $"probes in 3 s: {s.Probes}");
                Assert.Equal(0, s.Host.GpuCreates, "no wgpu while the probe fails");
                s.ProbeProblem = null;
                long at = s.Run(5_000);
                Assert.True(at is >= 2_000 and < 3_500, $"switch back once the probe passes and 2 s pass ({at})");
            });

            t.Test("GPX_WINDOWS_SWITCH_BACK_AFTER_MS: default 2000 ms, custom value, off/0 keeps the window on software-gdi", () =>
            {
                Assert.Equal(TimeSpan.FromSeconds(2), SwitchBackOptions.Parse(null).StableFor);
                Assert.True(SwitchBackOptions.Parse("").Enabled);
                Assert.Equal(TimeSpan.FromMilliseconds(500), SwitchBackOptions.Parse("500").StableFor);
                Assert.Equal(TimeSpan.FromSeconds(2), SwitchBackOptions.Parse("soon").StableFor, "unparsable keeps the default");
                Assert.Equal(TimeSpan.FromSeconds(90), SwitchBackOptions.Parse("90000").MaxStableFor, "cap grows with a long base");
                Assert.False(SwitchBackOptions.Parse("off").Enabled);
                Assert.False(SwitchBackOptions.Parse("0").Enabled);
                var s = new Sim(SwitchBackOptions.Parse("off"));
                s.FallBack();
                Assert.Equal(SwitchBackState.Exhausted, s.Switcher.Policy.State);
                Assert.False(s.Switcher.Polling);
                Assert.Equal(-1L, s.Run(60_000));
                Assert.Equal(1, s.Switcher.Switches);
            });
        });

        t.Group("wgpu/switch-back", t =>
        {
            static void DrawSolid(WindowsWindow w, Rgba c) => w.Draw(new Scene { ViewportSize = w.DevicePixelSize, ClearColor = c, ScaleFactor = w.ScaleFactor });
            // A wgpu window forced onto software-gdi by a present block, with switch-back after `after`; cleans both variables up.
            static void FallenBack(string after, Action<WindowsWindow> body)
            {
                Environment.SetEnvironmentVariable(SwitchBackOptions.AfterVariable, after);
                var w = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
                {
                    Title = "gpx-wgpu-switch-back", Show = false, Focus = false, Bounds = new Bounds(new Point(60, 60), new Size(160, 100)),
                    Renderer = RendererPreference.Wgpu,
                });
                try
                {
                    ((WgpuRenderer)w.Renderer!).FallbackAfter = TimeSpan.FromMilliseconds(100);
                    DrawSolid(w, Rgba.White);
                    Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, "1");
                    DrawSolid(w, Rgba.White); Thread.Sleep(150); DrawSolid(w, Rgba.White);
                    Shared.Pump();
                    Assert.Equal("software-gdi", w.RendererName, "fell back");
                    body(w);
                }
                finally
                {
                    Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null);
                    Environment.SetEnvironmentVariable(SwitchBackOptions.AfterVariable, null);
                    w.Dispose();
                }
            }
            static bool PumpUntil(Func<bool> done, int ms)
            {
                var end = Environment.TickCount64 + ms;
                while (Environment.TickCount64 < end) { Shared.Pump(); if (done()) return true; Thread.Sleep(20); }
                return done();
            }

            t.WgpuDesktop("clearing a forced block switches the window back to wgpu after the gate stayed open; RendererSwitches = 2; drawing and capture work", () =>
                FallenBack("300", w =>
                {
                    Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null);
                    Assert.True(PumpUntil(() => w.RendererName == "wgpu", 5_000), "switched back within 5 s: " + w.FallbackReason);
                    Assert.Equal(2, w.RendererSwitches);
                    Assert.Null(w.FallbackReason);
                    var r = (WgpuRenderer)w.Renderer!;
                    Assert.True(r.PresentPrecondition is not null, "gate wired on the new renderer");
                    DrawSolid(w, new Rgba(0, 1, 0, 1));
                    Assert.Null(r.PresentBlockedReason);
                    var img = Assert.NotNull(w.CaptureFrame());
                    Assert.Equal(w.DevicePixelSize.Width, img.Width);
                    Assert.Equal(0, WgpuContext.DrainErrors().Length);
                }));

            t.WgpuDesktop("while the block persists the window stays on software-gdi (no flapping)", () => FallenBack("300", w =>
            {
                Assert.False(PumpUntil(() => w.RendererName == "wgpu", 1_500), "no switch back while blocked");
                Assert.Equal(1, w.RendererSwitches);
            }));

            t.WgpuDesktop("GPX_WINDOWS_SWITCH_BACK_AFTER_MS=off keeps the window on software-gdi after the block clears", () => FallenBack("off", w =>
            {
                Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null);
                Assert.False(PumpUntil(() => w.RendererName == "wgpu", 1_500), "switching back disabled");
                Assert.Equal(1, w.RendererSwitches);
            }));
        });
    }
}
#pragma warning restore CA1416
