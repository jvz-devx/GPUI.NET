using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Seeded regression properties for the app core: executor, Spawn, entities, subscriptions, lifecycle and quit.
// Each property fails when the fix named above it is reverted (see the ledger for the exact T1 mutation).
static class RegressAppPropertyTests
{
    const string WrongThread = "was called from thread";
    static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(3);

    public static void Register(TestRegistry tests)
    {
        // ---------------- Spawn: retention ----------------

        // fix 34b781c: a WeakEntity held its Entity strongly, so a live weak handle kept the quit app (slot -> core) reachable
        tests.Test("regress/weak entity: weak handles never keep a quit app alive", () => Prop.ForAll(
            g => (Count: g.Int(1, 4), Release: g.Int(0, 15), Owned: g.Bool()),
            input =>
            {
                var (app, weak, ids) = CreateWeakAndQuit(input.Count, input.Release, input.Owned);
                Collect();
                Assert.False(app.IsAlive, "weak entity handles retained the quit app");
                for (int i = 0; i < weak.Count; i++)
                {
                    Assert.Null(weak[i].Upgrade(), $"weak handle {i} upgraded after quit");
                    Assert.Equal(ids[i], weak[i].Id, $"weak handle {i} lost its id");
                }
                GC.KeepAlive(weak);
            }, cases: 20));

        // fix 1b7a2d3: awaiting a foreign task captured the SpawnScope as SynchronizationContext, so the pending task kept the quit app alive
        tests.Test("regress/spawn retention: pending foreign tasks never keep a quit app alive", () => Prop.ForAll(
            g => g.List(1, 4, g => (Entity: g.Bool(), Generic: g.Bool())),
            plan =>
            {
                var (app, pending, tasks) = StartForeignAndQuit(plan);
                for (int i = 0; i < tasks.Count; i++) Assert.True(tasks[i].IsCanceled, $"spawn {i} was not cancelled by quit");
                Collect();
                Assert.False(app.IsAlive, "a pending foreign task retained the quit app");
                foreach (var tcs in pending) tcs.SetResult(1);
            }, cases: 20));

        // fix 7565f22: completed spawns stayed registered on the scope token, so the app scope retained every finished task and result
        tests.Test("regress/spawn retention: finished spawns are collectible while their scope lives", () => Prop.ForAll(
            g => g.List(1, 6, g => g.Int(0, 4)),
            kinds =>
            {
                using var cx = TestAppContext.New();
                cx.FailOnSpawnFault = false;
                var pending = cx.App.Spawn(_ => new TaskCompletionSource().Task);
                var references = FinishSpawns(cx, kinds);
                Collect();
                for (int i = 0; i < references.Count; i++)
                    Assert.False(references[i].IsAlive, $"finished spawn {i} (kind {kinds[i]}) or its result is retained by the app scope");
                Assert.False(pending.IsCompleted);
                cx.Quit();
                Assert.True(pending.IsCanceled);
            }, cases: 15));

        // comment AppCore.cs:669 ("cleared: the pool must not keep callbacks alive"): a pooled observer snapshot returned uncleared
        // keeps disposed subscription entries reachable from the shared ArrayPool
        tests.Test("regress/subscription retention: notify snapshots do not keep disposed entries alive", () => Prop.ForAll(
            g => (Observers: g.Int(2, 8), Notifies: g.Int(1, 3)),
            input =>
            {
                using var cx = TestAppContext.New();
                var entity = cx.New(() => new Counter());
                var entries = NotifyAndDispose(cx, entity, input.Observers, input.Notifies);
                Collect();
                for (int i = 0; i < entries.Count; i++) Assert.False(entries[i].IsAlive, $"disposed subscription entry {i} is still reachable");
            }, cases: 15));

        // ---------------- Spawn: cancellation and unwinding ----------------

        // fix f01fb72: Gpx timers and background waits ignored the Spawn scope, so release or quit left their finally blocks unrun
        // fix eb4ed5b: cancellation cleanup posted during quit ran only on a later pump, after Quit had returned
        tests.Test("regress/spawn cancellation: release and quit unwind cooperative waits through finally", () => Prop.ForAll(
            g => (Plan: g.List(1, 4, g => (Entity: g.Bool(), Timer: g.Bool())), Quit: g.Bool()),
            input =>
            {
                using var cx = TestAppContext.New(seed: 7);
                var never = new TaskCompletionSource<int>();
                var probes = new List<WaitProbe>();
                var tasks = new List<Task>();
                var owners = new List<Entity<Counter>?>();
                foreach (var (entityScoped, timer) in input.Plan)
                {
                    var probe = new WaitProbe();
                    probes.Add(probe);
                    if (entityScoped)
                    {
                        var owner = cx.New(() => new Counter());
                        owners.Add(owner);
                        tasks.Add(owner.Update(cx.App, (_, c) => c.Spawn((_, app) => Wait(app, timer, probe, never))));
                    }
                    else
                    {
                        owners.Add(null);
                        tasks.Add(cx.App.Spawn(app => Wait(app, timer, probe, never)));
                    }
                }
                cx.RunUntilParked();
                if (input.Quit)
                {
                    cx.Quit();
                    for (int i = 0; i < tasks.Count; i++)
                    {
                        Assert.Equal(1, probes[i].Finally, $"spawn {i}: cleanup ran before Quit returned");
                        Assert.True(tasks[i].IsCanceled, $"spawn {i}: quit did not cancel the task");
                        Assert.False(probes[i].Resumed, $"spawn {i}: the wait resumed normally after quit");
                    }
                }
                else
                {
                    foreach (var owner in owners) owner?.Release(cx.App);
                    cx.RunUntilParked();
                    for (int i = 0; i < tasks.Count; i++)
                    {
                        bool cancelled = owners[i] is not null;
                        Assert.Equal(cancelled ? 1 : 0, probes[i].Finally, $"spawn {i}: finally did not run exactly once after its owner was released");
                        Assert.Equal(cancelled, tasks[i].IsCanceled, $"spawn {i}: cancellation state");
                        Assert.False(probes[i].Resumed, $"spawn {i}: the wait resumed normally");
                    }
                }
                never.TrySetResult(0);
            }, cases: 60));

        // fix ca1a82d: a context first used after its entity was released created a live scope, so late spawns ran
        tests.Test("regress/spawn cancellation: a scope first used after release is cancelled and runs nothing", () => Prop.ForAll(
            g => (Spawn: g.Bool(), ReleaseFirst: g.Bool()),
            input =>
            {
                using var harness = TestAppContext.New();
                Context<Counter>? captured = null;
                var entity = harness.New<Counter>(context => { captured = context; return new Counter(); });
                if (input.ReleaseFirst) entity.Release(harness.App);
                int started = 0;
                var task = input.Spawn ? captured!.Spawn((_, _) => { started++; return Task.CompletedTask; }) : null;
                var token = captured!.SpawnToken;
                if (!input.ReleaseFirst) entity.Release(harness.App);
                harness.RunUntilParked();
                Assert.True(token.IsCancellationRequested, "the scope token is cancelled");
                Assert.Equal(0, started, "spawns started");
                if (task is not null) Assert.True(task.IsCanceled, "the spawn task is cancelled");
            }, cases: 20));

        // fix 2ef05fa: a cancelled scope ran every later post inline (foreign continuations, cleanup loops) instead of only the
        // cleanup woken by the cancelling thread
        // comment Executor.cs Timer/Run remarks ("Calls from an already-cancelled Spawn return a task that does not resume the caller"):
        // a cancelled-scope Timer returned Task.FromCanceled, so a retry loop spun instead of parking
        tests.Test("regress/spawn cancellation: a cancelled scope drops foreign continuations and parks retry loops", () => Prop.ForAll(
            g => (Scenario: g.Pick("foreign", "cleanup-yields", "retry-loop"), Entity: g.Bool(), Limit: g.Int(2, 32), Quit: g.Bool()),
            input =>
            {
                using var cx = TestAppContext.New();
                var owner = cx.New(() => new Counter());
                Task Start(Func<App, Task> body) => input.Entity
                    ? owner.Update(cx.App, (_, c) => c.Spawn((_, app) => body(app)))
                    : cx.App.Spawn(body);
                void Cancel() { if (input.Quit || !input.Entity) cx.Quit(); else owner.Release(cx.App); }
                switch (input.Scenario)
                {
                    case "foreign":
                    {
                        var gate = new TaskCompletionSource();
                        int iterations = 0;
                        var task = Start(async _ =>
                        {
                            await gate.Task;
                            while (iterations < input.Limit) { iterations++; await Task.Yield(); }
                        });
                        cx.RunUntilParked();
                        Cancel();
                        gate.SetResult();
                        if (!cx.Platform.IsQuit) cx.RunUntilParked();
                        else cx.Platform.RunUntilParked();
                        Assert.True(task.IsCanceled, "foreign: task not cancelled");
                        Assert.Equal(0, iterations, "foreign: a continuation woken after cancellation ran");
                        break;
                    }
                    case "cleanup-yields":
                    {
                        int cleanups = 0, yields = 0;
                        var task = Start(async app =>
                        {
                            try { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }
                            finally
                            {
                                cleanups++;
                                while (yields < input.Limit) { yields++; await Task.Yield(); }
                            }
                        });
                        cx.RunUntilParked();
                        Cancel();
                        if (!cx.Platform.IsQuit) cx.RunUntilParked();
                        else cx.Platform.RunUntilParked();
                        Assert.True(task.IsCanceled, "cleanup-yields: task not cancelled");
                        Assert.Equal(1, cleanups, "cleanup-yields: finally did not run once");
                        Assert.Equal(1, yields, "cleanup-yields: cleanup continued past its first yield after cancellation");
                        break;
                    }
                    default:
                    {
                        int iterations = 0, cancellations = 0;
                        var task = Start(async app =>
                        {
                            while (iterations < 64 * input.Limit)
                            {
                                iterations++;
                                try { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }
                                catch (Exception) { cancellations++; }
                            }
                        });
                        cx.AdvanceClock(TimeSpan.FromSeconds(input.Limit % 4));
                        int before = iterations;
                        Cancel();
                        if (!cx.Platform.IsQuit) cx.RunUntilParked();
                        else cx.Platform.RunUntilParked();
                        Assert.True(task.IsCanceled, "retry-loop: task not cancelled");
                        Assert.Equal(1, cancellations, "retry-loop: the loop kept retrying after cancellation");
                        Assert.Equal(before + 1, iterations, "retry-loop: iterations after cancellation");
                        break;
                    }
                }
            }, cases: 90));

        // ---------------- Spawn: completion within the pump ----------------

        // fix c2ca634: Spawn completed its task through a thread-pool continuation, so a spawn returning a timer task directly
        // could still be pending when AdvanceClock returned
        tests.Test("regress/spawn pump: spawns returning timer tasks complete within AdvanceClock", () => Prop.ForAll(
            g => g.List(1, 5, g => g.Int(1, 50)),
            delays =>
            {
                using var cx = TestAppContext.New();
                var tasks = delays.Select(d => cx.App.Spawn(app => app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(d)))).ToList();
                cx.AdvanceClock(TimeSpan.FromMilliseconds(delays.Max()));
                for (int i = 0; i < tasks.Count; i++)
                    Assert.True(tasks[i].IsCompletedSuccessfully, $"spawn {i} ({delays[i]} ms) still {tasks[i].Status} after AdvanceClock");
            }, cases: 60));

        // fix 31555dd: Timer completed through WaitAsync on the thread pool, so chained timers missed their deadlines inside one AdvanceClock
        tests.Test("regress/spawn pump: chained timers resume at each deadline within one AdvanceClock", () => Prop.ForAll(
            g => (Delays: g.List(1, 4, g => g.Int(1, 40)), Extra: g.Int(0, 20), Entity: g.Bool()),
            input =>
            {
                using var cx = TestAppContext.New();
                var owner = cx.New(() => new Counter());
                var seen = new List<TimeSpan>();
                var start = cx.Dispatcher.Now;
                async Task Chain(App app)
                {
                    foreach (var d in input.Delays)
                    {
                        await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(d));
                        seen.Add(cx.Dispatcher.Now - start);
                    }
                }
                var task = input.Entity ? owner.Update(cx.App, (_, c) => c.Spawn((_, app) => Chain(app))) : cx.App.Spawn(Chain);
                cx.RunUntilParked();
                int total = input.Delays.Sum();
                cx.AdvanceClock(TimeSpan.FromMilliseconds(total + input.Extra));
                var expected = new List<TimeSpan>();
                int sum = 0;
                foreach (var d in input.Delays) expected.Add(TimeSpan.FromMilliseconds(sum += d));
                Assert.SequenceEqual(expected, seen, "timer deadlines");
                Assert.True(task.IsCompletedSuccessfully, $"chain still {task.Status}");
            }, cases: 60));

        // fix 03b7ab6: an async lambda passed to BackgroundExecutor.Run bound to Run<Task>(Func<Task>), so awaiting it returned at the
        // lambda's first await instead of when its work finished
        tests.Test("regress/background: awaiting Run(async work) resumes after the work finishes", () => Prop.ForAll(
            g => (Seeded: g.Bool(), Yields: g.Int(1, 5), Nested: g.Bool()),
            input =>
            {
                using var cx = TestAppContext.New(seed: input.Seeded ? 5 : null);
                bool done = false, doneAtResume = false;
                var task = cx.App.Spawn(async app =>
                {
                    await app.BackgroundExecutor.Run(async () =>
                    {
                        for (int i = 0; i < input.Yields; i++) await Task.Yield();
                        if (input.Nested) await app.BackgroundExecutor.Run(() => 1);
                        done = true;
                    });
                    doneAtResume = Volatile.Read(ref done);
                });
                cx.RunUntilParked();
                Assert.True(task.IsCompletedSuccessfully, $"spawn {task.Status}");
                Assert.True(doneAtResume, "awaiting Run(Func<Task>) resumed before the async work finished");
            }, cases: 60));

        // ---------------- Spawn: faults and diagnostics ----------------

        // fix 788021b: faults of fire-and-forget spawns were never reported
        // fix ae13e02: awaited or handled spawn faults were reported too (only unobserved ones must be)
        tests.Test("regress/spawn faults: exactly the unobserved faults are reported, once each", () => Prop.ForAll(
            g => g.List(1, 6, g => (Kind: g.Pick("abandoned", "handled", "observed", "success", "awaited-unhandled"), Generic: g.Bool())),
            plan =>
            {
                using var cx = TestAppContext.New();
                cx.FailOnSpawnFault = false;
                var failures = new List<Exception>();
                var reports = new List<Exception>();
                var previous = CallbackDiagnostics.OnCallbackException;
                try
                {
                    CallbackDiagnostics.OnCallbackException = error => { lock (reports) reports.Add(error); };
                    StartFaults(cx, plan, failures);
                    cx.ReportUnobservedSpawnFaults();
                    cx.ReportUnobservedSpawnFaults();
                }
                finally { CallbackDiagnostics.OnCallbackException = previous; }
                for (int i = 0; i < plan.Count; i++)
                {
                    int count;
                    lock (reports) count = reports.Count(r => ReferenceEquals(r, failures[i]));
                    int expected = plan[i].Kind is "abandoned" or "awaited-unhandled" ? 1 : 0;
                    Assert.Equal(expected, count, $"spawn {i} ({plan[i].Kind}) report count");
                }
            }, cases: 12));

        // fix 561a06a: the headless pump swallowed spawn faults; it must rethrow the original first fault of each pump
        tests.Test("regress/spawn faults: each pump rethrows the original fault that happened in it", () => Prop.ForAll(
            g =>
            {
                int n = g.Int(1, 5);
                var delays = Enumerable.Range(1, 8).OrderBy(_ => g.NextULong()).Take(n).ToList();
                return delays.Select(d => (Delay: d, Fail: g.Bool(), Generic: g.Bool())).ToList();
            },
            plan =>
            {
                using var cx = TestAppContext.New();
                var failures = new Exception?[plan.Count];
                for (int i = 0; i < plan.Count; i++)
                {
                    var (delay, fail, generic) = plan[i];
                    var failure = fail ? new FormatException($"regress pump fault {i}") : null;
                    failures[i] = failure;
                    if (generic)
                        _ = cx.App.Spawn<int>(async app =>
                        {
                            await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(delay));
                            if (failure is not null) throw failure;
                            return delay;
                        });
                    else
                        _ = cx.App.Spawn(async app =>
                        {
                            await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(delay));
                            if (failure is not null) throw failure;
                        });
                }
                cx.RunUntilParked();
                for (int step = 1; step <= 8; step++)
                {
                    var error = Catch(() => cx.AdvanceClock(TimeSpan.FromMilliseconds(1)));
                    int index = plan.FindIndex(p => p.Delay == step);
                    var expected = index >= 0 ? failures[index] : null;
                    Assert.True(ReferenceEquals(expected, error),
                        $"step {step}: expected {(expected is null ? "no fault" : "the original fault of spawn " + index)} but got {error?.GetType().Name ?? "nothing"}");
                }
            }, cases: 60));

        // fix ed16d66: the headless harness had no count of unfinished spawns to explain a timeout; it must match the live tasks
        tests.Test("regress/spawn faults: PendingSpawnCount equals the spawns not yet finished", () => Prop.ForAll(
            g => g.List(1, 8, g => g.Pick("completed", "faulted", "thrown", "canceled", "gate", "released", "timer")),
            kinds =>
            {
                using var cx = TestAppContext.New();
                cx.FailOnSpawnFault = false;
                var gate = new TaskCompletionSource<int>();
                var owner = cx.New(() => new Counter());
                var tasks = new List<Task>();
                foreach (var kind in kinds)
                    tasks.Add(kind switch
                    {
                        "completed" => cx.App.Spawn(_ => Task.FromResult(1)),
                        "faulted" => cx.App.Spawn(_ => Task.FromException(new FormatException("regress pending"))),
                        "thrown" => cx.App.Spawn<int>(_ => throw new FormatException("regress pending")),
                        "canceled" => cx.App.Spawn(_ => Task.FromCanceled<int>(new CancellationToken(true))),
                        "gate" => cx.App.Spawn(_ => gate.Task),
                        "released" => owner.Update(cx.App, (_, c) => c.Spawn((_, _) => (Task)gate.Task)),
                        _ => cx.App.Spawn(app => app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1))),
                    });
                void Check(string stage)
                {
                    foreach (var task in tasks) if (task.IsFaulted) _ = task.Exception;
                    Assert.Equal(tasks.Count(task => !task.IsCompleted), cx.PendingSpawnCount, $"{stage}: PendingSpawnCount");
                }
                Check("queued");
                cx.RunUntilParked();
                Check("started");
                owner.Release(cx.App);
                cx.RunUntilParked();
                Check("owner released");
                gate.SetResult(1);
                cx.RunUntilParked();
                Check("gate completed");
                cx.AdvanceClock(TimeSpan.FromSeconds(1));
                Check("timers fired");
                Assert.Equal(0, cx.PendingSpawnCount, "every spawn finished");
            }, cases: 80));

        // ---------------- thread affinity ----------------

        // fix 0ffb162: Window.Close ran from a worker; fix 1c0fa7e: UI mutators (ReduceMotion, SetQuitMode, globals, OnRelease,
        // focus, title, refresh, observers) applied changes off-thread; fix 35ec4af: platform mutators and OnAppQuit; fix e397668:
        // App.Spawn, system services, asset setters and app-subscription disposal; fix b009f66: standalone subscriptions name their
        // creating thread; fix 9859e1b: entity Spawn/SpawnToken; fix 9508582: Defer; fix 0c4c4b6: TextSystem caches (the seeded
        // background axis catches an app TextSystem that does not share the app's affinity). Each op must throw before mutating.
        tests.Test("regress/thread affinity: guarded app, window, context and text ops reject workers before mutating", () => Prop.ForAll(
            g => (Op: g.Pick(GuardedOps), Seeded: g.Bool()),
            input => CheckGuard(input.Op, input.Seeded), cases: 200));

        // fix 2f2fbe9: Application.New off the platform thread silently disabled every thread check
        tests.Test("regress/thread affinity: Application.New rejects a worker thread", () => Prop.ForAll(
            g => (Width: g.Int(100, 1600), Height: g.Int(100, 1200), Scale: g.Pick(1f, 1.5f, 2f), Seed: g.Chance(0.5) ? g.Int(0, 99) : (int?)null),
            input =>
            {
                var platform = new HeadlessPlatform(new Size(input.Width, input.Height), input.Scale, input.Seed);
                var error = OnWorker(() => Application.New(platform));
                Assert.True(error is InvalidOperationException && error.Message.Contains("platform's main (UI) thread", StringComparison.Ordinal),
                    $"worker Application.New: {error?.GetType().Name ?? "no exception"}");
                var application = Application.New(platform);
                application.App.Quit();
            }, cases: 30));

        // fix e0d7cd0: entity handles from one app were accepted by another app's context and mutated its registry
        tests.Test("regress/ownership: foreign entity handles are rejected without side effects", () => Prop.ForAll(
            g => g.Pick(ForeignOps),
            op => CheckForeign(op), cases: 120));

        // ---------------- subscriptions and effects ----------------

        // fix 9d4f7ba: released targets dropped their observer lists without cancelling the entries, so subscriptions stayed
        // IsActive and kept their captures until disposed
        tests.Test("regress/subscriptions: IsActive, delivery and counts follow disposal and endpoint release", () => Prop.ForAll(
            g => (Entities: g.Int(2, 5),
                  Subs: g.List(1, 8, g => (Kind: g.Pick("app-observe", "ctx-observe", "ctx-subscribe", "app-release"), A: g.Int(0, 4), B: g.Int(0, 4))),
                  Ops: g.List(1, 12, g => (Kind: g.Pick("dispose", "release", "notify", "emit"), Index: g.Int(0, 7)))),
            input => CheckSubscriptionModel(input.Entities, input.Subs, input.Ops), cases: 150));

        // fix 9508582: disposing an ObserveNew subscription neither skipped queued deliveries nor reported IsActive correctly
        tests.Test("regress/subscriptions: ObserveNew delivers only to observers still subscribed at flush", () => Prop.ForAll(
            g => (Observers: g.Int(1, 3), Batches: g.List(1, 5, g => g.List(1, 4, g => g.Chance(0.6) ? -1 : g.Int(0, 2)))),
            input =>
            {
                using var cx = TestAppContext.New();
                int m = input.Observers;
                var delivered = new int[m];
                var expected = new int[m];
                var disposed = new bool[m];
                var subscriptions = new Subscription[m];
                for (int i = 0; i < m; i++)
                {
                    int index = i;
                    subscriptions[i] = cx.App.ObserveNew<Counter>((_, _, _) => delivered[index]++);
                }
                foreach (var batch in input.Batches)
                {
                    var queued = new List<int>();
                    cx.Update(app =>
                    {
                        foreach (var action in batch)
                        {
                            if (action < 0)
                            {
                                app.New(() => new Counter());
                                for (int i = 0; i < m; i++) if (!disposed[i]) queued.Add(i);
                            }
                            else if (action < m && !disposed[action])
                            {
                                subscriptions[action].Dispose();
                                disposed[action] = true;
                            }
                        }
                    });
                    foreach (var i in queued) if (!disposed[i]) expected[i]++;
                    for (int i = 0; i < m; i++)
                    {
                        Assert.Equal(expected[i], delivered[i], $"observer {i} deliveries");
                        Assert.Equal(!disposed[i], subscriptions[i].IsActive, $"observer {i} IsActive");
                    }
                }
            }));

        // fix 62a3cf5: quit callbacks registered through an entity context outlived the entity and could not be disposed
        tests.Test("regress/subscriptions: quit callbacks end with their owner entity or disposal", () => Prop.ForAll(
            g => (Owners: g.List(0, 4, g => g.Int(0, 2)), AppLevel: g.Int(0, 2), Released: g.Int(0, 15), Disposed: g.Int(0, 255)),
            input =>
            {
                using var cx = TestAppContext.New();
                var ran = new List<int>();
                var subs = new List<(Subscription Sub, int Owner)>();
                var owners = new List<Entity<Counter>>();
                for (int k = 0; k < input.Owners.Count; k++)
                {
                    var owner = cx.New(() => new Counter());
                    owners.Add(owner);
                    for (int j = 0; j < input.Owners[k]; j++)
                    {
                        int label = subs.Count;
                        subs.Add((owner.Update(cx.App, (_, c) => c.OnQuit(_ => ran.Add(label))), k));
                    }
                }
                for (int j = 0; j < input.AppLevel; j++)
                {
                    int label = subs.Count;
                    subs.Add((cx.App.OnQuit(_ => ran.Add(label)), -1));
                }
                for (int k = 0; k < owners.Count; k++) if ((input.Released & (1 << k)) != 0) owners[k].Release(cx.App);
                for (int i = 0; i < subs.Count; i++) if ((input.Disposed & (1 << i)) != 0) subs[i].Sub.Dispose();
                var expected = new List<int>();
                for (int i = 0; i < subs.Count; i++)
                {
                    bool ownerReleased = subs[i].Owner >= 0 && (input.Released & (1 << subs[i].Owner)) != 0;
                    bool live = (input.Disposed & (1 << i)) == 0 && !ownerReleased;
                    Assert.Equal(live, subs[i].Sub.IsActive, $"quit subscription {i} IsActive before quit");
                    if (live) expected.Add(i);
                }
                Assert.Equal(expected.Count, cx.App.Core.QuitCallbacks.Count, "registered quit callbacks before quit");
                cx.Quit();
                Assert.SequenceEqual(expected, ran, "quit callbacks that ran");
                for (int i = 0; i < subs.Count; i++) Assert.False(subs[i].Sub.IsActive, $"quit subscription {i} active after quit");
                Assert.Equal(0, cx.App.Core.QuitCallbacks.Count, "quit callbacks left after quit");
            }));

        // fix d46e913: one throwing observer stopped the remaining observers of the same notification
        tests.Test("regress/effects: a throwing observer does not skip the other observers of a notification", () => Prop.ForAll(
            g =>
            {
                int k = g.Int(2, 6);
                var failing = Enumerable.Range(0, k).Select(_ => g.Chance(0.4)).ToArray();
                failing[g.Int(0, k - 2)] = true;
                return failing;
            },
            failing =>
            {
                using var cx = TestAppContext.New();
                var entity = cx.New(() => new Counter());
                var calls = new int[failing.Length];
                var failures = new List<Exception>();
                for (int i = 0; i < failing.Length; i++)
                {
                    int index = i;
                    var failure = new InvalidOperationException($"regress observer {i}");
                    if (failing[i]) failures.Add(failure);
                    cx.App.Observe(entity, (Action<Entity<Counter>, App>)((_, _) =>
                    {
                        calls[index]++;
                        if (failing[index]) throw failure;
                    }));
                }
                var error = Catch(() => cx.Update(app => app.Notify(entity.Id)));
                for (int i = 0; i < calls.Length; i++) Assert.Equal(1, calls[i], $"observer {i} calls");
                var thrown = error is AggregateException aggregate ? aggregate.InnerExceptions.ToList() : error is null ? [] : [error];
                Assert.Equal(failures.Count, thrown.Count, "surfaced observer errors");
                for (int i = 0; i < failures.Count; i++) Assert.True(ReferenceEquals(failures[i], thrown[i]), $"surfaced error {i} is not the original");
            }));

        // fix c9968da (and d46e913 for observers): a failing callback that re-triggers its own source ran again in the same flush
        // (observers, event subscribers and global observers), looping until something else stopped it
        tests.Test("regress/effects: a failing callback runs once per flush even when it re-triggers its source", () => Prop.ForAll(
            g => (Source: g.Pick("notify", "emit", "global"), Healthy: g.Int(0, 3), Failing: g.Int(1, 2), Cap: g.Int(2, 6)),
            input =>
            {
                using var cx = TestAppContext.New();
                var entity = cx.New(() => new Counter());
                cx.App.SetGlobal(new RegressGlobal());
                var failingCalls = new int[input.Failing];
                int healthyCalls = 0;
                void Retrigger(App app)
                {
                    switch (input.Source)
                    {
                        case "notify": app.Notify(entity.Id); break;
                        case "emit": entity.Update(app, (_, c) => c.Emit(new CountChanged(1))); break;
                        default: app.UpdateGlobal<RegressGlobal>((global, _) => global.Value++); break;
                    }
                }
                void Register(Action<App> callback)
                {
                    switch (input.Source)
                    {
                        case "notify": cx.App.Observe(entity, (Action<Entity<Counter>, App>)((_, app) => callback(app))); break;
                        case "emit": cx.App.Subscribe<Counter, CountChanged>(entity, (Action<Entity<Counter>, CountChanged, App>)((_, _, app) => callback(app))); break;
                        default: cx.App.ObserveGlobal<RegressGlobal>((Action<App>)(app => callback(app))); break;
                    }
                }
                for (int i = 0; i < input.Healthy; i++) Register(_ => healthyCalls++);
                for (int i = 0; i < input.Failing; i++)
                {
                    int index = i;
                    Register(app =>
                    {
                        if (++failingCalls[index] <= input.Cap) Retrigger(app);
                        throw new InvalidOperationException($"regress failing callback {index}");
                    });
                }
                for (int flush = 1; flush <= 2; flush++)
                {
                    Assert.True(Catch(() => cx.Update(Retrigger)) is not null, $"flush {flush}: the failure was not surfaced");
                    for (int i = 0; i < input.Failing; i++)
                        Assert.Equal(flush, failingCalls[i], $"flush {flush}: failing {input.Source} callback {i} calls");
                }
                if (input.Healthy > 0) Assert.True(healthyCalls >= 2 * input.Healthy, "healthy callbacks were skipped");
            }));

        // fix 4399ad0: the first throwing system observer (appearance, keyboard layout, displays) stopped delivery to the rest
        tests.Test("regress/effects: system observers all run before the first error surfaces", () => Prop.ForAll(
            g =>
            {
                var failing = g.List(2, 6, g => g.Chance(0.5));
                failing[g.Int(0, failing.Count - 2)] = true;
                return (Kind: g.Pick("appearance", "keyboard", "displays"), Failing: failing);
            },
            input =>
            {
                using var cx = TestAppContext.New();
                var calls = new int[input.Failing.Count];
                var failures = new List<Exception>();
                for (int i = 0; i < calls.Length; i++)
                {
                    int index = i;
                    var failure = new InvalidOperationException($"regress system observer {i}");
                    if (input.Failing[i]) failures.Add(failure);
                    void Callback() { calls[index]++; if (input.Failing[index]) throw failure; }
                    switch (input.Kind)
                    {
                        case "appearance": cx.App.ObserveAppearance(_ => Callback()); break;
                        case "keyboard": cx.App.ObserveKeyboardLayout(_ => Callback()); break;
                        default: cx.App.ObserveDisplays((_, _) => Callback()); break;
                    }
                }
                var error = input.Kind switch
                {
                    "appearance" => Catch(() => cx.Platform.SimulateAppearanceChange(
                        cx.App.Appearance == WindowAppearance.Light ? WindowAppearance.Dark : WindowAppearance.Light)),
                    "keyboard" => Catch(() => cx.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout("regress", "Regress"))),
                    _ => Catch(() =>
                    {
                        cx.Platform.SimulateDisplayAdded(new PlatformDisplay(77, false, new Bounds(Point.Zero, new Size(800, 600)),
                            new Bounds(Point.Zero, new Size(800, 600)), 1, 60));
                        cx.RunUntilParked();
                    }),
                };
                for (int i = 0; i < calls.Length; i++) Assert.Equal(1, calls[i], $"{input.Kind} observer {i} calls");
                CheckPrimary(failures, error, input.Kind);
            }));

        // ---------------- lifecycle and quit ----------------

        // fix 76b9216: Quit inside an entity update released the leased entity (and its tree) before the update finished
        tests.Test("regress/quit: Quit inside nested updates waits until the outermost update returns", () => Prop.ForAll(
            g => (Depth: g.Int(1, 4), Outer: g.Bool()),
            input =>
            {
                using var cx = TestAppContext.New();
                var finals = new int[input.Depth];
                var entities = new List<Entity<Counter>>();
                for (int i = 0; i < input.Depth; i++)
                {
                    int index = i;
                    entities.Add(cx.New<Counter>(c => { c.OnRelease((state, _) => finals[index] = state.Count); return new Counter(); }));
                }
                void Level(App app, int i) => entities[i].Update(app, (state, c) =>
                {
                    state.Count = 1;
                    if (i + 1 < input.Depth) Level(c, i + 1);
                    else
                    {
                        c.Quit();
                        Assert.False(c.Entity.IsReleased, "Quit released the entity while its update was running");
                        Assert.False(cx.Platform.IsQuit, "the platform quit while an update was running");
                    }
                    for (int j = 0; j <= i; j++) Assert.False(entities[j].IsReleased, $"entity {j} released before its update returned");
                    state.Count = 2;
                });
                if (input.Outer) cx.Update(app => Level(app, 0));
                else Level(cx.App, 0);
                Assert.True(cx.Platform.IsQuit, "deferred quit did not run");
                for (int i = 0; i < input.Depth; i++) Assert.Equal(2, finals[i], $"entity {i} final state at release");
            }));

        // fix cb89522: when quit callbacks (or window disposal) failed, Quit threw an AggregateException instead of the original failure
        tests.Test("regress/quit: Quit rethrows the first quit failure and keeps the others as cleanup errors", () => Prop.ForAll(
            g =>
            {
                var failing = g.List(1, 5, g => g.Chance(0.6));
                failing[g.Int(0, failing.Count - 1)] = true;
                return failing;
            },
            failing =>
            {
                using var cx = TestAppContext.New();
                var calls = new int[failing.Count];
                var failures = new List<Exception>();
                for (int i = 0; i < failing.Count; i++)
                {
                    int index = i;
                    var failure = new FormatException($"regress quit callback {i}");
                    if (failing[i]) failures.Add(failure);
                    cx.App.OnQuit((Action<App>)(_ => { calls[index]++; if (failing[index]) throw failure; }));
                }
                var error = Catch(cx.Quit);
                for (int i = 0; i < calls.Length; i++) Assert.Equal(1, calls[i], $"quit callback {i} calls");
                Assert.True(cx.Platform.IsQuit, "platform did not quit");
                CheckPrimary(failures, error, "quit");
                Assert.True(Catch(cx.App.Quit) is null, "a second Quit threw");
            }));

        // fix 9508582: a throwing window-closed observer skipped the remaining observers and the last-window auto-quit
        tests.Test("regress/quit: window-closed failures still run every observer and the last-window quit", () => Prop.ForAll(
            g =>
            {
                var failing = g.List(1, 5, g => g.Chance(0.5));
                failing[g.Int(0, failing.Count - 1)] = true;
                return failing;
            },
            failing =>
            {
                using var cx = TestAppContext.New();
                cx.App.SetQuitMode(QuitMode.LastWindowClosed);
                var calls = new int[failing.Count];
                var failures = new List<Exception>();
                for (int i = 0; i < failing.Count; i++)
                {
                    int index = i;
                    var failure = new InvalidOperationException($"regress close observer {i}");
                    if (failing[i]) failures.Add(failure);
                    cx.App.OnWindowClosed((Action<App, WindowId>)((_, _) => { calls[index]++; if (failing[index]) throw failure; }));
                }
                var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                var error = Catch(window.Close);
                Assert.True(window.IsClosed, "window did not close");
                for (int i = 0; i < calls.Length; i++) Assert.Equal(1, calls[i], $"close observer {i} calls");
                Assert.True(cx.Platform.IsQuit, "closing the last window did not quit after an observer failed");
                CheckPrimary(failures, error, "window closed");
            }));

        // fix 9508582: Application.Run left its main-thread SynchronizationContext installed on the caller's thread
        tests.Test("regress/quit: Application.Run restores the caller's context and shuts down", () => Prop.ForAll(
            g => (Fail: g.Bool(), Caller: g.Bool(), Entities: g.Int(0, 3)),
            input =>
            {
                var platform = new HeadlessPlatform();
                var application = Application.New(platform);
                var original = SynchronizationContext.Current;
                var caller = input.Caller ? new SynchronizationContext() : null;
                var primary = new InvalidOperationException("regress dispatch failure");
                SynchronizationContext.SetSynchronizationContext(caller);
                try
                {
                    var error = Catch(() => application.Run(app =>
                    {
                        for (int i = 0; i < input.Entities; i++) app.New(() => new Counter());
                        if (input.Fail) platform.Dispatcher.DispatchOnMainThread(() => throw primary);
                        else platform.Quit();
                    }));
                    Assert.True(ReferenceEquals(input.Fail ? primary : null, error), $"Run threw {error?.GetType().Name ?? "nothing"}");
                    Assert.True(ReferenceEquals(caller, SynchronizationContext.Current), "Run did not restore the caller's SynchronizationContext");
                    Assert.True(platform.IsQuit, "platform still running");
                    Assert.Equal(0, application.App.EntityCount, "Run did not shut the app down");
                }
                finally { SynchronizationContext.SetSynchronizationContext(original); }
            }, cases: 40));

        // comment Application.cs:54 ("Some platforms report displays only once their run loop started"): Run must diff the
        // displays once the loop starts, so observers registered before Run see displays that appeared before it
        tests.Test("regress/quit: Run reports displays that changed before the loop started", () => Prop.ForAll(
            g => (RemovePrimary: g.Bool(), Added: g.Int(0, 3)),
            input =>
            {
                var platform = new HeadlessPlatform();
                var application = Application.New(platform);
                var events = new List<DisplayEvent>();
                application.App.ObserveDisplays((ev, _) => events.Add(ev));
                var expected = new List<DisplayEvent>();
                if (input.RemovePrimary)
                {
                    platform.SimulatedDisplays.RemoveAll(d => d.Id == 1);
                    expected.Add(new DisplayEvent(DisplayEventKind.Removed, 1));
                }
                for (int i = 0; i < input.Added; i++)
                {
                    uint id = (uint)(10 + i);
                    platform.SimulatedDisplays.Add(new PlatformDisplay(id, false, new Bounds(new Point(1920 * (i + 1), 0), new Size(1280, 720)),
                        new Bounds(new Point(1920 * (i + 1), 0), new Size(1280, 720)), 1, 60));
                    expected.Add(new DisplayEvent(DisplayEventKind.Added, id));
                }
                List<DisplayEvent>? atLaunch = null;
                application.Run(_ => { atLaunch = [.. events]; platform.Quit(); });
                Assert.SequenceEqual(expected, atLaunch!, "display events delivered before launch");
            }, cases: 30));

        // fix 74f577a: App.Windows exposed the live list, so closing windows while enumerating it threw
        tests.Test("regress/quit: closing windows while enumerating App.Windows keeps a stable snapshot", () => Prop.ForAll(
            g => (Count: g.Int(1, 4), Close: g.Int(1, 15)),
            input =>
            {
                using var cx = TestAppContext.New();
                var opened = new List<Window>();
                for (int i = 0; i < input.Count; i++) opened.Add(cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window);
                var snapshot = cx.App.Windows;
                int index = 0, closed = 0;
                var error = Catch(() =>
                {
                    foreach (var window in cx.App.Windows)
                    {
                        if ((input.Close & (1 << index++)) != 0) { window.Close(); closed++; }
                    }
                });
                Assert.Null(error, $"enumerating App.Windows while closing threw {error?.GetType().Name}");
                Assert.SequenceEqual(opened, snapshot, "earlier snapshot changed");
                Assert.Equal(input.Count - closed, cx.App.Windows.Count, "open windows after closing");
            }, cases: 60));

        // fix ab335c9: a worker's synchronous Send blocked forever when the app quit before the UI thread ran it
        tests.Test("regress/quit: synchronous Sends complete at quit without running", () => Prop.ForAll(
            g => (Before: g.Int(0, 3), Pending: g.Int(1, 3), After: g.Int(0, 2)),
            input => CheckSendAtQuit(input.Before, input.Pending, input.After), cases: 12));

        // ---------------- assets and caches ----------------

        // fix 8806747: FileAssetSource checked containment with a bare prefix, so sibling directories ("assets-evil") and List escaped the root
        tests.Test("regress/assets: FileAssetSource never loads or lists outside its root", () =>
        {
            var fixture = AssetFixture.Create();
            try
            {
                var source = new FileAssetSource(fixture.Root);
                Assert.Equal("in:a", System.Text.Encoding.UTF8.GetString(Assert.NotNull(source.Load("a.txt"))));
                Assert.Equal("in:b", System.Text.Encoding.UTF8.GetString(Assert.NotNull(source.Load("sub/b.txt"))));
                Prop.ForAll(
                    g => g.Chance(0.1) ? fixture.Absolute(g.Pick("top.txt", "assets-evil/x.txt", "assets/a.txt"))
                        : g.Chance(0.3) ? g.Pick("", "./", "sub/../", "sub/../sub/../") + g.Pick("../assets-evil", "../assets-evil/x.txt", "../assets-evil/", "../top.txt", "..")
                        : string.Join(g.Pick("/", "\\"), g.List(1, 5, g => g.Pick("a.txt", "b.txt", "x.txt", "top.txt", "sub", "..", ".", "assets", "assets-evil", ""))),
                    path =>
                    {
                        if (source.Load(path) is { } bytes)
                            Assert.True(System.Text.Encoding.UTF8.GetString(bytes).StartsWith("in:", StringComparison.Ordinal), $"Load escaped the root");
                        foreach (var listed in source.List(path))
                        {
                            Assert.False(listed.StartsWith("..", StringComparison.Ordinal), $"List returned {listed} outside the root");
                            var content = source.Load(listed);
                            Assert.True(content is not null && System.Text.Encoding.UTF8.GetString(content).StartsWith("in:", StringComparison.Ordinal),
                                $"listed {listed} does not load from inside the root");
                        }
                    }, cases: 300);
            }
            finally { fixture.Delete(); }
        });

        // fix 2120c92: the decoded image cache had no byte budget, so preloading many images grew it without bound
        tests.Test("regress/images: decoded image bytes never exceed the cache budget", () => Prop.ForAll(
            g => (Budget: g.Int(0, 64 * 1024), Loads: g.List(1, 24, g => (Key: g.Int(0, 9), W: g.Int(1, 64), H: g.Int(1, 64)))),
            input =>
            {
                using var cx = TestAppContext.New(seed: 1);
                cx.App.DecodedImageCacheBudget = input.Budget;
                cx.Platform.ImageDecoder = data => new DecodedImage([new ImageFrame(new RgbaImage(data[0], data[1], new byte[data[0] * data[1] * 4]), TimeSpan.Zero)]);
                var sizes = new Dictionary<int, (int W, int H)>();
                foreach (var (key, w, h) in input.Loads)
                {
                    if (!sizes.TryGetValue(key, out var size)) sizes[key] = size = (w, h);
                    var source = ImageSource.Bytes($"regress-{key}", [(byte)size.W, (byte)size.H]);
                    cx.App.PreloadImage(source);
                    cx.RunUntilParked();
                    long bytes = (long)size.W * size.H * 4;
                    Assert.True(cx.App.Core.Images.DecodedBytes <= input.Budget,
                        $"decoded bytes {cx.App.Core.Images.DecodedBytes} exceed the budget {input.Budget}");
                    if (bytes <= input.Budget) Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(source), $"state of image {key}");
                }
            }, cases: 80));

        // fix ea3427c (in-lane part): glyph raster recipes outlived the last window, so an app with no windows kept its raster cache
        tests.Test("regress/images: closing the last window clears glyph raster recipes", () => Prop.ForAll(
            g => (Windows: g.Int(1, 3), Order: g.Int(0, 5)),
            input =>
            {
                using var cx = TestAppContext.New(new Size(80, 80));
                var text = cx.App.TextSystem;
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var windows = new List<Window>();
                for (int i = 0; i < input.Windows; i++)
                {
                    float fontSize = 12 + i;
                    windows.Add(cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => false,
                        (_, _, window, _) => window.PaintGlyph(new Point(40, 40), font, new GlyphId(65), fontSize, Rgba.Black)).SizeFull())).Window);
                }
                cx.RunUntilParked();
                if (RasterCount(text) == 0) Assert.Fail("fixture painted no glyph raster recipes");
                var order = Enumerable.Range(0, windows.Count).Select(i => windows[(i + input.Order) % windows.Count]).ToList();
                for (int i = 0; i < order.Count; i++)
                {
                    order[i].Close();
                    cx.RunUntilParked();
                    bool last = i == order.Count - 1;
                    if (last) Assert.Equal(0, RasterCount(text), "raster recipes after the last window closed");
                }
            }, cases: 20));
    }

    // ---------------- thread-affinity cases ----------------

    static readonly string[] GuardedOps =
    [
        "Window.Close", "Window.Refresh", "Window.SetTitle", "Window.OnNextFrame", "Window.Focus", "Window.Blur",
        "Window.Activate", "Window.Minimize", "Window.Resize", "Window.SetWindowEdited",
        "ReduceMotion", "SetQuitMode", "SetGlobal", "GlobalOrDefault", "RemoveGlobal", "RefreshWindows",
        "OnRelease", "OnQuit", "OnWindowClosed", "OnAppQuit", "ObserveNew", "Defer",
        "OpenUrl", "RevealPath", "OpenWithSystem", "WriteClipboardText", "AssetSource",
        "App.Spawn", "Subscription.Dispose", "Subscription(standalone).Dispose", "Context.Spawn", "SpawnToken",
        "TextSystem.ResolveFont", "TextSystem.LayoutLine", "TextSystem.FinishFrame",
    ];

    sealed class RegressGlobal { public int Value; }

    static void CheckGuard(string op, bool seeded)
    {
        // A standalone subscription is bound to its creating thread only; a seeded background item runs on that thread.
        if (op == "Subscription(standalone).Dispose") seeded = false;
        using var cx = TestAppContext.New(seed: seeded ? 3 : null);
        var app = cx.App;
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
        var platform = cx.PlatformWindow(window);
        Context<Counter> context = null!;
        var entity = cx.New<Counter>(c => { context = c; return new Counter(); });
        var focus = app.FocusHandle();
        var subscription = app.Observe(entity, (_, _) => { });
        int disposals = 0, factoryRuns = 0;
        bool deferred = false;
        var standalone = new Subscription(() => disposals++);
        if (op == "RemoveGlobal") app.SetGlobal(new RegressGlobal());
        cx.RunUntilParked();
        var text = app.TextSystem;
        string expected = op switch
        {
            "Subscription(standalone).Dispose" => "Dispose it on its creating thread.",
            "Context.Spawn" or "App.Spawn" => "Spawn " + WrongThread,
            _ => op + " " + WrongThread,
        };
        (Action Call, Func<string> Probe) test = op switch
        {
            "Window.Close" => (window.Close, () => $"{window.IsClosed}/{app.Windows.Count}"),
            "Window.Refresh" => (window.Refresh, () => $"{platform.RequestFrameCount}"),
            "Window.SetTitle" => (() => window.SetTitle("regress worker"), () => platform.Title),
            "Window.OnNextFrame" => (() => window.OnNextFrame((_, _) => { }), () => $"{platform.RequestFrameCount}"),
            "Window.Focus" => (() => window.Focus(focus), () => $"{window.FocusedHandle?.Id}"),
            "Window.Blur" => (window.Blur, () => $"{window.FocusedHandle?.Id}"),
            "Window.Activate" => (window.Activate, () => $"{platform.IsActive}/{platform.IsMinimized}"),
            "Window.Minimize" => (window.Minimize, () => $"{platform.IsMinimized}"),
            "Window.Resize" => (() => window.Resize(new Size(123, 45)), () => $"{platform.ContentSize}"),
            "Window.SetWindowEdited" => (() => window.SetWindowEdited(true), () => $"{platform.IsEdited}"),
            "ReduceMotion" => (() => app.ReduceMotion = true, () => $"{app.ReduceMotion}/{platform.RequestFrameCount}"),
            "SetQuitMode" => (() => app.SetQuitMode(QuitMode.Explicit), () => $"{app.Core.QuitMode}"),
            "SetGlobal" => (() => app.SetGlobal(new RegressGlobal()), () => $"{app.HasGlobal<RegressGlobal>()}"),
            "GlobalOrDefault" => (() => app.GlobalOrDefault(() => { factoryRuns++; return new RegressGlobal(); }),
                () => $"{factoryRuns}/{app.HasGlobal<RegressGlobal>()}"),
            "RemoveGlobal" => (() => app.RemoveGlobal<RegressGlobal>(), () => $"{app.HasGlobal<RegressGlobal>()}"),
            "RefreshWindows" => (app.RefreshWindows, () => $"{platform.RequestFrameCount}"),
            "OnRelease" => (() => context.OnRelease((_, _) => { }), () => $"{entity.Slot.ReleaseCallbacks?.Count ?? 0}"),
            "OnQuit" => (() => app.OnQuit(_ => { }), () => $"{app.Core.QuitCallbacks.Count}"),
            "OnWindowClosed" => (() => app.OnWindowClosed((_, _) => { }), () => $"{app.Core.WindowClosedCallbacks.Count}"),
            "OnAppQuit" => (() => context.OnAppQuit((_, _) => { }), () => $"{app.Core.QuitCallbacks.Count}"),
            "ObserveNew" => (() => app.ObserveNew<Counter>((_, _, _) => { }), () => ""),
            "Defer" => (() => app.Defer(_ => deferred = true), () => $"{deferred}/{app.Diagnostics.PendingEffects}"),
            "OpenUrl" => (() => app.OpenUrl("https://example.com/regress"), () => $"{cx.Platform.OpenedUrls.Count}"),
            "RevealPath" => (() => app.RevealPath("/tmp/regress"), () => $"{cx.Platform.RevealedPaths.Count}"),
            "OpenWithSystem" => (() => app.OpenWithSystem("/tmp/regress"), () => $"{cx.Platform.OpenedWithSystem.Count}"),
            "WriteClipboardText" => (() => app.WriteClipboardText("regress worker"), () => app.ReadClipboardText() ?? "<null>"),
            "AssetSource" => (() => app.AssetSource = new MemoryAssetSource(), () => $"{app.AssetSource is null}"),
            "App.Spawn" => (() => app.Spawn(_ => Task.CompletedTask), () => $"{cx.PendingSpawnCount}/{cx.Dispatcher.QueuedCount}"),
            "Subscription.Dispose" => (subscription.Dispose, () => $"{subscription.IsActive}"),
            "Subscription(standalone).Dispose" => (standalone.Dispose, () => $"{standalone.IsActive}/{disposals}"),
            "Context.Spawn" => (() => context.Spawn((_, _) => Task.CompletedTask), () => $"{entity.Slot.Scope is null}/{cx.PendingSpawnCount}"),
            "SpawnToken" => (() => _ = context.SpawnToken, () => $"{entity.Slot.Scope is null}"),
            "TextSystem.ResolveFont" => (() => text.ResolveFont(new Font(Font.SystemUi)), () => ""),
            "TextSystem.LayoutLine" => (() => text.LayoutLine("regress", 16, []), () => ""),
            "TextSystem.FinishFrame" => (text.FinishFrame, () => ""),
            _ => throw new ArgumentException(op),
        };
        var before = test.Probe();
        var error = seeded ? OnSeededBackground(cx, test.Call) : OnWorker(test.Call);
        var after = test.Probe();
        Assert.True(error is InvalidOperationException, $"{op}: expected InvalidOperationException, got {error?.GetType().Name ?? "no exception"}");
        bool named = op == "Subscription(standalone).Dispose"
            ? error!.Message.EndsWith(expected, StringComparison.Ordinal)
            : error!.Message.StartsWith(expected, StringComparison.Ordinal);
        Assert.True(named, $"{op}: the guard that threw was not the op's own: {error.Message}");
        Assert.Equal(before, after, $"{op}: state changed before the guard threw");
        subscription.Dispose();
        standalone.Dispose();
    }

    static Exception? OnWorker(Action call)
    {
        var task = Task.Run(() =>
        {
            try { call(); return null; }
            catch (Exception error) { return (Exception?)error; }
        });
        Assert.True(task.Wait(TimeSpan.FromSeconds(10)), "worker call did not return");
        return task.Result;
    }

    static Exception? OnSeededBackground(TestAppContext cx, Action call)
    {
        Exception? error = null;
        bool ran = false;
        _ = cx.App.BackgroundExecutor.Run(() =>
        {
            ran = true;
            try { call(); }
            catch (Exception failure) { error = failure; }
        });
        cx.RunUntilParked();
        Assert.True(ran, "seeded background item did not run");
        return error;
    }

    // ---------------- foreign handles ----------------

    static readonly string[] ForeignOps =
    [
        "Entity.Read", "Entity.Update", "Entity.Notify", "Entity.Release", "App.Observe", "App.ObserveRelease", "App.Subscribe",
        "Context.Observe", "Context.Subscribe", "Context.ObserveRelease", "WeakEntity.Read", "WeakEntity.TryUpdate",
    ];

    static void CheckForeign(string op)
    {
        using var a = TestAppContext.New();
        using var b = TestAppContext.New();
        var entity = a.New(() => new Counter());
        var local = b.New(() => new Counter());
        int aCalls = 0, bCalls = 0;
        using var observer = a.App.Observe(entity, (_, _) => aCalls++);
        Action call = op switch
        {
            "Entity.Read" => () => entity.Read(b.App),
            "Entity.Update" => () => entity.Update(b.App, (state, _) => state.Count++),
            "Entity.Notify" => () => entity.Notify(b.App),
            "Entity.Release" => () => entity.Release(b.App),
            "App.Observe" => () => b.App.Observe(entity, (_, _) => bCalls++),
            "App.ObserveRelease" => () => b.App.ObserveRelease(entity, (_, _) => bCalls++),
            "App.Subscribe" => () => b.App.Subscribe<Counter, CountChanged>(entity, (_, _, _) => bCalls++),
            "Context.Observe" => () => local.Update(b.App, (_, c) => c.Observe(entity, (_, _, _) => bCalls++)),
            "Context.Subscribe" => () => local.Update(b.App, (_, c) => c.Subscribe<Counter, CountChanged>(entity, (_, _, _, _) => bCalls++)),
            "Context.ObserveRelease" => () => local.Update(b.App, (_, c) => c.ObserveRelease(entity, (_, _, _) => bCalls++)),
            "WeakEntity.Read" => () => entity.Downgrade().Read(b.App, (state, _) => state.Count),
            "WeakEntity.TryUpdate" => () => entity.Downgrade().TryUpdate(b.App, (state, _) => state.Count++),
            _ => throw new ArgumentException(op),
        };
        string Probe() => $"{entity.IsReleased}/{(entity.IsReleased ? -1 : entity.Read(a.App).Count)}/{a.App.Diagnostics.ActiveSubscriptions}/" +
            $"{b.App.Diagnostics.ActiveSubscriptions}/{aCalls}/{bCalls}/{a.App.EntityCount}/{b.App.EntityCount}";
        var before = Probe();
        var error = Catch(call);
        a.RunUntilParked();
        b.RunUntilParked();
        var after = Probe();
        Assert.True(error is InvalidOperationException && error.Message.Contains("belongs to a different application", StringComparison.Ordinal),
            $"{op}: expected the ownership error, got {error?.GetType().Name ?? "no exception"}: {error?.Message}");
        Assert.Equal(before, after, $"{op}: a foreign call changed state");
    }

    // ---------------- subscription model ----------------

    static void CheckSubscriptionModel(int entityCount, List<(string Kind, int A, int B)> plan, List<(string Kind, int Index)> ops)
    {
        using var cx = TestAppContext.New();
        var entities = Enumerable.Range(0, entityCount).Select(_ => cx.New(() => new Counter())).ToList();
        var alive = Enumerable.Repeat(true, entityCount).ToArray();
        var subs = new List<(string Kind, int Target, int Subscriber, Subscription Sub)>();
        var calls = new List<int>();
        var expectedCalls = new List<int>();
        var disposed = new List<bool>();
        foreach (var (kind, a, b) in plan)
        {
            int target = a % entityCount, subscriber = b % entityCount;
            if (kind.StartsWith("ctx", StringComparison.Ordinal) && subscriber == target) subscriber = (subscriber + 1) % entityCount;
            int index = calls.Count;
            calls.Add(0);
            expectedCalls.Add(0);
            disposed.Add(false);
            var targetEntity = entities[target];
            Subscription sub = kind switch
            {
                "app-observe" => cx.App.Observe(targetEntity, (_, _) => calls[index]++),
                "ctx-observe" => entities[subscriber].Update(cx.App, (_, c) => c.Observe(targetEntity, (_, _, _) => calls[index]++)),
                "ctx-subscribe" => entities[subscriber].Update(cx.App, (_, c) => c.Subscribe<Counter, CountChanged>(targetEntity, (_, _, _, _) => calls[index]++)),
                _ => cx.App.ObserveRelease(targetEntity, (_, _) => calls[index]++),
            };
            subs.Add((kind, target, kind.StartsWith("ctx", StringComparison.Ordinal) ? subscriber : -1, sub));
        }
        bool Active(int i) => !disposed[i] && alive[subs[i].Target] && (subs[i].Subscriber < 0 || alive[subs[i].Subscriber]);
        for (int step = 0; step < ops.Count; step++)
        {
            var (kind, raw) = ops[step];
            switch (kind)
            {
                case "dispose":
                {
                    int i = raw % subs.Count;
                    subs[i].Sub.Dispose();
                    disposed[i] = true;
                    break;
                }
                case "release":
                {
                    int e = raw % entityCount;
                    if (!alive[e]) break;
                    for (int i = 0; i < subs.Count; i++) if (subs[i].Kind == "app-release" && subs[i].Target == e && Active(i)) expectedCalls[i]++;
                    entities[e].Release(cx.App);
                    alive[e] = false;
                    break;
                }
                case "notify":
                {
                    int e = raw % entityCount;
                    if (!alive[e]) break;
                    for (int i = 0; i < subs.Count; i++) if (subs[i].Kind is "app-observe" or "ctx-observe" && subs[i].Target == e && Active(i)) expectedCalls[i]++;
                    cx.Update(app => app.Notify(entities[e].Id));
                    break;
                }
                default:
                {
                    int e = raw % entityCount;
                    if (!alive[e]) break;
                    for (int i = 0; i < subs.Count; i++) if (subs[i].Kind == "ctx-subscribe" && subs[i].Target == e && Active(i)) expectedCalls[i]++;
                    entities[e].Update(cx.App, (_, c) => c.Emit(new CountChanged(step)));
                    break;
                }
            }
            int activeCount = 0;
            for (int i = 0; i < subs.Count; i++)
            {
                bool active = Active(i) && !(subs[i].Kind == "app-release" && !alive[subs[i].Target]);
                if (active) activeCount++;
                Assert.Equal(active, subs[i].Sub.IsActive, $"step {step} ({kind}): sub {i} ({subs[i].Kind} {subs[i].Subscriber}->{subs[i].Target}) IsActive");
                Assert.Equal(expectedCalls[i], calls[i], $"step {step} ({kind}): sub {i} ({subs[i].Kind}) calls");
            }
            Assert.Equal(activeCount, cx.App.Diagnostics.ActiveSubscriptions, $"step {step} ({kind}): ActiveSubscriptions");
        }
    }

    // ---------------- Send at quit ----------------

    static void CheckSendAtQuit(int before, int pending, int after)
    {
        using var cx = TestAppContext.New();
        var sync = cx.App.Core.SyncContext;
        int ran = 0, lateRan = 0;
        var early = StartSends(before, () => sync.Send(_ => Interlocked.Increment(ref ran), null));
        Assert.True(SpinWait.SpinUntil(() => cx.Dispatcher.QueuedCount == before, WaitLimit), "early Sends were not queued");
        cx.RunUntilParked();
        foreach (var thread in early) Assert.True(thread.Join(WaitLimit), "a pumped Send did not return");
        Assert.Equal(before, ran, "pumped Sends that ran");
        var blocked = StartSends(pending, () => sync.Send(_ => Interlocked.Increment(ref lateRan), null));
        try
        {
            Assert.True(SpinWait.SpinUntil(() => cx.Dispatcher.QueuedCount == pending, WaitLimit), "pending Sends were not queued");
            cx.Quit();
            foreach (var thread in blocked) Assert.True(thread.Join(TimeSpan.FromSeconds(2)), "a Send queued before quit did not return at quit");
            var late = StartSends(after, () => sync.Send(_ => Interlocked.Increment(ref lateRan), null));
            foreach (var thread in late) Assert.True(thread.Join(TimeSpan.FromSeconds(2)), "a Send after quit did not return");
        }
        finally
        {
            // Releases blocked workers when the fix is disabled; queued Sends observe the shutdown and skip their delegates.
            cx.Platform.RunUntilParked();
            foreach (var thread in blocked) thread.Join(WaitLimit);
        }
        Assert.Equal(0, lateRan, "a Send ran its delegate after quit");
    }

    static List<Thread> StartSends(int count, ThreadStart send)
    {
        var threads = new List<Thread>();
        for (int i = 0; i < count; i++)
        {
            var thread = new Thread(send) { IsBackground = true };
            thread.Start();
            threads.Add(thread);
        }
        return threads;
    }

    // ---------------- helpers ----------------

    sealed class WaitProbe { public bool Resumed; public int Finally; }

    static async Task Wait(App app, bool timer, WaitProbe probe, TaskCompletionSource<int> never)
    {
        try
        {
            if (timer) await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(10));
            else await app.BackgroundExecutor.Run(() => never.Task);
            probe.Resumed = true;
        }
        finally { probe.Finally++; }
    }

    static Exception? Catch(Action action)
    {
        try { action(); return null; }
        catch (Exception error) { return error; }
    }

    static void CheckPrimary(List<Exception> failures, Exception? error, string what)
    {
        Assert.True(failures.Count > 0 && ReferenceEquals(failures[0], error),
            $"{what}: expected the first failure itself, got {error?.GetType().Name ?? "nothing"}");
        var cleanup = error!.Data["Gpx.CleanupErrors"] as List<Exception>;
        for (int i = 1; i < failures.Count; i++)
            Assert.True(cleanup is not null && cleanup.Contains(failures[i]), $"{what}: failure {i} was not kept as a cleanup error");
    }

    static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }

    static int RasterCount(TextSystem text) => ((IDictionary)typeof(TextSystem)
        .GetField("_rasters", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(text)!).Count;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference App, List<WeakEntity<Counter>> Weak, List<EntityId> Ids) CreateWeakAndQuit(int count, int releaseMask, bool owned)
    {
        using var cx = TestAppContext.New();
        var entities = new List<Entity<Counter>>();
        for (int i = 0; i < count; i++)
            entities.Add(owned && i > 0 ? entities[0].Update(cx.App, (_, c) => c.New(() => new Counter())) : cx.New(() => new Counter()));
        var weak = entities.Select(e => e.Downgrade()).ToList();
        var ids = entities.Select(e => e.Id).ToList();
        for (int i = 0; i < count; i++)
        {
            if ((releaseMask & (1 << i)) == 0 || entities[i].IsReleased) continue;
            entities[i].Release(cx.App);
            Assert.Null(weak[i].Upgrade(), $"weak handle {i} upgraded after release");
        }
        cx.Quit();
        return (new WeakReference(cx.App), weak, ids);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference App, List<TaskCompletionSource<int>> Pending, List<Task> Tasks) StartForeignAndQuit(List<(bool Entity, bool Generic)> plan)
    {
        using var cx = TestAppContext.New();
        var owner = cx.New(() => new Counter());
        var pending = new List<TaskCompletionSource<int>>();
        var tasks = new List<Task>();
        foreach (var (entityScoped, generic) in plan)
        {
            var tcs = new TaskCompletionSource<int>();
            pending.Add(tcs);
            tasks.Add(entityScoped
                ? generic ? owner.Update(cx.App, (_, c) => (Task)c.Spawn<int>((_, _) => tcs.Task)) : owner.Update(cx.App, (_, c) => c.Spawn((_, _) => (Task)tcs.Task))
                : generic ? cx.App.Spawn(_ => tcs.Task) : cx.App.Spawn(_ => (Task)tcs.Task));
        }
        cx.RunUntilParked();
        cx.Quit();
        return (new WeakReference(cx.App), pending, tasks);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<WeakReference> FinishSpawns(TestAppContext cx, List<int> kinds)
    {
        var tasks = new List<Task>();
        foreach (var kind in kinds)
            tasks.Add(kind switch
            {
                0 => cx.App.Spawn(_ => Task.FromResult(new byte[65536])),
                1 => cx.App.Spawn(_ => Task.FromException<int>(new FormatException("regress finished"))),
                2 => cx.App.Spawn<int>(_ => throw new FormatException("regress finished")),
                3 => cx.App.Spawn(_ => Task.FromCanceled<int>(new CancellationToken(true))),
                _ => cx.App.Spawn(async _ => await Task.Yield()),
            });
        cx.RunUntilParked();
        var references = new List<WeakReference>();
        foreach (var task in tasks)
        {
            Assert.True(task.IsCompleted, $"spawn {task.Status} after the pump");
            if (task.IsFaulted) _ = task.Exception;
            references.Add(new WeakReference(task is Task<byte[]> { IsCompletedSuccessfully: true } bytes ? bytes.Result : task));
        }
        return references;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<WeakReference> NotifyAndDispose(TestAppContext cx, Entity<Counter> entity, int observers, int notifies)
    {
        var entryField = typeof(Subscription).GetField("_entry", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var subscriptions = new List<Subscription>();
        for (int i = 0; i < observers; i++) subscriptions.Add(cx.App.Observe(entity, (_, _) => { }));
        for (int i = 0; i < notifies; i++) cx.Update(app => app.Notify(entity.Id));
        var entries = subscriptions.Select(s => new WeakReference(Assert.NotNull(entryField.GetValue(s)))).ToList();
        foreach (var subscription in subscriptions) subscription.Dispose();
        return entries;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void StartFaults(TestAppContext cx, List<(string Kind, bool Generic)> plan, List<Exception> failures)
    {
        var observed = new List<Task>();
        for (int i = 0; i < plan.Count; i++)
        {
            var failure = new FormatException($"regress spawn fault {i}");
            failures.Add(failure);
            switch (plan[i].Kind)
            {
                case "abandoned":
                    if (plan[i].Generic) _ = cx.App.Spawn(_ => Task.FromException<int>(failure));
                    else _ = cx.App.Spawn(_ => Task.FromException(failure));
                    break;
                case "handled":
                    _ = cx.App.Spawn(async app =>
                    {
                        try { await app.Spawn(_ => Task.FromException(failure)); }
                        catch (FormatException error) when (ReferenceEquals(error, failure)) { }
                    });
                    break;
                case "observed":
                    observed.Add(plan[i].Generic ? cx.App.Spawn(_ => Task.FromException<int>(failure)) : cx.App.Spawn(_ => Task.FromException(failure)));
                    break;
                case "success":
                    _ = cx.App.Spawn(_ => Task.CompletedTask);
                    break;
                default:
                    _ = cx.App.Spawn(async app => await app.Spawn(_ => Task.FromException(failure)));
                    break;
            }
        }
        cx.RunUntilParked();
        foreach (var task in observed) _ = task.Exception;
    }

    sealed class AssetFixture
    {
        public required string Base, Root;

        public static AssetFixture Create()
        {
            var basePath = Path.Combine(Path.GetTempPath(), "gpx-regress-assets-" + Guid.NewGuid().ToString("N"));
            var root = Path.Combine(basePath, "assets");
            Directory.CreateDirectory(Path.Combine(root, "sub"));
            Directory.CreateDirectory(Path.Combine(basePath, "assets-evil"));
            File.WriteAllText(Path.Combine(root, "a.txt"), "in:a");
            File.WriteAllText(Path.Combine(root, "sub", "b.txt"), "in:b");
            File.WriteAllText(Path.Combine(basePath, "assets-evil", "x.txt"), "out:x");
            File.WriteAllText(Path.Combine(basePath, "top.txt"), "out:top");
            return new AssetFixture { Base = basePath, Root = root };
        }

        public string Absolute(string relative) => Path.Combine(Base, relative);

        public void Delete()
        {
            try { Directory.Delete(Base, recursive: true); }
            catch (IOException) { }
        }
    }
}
