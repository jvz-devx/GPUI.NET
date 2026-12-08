using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class R6AsyncTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("r6-async: advancing the clock starts queued spawns before moving time", () =>
        {
            using var harness = TestAppContext.New();
            var task = harness.App.Spawn(app => app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(250)));

            harness.AdvanceClock(TimeSpan.FromMilliseconds(300));

            Assert.True(task.IsCompletedSuccessfully);
        });

        tests.Test("r6-async: chained timers run at each deadline before the clock reaches its target", () =>
        {
            using var harness = TestAppContext.New();
            var deadlines = new List<TimeSpan>();
            var delay = TimeSpan.FromMilliseconds(100);
            var task = harness.App.Spawn(async app =>
            {
                await app.BackgroundExecutor.Timer(delay);
                deadlines.Add(harness.Dispatcher.Now);
                await app.BackgroundExecutor.Timer(delay);
                deadlines.Add(harness.Dispatcher.Now);
            });
            harness.RunUntilParked();

            harness.AdvanceClock(TimeSpan.FromMilliseconds(300));

            Assert.SequenceEqual(new[] { delay, delay + delay }, deadlines);
            Assert.True(task.IsCompletedSuccessfully);
            Assert.Equal(TimeSpan.FromMilliseconds(300), harness.Dispatcher.Now);
        });

        tests.Test("r6-async: entity release unwinds a spawn waiting on a timer", () =>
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

        tests.Test("r6-async: app quit unwinds a spawn waiting on a timer", () =>
        {
            using var harness = TestAppContext.New();
            var cleanup = new Cleanup();
            var task = harness.App.Spawn(app => Wait(app, cleanup));
            harness.RunUntilParked();

            harness.Quit();

            CheckCleanup(task, cleanup);
        });

        tests.Test("r6-async: releasing an entity cancels its wait for background work", () =>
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

        tests.Test("r6-async: fire-and-forget spawn faults reach stderr", () =>
        {
            using var harness = TestAppContext.New();
            var stderr = Console.Error;
            using var capture = new StringWriter();
            try
            {
                Console.SetError(capture);
                _ = harness.App.Spawn(async app =>
                {
                    await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(10));
                    throw new IndexOutOfRangeException("spawn regression probe");
                });
                harness.RunUntilParked();
                harness.AdvanceClock(TimeSpan.FromMilliseconds(10));
            }
            finally { Console.SetError(stderr); }

            Assert.True(capture.ToString().Contains("IndexOutOfRangeException: spawn regression probe"), capture.ToString());
        });

        tests.Test("r6-async: a dispatched observer failure reaches the callback hook once", () =>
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
