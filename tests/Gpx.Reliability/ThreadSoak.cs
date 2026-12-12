using System.Collections.Concurrent;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Reliability;

/// <summary>R11 race soaks (headless, unseeded so background work runs on the thread pool): worker threads behind a barrier
/// post, send and spawn onto the main thread with seeded random delays while the main thread pumps, and optionally quits midway.
/// Checks: no lost or duplicated updates, no deadlock (every thread joins within a timeout), no exception on any thread, and no
/// main-thread callback after shutdown.</summary>
static class ThreadSoak
{
    sealed class Model { public int Count; }

    public static void Register(TestRegistry t) => t.Group("threads", t =>
    {
        t.Test("post, send and background work from many threads lose no update and never deadlock", () =>
            Prop.ForAll(g => (Threads: g.Int(2, 8), Ops: g.Int(10, 200), Seed: g.Int(0, int.MaxValue - 1)), input => Run(input.Threads, input.Ops, input.Seed, quitAt: -1),
                cases: Mem.Scaled(40)));
        t.Test("quit racing posts and sends from many threads releases every sender and runs nothing after shutdown", () =>
            Prop.ForAll(g => (Threads: g.Int(2, 8), Ops: g.Int(10, 200), Seed: g.Int(0, int.MaxValue - 1), QuitAt: g.Int(0, 50)), input =>
                Run(input.Threads, input.Ops, input.Seed, input.QuitAt), cases: Mem.Scaled(40)));
        // Challenge to "Send and Post never lose, duplicate or hang": callbacks post and send again (Send on the main thread runs
        // inline), quit hooks post and send, and the quit itself starts from inside a dispatched callback.
        t.Test("nested posts and sends with a quit from inside a callback run each update at most once and release every sender", () =>
            Prop.ForAll(g => (Threads: g.Int(2, 8), Ops: g.Int(10, 150), Seed: g.Int(0, int.MaxValue - 1), QuitAt: g.Int(-1, 400)), input =>
                RunNested(input.Threads, input.Ops, input.Seed, input.QuitAt), cases: Mem.Scaled(40)));
    });

    static void RunNested(int threads, int ops, int seed, int quitAt)
    {
        using var test = TestAppContext.New();
        var core = test.App.Core;
        var model = test.New(() => new Model());
        SynchronizationContext main = null!;
        test.Update(_ => main = SynchronizationContext.Current!);
        var errors = new ConcurrentQueue<Exception>();
        var ran = new ConcurrentDictionary<int, int>();
        int issued = 0, late = 0, dispatched = 0;
        test.Update(app => app.OnQuit(_ =>
        {
            main.Post(_ => Interlocked.Increment(ref late), null);
            main.Send(_ => { if (core.ShutDown) Interlocked.Increment(ref late); }, null);
        }));
        void Issue(Random rng, int depth)
        {
            int id = Interlocked.Increment(ref issued);
            int kind = rng.Next(4);
            SendOrPostCallback body = _ =>
            {
                if (core.ShutDown) { Interlocked.Increment(ref late); return; }
                ran.AddOrUpdate(id, 1, (_, n) => n + 1);
                model.Update(test.App, (state, _) => state.Count++);
                if (Interlocked.Increment(ref dispatched) == quitAt) test.App.Quit();
                else if (depth < 2 && kind >= 2) Issue(new Random(id), depth + 1);
            };
            if (kind % 2 == 0) main.Post(body, null); else main.Send(body, null);
        }
        using var start = new Barrier(threads);
        var workers = Enumerable.Range(0, threads).Select(index => new Thread(() =>
        {
            var rng = new Random(seed + index);
            try
            {
                start.SignalAndWait();
                for (int i = 0; i < ops; i++)
                {
                    if (rng.Next(4) == 0) Thread.Sleep(rng.Next(0, 2));
                    Issue(rng, 0);
                }
            }
            catch (Exception error) { errors.Enqueue(error); }
        }) { IsBackground = true, Name = "gpx-nested-" + index }).ToList();
        workers.ForEach(worker => worker.Start());
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (workers.Any(worker => worker.IsAlive))
        {
            if (DateTime.UtcNow > deadline) throw new AssertionException("a worker is stuck (Send deadlock?)");
            test.RunUntilParked();
            Thread.Yield();
        }
        test.RunUntilParked();
        foreach (var worker in workers) Assert.True(worker.Join(TimeSpan.FromSeconds(10)), "worker did not finish");
        if (!errors.IsEmpty) throw new AggregateException(errors);
        Assert.Equal(0, late, "callbacks ran after shutdown");
        var twice = ran.Where(pair => pair.Value > 1).Select(pair => pair.Key).ToArray();
        Assert.True(twice.Length == 0, $"updates ran more than once: {string.Join(", ", twice.Take(10))}");
        if (!core.ShutDown) Assert.Equal(issued, test.Read(model).Count, "lost main-thread updates");
    }

    static void Run(int threads, int ops, int seed, int quitAt)
    {
        using var test = TestAppContext.New();
        var core = test.App.Core;
        var model = test.New(() => new Model());
        SynchronizationContext main = null!;
        test.Update(_ => main = SynchronizationContext.Current!);
        var errors = new ConcurrentQueue<Exception>();
        int expected = 0, late = 0;
        using var start = new Barrier(threads);
        var workers = Enumerable.Range(0, threads).Select(index => new Thread(() =>
        {
            var rng = new Random(seed + index);
            try
            {
                start.SignalAndWait();
                for (int i = 0; i < ops; i++)
                {
                    if (rng.Next(4) == 0) Thread.Sleep(rng.Next(0, 2));
                    // A single pump can drain the entire queue. Tie quit to a real worker operation
                    // so it always races the remaining sends, regardless of how often the pump returns.
                    if (index == 0 && i == Math.Min(quitAt, ops - 1))
                        main.Send(_ => test.Quit(), null);
                    SendOrPostCallback bump = _ =>
                    {
                        if (core.ShutDown) { Interlocked.Increment(ref late); return; }
                        model.Update(test.App, (state, _) => state.Count++);
                    };
                    Interlocked.Increment(ref expected);
                    if (rng.Next(2) == 0) main.Post(bump, null); else main.Send(bump, null);
                }
            }
            catch (Exception error) { errors.Enqueue(error); }
        }) { IsBackground = true, Name = "gpx-soak-" + index }).ToList();
        workers.ForEach(worker => worker.Start());
        int spawned = 0;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        for (int round = 0; workers.Any(worker => worker.IsAlive); round++)
        {
            if (DateTime.UtcNow > deadline) throw new AssertionException("a worker is stuck (Send deadlock?)");
            if (!core.ShutDown && round % 3 == 0)
            {
                spawned++;
                test.App.Spawn(async app => { int n = await app.BackgroundExecutor.Run(() => 1); if (!model.IsReleased) model.Update(app, (state, _) => state.Count += n - 1); });
            }
            test.RunUntilParked();
            Thread.Yield();
        }
        test.RunUntilParked();
        foreach (var worker in workers) Assert.True(worker.Join(TimeSpan.FromSeconds(10)), "worker did not finish");
        if (!errors.IsEmpty) throw new AggregateException(errors);
        Assert.Equal(0, late, "callbacks ran after shutdown");
        if (quitAt < 0) Assert.Equal(expected, test.Read(model).Count, "lost or duplicated main-thread updates");
        else Assert.True(core.ShutDown, "quit ran");
    }
}
