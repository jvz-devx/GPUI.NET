using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>Semantics of the allocation-free entity paths: the direct Update overloads, the reused Context, state-passing
/// observer/subscription/listener delivery and the pooled observer snapshots.</summary>
static class EntityHotPathTests
{
    public static void Register(TestRegistry t) => t.Group("entity hot path", t =>
    {
        t.Test("update overloads share the entity context and keep ownership", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter { Count = 1 });
            Context<Counter>? first = null;
            Entity<Counter>? child = null;
            cx.Update(app => e.Update(app, (c, ecx) => { c.Count++; first = ecx; child = ecx.New(() => new Counter()); }));
            var second = cx.Update(app => e.Update(app, (c, ecx) => { c.Count++; return ecx; }));
            Assert.Equal(3, cx.Read(e).Count);
            Assert.True(ReferenceEquals(e, second.Entity) && e.Id == second.EntityId, "the context belongs to the updated entity");
            Assert.True(ReferenceEquals(first, second), "updates of one entity reuse its context");
            cx.Update(app => e.Release(app));
            Assert.True(child!.IsReleased, "entities created through the context are owned by the entity");
        });

        t.Test("re-entrant update throws on every overload and leaves the entity usable", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
#pragma warning disable GPX1001 // deliberate re-entrant updates: the test checks the runtime guard that GPX1001 reports earlier
            Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => e.Update(app, (c, ecx) => e.Update(ecx, (_, _) => { }))));
            Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => e.Update(app, (c, ecx) => e.Update(ecx, (_, _) => 1))));
            Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => e.Update(app, (c, ecx) => ecx.Entity.Update(ecx, (_, _) => { }))));
#pragma warning restore GPX1001
            cx.Update(app => e.Update(app, (c, _) => c.Count = 7));
            Assert.Equal(7, cx.Read(e).Count);
            Assert.Equal(0, cx.App.Diagnostics.PendingEffects);
        });

        t.Test("released entity throws on every overload", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
            var weak = e.Downgrade();
            cx.Update(app => e.Release(app));
            Assert.Throws<EntityReleasedException>(() => cx.Update(app => e.Update(app, (_, _) => { })));
            Assert.Throws<EntityReleasedException>(() => cx.Update(app => e.Update(app, (_, _) => 1)));
            Assert.Throws<EntityReleasedException>(() => cx.Update(app => weak.Update(app, (_, _) => { })));
            Assert.False(cx.Update(app => weak.TryUpdate(app, (_, _) => { })));
        });

        t.Test("throwing update unwinds the lease and still flushes its effects", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.New(() => new Counter());
            var b = cx.New<Counter>(bcx => { bcx.Observe(a, (self, _, _) => self.Count++); return new Counter(); });
            var boom = new InvalidOperationException("boom");
            var thrown = Assert.Throws<InvalidOperationException>(() => cx.Update(app => a.Update(app, (c, acx) => { c.Count = 1; acx.Notify(); Raise(boom); })));
            Assert.True(ReferenceEquals(boom, thrown));
            Assert.Equal(1, cx.Read(b).Count, "the notify queued before the throw is delivered");
            Assert.Throws<InvalidOperationException>(() => cx.Update(app => a.Update(app, (c, _) => c.Count > 0 ? throw boom : 0)));
            Assert.Equal(1, cx.Read(a).Count, "readable: the lease was released");
            cx.Update(app => a.Update(app, (c, acx) => { c.Count = 2; acx.Notify(); }));
            Assert.Equal(2, cx.Read(b).Count);

            // An observer that throws: the error surfaces, the observer's own lease is released, later deliveries still run.
            var thrower = cx.New<Counter>(tcx => { tcx.Observe(a, (self, _, _) => { self.Count++; Raise(boom); }); return new Counter(); });
            Assert.Throws<InvalidOperationException>(() => cx.Update(app => a.Update(app, (_, acx) => acx.Notify())));
            Assert.Equal(1, cx.Read(thrower).Count);
            Assert.Equal(3, cx.Read(b).Count);
            cx.Update(app => thrower.Update(app, (s, _) => s.Count = 10));
            Assert.Equal(0, cx.App.Diagnostics.PendingEffects);
        });

        t.Test("nested observer notify chains run in FIFO order after the outermost update", () =>
        {
            using var cx = TestAppContext.New();
            var log = new List<string>();
            var a = cx.New(() => new Counter());
            var b = cx.New<Counter>(bcx =>
            {
                bcx.Observe(a, (self, ae, c1) => { log.Add("b sees a=" + ae.Read(c1).Count); self.Count++; c1.Notify(); });
                return new Counter();
            });
            var dee = cx.New(() => new Counter());
            var cee = cx.New<Counter>(ccx =>
            {
                ccx.Observe(b, (self, be, c2) => { log.Add("c sees b=" + be.Read(c2).Count); dee.Update(c2, (dd, dcx) => { dd.Count++; dcx.Notify(); }); });
                ccx.ObserveSelf((self, c2) => log.Add("c self"));
                return new Counter();
            });
            cx.New<Counter>(ecx => { ecx.Observe(dee, (self, de, c3) => log.Add("e sees d=" + de.Read(c3).Count)); return new Counter(); });
            cx.Update(app => a.Update(app, (s, acx) => { s.Count = 5; acx.Notify(); log.Add("a body"); }));
            Assert.SequenceEqual(["a body", "b sees a=5", "c sees b=1", "e sees d=1"], log);
            log.Clear();
            cx.Update(app => cee.Update(app, (_, ccx) => ccx.Notify()));
            Assert.SequenceEqual(["c self"], log);
        });

        t.Test("observers unsubscribed or added mid-notify follow snapshot semantics", () =>
        {
            foreach (int count in new[] { 1, 2, 10 })
            {
                using var cx = TestAppContext.New();
                var a = cx.New(() => new Counter());
                var calls = new int[count + 1];
                var subs = new Subscription[count];
                Subscription? late = null;
                for (int i = 0; i < count; i++)
                {
                    int index = i;
                    subs[i] = cx.Update(app => app.Observe(a, (_, app2) =>
                    {
                        calls[index]++;
                        if (index == 0 && count > 1) subs[1].Dispose();   // cancel a later observer mid-delivery
                        if (index == 0 && count == 1) subs[0].Dispose();  // cancel itself mid-delivery
                        if (index == 0 && late is null) late = app2.Observe(a, (_, _) => calls[count]++);
                    }));
                }
                cx.Update(app => a.Update(app, (_, acx) => acx.Notify()));
                Assert.Equal(1, calls[0], $"count={count}: first observer runs");
                if (count > 1) Assert.Equal(0, calls[1], $"count={count}: observer cancelled mid-delivery is skipped");
                for (int i = 2; i < count; i++) Assert.Equal(1, calls[i], $"count={count}: observer {i} runs once");
                Assert.Equal(0, calls[count], $"count={count}: observer added mid-delivery waits for the next notify");
                cx.Update(app => a.Update(app, (_, acx) => acx.Notify()));
                Assert.Equal(count == 1 ? 1 : 2, calls[0], $"count={count}: first observer after second notify");
                if (count > 1) Assert.Equal(0, calls[1]);
                Assert.Equal(1, calls[count], $"count={count}: late observer runs on the next notify");
            }
        });

        t.Test("events reach subscribers in order and skip released subscribers", () =>
        {
            using var cx = TestAppContext.New();
            var emitter = cx.New(() => new Counter());
            var got = new List<string>();
            Entity<Counter>? second = null;
            var first = cx.New<Counter>(fcx =>
            {
                fcx.Subscribe<Counter, CountChanged>(emitter, (self, em, ev, c) =>
                {
                    got.Add("first " + ev.Value);
                    if (ev.Value == 1) second!.Release(c);  // released mid-delivery: no further events
                });
                return new Counter();
            });
            second = cx.New<Counter>(scx => { scx.Subscribe<Counter, CountChanged>(emitter, (self, em, ev, c) => got.Add("second " + ev.Value)); return new Counter(); });
            var selfLog = new List<int>();
            var selfSub = cx.Update(app => emitter.Update(app, (_, ecx) => ecx.SubscribeSelf<CountChanged>((s, ev, c) => selfLog.Add(ev.Value))));
            cx.Update(app => emitter.Update(app, (_, ecx) => { ecx.Emit(new CountChanged(1)); ecx.Emit(new CountChanged(2)); }));
            Assert.SequenceEqual(["first 1", "first 2"], got);
            Assert.SequenceEqual([1, 2], selfLog);
            Assert.True(second.IsReleased);
            selfSub.Dispose();
        });

        t.Test("listener, DeferIn and OnNextFrame pass their arguments and stop after release", () =>
        {
            var (cx, handle) = H.Window((v, w, c) => Ui.Div());
            using var _ = cx;
            var window = handle.Window;
            Action<int, Window, App>? listener = null;
            var log = new List<string>();
            cx.Update(app => handle.RootView.Update(app, (v, c) =>
            {
                listener = c.Listener<int>((self, n, win, cc) => { self.Value += n; log.Add($"listener {n} {ReferenceEquals(win, window)}"); });
                c.DeferIn(window, (self, win, cc) => log.Add($"defer {ReferenceEquals(win, window)}"));
                c.OnNextFrame(window, (self, win, cc) => log.Add($"next frame {ReferenceEquals(win, window)}"));
            }));
            listener!(4, window, cx.App);
            Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => handle.RootView.Update(app, (_, _) => listener!(1, window, app))));
            window.Refresh();
            cx.RunUntilParked();
            Assert.Equal(4, handle.Read(cx.App).Value);
            Assert.SequenceEqual(["defer True", "listener 4 True", "next frame True"], log);
            window.Close();
            listener!(4, window, cx.App); // ignored after release
            Assert.Equal(3, log.Count);
        });

        t.Test("closed window retains no entities, windows or callback state", () =>
        {
            using var cx = TestAppContext.New();
            var model = cx.New(() => new Counter());
            var baseline = cx.App.Diagnostics;
            var (view, window, state) = OpenUseAndClose(cx, model);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(view.IsAlive, "view entity handle collected");
            Assert.False(state.IsAlive, "view state collected");
            Assert.False(window.IsAlive, "window collected");
            Assert.Equal(baseline, cx.App.Diagnostics, "app counters back to baseline");
            cx.Update(app => model.Update(app, (m, mcx) => { m.Count++; mcx.Notify(); mcx.Emit(new CountChanged(1)); }));
            Assert.Equal(baseline, cx.App.Diagnostics);
        });
    });

    /// <summary>Throws from a void call, so a lambda that always throws still binds to the synchronous Action overloads.</summary>
    static void Raise(Exception error) => throw error;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference View, WeakReference Window, WeakReference State) OpenUseAndClose(TestAppContext cx, Entity<Counter> model)
    {
        Action<int, Window, App>? listener = null;
        var handle = cx.Update(app => app.OpenWindow(new WindowOptions(), (win, a) => a.New<FnView>(c =>
        {
            c.Observe(model, (self, _, _) => self.Value++);
            c.ObserveIn(model, win, (self, _, _, _) => self.Value++);
            c.Subscribe<Counter, CountChanged>(model, (self, _, ev, _) => self.Value += ev.Value);
            c.SubscribeIn<Counter, CountChanged>(model, win, (self, _, ev, _, _) => self.Value += ev.Value);
            return new FnView((v, w, cc) => { listener = cc.Listener<int>((self, n, _, _) => self.Value += n); return Ui.Div(); });
        })));
        cx.RunUntilParked();
        for (int i = 0; i < 3; i++)
        {
            cx.Update(app => model.Update(app, (m, mcx) => { m.Count++; mcx.Notify(); mcx.Emit(new CountChanged(1)); }));
            cx.RunUntilParked();
        }
        listener!(3, handle.Window, cx.App);
        cx.Update(app => handle.RootView.Update(app, (v, c) =>
        {
            c.DeferIn(handle.Window, (self, _, _) => self.Value++);
            c.OnNextFrame(handle.Window, (self, _, _) => self.Value++);
        }));
        cx.RunUntilParked();
        Assert.True(handle.Read(cx.App).Value >= 15, "observers, subscriptions and the listener ran");
        var result = (new WeakReference(handle.RootView), new WeakReference(handle.Window), new WeakReference(handle.Read(cx.App)));
        handle.Window.Close();
        cx.RunUntilParked();
        return result;
    }
}
