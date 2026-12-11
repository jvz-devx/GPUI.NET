using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class CoreBoundaryTests
{
    static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(3);

    public static void Register(TestRegistry tests) => tests.Group("core-boundaries", tests =>
    {
        tests.Test("handoff counts a completed worker until its UI post is delivered", GatedHandoff);
        tests.Test("single pump resumes 400 fresh unseeded apps", SinglePumpProbe);
        tests.Test("single pump completes nested context-free awaits", () => ContextFreeAwait(yieldAfterAwait: false));
        tests.Test("single pump completes nested context-free awaits followed by a yield", () => ContextFreeAwait(yieldAfterAwait: true));
        tests.Test("pump parks during a suspended background await", SuspendedBackground);
        tests.Test("background cancellation matches the delegate overload", BackgroundCancellation);
        tests.Test("Spawn can apply an awaited result with a fresh synchronous Update", SyncUpdateAfterSpawn);
        tests.Test("normal Run restores the caller context and shuts down once", () => RunApplication(fail: false));
        tests.Test("exceptional Run restores the caller context and keeps the original failure", () => RunApplication(fail: true));
        tests.Test("window-close failures do not skip observers or auto-quit", () => WindowClosed(replace: false));
        tests.Test("a later close observer can replace the last window after a failure", () => WindowClosed(replace: true));
        tests.Test("Defer rejects the worker and preserves owner-thread FIFO order", Defer);
        tests.Test("DeferIn rejects the worker before adding an effect", DeferIn);
        tests.Test("disposed new-entity observers release captures and skip queued delivery", ObserveNewLifetime);
        tests.Test("disposed new-entity registrations do not enqueue effects", DisposedObserveNew);
        tests.Test("callback-backed subscriptions are active until disposed", ObserveNewActivity);
    });

    sealed class GatedPost(SynchronizationContext inner, ManualResetEventSlim entered, ManualResetEventSlim release) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            entered.Set();
            release.Wait();
            inner.Post(callback, state);
        }
    }

    static async Task<T> AwaitWith<T>(Task<T> task, SynchronizationContext context)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try { return await task; }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    static void GatedHandoff()
    {
        using var cx = TestAppContext.New();
        using var releaseWorker = new ManualResetEventSlim();
        using var enteredPost = new ManualResetEventSlim();
        using var releasePost = new ManualResetEventSlim();
        var executor = cx.App.BackgroundExecutor;
        int owner = Environment.CurrentManagedThreadId;
        int worker = owner, resumed = -1;
        var task = cx.App.Spawn(async _ =>
        {
            var work = executor.Run(() =>
            {
                if (!releaseWorker.Wait(WaitLimit)) throw new TimeoutException("worker gate was not released");
                return Environment.CurrentManagedThreadId;
            });
            worker = await AwaitWith(work, new GatedPost(SynchronizationContext.Current!, enteredPost, releasePost));
            resumed = Environment.CurrentManagedThreadId;
        });
        bool handoffWasRunnable = false;
        cx.Dispatcher.DispatchOnMainThread(() =>
        {
            releaseWorker.Set();
            try
            {
                Assert.True(enteredPost.Wait(WaitLimit), "worker reached the captured Post");
                Assert.Equal(0, cx.Dispatcher.QueuedCount, "the worker has not queued the continuation");
                handoffWasRunnable = executor.HasRunnableWork;
            }
            finally { releasePost.Set(); }
        });
        cx.RunUntilParked();
        Assert.True(handoffWasRunnable, "idle detection must still see the completion handoff");
        Assert.True(task.IsCompletedSuccessfully, task.Exception?.ToString());
        Assert.NotEqual(owner, worker);
        Assert.Equal(owner, resumed);
    }

    static void SinglePumpProbe()
    {
        const int trials = 400;
        int early = 0;
        for (int attempt = 0; attempt < trials; attempt++)
        {
            using var cx = TestAppContext.New();
            using var gate = new SemaphoreSlim(0);
            int owner = Environment.CurrentManagedThreadId;
            var task = cx.App.Spawn(async app =>
            {
                int worker = await app.BackgroundExecutor.Run(() =>
                {
                    if (!gate.Wait(WaitLimit)) throw new TimeoutException("worker gate was not released");
                    return Environment.CurrentManagedThreadId;
                });
                Assert.NotEqual(owner, worker);
                Assert.Equal(owner, Environment.CurrentManagedThreadId);
            });
            cx.Dispatcher.DispatchOnMainThread(() => gate.Release());
            cx.RunUntilParked();
            if (!task.IsCompleted) early++;
            else task.GetAwaiter().GetResult();
        }
        Assert.Equal(0, early, $"early returns: {early}/{trials}");
    }

    static void ContextFreeAwait(bool yieldAfterAwait)
    {
        const int trials = 400;
        for (int attempt = 0; attempt < trials; attempt++)
        {
            using var cx = TestAppContext.New();
            var task = cx.App.Spawn(async app => await app.BackgroundExecutor.Run(async () =>
            {
                int result = await app.BackgroundExecutor.Run(() => 7).ConfigureAwait(false);
                if (yieldAfterAwait) await Task.Yield();
                Thread.Sleep(1);
                return result;
            }));
            cx.RunUntilParked();
            Assert.True(task.IsCompletedSuccessfully, $"single pump stopped early on trial {attempt + 1}/{trials}: {task.Status}");
            Assert.Equal(7, task.Result);
        }
    }

    static void SuspendedBackground()
    {
        foreach (int? seed in new int?[] { null, 17 })
        {
            using var cx = TestAppContext.New(seed: seed);
            var external = new TaskCompletionSource();
            bool started = false;
            var task = cx.App.Spawn(async app => await app.BackgroundExecutor.Run(async () =>
            {
                started = true;
                await external.Task;
                Assert.False(cx.Dispatcher.IsMainThread);
                return 42;
            }));
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            cx.RunUntilParked();
            Assert.True(started);
            Assert.False(task.IsCompleted);
            Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(start) < TimeSpan.FromMilliseconds(500), "a suspended await should not consume the pump timeout");
            external.SetResult();
            cx.RunUntilParked();
            Assert.True(task.IsCompletedSuccessfully, task.Exception?.ToString());
            Assert.Equal(42, task.Result);
        }
    }

    static void BackgroundCancellation()
    {
        foreach (int? seed in new int?[] { null, 17 })
        {
            using var cx = TestAppContext.New(seed: seed);
            var error = new OperationCanceledException(new CancellationToken(canceled: true));
            Func<int> fail = () => throw error;
            var synchronous = cx.App.BackgroundExecutor.Run(fail);
            var asynchronous = cx.App.BackgroundExecutor.Run(() => Task.FromException<int>(error));
            cx.RunUntilParked();
            Assert.True(synchronous.IsFaulted);
            Assert.True(ReferenceEquals(error, Assert.Throws<OperationCanceledException>(() => synchronous.GetAwaiter().GetResult())));
            Assert.True(asynchronous.IsCanceled);
            Assert.Equal(error.CancellationToken, Assert.Throws<TaskCanceledException>(() => asynchronous.GetAwaiter().GetResult()).CancellationToken);
        }
    }

    static void SyncUpdateAfterSpawn()
    {
        using var cx = TestAppContext.New();
        var entity = cx.New(() => new Counter());
        var gate = new TaskCompletionSource<int>();
        var task = cx.App.Spawn(async app =>
        {
            int result = await gate.Task;
#pragma warning disable GPX4003 // the entity outlives the test body, which checks the synchronous result of Update in a Spawn
            Assert.Equal(result, entity.Update(app, (model, _) => model.Count = result));
#pragma warning restore GPX4003
        });
        cx.RunUntilParked();
        Assert.False(task.IsCompleted);
        gate.SetResult(42);
        cx.RunUntilParked();
        Assert.True(task.IsCompletedSuccessfully, task.Exception?.ToString());
        Assert.Equal(42, entity.Read(cx.App, (model, _) => model.Count));
    }

    static void RunApplication(bool fail)
    {
        var platform = new HeadlessPlatform();
        var application = Application.New(platform);
        var original = SynchronizationContext.Current;
        var caller = new SynchronizationContext();
        var primary = new InvalidOperationException("dispatch failed");
        int platformQuits = 0, appQuits = 0, releases = 0;
        if (fail) platform.OnQuit(() => throw new InvalidOperationException("platform cleanup failed"));
        platform.OnQuit(() => platformQuits++);
        SynchronizationContext.SetSynchronizationContext(caller);
        try
        {
            void Launch(App app)
            {
                Assert.True(SynchronizationContext.Current is MainThreadSynchronizationContext);
                app.New<Counter>(context => { context.OnRelease((_, _) => releases++); return new Counter(); });
                app.OnQuit(_ => { appQuits++; if (fail) throw new InvalidOperationException("app cleanup failed"); });
                if (fail) platform.Dispatcher.DispatchOnMainThread(() => throw primary);
                else platform.Quit();
            }
            if (fail)
            {
                var thrown = Assert.Throws<InvalidOperationException>(() => application.Run(Launch));
                Assert.True(ReferenceEquals(primary, thrown));
                Assert.Equal(0, thrown.Data.Count);
            }
            else application.Run(Launch);
            Assert.True(ReferenceEquals(caller, SynchronizationContext.Current));
            Assert.True(platform.IsQuit);
            Assert.Equal(0, application.App.EntityCount);
            platform.Quit();
            application.App.Quit();
            Assert.Equal(1, releases);
            Assert.Equal(1, appQuits);
            Assert.Equal(1, platformQuits);
        }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
    }

    static void WindowClosed(bool replace)
    {
        using var cx = TestAppContext.New();
        cx.App.SetQuitMode(QuitMode.LastWindowClosed);
        var first = new InvalidOperationException("first close observer");
        var order = new List<string>();
        cx.App.OnQuit(_ => order.Add("quit"));
        cx.App.OnWindowClosed((Action<App, WindowId>)((_, _) => { order.Add("first"); throw first; }));
        cx.App.OnWindowClosed((Action<App, WindowId>)((_, _) => { order.Add("second"); throw new InvalidOperationException("second close observer"); }));
        cx.App.OnWindowClosed((app, _) =>
        {
            order.Add("third");
            if (replace) app.OpenWindow(new WindowOptions(), (_, context) => context.New(() => new FnView((_, _, _) => Ui.Div())));
        });
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
        Assert.True(ReferenceEquals(first, Assert.Throws<InvalidOperationException>(window.Close)));
        Assert.True(window.IsClosed);
        Assert.SequenceEqual(replace ? ["first", "second", "third"] : new[] { "first", "second", "third", "quit" }, order);
        Assert.Equal(replace ? 1 : 0, cx.App.Windows.Count);
        Assert.Equal(!replace, cx.Platform.IsQuit);
    }

    static void Defer()
    {
        using var cx = TestAppContext.New();
        var order = new List<string>();
        var failure = Task.Run(() => Assert.Throws<InvalidOperationException>(() => cx.App.Defer(_ => order.Add("worker")))).GetAwaiter().GetResult();
        Assert.True(failure.Message.Contains("not the main (UI) thread", StringComparison.Ordinal));
        cx.Update(app =>
        {
            app.Defer(_ => { order.Add("first"); app.Defer(_ => order.Add("last")); });
            app.Defer(_ => order.Add("second"));
            order.Add("body");
        });
        Assert.SequenceEqual(["body", "first", "second", "last"], order);
    }

    static void DeferIn()
    {
        using var cx = TestAppContext.New();
        var entity = cx.New(() => new Counter());
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
        var order = new List<string>();
        entity.Update(cx.App, (_, context) =>
        {
            int before = context.Diagnostics.PendingEffects;
            var error = Task.Run(() => Assert.Throws<InvalidOperationException>(
                () => context.DeferIn(window, (_, _, _) => order.Add("worker")))).GetAwaiter().GetResult();
            Assert.True(error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal));
            Assert.Equal(before, context.Diagnostics.PendingEffects);
            context.DeferIn(window, (_, _, _) => order.Add("deferred"));
            order.Add("body");
        });
        Assert.SequenceEqual(["body", "deferred"], order);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ObserveAndDispose(TestAppContext cx, Action delivered)
    {
        var payload = new object();
        var subscription = cx.App.ObserveNew<Counter>((_, _, _) => { delivered(); GC.KeepAlive(payload); });
        cx.New(() => new Counter());
        subscription.Dispose();
        return new WeakReference(payload);
    }

    static void ObserveNewLifetime()
    {
        using var cx = TestAppContext.New();
        int delivered = 0;
        cx.Update(_ =>
        {
            var capture = ObserveAndDispose(cx, () => delivered++);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(capture.IsAlive, "neither the app nor a queued delivery should retain the callback capture");
        });
        Assert.Equal(0, delivered);
        GC.KeepAlive(cx);
    }

    static void ObserveNewActivity()
    {
        using var cx = TestAppContext.New();
        int delivered = 0;
        using var subscription = cx.App.ObserveNew<Counter>((_, _, _) => delivered++);
        Assert.True(subscription.IsActive);
        cx.New(() => new Counter());
        Assert.Equal(1, delivered);
        Assert.True(subscription.IsActive);
        subscription.Dispose();
        Assert.False(subscription.IsActive);
        cx.New(() => new Counter());
        Assert.Equal(1, delivered);
    }

    static void DisposedObserveNew()
    {
        using var cx = TestAppContext.New();
        for (int attempt = 0; attempt < 100; attempt++) cx.App.ObserveNew<Counter>(static (_, _, _) => { }).Dispose();
        cx.Update(app =>
        {
            int before = app.Diagnostics.PendingEffects;
            cx.New(() => new Counter());
            Assert.Equal(before, app.Diagnostics.PendingEffects);
        });
    }
}
