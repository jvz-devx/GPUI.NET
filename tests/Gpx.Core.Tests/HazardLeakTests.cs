using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// R11 leak hunt: random open/subscribe/notify/release/close sequences must leave the app's registries at their baseline
// size, and released entity state and closed windows must become collectable.
static class HazardLeakTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("hazard/leak: registries return to baseline after random subscribe, notify, release and close cycles", () =>
            Prop.ForAll(g => g.List(1, 40, g => (Op: g.Int(0, 13), A: g.Int(0, 99), B: g.Int(0, 99))), RunCycle, cases: 60));
        // Challenge to "unlinking leaves no registry growth": the callbacks themselves subscribe, dispose (others and themselves),
        // notify, emit and release while delivery is in progress.
        tests.Test("hazard/leak: subscribe, dispose and release from inside callbacks leaves no registry growth and nothing fires after dispose", () =>
            Prop.ForAll(g => g.List(1, 30, g => (Op: g.Int(0, 9), A: g.Int(0, 99), B: g.Int(0, 99))), RunReentrant, cases: 80));
        tests.Test("hazard/leak: released entity state and closed windows become collectable", CollectReleased);
        // fix "R11-HAZ: Drop an OnReleaseIn callback, and its window, when the window closes"
        tests.Test("regress/leak: OnReleaseIn on a long-lived entity drops its callback and the window when the window closes", () =>
            Prop.ForAll(g => (Windows: g.Int(1, 8), Calls: g.Int(1, 3), KeepOpen: g.Int(0, 2)), input =>
            {
                using var test = TestAppContext.New();
                var model = test.New(() => new Counter());
                int fired = 0;
                var (open, closed) = ReleaseInChurn(test, model, input.Windows, input.Calls, input.KeepOpen, () => fired++);
                test.RunUntilParked();
                // The most recently closed window stays reachable until another window opens and closes (bounded, unrelated to
                // OnReleaseIn): a probe window takes that place so only the windows under test are checked.
                var probe = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(10))).Window;
                test.RunUntilParked();
                test.Update(_ => probe.Close());
                test.RunUntilParked();
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                Assert.Equal(0, closed.Count(weak => weak.IsAlive), "closed windows kept alive by OnReleaseIn");
                int retained = model.Slot.ReleaseCallbacks?.Count ?? 0;
                Assert.Equal(open.Count * input.Calls, retained, "release callbacks retained for closed windows");
                test.Update(app => model.Release(app));
                test.RunUntilParked();
                Assert.Equal(open.Count * input.Calls, fired, "callbacks run once for each window still open");
            }, cases: 30));
        // fix "R11-HAZ: Bound the standalone text line cache when no frames are drawn"
        tests.Test("regress/leak: shaping unique lines outside any frame keeps the line cache bounded and recent lines cached", () =>
            Prop.ForAll(g => (Lines: g.Int(1, 12_000), Size: g.Float(8, 40), Repeat: g.Int(1, 3)), input =>
            {
                var text = new TextSystem(new HeadlessTextSystem());
                TextRun[] runs = [new(1, new Font(Font.SystemUi), Rgba.Black)];
                for (int i = 0; i < input.Lines; i++)
                {
                    string line = "line " + i;
                    runs[0] = runs[0] with { Length = line.Length };
                    for (int r = 0; r < input.Repeat; r++) text.ShapeLine(line, input.Size, runs);
                }
                Assert.True(RetainedLines(text) <= 8192, $"{RetainedLines(text)} line layouts retained after {input.Lines} unique lines without a frame");
                string last = "line " + (input.Lines - 1);
                runs[0] = runs[0] with { Length = last.Length };
                long misses = text.CacheMisses;
                text.ShapeLine(last, input.Size, runs);
                Assert.Equal(misses, text.CacheMisses, "the most recent line is still cached");
            }, cases: 12));
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Cache retention probe reads private fields.")]
    static int RetainedLines(TextSystem text) => ((IDictionary)typeof(TextSystem).GetField("_current", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(text)!).Count +
        ((IDictionary)typeof(TextSystem).GetField("_previous", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(text)!).Count;

    sealed class Marker;

    static void RunCycle(List<(int Op, int A, int B)> ops)
    {
        using var test = TestAppContext.New();
        test.RunUntilParked();
        var core = test.App.Core;
        long baseline = Footprint(core, out string before);
        var entities = new List<Entity<Counter>>();
        var subs = new List<Subscription>();
        var windows = new List<Window>();
        Entity<Counter> Pick(int i) => entities[i % entities.Count];
        foreach (var (op, a, b) in ops)
        {
            test.Update(app =>
            {
                if (entities.Count == 0 || op == 0) { entities.Add(app.New(() => new Counter())); return; }
                var x = Pick(a); var y = Pick(b);
                switch (op)
                {
                    case 1 when !x.IsReleased:
                        entities.Add(x.Update(app, (_, cx) => cx.New(() => new Counter()))); break;
                    case 2 when !x.IsReleased && !y.IsReleased:
                        subs.Add(x.Update(app, (_, cx) => cx.Observe(y, (s, _, _) => s.Count++))); break;
                    case 3 when !x.IsReleased && !y.IsReleased:
                        subs.Add(x.Update(app, (_, cx) => cx.Subscribe<Counter, CountChanged>(y, (s, _, e, _) => s.Count += e.Value))); break;
                    case 4 when !x.IsReleased && !y.IsReleased:
                        subs.Add(x.Update(app, (_, cx) => cx.ObserveRelease(y, (s, _, _) => s.Count++))); break;
                    case 5 when !x.IsReleased:
                        x.Update(app, (_, cx) => cx.OnRelease((s, _) => s.Count++)); break;
                    case 6 when !y.IsReleased:
                        subs.Add(app.Observe(y, (_, _) => { })); subs.Add(app.Subscribe<Counter, CountChanged>(y, (_, _, _) => { })); break;
                    case 7:
                        subs.Add(app.ObserveGlobal<Marker>(_ => { })); subs.Add(app.OnWindowClosed((_, _) => { })); subs.Add(app.OnQuit(_ => { })); break;
                    case 8 when !x.IsReleased:
                        x.Update(app, (s, cx) => { s.Count++; cx.Notify(); cx.Emit(new CountChanged(1)); }); app.SetGlobal(new Marker()); break;
                    case 9 when subs.Count > 0:
                        subs[a % subs.Count].Dispose(); break;
                    case 10 when !x.IsReleased:
                        x.Release(app); break;
                    case 11:
                        var model = x;
                        windows.Add(app.OpenWindow(new WindowOptions(), (w, app) => app.New<FnView>(cx =>
                        {
                            if (!model.IsReleased) cx.Observe(model, (_, _, c) => c.Notify());
                            cx.ObserveWindowBounds(w, (_, _, _) => { });
                            cx.ObserveWindowActivation(w, (_, _, _) => { });
                            var focus = cx.FocusHandle();
                            focus.Focus(w);
                            return new FnView((_, _, _) => Ui.Div().Size(10).TrackFocus(focus));
                        })).Window);
                        break;
                    case 12 when windows.Count > 0:
                        var window = windows[a % windows.Count];
                        if (!window.IsClosed) window.Close();
                        break;
                    case 13 when !x.IsReleased && windows.Count > 0 && !windows[b % windows.Count].IsClosed:
                        var target = windows[b % windows.Count];
                        subs.Add(x.Update(app, (_, cx) => cx.ObserveWindowBounds(target, (_, _, _) => { })));
                        x.Update(app, (_, cx) => cx.OnReleaseIn(target, (_, _, _) => { }));
                        break;
                }
            });
            test.RunUntilParked();
        }
        test.Update(app =>
        {
            foreach (var sub in subs) sub.Dispose();
            foreach (var e in entities) if (!e.IsReleased) e.Release(app);
            foreach (var w in windows) if (!w.IsClosed) w.Close();
            app.RemoveGlobal<Marker>();
        });
        test.RunUntilParked();
        long after = Footprint(core, out string now);
        Assert.True(after == baseline, $"registries grew from {baseline} to {after}:\n before: {before}\n after:  {now}");
    }

    sealed class Reg { public Subscription? Sub; public bool Disposed; }

    static void RunReentrant(List<(int Op, int A, int B)> steps)
    {
        using var test = TestAppContext.New();
        test.RunUntilParked();
        long baseline = Footprint(test.App.Core, out string before);
        var entities = new List<Entity<Counter>>();
        var regs = new List<Reg>();
        int budget = 400, cursor = 0, late = 0;

        void Fire(Reg self, App app, Entity<Counter>? leased)
        {
            if (self.Disposed) late++;
            // Two actions per callback half the time, so effects queue up behind each other and a dispose can land between a
            // release and its queued release callbacks.
            for (int n = steps[cursor % steps.Count].B % 2 + 1; n > 0 && --budget > 0; n--) Act(steps[cursor++ % steps.Count], app, self, leased);
        }
        Reg Track(Func<Reg, Subscription> subscribe)
        {
            var reg = new Reg();
            regs.Add(reg);
            reg.Sub = subscribe(reg);
            return reg;
        }
        void Act((int Op, int A, int B) step, App app, Reg? self, Entity<Counter>? leased)
        {
            // A callback's context entity can be released under it (its owner was released by an earlier action); entity
            // creation through that context then throws by design, so the root app takes over.
            if (leased is { IsReleased: true }) app = test.App;
            var live = entities.Where(e => !e.IsReleased && e != leased).ToList();
            if (live.Count == 0 || step.Op == 0) { entities.Add(app.New(() => new Counter())); return; }
            var x = live[step.A % live.Count];
            var y = live[step.B % live.Count];
            switch (step.Op)
            {
                case 1: Track(r => x.Update(app, (_, cx) => cx.Observe(y, (_, _, c) => Fire(r, c, x)))); break;
                case 2: Track(r => x.Update(app, (_, cx) => cx.Subscribe<Counter, CountChanged>(y, (_, _, _, c) => Fire(r, c, x)))); break;
                case 3: Track(r => x.Update(app, (_, cx) => cx.ObserveRelease(y, (_, _, a) => Fire(r, a, x)))); break;
                case 4: Track(r => app.Observe(y, (_, a) => Fire(r, a, null))); break;
                case 5 when regs.Count > 0:
                    var victim = self is not null && step.A % 3 == 0 ? self : regs[step.A % regs.Count];
                    victim.Sub?.Dispose();
                    victim.Disposed = true;
                    break;
                case 6: y.Update(app, (st, cx) => { st.Count++; cx.Notify(); }); break;
                case 7: y.Update(app, (_, cx) => cx.Emit(new CountChanged(1))); break;
                case 8: y.Release(app); break;
                case 9: Track(r => app.ObserveRelease(y, (_, a) => Fire(r, a, null))); break;
            }
        }

        for (int round = 0; round < steps.Count; round++)
        {
            int at = round;
            test.Update(app => { Act(steps[at], app, null, null); Act(steps[(at * 7 + 3) % steps.Count], app, null, null); });
            test.RunUntilParked();
        }
        test.Update(app =>
        {
            foreach (var reg in regs) { reg.Sub?.Dispose(); reg.Disposed = true; }
            foreach (var e in entities) if (!e.IsReleased) e.Release(app);
        });
        test.RunUntilParked();
        Assert.Equal(0, late, "callbacks that ran after their subscription was disposed");
        long after = Footprint(test.App.Core, out string now);
        Assert.True(after == baseline, $"registries grew from {baseline} to {after}:\n before: {before}\n after:  {now}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (List<Window> Open, List<WeakReference> Closed) ReleaseInChurn(TestAppContext test, Entity<Counter> model, int windows, int calls, int keepOpen, Action fired)
    {
        var open = new List<Window>();
        var closed = new List<WeakReference>();
        for (int i = 0; i < windows; i++)
        {
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(10))).Window;
            test.Update(app => model.Update(app, (_, cx) => { for (int c = 0; c < calls; c++) cx.OnReleaseIn(window, (_, _, _) => fired()); }));
            test.RunUntilParked();
            if (i >= windows - keepOpen) { open.Add(window); continue; }
            test.Update(_ => window.Close());
            closed.Add(new WeakReference(window));
        }
        return (open, closed);
    }

    static void CollectReleased()
    {
        using var test = TestAppContext.New();
        var refs = Churn(test);
        test.RunUntilParked();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var alive = refs.Where(r => r.Weak.IsAlive).Select(r => r.Name).ToArray();
        Assert.True(alive.Length == 0, "still reachable after release/close: " + string.Join(", ", alive.Distinct()));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<(string Name, WeakReference Weak)> Churn(TestAppContext test)
    {
        var refs = new List<(string, WeakReference)>();
        var root = test.New(() => new Counter());
        var models = new List<Entity<Counter>>();
        for (int i = 0; i < 20; i++)
        {
            test.Update(app =>
            {
                var model = app.New(() => new Counter());
                models.Add(model);
                refs.Add(("entity state", new WeakReference(model.Read(app))));
                refs.Add(("entity handle", new WeakReference(model)));
                var sub = root.Update(app, (_, cx) => cx.Observe(model, (s, _, _) => s.Count++));
                root.Update(app, (_, cx) => cx.ObserveRelease(model, (s, _, _) => s.Count++));
                var window = app.OpenWindow(new WindowOptions(), (w, app) => app.New<FnView>(cx =>
                {
                    cx.Observe(model, (_, _, c) => c.Notify());
                    cx.ObserveWindowBounds(w, (_, _, _) => { });
                    var focus = cx.FocusHandle();
                    focus.Focus(w);
                    return new FnView((_, _, _) => Ui.Div().Size(10).TrackFocus(focus));
                })).Window;
                refs.Add(("window", new WeakReference(window)));
                refs.Add(("window view", new WeakReference(window.Root!.Entity)));
                model.Update(app, (s, cx) => { s.Count++; cx.Notify(); });
                if (i % 2 == 0) sub.Dispose();
            });
            test.RunUntilParked();
            test.Update(app =>
            {
                foreach (var w in app.Core.Windows.ToArray()) w.Close();
            });
            test.RunUntilParked();
            test.Update(app => models[^1].Release(app));
            test.RunUntilParked();
        }
        models.Clear();
        return refs;
    }

    // Sum of the element counts of every collection field on the app core (one level of nesting for dictionaries of lists).
    static long Footprint(AppCore owner, out string detail)
    {
        long total = 0;
        var parts = new List<string>();
        {
            foreach (var field in typeof(AppCore).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.GetValue(owner) is not ICollection collection || field.FieldType.IsArray) continue;
                long count = collection.Count;
                if (collection is IDictionary dictionary)
                    foreach (var value in dictionary.Values) if (value is ICollection inner) count += inner.Count;
                if (count != 0) parts.Add($"{field.Name}={count}");
                total += count;
            }
        }
        detail = string.Join(" ", parts);
        return total;
    }
}
