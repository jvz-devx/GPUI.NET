using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Properties of the adaptive frames-in-flight controller (<see cref="WaylandFramePacing"/>), driven headlessly with
/// synthetic <c>wl_callback.done</c> times and frame costs.</summary>
static class WaylandFramePacingTests
{
    const long R = 16_666_667; // 60 Hz
    const long Fast = R / 8, Slow = R / 2; // CPU cost per frame: fits the refresh with margin / does not

    sealed class Sim
    {
        public readonly WaylandFramePacing Pacing = new() { OutputRefreshNs = R };
        long _t = 1_000_000_000;
        public readonly List<(int Frame, int Depth)> Changes = [];
        public int Frames;
        public int Misses;
        public Sim() => Pacing.CallbackDone(_t, true); // the first done: intervals are measured from here

        /// <summary>One presented frame costing <paramref name="cpu"/>, shown <paramref name="refreshes"/> refreshes after the previous one.</summary>
        public void Frame(long cpu, int refreshes, bool continuous = true)
        {
            int before = Pacing.Depth;
            Pacing.FramePresented(cpu);
            _t += refreshes * R;
            if (refreshes >= 2 && continuous && Pacing.Depth == 1) Misses++;
            Pacing.CallbackDone(_t, continuous);
            Frames++;
            if (Pacing.Depth != before) Changes.Add((Frames, Pacing.Depth));
        }
    }

    public static void Register(TestRegistry t) => t.Group("wayland-pacing", t =>
    {
        t.Test("frames that keep their refresh never leave one in flight, even with scattered misses", () =>
            Prop.ForAll(g => g.List(30, 400, g => (g.Bool() ? Fast : Slow, g.Chance(0.03) ? 2 : 1)), frames =>
            {
                var sim = new Sim();
                var recent = new Queue<bool>();
                foreach (var (cpu, refreshes) in frames)
                {
                    recent.Enqueue(refreshes >= 2);
                    if (recent.Count > WaylandFramePacing.MissWindow) recent.Dequeue();
                    bool sustained = recent.Count(m => m) >= WaylandFramePacing.MissesToGoAhead;
                    sim.Frame(cpu, refreshes);
                    if (!sustained) Assert.Equal(1, sim.Pacing.Depth, "two in flight only after sustained misses");
                    else break;
                }
            }));
        t.Test("a steady miss rate below the threshold keeps one in flight for good; at the threshold it moves to two", () =>
            Prop.ForAll(g => (Rate: g.Int(1, WaylandFramePacing.MissesToGoAhead), Phase: g.Int(0, 59), Slow: g.Bool()), c =>
            {
                // Rate misses in every MissWindow frames, evenly spread (one a second at 60 Hz is Rate 1): one refresh of latency on
                // every frame would cost more than the misses, which the window removes at their cause (docs/WAYLAND-BACKEND.md 7.3).
                int every = WaylandFramePacing.MissWindow / c.Rate;
                var sim = new Sim();
                for (int i = 0; i < 20_000 && sim.Pacing.Depth == 1; i++)
                    sim.Frame(c.Slow ? Slow : Fast, (i + c.Phase) % every == 0 ? 2 : 1);
                if (c.Rate < WaylandFramePacing.MissesToGoAhead)
                {
                    Assert.Equal(1, sim.Pacing.Depth, $"{c.Rate} misses in every {WaylandFramePacing.MissWindow} frames");
                    Assert.Equal(0, sim.Pacing.Switches);
                }
                else Assert.Equal(2, sim.Pacing.Depth, $"{c.Rate} misses in every {WaylandFramePacing.MissWindow} frames are sustained");
            }));
        t.Test("sustained misses move to two in flight as soon as the window holds enough of them", () =>
            Prop.ForAll(g => (Gap: g.Int(0, WaylandFramePacing.MissWindow / WaylandFramePacing.MissesToGoAhead - 1), Lead: g.Int(0, 50)), c =>
            {
                var sim = new Sim();
                for (int i = 0; i < c.Lead; i++) sim.Frame(Slow, 1);
                for (int miss = 0; miss < WaylandFramePacing.MissesToGoAhead; miss++)
                {
                    Assert.Equal(1, sim.Pacing.Depth);
                    for (int i = 0; i < c.Gap; i++) sim.Frame(Slow, 1);
                    sim.Frame(Slow, 2);
                }
                Assert.Equal(2, sim.Pacing.Depth);
                Assert.Equal(1, sim.Pacing.Switches);
            }));
        t.Test("returns to one in flight once frames fit the refresh, and stays there", () =>
            Prop.ForAll(g => g.Int(0, 100), extra =>
            {
                var sim = new Sim();
                for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) sim.Frame(Slow, 2);
                Assert.Equal(2, sim.Pacing.Depth);
                for (int i = 0; i < extra; i++) sim.Frame(Slow, 1); // slow frames hold depth 2
                Assert.Equal(2, sim.Pacing.Depth);
                for (int i = 0; i < WaylandFramePacing.HoldFrames + WaylandFramePacing.FitFrames; i++) sim.Frame(Fast, 1);
                Assert.Equal(1, sim.Pacing.Depth, "fast frames for the hold period probe one in flight");
                for (int i = 0; i < 2 * WaylandFramePacing.ProbeSettledFrames; i++) sim.Frame(Fast, 1);
                Assert.Equal(1, sim.Pacing.Depth);
                Assert.Equal(2, sim.Pacing.Switches);
            }));
        t.Test("an occasional slow frame does not keep it at two in flight, mostly slow frames do", () =>
            Prop.ForAll(g => (Every: g.Int(6, 30), Phase: g.Int(0, 5)), c =>
            {
                var sim = new Sim();
                for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) sim.Frame(Slow, 2);
                Assert.Equal(2, sim.Pacing.Depth);
                for (int i = 0; i < 4 * WaylandFramePacing.HoldFrames; i++) sim.Frame(i % 2 == 0 ? Slow : Fast, 1);
                Assert.Equal(2, sim.Pacing.Depth, "half the frames over the fit budget keep two in flight");
                for (int i = 0; i < WaylandFramePacing.HoldFrames + WaylandFramePacing.FitFrames && sim.Pacing.Depth == 2; i++)
                    sim.Frame((i + c.Phase) % c.Every == 0 ? Slow : Fast, 1);
                Assert.Equal(1, sim.Pacing.Depth, $"one slow frame in {c.Every} must not block the return to one in flight");
            }));
        t.Test("costs and misses alternating around the thresholds cannot make it flap", () =>
            Prop.ForAll(g => (Seed: g.Int(0, int.MaxValue), PFast: g.Float(0.3f, 1f), PMiss: g.Float(0f, 0.5f)), c =>
            {
                var rng = new Random(c.Seed);
                var sim = new Sim();
                const int n = 20_000;
                for (int i = 0; i < n; i++)
                    sim.Frame(rng.NextDouble() < c.PFast ? Fast : Slow, rng.NextDouble() < c.PMiss ? 2 : 1);
                // Every stay at two in flight lasts at least the hold period, and failed probes double it.
                for (int i = 0; i + 1 < sim.Changes.Count; i++)
                    if (sim.Changes[i].Depth == 2)
                        Assert.True(sim.Changes[i + 1].Frame - sim.Changes[i].Frame >= WaylandFramePacing.HoldFrames,
                            $"left depth 2 after {sim.Changes[i + 1].Frame - sim.Changes[i].Frame} frames");
                int probes = sim.Changes.Count(ch => ch.Depth == 1);
                Assert.True(probes <= 2 + n / WaylandFramePacing.HoldFrames, $"{probes} probes in {n} frames");
                Assert.True(sim.Pacing.Switches == sim.Changes.Count);
            }, cases: 60));
        t.Test("a probe that misses again backs off: the hold doubles up to its cap", () =>
        {
            var sim = new Sim();
            for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) sim.Frame(Slow, 2);
            var holds = new List<int>();
            int enteredAt = sim.Frames;
            for (int cycle = 0; cycle < 8; cycle++)
            {
                while (sim.Pacing.Depth == 2) sim.Frame(Fast, 1);
                holds.Add(sim.Frames - enteredAt);
                for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) sim.Frame(Fast, 2); // the probe misses
                Assert.Equal(2, sim.Pacing.Depth);
                enteredAt = sim.Frames;
            }
            for (int i = 1; i < holds.Count; i++)
                Assert.True(holds[i] >= Math.Min(2 * holds[i - 1], WaylandFramePacing.MaxHoldFrames) - 1, string.Join(",", holds));
            Assert.True(holds[^1] <= WaylandFramePacing.MaxHoldFrames + WaylandFramePacing.FitFrames, string.Join(",", holds));
        });
        t.Test("stalls and breaks in the animation are not misses", () =>
            Prop.ForAll(g => g.List(1, 200, g => g.Int(0, 4)), kinds =>
            {
                var sim = new Sim();
                foreach (int k in kinds)
                    switch (k)
                    {
                        case 0: sim.Frame(Slow, 1); break;
                        case 1: sim.Frame(Slow, 30); break; // hidden or minimised: no done for half a second
                        case 2: sim.Frame(Slow, 5, continuous: false); break; // the app went idle in between
                        case 3: sim.Frame(3 * R, 4); break; // a frame that alone took three refreshes (a collection)
                        default: sim.Frame(Slow, 1, continuous: false); break;
                    }
                Assert.Equal(1, sim.Pacing.Depth);
                Assert.Equal(0, sim.Pacing.Switches);
            }));
        t.Test("without an output mode the refresh comes from the done intervals", () =>
        {
            var p = new WaylandFramePacing();
            long t = 0, r144 = 1_000_000_000 / 144;
            for (int i = 0; i < 50; i++) { p.FramePresented(Fast); p.CallbackDone(t += r144, true); }
            Assert.Equal(r144, p.RefreshNs);
            Assert.Equal(1, p.Depth);
            for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) { p.FramePresented(Fast); p.CallbackDone(t += 2 * r144, true); }
            Assert.Equal(2, p.Depth, "two 144 Hz refreshes apart is a miss even though it is shorter than a 60 Hz refresh");
        });
        t.Test("a frame started on done is held back so its predicted end lands half a refresh after done, never later", () =>
            Prop.ForAll(g => g.List(1, 400, g => (Cpu: (long)g.Int(0, (int)R), Miss: g.Chance(0.02))), frames =>
            {
                var sim = new LateSim();
                var costs = new Queue<long>();
                long previous = 0;
                foreach (var (cpu, miss) in frames)
                {
                    long delay = sim.Pacing.NextStartDelayNs();
                    Assert.True(delay >= 0);
                    if (costs.Count == WaylandFramePacing.CostFrames && delay > 0)
                        Assert.True(delay + costs.Max() <= WaylandFramePacing.StartTargetFraction * R + 1,
                            $"delay {delay} + recent cost {costs.Max()} passes the target");
                    if (costs.Count < WaylandFramePacing.CostFrames) Assert.Equal(0L, delay, "no prediction yet");
                    Assert.True(delay <= previous + WaylandFramePacing.DelayStepNs, $"delay grew from {previous} to {delay}");
                    sim.Frame(delay, cpu, miss ? 2 : 1);
                    previous = sim.Pacing.Depth == 1 ? delay : 0;
                    costs.Enqueue(cpu);
                    if (costs.Count > WaylandFramePacing.CostFrames) costs.Dequeue();
                }
            }));
        t.Test("cheap frames reach the full delay within a second, and dearer frames shorten it at once", () =>
            Prop.ForAll(g => (Cheap: (long)g.Int(0, (int)(R / 4)), Dear: (long)g.Int((int)(R / 4), (int)(R / 2))), c =>
            {
                var sim = new LateSim();
                for (int i = 0; i < 60; i++) sim.Frame(sim.Pacing.NextStartDelayNs(), c.Cheap, 1);
                long full = (long)(WaylandFramePacing.StartTargetFraction * R) - c.Cheap;
                Assert.Equal(full, sim.Pacing.NextStartDelayNs());
                sim.Frame(sim.Pacing.NextStartDelayNs(), c.Dear, 1);
                Assert.Equal(Math.Max(0, (long)(WaylandFramePacing.StartTargetFraction * R) - c.Dear), sim.Pacing.NextStartDelayNs());
            }));
        t.Test("delayed frames that miss their latch as often as three in 60 turn the delay off for a hold that doubles up to its cap", () =>
            Prop.ForAll(g => (Gap: g.Int(0, (WaylandFramePacing.MissWindow - 3) / (WaylandFramePacing.DelayMissesToBackOff - 1)), Lead: g.Int(0, 50)), c =>
        {
            var sim = new LateSim();
            var holds = new List<int>();
            for (int cycle = 0; cycle < 7; cycle++)
            {
                while (sim.Pacing.NextStartDelayNs() == 0) sim.Frame(0, Fast, 1);
                for (int i = 0; i < c.Lead; i++) sim.Frame(sim.Pacing.NextStartDelayNs(), Fast, 1);
                for (int miss = 0; miss < WaylandFramePacing.DelayMissesToBackOff; miss++)
                {
                    long delay = sim.Pacing.NextStartDelayNs();
                    Assert.True(delay > 0, $"still delayed before miss {miss + 1}");
                    sim.Frame(delay, Fast, 2); // the delayed frame misses
                    for (int i = 0; i < c.Gap && miss + 1 < WaylandFramePacing.DelayMissesToBackOff; i++)
                        sim.Frame(sim.Pacing.NextStartDelayNs(), Fast, 1);
                }
                Assert.Equal(1, sim.Pacing.Depth, "three misses stay at one in flight");
                int off = 0;
                while (sim.Pacing.NextStartDelayNs() == 0) { sim.Frame(0, Fast, 1); off++; }
                holds.Add(off);
            }
            Assert.Equal(WaylandFramePacing.DelayHoldFrames, holds[0], string.Join(",", holds));
            for (int i = 1; i < holds.Count; i++)
                Assert.Equal(Math.Min(2 * holds[i - 1], WaylandFramePacing.MaxDelayHoldFrames), holds[i], string.Join(",", holds));
        }));
        t.Test("delayed frames that miss at the compositor's own rate keep the delay", () =>
            Prop.ForAll(g => (Every: g.Int(WaylandFramePacing.MissWindow / (WaylandFramePacing.DelayMissesToBackOff - 1) + 1, 400), Phase: g.Int(0, 400)), c =>
            {
                // At most two misses in any 60 delayed frames (Mutter misses just under 1% of latches either way).
                var sim = new LateSim();
                for (int i = 0; i < 40; i++) sim.Frame(sim.Pacing.NextStartDelayNs(), Fast, 1);
                for (int i = 0; i < 3000; i++)
                {
                    long delay = sim.Pacing.NextStartDelayNs();
                    Assert.True(delay > 0, $"the delay turned off at frame {i}");
                    sim.Frame(delay, Fast, (i + c.Phase) % c.Every == 0 ? 2 : 1);
                }
            }));
        t.Test("a miss of a frame that started at once keeps the delay; delayed frames that keep their latch reset the hold", () =>
        {
            var sim = new LateSim();
            for (int i = 0; i < 60; i++) sim.Frame(sim.Pacing.NextStartDelayNs(), Fast, 1);
            Assert.True(sim.Pacing.NextStartDelayNs() > 0);
            // Two frames that input started at once miss, then two delayed ones: only the delayed misses count.
            for (int m = 0; m < 2; m++) sim.Frame(0, Fast, 2);
            for (int m = 0; m < WaylandFramePacing.DelayMissesToBackOff - 1; m++)
            {
                long delay = sim.Pacing.NextStartDelayNs();
                Assert.True(delay > 0, "misses without a delay say nothing about the delay");
                sim.Frame(delay, Fast, 2);
            }
            Assert.True(sim.Pacing.NextStartDelayNs() > 0);
            sim.Frame(sim.Pacing.NextStartDelayNs(), Fast, 2);
            Assert.Equal(0L, sim.Pacing.NextStartDelayNs(), "the third delayed miss turns it off");
            Assert.Equal(1, sim.Pacing.Depth);
            void TurnOff() { for (int m = 0; m < WaylandFramePacing.DelayMissesToBackOff; m++) sim.Frame(sim.Pacing.NextStartDelayNs(), Fast, 2); }
            for (int round = 0; round < 3; round++)
            {
                if (round > 0) TurnOff();
                while (sim.Pacing.NextStartDelayNs() == 0) sim.Frame(0, Fast, 1);
            }
            for (int i = 0; i < WaylandFramePacing.ProbeSettledFrames; i++) sim.Frame(sim.Pacing.NextStartDelayNs(), Fast, 1);
            TurnOff();
            int off = 0;
            while (sim.Pacing.NextStartDelayNs() == 0) { sim.Frame(0, Fast, 1); off++; }
            Assert.Equal(WaylandFramePacing.DelayHoldFrames, off, "the hold starts over after a settled stretch");
        });
        t.Test("no start delay with two frames in flight or while probing one", () =>
            Prop.ForAll(g => g.Int(0, 2000), extra =>
            {
                var sim = new LateSim();
                for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) sim.Frame(0, Slow, 2);
                Assert.Equal(2, sim.Pacing.Depth);
                int atOne = 0;
                for (int i = 0; i < extra + WaylandFramePacing.HoldFrames + WaylandFramePacing.FitFrames; i++)
                {
                    long delay = sim.Pacing.NextStartDelayNs();
                    if (sim.Pacing.Depth == 2) Assert.Equal(0L, delay, "two in flight");
                    else if (atOne++ < WaylandFramePacing.ProbeSettledFrames) Assert.Equal(0L, delay, "probing one in flight");
                    sim.Frame(delay, Fast, 1);
                }
                if (atOne > WaylandFramePacing.ProbeSettledFrames + 1) Assert.True(sim.Pacing.NextStartDelayNs() > 0, "a settled probe delays again");
            }));
    });

    /// <summary>Drives the controller as the window does: the delay for the frame a done unblocks, then its cost and when it
    /// was shown.</summary>
    sealed class LateSim
    {
        public readonly WaylandFramePacing Pacing = new() { OutputRefreshNs = R };
        long _t = 1_000_000_000;
        public LateSim() => Pacing.CallbackDone(_t, true);

        public void Frame(long delay, long cpu, int refreshes)
        {
            Pacing.FrameStarting(delay);
            Pacing.FramePresented(cpu);
            _t += refreshes * R;
            Pacing.CallbackDone(_t, true);
        }
    }
}
