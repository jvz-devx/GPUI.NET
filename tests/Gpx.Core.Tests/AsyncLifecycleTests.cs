using System.Diagnostics;
using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class AsyncLifecycleTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("spawn cancellation/entity release frees a gate for another spawn", () =>
        {
            using var harness = TestAppContext.New();
            using var gate = new SemaphoreSlim(1, 1);
            var owner = harness.New(() => new object());
            var first = owner.Update(harness.App, (_, context) => context.Spawn(async (_, app) =>
            {
                await gate.WaitAsync();
                try { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }
                finally { gate.Release(); }
            }));
            harness.RunUntilParked();
            Assert.Equal(0, gate.CurrentCount);

            owner.Release(harness.App);
            harness.RunUntilParked();
            Assert.True(first.IsCanceled);
            Assert.Equal(1, gate.CurrentCount);

            var second = harness.App.Spawn(async app =>
            {
                await gate.WaitAsync();
                gate.Release();
            });
            harness.RunUntilParked();
            Assert.True(second.IsCompletedSuccessfully);
        });

        tests.Test("async lifecycle: advancing the clock starts queued spawns before moving time", () =>
        {
            using var harness = TestAppContext.New();
            var task = harness.App.Spawn(app => app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(250)));

            harness.AdvanceClock(TimeSpan.FromMilliseconds(300));

            Assert.True(task.IsCompletedSuccessfully);
        });

        // 31555dd: a timer resumed through the thread pool, so AdvanceClock passed the next deadline before the chained timer was armed.
        tests.Test("regress/async: chained timers resume at each deadline before AdvanceClock reaches its target", () =>
            Prop.ForAll(g => (Delays: g.List(1, 8, g => g.Int(1, 500)), Slack: g.Int(0, 300)), c =>
            {
                using var harness = TestAppContext.New();
                var deadlines = new List<TimeSpan>();
                var task = harness.App.Spawn(async app =>
                {
                    foreach (int delay in c.Delays)
                    {
                        await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(delay));
                        deadlines.Add(harness.Dispatcher.Now);
                    }
                });
                harness.RunUntilParked();
                var target = TimeSpan.FromMilliseconds(c.Delays.Sum() + c.Slack);
                harness.AdvanceClock(target);
                int sum = 0;
                Assert.SequenceEqual(c.Delays.Select(delay => TimeSpan.FromMilliseconds(sum += delay)), deadlines);
                Assert.True(task.IsCompletedSuccessfully);
                Assert.Equal(target, harness.Dispatcher.Now);
            }, cases: 100));

        tests.Test("async lifecycle: entity release unwinds a spawn waiting on a timer", () =>
        {
            using var harness = TestAppContext.New();
            var entity = harness.New(() => new object());
            var cleanup = new Cleanup();
            var task = entity.Update(harness.App, (_, context) => context.Spawn((_, app) => Wait(app, cleanup)));
            harness.RunUntilParked();

            entity.Release(harness.App);
            harness.RunUntilParked();

            CheckCleanup(task, cleanup);
        });

        tests.Test("async lifecycle: app quit unwinds a spawn waiting on a timer", () =>
        {
            using var harness = TestAppContext.New();
            var cleanup = new Cleanup();
            var task = harness.App.Spawn(app => Wait(app, cleanup));
            harness.RunUntilParked();

            harness.Quit();

            CheckCleanup(task, cleanup);
        });

        tests.Test("async lifecycle: releasing an entity cancels its wait for background work", () =>
        {
            using var harness = TestAppContext.New(seed: 7);
            var entity = harness.New(() => new object());
            var work = new TaskCompletionSource<int>();
            var cleanup = new Cleanup();
            var task = entity.Update(harness.App, (_, context) => context.Spawn(async (_, app) =>
            {
                using var resource = cleanup;
                try
                {
                    await app.BackgroundExecutor.Run(() => work.Task);
                    cleanup.Resumed = true;
                }
                finally { cleanup.FinallyRan = true; }
            }));
            harness.RunUntilParked();

            entity.Release(harness.App);
            harness.RunUntilParked();

            Assert.False(work.Task.IsCompleted);
            CheckCleanup(task, cleanup);
            work.SetResult(1);
            harness.RunUntilParked();
        });

        tests.Test("async lifecycle: a timer retry loop parks after the first cancellation", () =>
        {
            using var harness = TestAppContext.New();
            var entity = harness.New(() => new object());
            int iterations = 0, cancellations = 0;
            var task = entity.Update(harness.App, (_, context) => context.Spawn(async (weak, app) =>
            {
                while (iterations < 512)
                {
                    iterations++;
                    try
                    {
                        await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1));
                        weak.TryUpdate(app, (_, _) => { });
                    }
                    catch (Exception) { cancellations++; }
                }
            }));
            harness.AdvanceClock(TimeSpan.FromSeconds(2));
            int beforeRelease = iterations;

            entity.Release(harness.App);
            harness.RunUntilParked();

            Assert.True(task.IsCanceled);
            Assert.Equal(1, cancellations);
            Assert.Equal(beforeRelease + 1, iterations);
        });

        tests.Test("async lifecycle: quit drops foreign continuations without inline recursion", () =>
        {
            using var harness = TestAppContext.New();
            var gate = new TaskCompletionSource();
            int iterations = 0, firstDepth = 0, lastDepth = 0;
            var task = harness.App.Spawn(async _ =>
            {
                await gate.Task;
                while (iterations < 128)
                {
                    if (++iterations == 1) firstDepth = new StackTrace().FrameCount;
                    lastDepth = new StackTrace().FrameCount;
                    await Task.Yield();
                }
            });
            harness.RunUntilParked();

            harness.Quit();
            gate.SetResult();
            harness.RunUntilParked();

            Assert.True(task.IsCanceled);
            Assert.True(lastDepth - firstDepth <= 8, $"continuation stack grew from {firstDepth} to {lastDepth}");
            Assert.Equal(0, iterations);
        });

        tests.Test("async lifecycle: quit unwinds pending waits without running their continuations inline", () =>
        {
            using var harness = TestAppContext.New();
            var entity = harness.New(() => new object());
            int cleanupCount = 0, yields = 0;
            int cleanupDuringCancellation = -1;
            using var registration = entity.Update(harness.App, (_, context) => context.SpawnToken)
                .Register(() => cleanupDuringCancellation = cleanupCount);
            entity.Update(harness.App, (_, context) => context.Spawn(async (_, app) =>
            {
                try { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }
                finally
                {
                    cleanupCount++;
                    while (yields < 128) { yields++; await Task.Yield(); }
                }
            }));
            harness.RunUntilParked();

            harness.Quit();

            Assert.Equal(0, cleanupDuringCancellation);
            Assert.Equal(1, cleanupCount);
            Assert.Equal(1, yields);
        });

        tests.Test("async lifecycle: fire-and-forget spawn faults reach stderr", () =>
        {
            using var harness = TestAppContext.New();
            harness.FailOnSpawnFault = false;
            var stderr = Console.Error;
            using var capture = new StringWriter();
            try
            {
                Console.SetError(capture);
                StartFaultingSpawn(harness, new IndexOutOfRangeException("spawn regression probe"));
                harness.ReportUnobservedSpawnFaults();
            }
            finally { Console.SetError(stderr); }

            Assert.True(capture.ToString().Contains("IndexOutOfRangeException: spawn regression probe"), capture.ToString());
        });

        tests.Test("async lifecycle: an awaited and handled Spawn fault is not reported", () =>
        {
            using var harness = TestAppContext.New();
            var failure = new FormatException("handled spawn fault");
            Assert.SequenceEqual(Array.Empty<Exception>(), CaptureSpawnFaults(harness, () => AwaitAndHandleSpawn(harness, failure)));
        });

        tests.Test("async lifecycle: an awaited Spawn fault reports only at the unobserved outer task", () =>
        {
            using var harness = TestAppContext.New();
            var failure = new FormatException("nested spawn fault");
            Assert.SequenceEqual(new Exception[] { failure }, CaptureSpawnFaults(harness, () => StartNestedSpawn(harness, failure)));
        });

        tests.Test("async lifecycle: an unobserved generic Spawn fault reaches the hook once", () =>
        {
            using var harness = TestAppContext.New();
            var failure = new FormatException("generic spawn fault");
            Assert.SequenceEqual(new Exception[] { failure }, CaptureSpawnFaults(harness, () => StartGenericSpawn(harness, failure)));
        });

        tests.Test("async lifecycle: a dispatched observer failure reaches the callback hook once", () =>
        {
            using var harness = TestAppContext.New();
            var entity = harness.New(() => new object());
            var failure = new FormatException("observer regression probe");
            using var subscription = harness.App.Observe(entity, (Action<Entity<object>, App>)((_, _) => throw failure));
            var reported = new List<Exception>();
            int before = CallbackDiagnostics.CallbackExceptionCount;
            var previous = CallbackDiagnostics.OnCallbackException;
            try
            {
                CallbackDiagnostics.OnCallbackException = reported.Add;
                harness.Dispatcher.DispatchOnMainThread(() => entity.Notify(harness.App));

                Assert.True(ReferenceEquals(failure, Assert.Throws<FormatException>(harness.RunUntilParked)));
            }
            finally { CallbackDiagnostics.OnCallbackException = previous; }

            Assert.SequenceEqual(new Exception[] { failure }, reported);
            Assert.Equal(before + 1, CallbackDiagnostics.CallbackExceptionCount);
            Assert.True(ReferenceEquals(failure, CallbackDiagnostics.LastCallbackException));
        });
    }

    static List<Exception> CaptureSpawnFaults(TestAppContext harness, Action start)
    {
        harness.FailOnSpawnFault = false;
        var reports = new List<Exception>();
        var previous = CallbackDiagnostics.OnCallbackException;
        try
        {
            CallbackDiagnostics.OnCallbackException = reports.Add;
            start();
            harness.ReportUnobservedSpawnFaults();
            return reports;
        }
        finally { CallbackDiagnostics.OnCallbackException = previous; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void StartFaultingSpawn(TestAppContext harness, Exception failure)
    {
        _ = harness.App.Spawn(async app =>
        {
            await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(10));
            throw failure;
        });
        harness.AdvanceClock(TimeSpan.FromMilliseconds(10));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void AwaitAndHandleSpawn(TestAppContext harness, Exception failure)
    {
        bool handled = false;
        var task = harness.App.Spawn(async app =>
        {
            try { await app.Spawn(_ => Task.FromException(failure)); }
            catch (FormatException error) when (ReferenceEquals(error, failure)) { handled = true; }
        });
        harness.RunUntilParked();
        Assert.True(task.IsCompletedSuccessfully);
        Assert.True(handled);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void StartNestedSpawn(TestAppContext harness, Exception failure)
    {
        _ = harness.App.Spawn(async app => await app.Spawn(_ => Task.FromException(failure)));
        harness.RunUntilParked();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void StartGenericSpawn(TestAppContext harness, Exception failure)
    {
        _ = harness.App.Spawn(_ => Task.FromException<int>(failure));
        harness.RunUntilParked();
    }

    static async Task Wait(App app, Cleanup cleanup)
    {
        using var resource = cleanup;
        try
        {
            await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(10));
            cleanup.Resumed = true;
        }
        finally { cleanup.FinallyRan = true; }
    }

    static void CheckCleanup(Task task, Cleanup cleanup)
    {
        Assert.True(task.IsCanceled);
        Assert.False(cleanup.Resumed);
        Assert.True(cleanup.FinallyRan, "finally did not run");
        Assert.True(cleanup.Disposed, "using did not dispose");
    }

    sealed class Cleanup : IDisposable
    {
        public bool Resumed, FinallyRan, Disposed;

        public void Dispose() => Disposed = true;
    }
}
