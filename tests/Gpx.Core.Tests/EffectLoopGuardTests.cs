using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Analyzer catalog GPX2003: an observer that re-triggers its own source re-queues the effect that runs it, so FlushEffects
// never empties its queue and the UI thread spins. Each loop below is bounded at twice the depth limit so that without the
// guard the test fails on a missing exception (all deliveries run inside one Update call) instead of hanging.
static class EffectLoopGuardTests
{
    const int Bound = 2 * AppCore.MaxEffectDepth;

    sealed class Settings { public int Seen; }

    public static void Register(TestRegistry tests)
    {
        // Every kind runs (no random pick), so each enqueue path's check is exercised.
        tests.Test("guards/effect-loop: a self-retriggering observer, subscriber, global observer or defer throws instead of spinning", () =>
        {
            foreach (var kind in new[] { "observe-self", "observe-other", "mutual", "subscribe-self", "observe-global", "defer" })
            {
                using var cx = TestAppContext.New();
                int runs = 0;
                bool looping = true;
                var subscriptions = new List<Subscription>();
                Action start = SetUp(cx, kind, () => ++runs < Bound && looping, subscriptions);
                InvalidOperationException error;
                try { error = Assert.Throws<InvalidOperationException>(() => cx.Update(_ => start())); }
                catch (Exception failure) { throw new InvalidOperationException($"{kind}: {failure.Message}", failure); }
                Assert.True(error.Message.Contains("Fix:") && error.Message.Contains($"past {AppCore.MaxEffectDepth} steps"), error.Message);
                Assert.True(runs <= AppCore.MaxEffectDepth + 2, $"{kind}: {runs} runs");
                // The same source still works once it stops looping: the failed callback was skipped for that flush only and
                // the entity was not left marked as pending.
                looping = false;
                int before = runs;
                cx.Update(_ => start());
                Assert.Equal(before + 1, runs, $"{kind}: the callback runs once on the next trigger");
            }
        });

        tests.Test("guards/effect-loop: converging observer chains and wide notify batches never trip the depth limit", () =>
            Prop.ForAll(g => (Steps: g.Int(0, 200), Width: g.Int(1, 2000)), input =>
            {
                using var cx = TestAppContext.New();
                var source = cx.New(() => new Counter());
                var subscriptions = new List<Subscription>();
                // A self-observer that notifies until its state settles: Steps notifies in a chain.
                subscriptions.Add(cx.App.Observe(source, (e, app) => e.Update(app, (s, c) => { if (s.Count < input.Steps) { s.Count++; c.Notify(); } })));
                var wide = Enumerable.Range(0, input.Width).Select(_ => cx.New(() => new Counter())).ToList();
                int delivered = 0;
                foreach (var e in wide) subscriptions.Add(cx.App.Observe(e, (_, _) => delivered++));
                cx.Update(app =>
                {
                    source.Update(app, (_, c) => c.Notify());
                    foreach (var e in wide) e.Update(app, (_, c) => c.Notify());
                });
                Assert.Equal(input.Steps, source.Read(cx.App).Count);
                Assert.Equal(input.Width, delivered);
            }, cases: 40));
    }

    static Action SetUp(TestAppContext cx, string kind, Func<bool> again, List<Subscription> keep)
    {
        var app = cx.App;
        var a = cx.New(() => new Counter());
        var b = cx.New(() => new Counter());
        switch (kind)
        {
            case "observe-self":
                keep.Add(app.Observe(a, (e, ap) => { if (again()) e.Update(ap, (_, c) => c.Notify()); }));
                return () => a.Update(app, (_, c) => c.Notify());
            case "observe-other":
                // b observes a and notifies a (cx.Observe(store, (self, st, c) => st.Notify(c))).
                b.Update(app, (_, c) => keep.Add(c.Observe(a, (_, store, c2) => { if (again()) store.Update(c2, (_, sc) => sc.Notify()); })));
                return () => a.Update(app, (_, c) => c.Notify());
            case "mutual":
                keep.Add(app.Observe(a, (_, ap) => { if (again()) b.Update(ap, (_, c) => c.Notify()); }));
                keep.Add(app.Observe(b, (_, ap) => { if (again()) a.Update(ap, (_, c) => c.Notify()); }));
                return () => a.Update(app, (_, c) => c.Notify());
            case "subscribe-self":
                a.Update(app, (_, c) => keep.Add(c.SubscribeSelf<CountChanged>((_, e, c2) => { if (again()) c2.Emit(e); })));
                return () => a.Update(app, (_, c) => c.Emit(new CountChanged(0)));
            case "observe-global":
                app.SetGlobal(new Settings());
                keep.Add(app.ObserveGlobal<Settings>(ap => { if (again()) ap.UpdateGlobal<Settings>((s, _) => s.Seen++); }));
                return () => app.UpdateGlobal<Settings>((s, _) => s.Seen++);
            default:
                Action<App>? step = null;
                step = ap => { if (again()) ap.Defer(step!); };
                return () => app.Defer(step);
        }
    }
}
