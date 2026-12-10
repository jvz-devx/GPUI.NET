using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Property tests for the failure modes the comments in src/Gpx/Animation/Animation.cs describe. Those guards came in with the first
// import (68c5195), so each test was proven by undoing its guard in place.
static class AnimationRegressionProperties
{
    static (TestAppContext Cx, List<(int Ix, float T)> Log) Open(Func<Div, List<(int, float)>, IIntoElement> build)
    {
        var log = new List<(int, float)>();
        var cx = TestAppContext.New(new Size(100, 100), 1);
        cx.OpenWindow((win, app) => app.New(() => new FnView((v, w, c) => Ui.Div().SizeFull().Child(build(Ui.Div().Size(Units.Px(10)), log)))));
        return (cx, log);
    }

    public static void Register(TestRegistry suite) => suite.Group("regress", t =>
    {
        // 68c5195 "reduce first": a synced animation's phase came from the whole uptime divided by the duration in float, which
        // has no sub-cycle precision left after days of uptime.
        t.Test("animation synced phase: the shown phase is uptime mod duration, also after months of uptime", () =>
            Prop.ForAll(g => (DurationMs: g.Int(16, 5000), UptimeMs: (long)g.Int(0, 400) * 86_400_000 + g.Int(0, 86_399_999)), x =>
            {
                var (cx, log) = Open((d, l) => d.WithAnimation("synced", new Animation(TimeSpan.FromMilliseconds(x.DurationMs)).RepeatSynced(),
                    (e, v) => { l.Add((0, v)); return e; }));
                using var _ = cx;
                cx.AdvanceClock(TimeSpan.FromMilliseconds(x.UptimeMs));
                float expected = (float)(x.UptimeMs % x.DurationMs / (double)x.DurationMs);
                Assert.True(MathF.Abs(log[^1].T - expected) < 1e-3f, $"phase {log[^1].T}, expected {expected}");
            }, cases: 40));

        // 68c5195 "integer step arithmetic": a stepped animation shows step k exactly from k/steps of its duration on; float
        // arithmetic put some boundaries one step early or late.
        t.Test("animation steps: at time T a stepped animation shows floor(T * steps / duration) / steps", () =>
            Prop.ForAll(g =>
            {
                int steps = g.Int(1, 60), perStepMs = g.Int(1, 200), k = g.Int(0, steps - 1);
                return (Steps: steps, DurationMs: steps * perStepMs, AtTicks: k * perStepMs * TimeSpan.TicksPerMillisecond + g.Pick(0, 0, 1, -1));
            }, x =>
            {
                var (cx, log) = Open((d, l) => d.WithAnimation("stepped", new Animation(TimeSpan.FromMilliseconds(x.DurationMs)).WithSteps(x.Steps),
                    (e, v) => { l.Add((0, v)); return e; }));
                using var _ = cx;
                long at = Math.Max(0, x.AtTicks);
                cx.AdvanceClock(TimeSpan.FromTicks(at));
                long durationTicks = x.DurationMs * TimeSpan.TicksPerMillisecond;
                float expected = (float)(int)(at * x.Steps / durationTicks) / x.Steps;
                Assert.Equal(expected, log[^1].T, $"value at {at} ticks of {durationTicks}");
            }, cases: 60));

        // 68c5195 "the chain may have become shorter": a chain that shrank below the running index read past its end.
        t.Test("animation chain: a chain that shrinks under its running index keeps rendering its last animation", () =>
            Prop.ForAll(g => (Length: g.Int(2, 6), Ran: g.Int(1, 5), Shrunk: g.Int(1, 5)), x =>
            {
                int ran = Math.Min(x.Ran, x.Length - 1), length = x.Length;
                var (cx, log) = Open((d, l) => d.WithAnimations("chain",
                    Enumerable.Range(0, length).Select(_ => new Animation(TimeSpan.FromMilliseconds(100))).ToArray(), (e, ix, v) => { l.Add((ix, v)); return e; }));
                using var _ = cx;
                for (int i = 0; i < ran; i++) cx.AdvanceClock(TimeSpan.FromMilliseconds(150));
                length = Math.Min(x.Shrunk, length);
                int before = log.Count;
                cx.App.RefreshWindows();
                cx.RunUntilParked();
                cx.AdvanceClock(TimeSpan.FromMilliseconds(30));
                Assert.True(log.Count > before, "the shrunk chain renders");
                Assert.True(log[^1].Ix < length, $"index {log[^1].Ix} past the shrunk chain of {length}");
            }, cases: 40));
    });
}
