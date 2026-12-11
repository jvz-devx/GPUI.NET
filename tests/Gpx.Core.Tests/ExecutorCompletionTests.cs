using System.Diagnostics;
using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// How a Spawn's task ends, how the main-thread context sends from other threads, and which synchronization context work leaves behind.
static class ExecutorCompletionTests
{
    static void RunUntil(TestAppContext cx, Func<bool> done, string what)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done())
        {
            if (elapsed.Elapsed >= TimeSpan.FromSeconds(10)) Assert.Fail($"timed out waiting for {what}");
            cx.Platform.RunUntilParked();
            Thread.Sleep(1);
        }
    }

    // Spawns a task on the app scope that awaits a one-second timer; only the returned weak reference keeps track of the timer's task.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference StartTimer(TestAppContext cx)
    {
        WeakReference? timer = null;
        cx.App.Spawn(async app =>
        {
            var wait = app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
            timer = new WeakReference(wait);
            await wait;
        });
        cx.RunUntilParked();
        return Assert.NotNull(timer, "the spawn started the timer");
    }

    static int ThrowCanceled() => throw new OperationCanceledException();

    public static void Register(TestRegistry t)
    {
        t.Test("regress/spawn completion: a spawned Task that throws OperationCanceledException ends cancelled, at once or after an await, and reports no fault", () =>
        {
            using var cx = TestAppContext.New();
            var now = cx.App.Spawn(_ => throw new OperationCanceledException());
            var later = cx.App.Spawn(async _ => { await Task.Yield(); throw new OperationCanceledException(); });
            // A task faulted with the exception (not cancelled by an async method) is a cancellation too.
            var faulted = cx.App.Spawn(_ => Task.FromException(new OperationCanceledException()));
            Assert.Equal(3, cx.PendingSpawnCount, "started, not finished");
            cx.RunUntilParked();
            Assert.True(now.IsCanceled, $"thrown at once: {now.Status}");
            Assert.True(later.IsCanceled, $"thrown after an await: {later.Status}");
            Assert.True(faulted.IsCanceled, $"a task faulted with it: {faulted.Status}");
            Assert.Equal(0, cx.PendingSpawnCount, "all spawns finished");
        });

        t.Test("regress/spawn scope: a continuation that wakes after its spawn was cancelled is dropped, also on the thread that cancelled it", () =>
        {
            using var cx = TestAppContext.New();
            var entity = cx.New(() => new object());
            var gate = new TaskCompletionSource();
            bool resumed = false;
            var task = entity.Update(cx.App, (_, context) => context.Spawn(async (_, _) => { await gate.Task; resumed = true; }));
            cx.RunUntilParked();
            entity.Release(cx.App);
            cx.RunUntilParked();
            gate.SetResult();
            cx.RunUntilParked();
            Assert.False(resumed, "the late continuation did not run");
            Assert.True(task.IsCanceled, $"spawn status {task.Status}");
        });

        t.Test("regress/background executor: seeded work that throws OperationCanceledException fails a plain Run and cancels an async Run, and neither stays pending", () =>
        {
            using var cx = TestAppContext.New(seed: 5);
            Task<int>? plain = null, awaited = null;
            var spawn = cx.App.Spawn(async app =>
            {
                plain = app.BackgroundExecutor.Run(ThrowCanceled);
                awaited = app.BackgroundExecutor.Run<int>(async () => { await Task.Yield(); throw new OperationCanceledException(); });
                try { await Task.WhenAll(plain, awaited); } catch (OperationCanceledException) { }
            });
            cx.RunUntilParked();
            Assert.True(spawn.IsCompletedSuccessfully, $"spawn status {spawn.Status}");
            Assert.True(Assert.NotNull(plain).IsFaulted, $"plain Run status {plain!.Status}");
            Assert.True(Assert.NotNull(awaited).IsCanceled, $"async Run status {awaited!.Status}");
            Assert.Equal(0, cx.App.BackgroundExecutor.PendingCount);
        });

        t.Test("regress/executor contexts: the main-thread context, a spawn scope and the background context copy as themselves", () =>
        {
            using var cx = TestAppContext.New(seed: 2);
            var main = cx.App.Core.SyncContext;
            Assert.True(ReferenceEquals(main, main.CreateCopy()), "main-thread context");
            Assert.True(ReferenceEquals(cx.App.Core.AppScope, cx.App.Core.AppScope.CreateCopy()), "spawn scope");
            SynchronizationContext? background = null, copy = null;
            var spawn = cx.App.Spawn(app => app.BackgroundExecutor.Run(() => { background = SynchronizationContext.Current; copy = background?.CreateCopy(); }));
            cx.RunUntilParked();
            Assert.True(spawn.IsCompletedSuccessfully, $"spawn status {spawn.Status}");
            Assert.NotNull(background, "background work runs in a context");
            Assert.True(ReferenceEquals(background, copy), "background context");
        });

        t.Test("regress/background executor: a timer that fired lets go of its task, though the spawn scope that owns its token lives on", () =>
        {
            using var cx = TestAppContext.New();
            var timer = StartTimer(cx);
            cx.RunUntilParked();
            cx.AdvanceClock(TimeSpan.FromSeconds(2));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(timer.IsAlive, "the fired timer's task is collectable");
        });

        t.Test("regress/spawn completion: a spawned Task<T> that throws ends faulted with that exception, and the pump reports the exception itself", () =>
        {
            using var cx = TestAppContext.New();
            var task = cx.App.Spawn<int>(async _ => { await Task.Yield(); throw new InvalidOperationException("late"); });
            Assert.Equal("late", Assert.Throws<InvalidOperationException>(cx.RunUntilParked).Message, "the pump reports the exception, not an aggregate of it");
            Assert.True(task.IsFaulted, $"status {task.Status}");
            Assert.Equal(1, task.Exception!.InnerExceptions.Count);
            Assert.Equal("late", Assert.Throws<InvalidOperationException>(() => task.GetAwaiter().GetResult()).Message);
            Assert.Equal(0, cx.PendingSpawnCount);
        });

        t.Test("regress/spawn completion: a spawned task carrying several exceptions ends faulted with all of them, and the pump reports them together", () =>
        {
            using var cx = TestAppContext.New();
            var task = cx.App.Spawn(_ => Task.WhenAll(Task.FromException(new InvalidOperationException("a")), Task.FromException(new InvalidOperationException("b"))));
            var reported = Assert.Throws<AggregateException>(cx.RunUntilParked);
            Assert.SequenceEqual(["a", "b"], reported.InnerExceptions.Select(e => e.Message), "reported");
            Assert.True(task.IsFaulted, $"status {task.Status}");
            Assert.SequenceEqual(["a", "b"], task.Exception!.InnerExceptions.Select(e => e.Message), "task exceptions");
            Assert.Equal(0, cx.PendingSpawnCount);
        });

        t.Test("regress/background executor: Run from a spawn that is being cancelled returns a task that never runs its work", () =>
        {
            using var cx = TestAppContext.New();
            var entity = cx.New(() => new object());
            Task<int>? plain = null, awaited = null;
            bool ran = false;
            var task = entity.Update(cx.App, (_, context) => context.Spawn(async (_, app) =>
            {
                try { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }
                finally
                {
                    plain = app.BackgroundExecutor.Run(() => { ran = true; return 1; });
                    awaited = app.BackgroundExecutor.Run(async () => { ran = true; await Task.Yield(); return 2; });
                }
            }));
            cx.RunUntilParked();
            entity.Release(cx.App);
            cx.RunUntilParked();
            cx.AdvanceClock(TimeSpan.FromSeconds(2));
            Assert.True(task.IsCanceled, $"spawn status {task.Status}");
            Assert.False(Assert.NotNull(plain, "Run was called").IsCompleted, "plain Run");
            Assert.False(Assert.NotNull(awaited, "async Run was called").IsCompleted, "async Run");
            Assert.False(ran, "the work did not run");
        });

        t.Test("regress/main context: Send from a pool thread runs the callback on the main thread and waits for it; on the main thread it runs inline; after quit it does nothing", () =>
        {
            using var cx = TestAppContext.New();
            var main = cx.App.Core.SyncContext;
            var ran = new List<string>();

            var sender = Task.Run(() => main.Send(_ => ran.Add("pool, main " + cx.Dispatcher.IsMainThread), null));
            Assert.False(sender.Wait(TimeSpan.FromMilliseconds(200)), "Send waits for the main thread to run the callback");
            RunUntil(cx, () => sender.IsCompleted, "the send");
            sender.GetAwaiter().GetResult();
            Assert.SequenceEqual(["pool, main True"], ran);

            var failing = Task.Run(() => main.Send(_ => throw new InvalidOperationException("send"), null));
            RunUntil(cx, () => failing.IsCompleted, "the failing send");
            Assert.Equal("send", Assert.Throws<InvalidOperationException>(() => failing.GetAwaiter().GetResult()).Message, "the sender gets the callback's exception");

            main.Send(_ => ran.Add("inline"), null);
            Assert.SequenceEqual(["pool, main True", "inline"], ran, "a send on the main thread runs before it returns");

            cx.Quit();
            main.Send(_ => ran.Add("main after quit"), null);
            var late = Task.Run(() => main.Send(_ => ran.Add("pool after quit"), null));
            Assert.True(late.Wait(TimeSpan.FromSeconds(10)), "a send after quit returns without the main thread");
            cx.Platform.RunUntilParked();
            Assert.SequenceEqual(["pool, main True", "inline"], ran, "nothing runs after quit");
        });

        t.Test("regress/spawn: the spawn body, its continuations and seeded background work leave the thread's synchronization context as they found it", () =>
        {
            foreach (int? seed in new int?[] { null, 3 })
            {
                using var cx = TestAppContext.New(seed: seed);
                var seen = new List<(string At, SynchronizationContext? Context)>();
                void Note(string at) => cx.Dispatcher.DispatchOnMainThread(() => { lock (seen) seen.Add((at, SynchronizationContext.Current)); });
                Note("before");
                var task = cx.App.Spawn(async app =>
                {
                    Note("after the body");
                    await Task.Yield();
                    Note("after a continuation");
                    await app.BackgroundExecutor.Run(() => Note("after background work"));
                    Note("after the background wait");
                });
                RunUntil(cx, () => task.IsCompleted && seen.Count == 5, "the spawn");
                task.GetAwaiter().GetResult();
                var ambient = seen[0].Context;
                foreach (var (at, context) in seen)
                    Assert.True(ReferenceEquals(ambient, context), $"seed {seed}, {at}: expected {ambient?.GetType().Name ?? "null"} but got {context?.GetType().Name ?? "null"}");
            }
        });
    }
}
