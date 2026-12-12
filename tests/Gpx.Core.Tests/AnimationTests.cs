namespace Gpx.Core.Tests;

// PARITY 2.12: with_animation / with_animations / easing / repeat / steps / max fps / reduce motion / spring.
static class AnimationTests
{
    static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
    static void Near(float expected, float actual, string what = "") => Assert.True(MathF.Abs(expected - actual) < 1e-4f, $"{what} expected {expected}, got {actual}");

    internal static (WindowHandle<FnView> Handle, List<(int Ix, float T)> Log) Mount(
        TestAppContext cx, Func<Div, List<(int, float)>, IIntoElement> build)
    {
        var log = new List<(int, float)>();
        var h = cx.OpenWindow((win, app) => app.New(() => new FnView((v, w, c) =>
            Ui.Div().SizeFull().Child(build(Ui.Div().Size(Units.Px(10)), log)))));
        return (h, log);
    }

    static void Animate(this TestRegistry tests, string name, Func<Animation, Animation> configure,
        Action<TestAppContext, WindowHandle<FnView>, List<(int Ix, float T)>> check, bool reduceMotion = false) =>
        tests.AppTest(name, new Size(200, 200), cx =>
        {
            cx.App.ReduceMotion = reduceMotion;
            var (h, log) = Mount(cx, (d, l) => d.WithAnimation("anim", configure(new Animation(Ms(1000))),
                (e, t) => { l.Add((0, t)); return e.Opacity(Math.Clamp(t, 0, 1)); }));
            check(cx, h, log);
        });

    public static void Register(TestRegistry t) => t.Group("animation", t =>
    {
        t.Animate("progress follows the virtual clock; frames stop when a one-shot animation ends", a => a, (cx, h, log) =>
        {
            Assert.Equal(1, log.Count); Near(0, log[^1].T, "mount");
            cx.RunUntilParked();
            Assert.Equal(1, log.Count, "no frame without the clock moving (RunUntilParked must not spin)");
            cx.AdvanceClock(Ms(100));
            Assert.Equal(2, log.Count, "one animation frame per clock step"); Near(0.1f, log[^1].T, "100ms");
            cx.AdvanceClock(Ms(400));
            Near(0.5f, log[^1].T, "500ms");
            cx.AdvanceClock(Ms(600));
            Near(1, log[^1].T, "end");
            int n = log.Count, req = cx.PlatformWindow(h.Window).AnimationFrameRequests;
            cx.AdvanceClock(Ms(1000));
            Assert.Equal(n, log.Count, "finished: no more renders");
            Assert.Equal(req, cx.PlatformWindow(h.Window).AnimationFrameRequests, "finished: no more frame requests");
        });

        t.Animate("repeat wraps; easing maps the value", a => a.Repeat().WithEasing(Easing.EaseInOut), (cx, h, log) =>
        {
            cx.AdvanceClock(Ms(1250));
            Near(Easing.EaseInOut(0.25f), log[^1].T, "1.25 cycles, eased");
            Near(0.125f, Easing.EaseInOut(0.25f), "ease-in-out(0.25)");
            cx.AdvanceClock(Ms(500));
            Near(Easing.EaseInOut(0.75f), log[^1].T, "1.75 cycles");
        });

        t.AppTest("a chain hands off to the next animation and reports its index", new Size(200, 200), cx =>
        {
            cx.App.ReduceMotion = false;
            var (h, log) = Mount(cx, (d, l) => d.WithAnimations("chain", [new Animation(Ms(1000)), new Animation(Ms(1000))], (e, ix, t) => { l.Add((ix, t)); return e; }));
            cx.AdvanceClock(Ms(1500));
            Assert.Equal((0, 1f), log[^1], "first animation ends at 1");
            cx.AdvanceClock(Ms(250));
            Assert.Equal(1, log[^1].Ix); Near(0.25f, log[^1].T, "second starts at the hand-off frame");
            cx.AdvanceClock(Ms(2000));
            Assert.Equal((1, 1f), log[^1]);
            int n = log.Count;
            cx.AdvanceClock(Ms(500));
            Assert.Equal(n, log.Count, "chain finished");
        });

        t.AppTest("synced repeats share the phase across elements mounted at different times", new Size(200, 200), cx =>
        {
            var first = new List<float>(); var second = new List<float>();
            bool showSecond = false;
            var h = cx.OpenWindow((win, app) => app.New(() => new FnView((v, w, c) =>
            {
                var root = Ui.Div().SizeFull().Child(Ui.Div().WithAnimation("a", new Animation(Ms(1000)).RepeatSynced(), (e, t) => { first.Add(t); return e; }));
                if (showSecond) root.Child(Ui.Div().WithAnimation("b", new Animation(Ms(1000)).RepeatSynced(), (e, t) => { second.Add(t); return e; }));
                return root;
            })));
            cx.AdvanceClock(Ms(250));
            showSecond = true; cx.App.RefreshWindows(); cx.RunUntilParked();
            Near(0.25f, second[0], "mounted a quarter through: shows the shared phase, not 0");
            cx.AdvanceClock(Ms(250));
            Near(0.5f, first[^1]); Near(first[^1], second[^1], "in step");
            cx.AdvanceClock(TimeSpan.FromDays(300) + Ms(250));
            Near(0.75f, first[^1], "phase survives months of uptime");
        });

        t.Animate("steps render only at step boundaries", a => a.WithSteps(4), (cx, h, log) =>
        {
            Assert.Equal(0, cx.PlatformWindow(h.Window).AnimationFrameRequests, "stepped: timers, not per-frame requests");
            cx.AdvanceClock(Ms(100));
            Assert.Equal(1, log.Count, "no render before the first step");
            cx.AdvanceClock(Ms(150));
            Assert.Equal(2, log.Count); Near(0.25f, log[^1].T);
            cx.AdvanceClock(Ms(800));
            Near(1f, log[^1].T, "one-shot steps end at 1");
        });

        t.Animate("max fps caps re-renders", a => a.WithMaxFps(10), (cx, h, log) =>
        {
            cx.AdvanceClock(Ms(50));
            Assert.Equal(1, log.Count, "less than 1/10 s since the last render");
            cx.AdvanceClock(Ms(50));
            Assert.Equal(2, log.Count); Near(0.1f, log[^1].T);
        });

        t.Animate("reduce motion renders one static frame (end state for one-shot) and requests none", a => a, (cx, h, log) =>
        {
            Assert.Equal(1, log.Count); Near(1f, log[0].T, "one-shot shows its end state");
            cx.AdvanceClock(Ms(500));
            Assert.Equal(1, log.Count);
            Assert.Equal(0, cx.PlatformWindow(h.Window).AnimationFrameRequests);
        }, reduceMotion: true);

        t.AppTest("spring moves toward a changed target, keeps velocity, settles exactly and stops", new Size(200, 200), cx =>
        {
            float target = 0;
            var values = new List<float>();
            var h = cx.OpenWindow((win, app) => app.New(() => new FnView((v, w, c) =>
                Ui.Div().SizeFull().Child(Ui.Div().WithSpring("s", new SpringAnimation(SpringConfig.Default).To(target), (e, x) => { values.Add(x); return e.W(Units.Px(x)); })))));
            Assert.Equal(0f, values[^1], "a new spring starts at its target");
            target = 100; cx.App.RefreshWindows(); cx.RunUntilParked();
            for (int i = 0; i < 5; i++) cx.AdvanceClock(Ms(16));
            float mid = values[^1];
            Assert.True(mid > 0 && mid < 100, "moving: " + mid);
            for (int i = 0; i < 200 && values[^1] != 100; i++) cx.AdvanceClock(Ms(16));
            Assert.Equal(100f, values[^1], "settles exactly on the target");
            int n = values.Count;
            cx.AdvanceClock(Ms(500));
            Assert.Equal(n, values.Count, "settled: no more frames");
        });

        t.Test("spring math: analytic step is frame-rate independent for all damping regimes", () =>
        {
            foreach (var cfg in new[] { new SpringConfig(100, 2, 1), SpringConfig.Default, new SpringConfig(100, 40, 1) })
            {
                var one = cfg.Step(new SpringState(0, 0), 1, 0.2f);
                var s = new SpringState(0, 0);
                for (int i = 0; i < 20; i++) s = cfg.Step(s, 1, 0.01f);
                Near(one.Position, s.Position, $"{cfg} position");
                Assert.True(MathF.Abs(one.Velocity - s.Velocity) < 1e-3f, $"{cfg} velocity {one.Velocity} vs {s.Velocity}");
                Assert.True(cfg.IsSettled(cfg.Step(new SpringState(0, 0), 1, 30), 1, 0.001f), $"{cfg} settles");
            }
            var under = new SpringConfig(100, 2, 1);
            float peak = 0; var st = new SpringState(0, 0);
            for (int i = 0; i < 100; i++) { st = under.Step(st, 1, 0.01f); peak = MathF.Max(peak, st.Position); }
            Assert.True(peak > 1.5f, "underdamped overshoots: " + peak);
        });
    });
}
