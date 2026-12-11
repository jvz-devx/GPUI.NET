using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX2003: an observer or subscriber that unconditionally re-triggers its own source. The evidence tests run the real effect
/// loop headless with a bounded callback (it stops re-triggering after <see cref="Limit"/> runs): the loop keeps delivering inside one
/// update for as long as the callback re-triggers, so an unconditional one never returns. A real hang is not run.</summary>
public static class Gpx2003Tests
{
    const int Limit = 1000;

    sealed record Ping(int N);
    sealed class Box : IEventEmitter<Ping> { public int Runs; }
    sealed class Setting { public int Runs; }

    public static void Register(TestRegistry t) => t.Group("GPX2003", t =>
    {
        t.Group("evidence", t =>
        {
            t.Test("an ObserveSelf callback that notifies runs again in the same flush for as long as it notifies", () =>
            {
                using var test = TestAppContext.New();
                var box = test.New<Box>(_ => new Box());
                test.Update(app => box.Update(app, (_, cx) => cx.ObserveSelf((self, c) => { if (++self.Runs < Limit) c.Notify(); })));
                test.Update(app => box.Notify(app));
                Assert.Equal(Limit, test.Read(box).Runs, "observer runs inside one Update");
            });

            t.Test("an unconditional notify runs until the effect-depth guard, which throws InvalidOperationException with a Fix: line", () =>
            {
                using var test = TestAppContext.New();
                var box = test.New<Box>(_ => new Box());
                test.Update(app => box.Update(app, (_, cx) => cx.ObserveSelf((self, c) => { self.Runs++; c.Notify(); })));
                var error = Assert.Throws<InvalidOperationException>(() => test.Update(app => box.Notify(app)));
                Assert.True(error.Message.Contains("Fix:", StringComparison.Ordinal), error.Message);
                Assert.Equal(10_001, test.Read(box).Runs, "observer runs before the guard throws");
            });

            t.Test("an observer that disposes its own subscription before it notifies runs once", () =>
            {
                using var test = TestAppContext.New();
                var box = test.New<Box>(_ => new Box());
                test.Update(app => box.Update(app, (_, cx) =>
                {
                    Subscription? once = null;
                    once = cx.ObserveSelf((self, c) => { once!.Dispose(); self.Runs++; c.Notify(); });
                }));
                test.Update(app => box.Notify(app));
                test.Update(app => box.Notify(app));
                Assert.Equal(1, test.Read(box).Runs, "one-shot observer runs");
            });

            t.Test("a SubscribeSelf handler or an ObserveGlobal callback that disposes its own subscription before it re-triggers runs once", () =>
            {
                using var test = TestAppContext.New();
                var box = test.New<Box>(_ => new Box());
                var setting = new Setting();
                test.Update(app => box.Update(app, (_, cx) =>
                {
                    Subscription? once = null;
                    once = cx.SubscribeSelf<Ping>((self, e, c) => { once!.Dispose(); self.Runs++; c.Emit(e); });
                }));
                test.Update(app =>
                {
                    app.SetGlobal(setting);
                    Subscription? once = null;
                    once = app.ObserveGlobal<Setting>(a => { once!.Dispose(); setting.Runs++; a.UpdateGlobal<Setting>((_, _) => { }); });
                });
                test.Update(app => box.Update(app, (_, cx) => cx.Emit(new Ping(0))));
                test.Update(app => app.UpdateGlobal<Setting>((_, _) => { }));
                test.Update(app => app.UpdateGlobal<Setting>((_, _) => { }));
                Assert.Equal(1, test.Read(box).Runs, "one-shot handler runs");
                Assert.Equal(1, setting.Runs, "one-shot global observer runs");
            });

            t.Test("a SubscribeSelf handler that emits the event it handles runs again in the same flush for as long as it emits", () =>
            {
                using var test = TestAppContext.New();
                var box = test.New<Box>(_ => new Box());
                test.Update(app => box.Update(app, (_, cx) => cx.SubscribeSelf<Ping>((self, e, c) => { if (++self.Runs < Limit) c.Emit(e); })));
                test.Update(app => box.Update(app, (_, cx) => cx.Emit(new Ping(0))));
                Assert.Equal(Limit, test.Read(box).Runs, "handler runs inside one Update");
            });

            t.Test("an ObserveGlobal callback that updates its global runs again in the same flush for as long as it updates", () =>
            {
                using var test = TestAppContext.New();
                var setting = new Setting();
                test.Update(app =>
                {
                    app.SetGlobal(setting);
                    app.ObserveGlobal<Setting>(a => { if (++setting.Runs < Limit) a.UpdateGlobal<Setting>((_, _) => { }); });
                });
                test.Update(app => app.UpdateGlobal<Setting>((_, _) => { }));
                Assert.Equal(Limit, setting.Runs, "observer runs inside one Update");
            });

            t.Test("a theme observer that toggles the theme runs again for as long as it toggles; SetTheme of the active theme stops", () =>
            {
                using var test = TestAppContext.New();
                int toggles = 0, sets = 0;
                Subscription? toggle = null;
                test.Update(app =>
                {
                    app.SetTheme(Theme.Light);
                    toggle = app.ObserveTheme((_, a) => { if (++toggles < Limit) a.ToggleTheme(); });
                });
                test.Update(app => app.SetTheme(Theme.Dark));
                test.Update(app => { toggle!.Dispose(); app.SetTheme(Theme.Light); });
                test.Update(app => app.ObserveTheme((_, a) => { sets++; a.SetTheme(Theme.Light); }));
                test.Update(app => app.SetTheme(Theme.Dark));
                Assert.Equal(Limit, toggles, "toggling observer runs");
                Assert.Equal(2, sets, "SetTheme(active theme) does not notify again");
            });
        });

        t.Test("notify of the observed entity, emit to itself and set or update of the observed global are reported", () => Verify.Diagnostics("""
            using Gpx;
            using Gpx.Styling;

            sealed class Ping { }
            sealed class Store : IEventEmitter<Ping> { public int Value; }
            sealed class Settings { public int Seen; }
            sealed class Me : IEventEmitter<Ping>, IEventEmitter<string> { }

            static class Probe
            {
                public static void Check(Entity<Me> me, Entity<Store> store, App app)
                {
                    me.Update(app, (s, cx) =>
                    {
                        cx.ObserveSelf((self, c) => {|GPX2003:c.Notify()|});
                        cx.ObserveSelf((self, c) => { {|GPX2003:cx.Notify()|}; });
                        cx.ObserveSelf((self, c) => {|GPX2003:c.Entity.Notify(c)|});
                        cx.ObserveSelf((self, c) => {|GPX2003:c.Notify(c.EntityId)|});
                        cx.Observe(store, (self, st, c) => {|GPX2003:st.Notify(c)|});
                        cx.Observe(store, (self, st, c) => {|GPX2003:store.Notify(c)|});
                        cx.Observe(store, (self, st, c) => {|GPX2003:c.Notify(st.Id)|});
                        cx.Observe(cx.Entity, (self, e, c) => {|GPX2003:c.Notify()|});
                        cx.SubscribeSelf<Ping>((self, e, c) => {|GPX2003:c.Emit(e)|});
                        cx.SubscribeSelf<Ping>((self, e, c) => { s.ToString(); {|GPX2003:c.Emit(new Ping())|}; });
                        cx.Subscribe<Me, Ping>(cx.Entity, (self, em, e, c) => {|GPX2003:c.Emit(e)|});
                    });
                    app.Observe(store, (st, a) => {|GPX2003:st.Notify(a)|});
                    app.ObserveGlobal<Settings>(a => {|GPX2003:a.UpdateGlobal<Settings>((g, _) => g.Seen++)|});
                    app.ObserveGlobal<Settings>(a => { try { {|GPX2003:a.SetGlobal(new Settings())|}; } finally { } });
                    app.ObserveGlobal<ActiveTheme>(a => {|GPX2003:a.ToggleTheme()|});
                    app.ObserveTheme((theme, a) => {|GPX2003:a.ToggleTheme()|});
                }
            }
            """));

        t.Test("notifying the observer, conditional re-triggers, other entities, other events and terminating global calls are not reported", () => Verify.Diagnostics("""
            using Gpx;
            using Gpx.Styling;

            sealed class Ping { }
            sealed class Store : IEventEmitter<Ping> { public int Value; }
            public sealed class Settings { public int Seen; }
            sealed class Other { }
            sealed class Me : IEventEmitter<Ping>, IEventEmitter<string> { public bool Dirty; }

            static class Probe
            {
                public static void Check(Entity<Me> me, Entity<Store> store, Entity<Store> other, App app)
                {
                    me.Update(app, (s, cx) =>
                    {
                        cx.Observe(store, (self, st, c) => c.Notify());
                        cx.Observe(store, (self, _, cx) => cx.Notify());
                        cx.Observe(store, (self, st, c) => other.Notify(c));
                        cx.ObserveSelf((self, c) => { if (self.Dirty) c.Notify(); });
                        cx.ObserveSelf((self, c) => { if (!self.Dirty) return; c.Notify(); });
                        cx.ObserveSelf((self, c) => { self.Dirty = false; other.Notify(c); });
                        cx.ObserveSelf((self, c) => { void Later() => c.Notify(); });
                        cx.ObserveSelf((self, c) => c.Spawn(async (weak, a) => { await Task.Yield(); weak.Update(a, (_, c2) => c2.Notify()); }));
                        cx.SubscribeSelf<Ping>((self, e, c) => c.Emit("text"));
                        cx.Subscribe<Store, Ping>(store, (self, em, e, c) => c.Emit(e));
                        cx.SubscribeSelf<Ping>((self, e, c) => _ = self.Dirty && Emit(c, e));
                    });
                    app.Observe(store, (st, a) => other.Notify(a));
                    app.ObserveGlobal<Settings>(a => a.SetTheme(Theme.Dark));
                    app.ObserveTheme((t, a) => a.SetTheme(Theme.Dark));
                    app.ObserveGlobal<Settings>(a => a.RemoveGlobal<Settings>());
                    app.ObserveGlobal<Settings>(a => a.SetGlobal(new Other()));
                    app.ObserveGlobal<Settings>(a => { if (a.Global<Settings>().Seen < 3) a.UpdateGlobal<Settings>((g, _) => g.Seen++); });
                    app.ObserveGlobal<Settings>(a => a.ToggleTheme());
                }

                static bool Emit(Context<Me> c, Ping e) { c.Emit(e); return true; }
            }
            """));

        t.Test("one-shot observers that dispose their own subscription are not reported; disposing another subscription is", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Ping { }
            sealed class Me : IEventEmitter<Ping> { }

            sealed class Probe
            {
                Subscription? _once;

                public void Check(Entity<Me> me, App app, Subscription other)
                {
                    me.Update(app, (s, cx) =>
                    {
                        Subscription? once = null;
                        once = cx.ObserveSelf((self, c) => { once!.Dispose(); c.Notify(); });
                        Subscription? later = null;
                        later = cx.ObserveSelf((self, c) => { c.Notify(); later?.Dispose(); });
                        _once = cx.SubscribeSelf<Ping>((self, e, c) => { _once!.Dispose(); c.Emit(e); });
                        Subscription? wrong = null;
                        wrong = cx.ObserveSelf((self, c) => { other.Dispose(); {|GPX2003:c.Notify()|}; });
                        var kept = cx.ObserveSelf((self, c) => {|GPX2003:c.Notify()|});
                    });
                }
            }
            """));

        t.Test("adversarial renames: the report survives renamed parameters, entities and globals", () => Rename.ForAll("""
            using Gpx;

            public sealed class $G$ { public int Seen; }
            sealed class $V$ { }

            static class Probe
            {
                public static void Check(Entity<$V$> $entity$, App $app$)
                {
                    $entity$.Update($app$, ($s$, $cx$) => $cx$.ObserveSelf(($self$, $c$) => {|GPX2003:$c$.Notify()|}));
                    $app$.Observe($entity$, ($e$, $a$) => { {|GPX2003:$entity$.Notify($a$)|}; });
                    $app$.ObserveGlobal<$G$>($a$ => {|GPX2003:$a$.UpdateGlobal<$G$>(($g$, _) => $g$.Seen++)|});
                }
            }
            """));

        t.Test("no fix is offered", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class Me { }

            static class Probe
            {
                public static void Check(Entity<Me> me, App app) => me.Update(app, (s, cx) => cx.ObserveSelf((self, c) => {|GPX2003:c.Notify()|}));
            }
            """));

        // Break-it: five misuse variants. Marked ones are caught; the others are documented gaps (docs/ANALYZERS.md#gpx2003).
        t.Test("break-it: a notify in try and through cx.Entity are caught; helpers, mutual observers and stored callbacks are gaps", () => Verify.Diagnostics("""
            using System;
            using Gpx;

            sealed class A { }
            sealed class B { }
            sealed class View
            {
                public View(Context<View> cx, Entity<A> a, Entity<B> b, App app)
                {
                    cx.ObserveSelf((self, c) => { try { {|GPX2003:c.Notify()|}; } finally { } });
                    cx.ObserveSelf((self, c) => {|GPX2003:c.Entity.Notify(c)|});
                    cx.ObserveSelf((self, c) => self.Bump(c));
                    a.Update(app, (_, ca) => ca.Observe(b, (s, e, c) => c.Notify()));
                    b.Update(app, (_, cb) => cb.Observe(a, (s, e, c) => c.Notify()));
                    Action<View, Context<View>> stored = (self, c) => c.Notify();
                    cx.ObserveSelf(stored);
                }
                void Bump(Context<View> c) => c.Notify();
            }
            """));
    });
}
