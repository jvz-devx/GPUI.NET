using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class AsyncTests
{
    public static void Register(TestRegistry t) => t.Group("async", t =>
    {
        t.Test("spawn runs on main thread after dispatch; awaits resume on main thread", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
            var log = new List<string>();
            Task? task = null;
            cx.Update(app => e.Update(app, (c, ecx) =>
            {
                task = ecx.Spawn(async (weak, acx) =>
                {
                    log.Add("start main=" + cx.Dispatcher.IsMainThread);
                    var worker = await acx.BackgroundExecutor.Run(() => Environment.CurrentManagedThreadId);
                    Assert.NotEqual(Environment.CurrentManagedThreadId, worker);
                    log.Add("resumed main=" + cx.Dispatcher.IsMainThread);
                    weak.Update(acx, (cc, ccx) => { cc.Count = 9; ccx.Notify(); });
                });
                log.Add("spawned");
            }));
            Assert.SequenceEqual(["spawned"], log, "body starts on next dispatcher turn");
            cx.RunUntilParked();
            Assert.SequenceEqual(["spawned", "start main=True", "resumed main=True"], log);
            Assert.True(task!.IsCompletedSuccessfully);
            Assert.Equal(9, cx.Read(e).Count);
        });

        t.Test("timer uses virtual clock", () =>
        {
            using var cx = TestAppContext.New();
            bool fired = false;
            var task = cx.App.Spawn(async app => { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(10)); fired = true; });
            cx.RunUntilParked();
            Assert.False(fired);
            cx.AdvanceClock(TimeSpan.FromSeconds(9));
            Assert.False(fired);
            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            Assert.True(fired);
            Assert.True(task.IsCompletedSuccessfully);
        });

        t.Test("weak entity update after release throws EntityReleasedException in task", () =>
        {
            using var cx = TestAppContext.New();
            cx.FailOnSpawnFault = false;
            var e = cx.New(() => new Counter());
            Task? task = null;
            // App-level task holding a weak handle (an entity-scoped Spawn would be cancelled instead; see lifecycle tests).
            var weak = e.Downgrade();
            task = cx.App.Spawn(async acx => { await acx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); weak.Update(acx, (cc, _) => cc.Count++); });
            cx.RunUntilParked();
            cx.Update(app => e.Release(app));
            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            Assert.True(task!.IsFaulted);
            Assert.True(task.Exception!.InnerException is EntityReleasedException);
        });

        t.Test("spawn returning value", () =>
        {
            using var cx = TestAppContext.New();
            var task = cx.App.Spawn(async app => { await Task.Yield(); return 42; });
            cx.RunUntilParked();
            Assert.Equal(42, task.Result);
        });

        t.Test("background async Run awaits completion and cancels the waiter (seeded)", () => AwaitBackgroundWork(seeded: true));
        t.Test("background async Run awaits completion and cancels the waiter (pool)", () => AwaitBackgroundWork(seeded: false));
    });

    static void AwaitBackgroundWork(bool seeded)
    {
        var platform = new HeadlessPlatform(seed: seeded ? 1 : null);
        var app = Application.New(seeded ? platform : new PoolPlatform(platform)).App;
        Assert.Equal(seeded, app.Core.Platform.Dispatcher is IDeterministicScheduler);
        var executor = app.BackgroundExecutor;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishAfterQuit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? awaited = null;
        bool reachedEndOfWork = false;
        bool observedEndOfWork = false;
        bool caughtCancellation = false;
        bool ranFinally = false;

        void PumpUntil(Func<bool> done, string description)
        {
            Assert.True(SpinWait.SpinUntil(() =>
            {
                platform.HeadlessDispatcher.RunQueued();
                return done();
            }, TimeSpan.FromSeconds(10)), $"timed out waiting for {description}");
        }

        try
        {
            var spawned = app.Spawn(async app =>
            {
                await app.BackgroundExecutor.Run(() => { });
                Assert.Equal(42, await app.BackgroundExecutor.Run(() => 42));
#pragma warning disable CS1998
                Assert.Equal(42, await app.BackgroundExecutor.Run(async () => 42));
#pragma warning restore CS1998
                awaited = app.BackgroundExecutor.Run(async () =>
                {
                    started.SetResult();
                    await finish.Task;
                    reachedEndOfWork = true;
                });
                await awaited;
                observedEndOfWork = reachedEndOfWork;
            });
            PumpUntil(() => started.Task.IsCompleted && awaited is not null, "background work to start");
            Assert.False(awaited is Task<Task>, "async Run must not return a nested task");
            Assert.False(awaited!.IsCompleted, "Run must wait for the background delegate");
            Assert.False(spawned.IsCompleted, "Spawn must still be awaiting Run");
            Assert.Equal(1, executor.PendingCount);
            finish.SetResult();
            PumpUntil(() => spawned.IsCompleted, "Spawn to resume");
            spawned.GetAwaiter().GetResult();
            Assert.True(observedEndOfWork);
            Assert.Equal(0, executor.PendingCount);

            var cancelled = app.Spawn(async app =>
            {
                try
                {
                    await app.BackgroundExecutor.Run(async () =>
                    {
                        cancellationStarted.SetResult();
                        await finishAfterQuit.Task;
                    });
                }
                catch (OperationCanceledException) { caughtCancellation = true; throw; }
                finally { ranFinally = true; }
            });
            PumpUntil(() => cancellationStarted.Task.IsCompleted, "background work to start before quit");
            Assert.False(cancelled.IsCompleted);
            app.Quit();
            Assert.True(cancelled.IsCanceled);
            Assert.True(caughtCancellation, "cancellation reached the await inside Spawn");
            Assert.True(ranFinally);
            Assert.Equal(1, executor.PendingCount, "cancelling the waiter does not abort running work");
            finishAfterQuit.SetResult();
            PumpUntil(() => executor.PendingCount == 0, "background work to finish after quit");
        }
        finally
        {
            finish.TrySetResult();
            finishAfterQuit.TrySetResult();
            app.Quit();
        }
    }

    sealed class PoolPlatform(HeadlessPlatform inner) : IPlatform, IPlatformDispatcher
    {
        public string Name => inner.Name;
        public IPlatformDispatcher Dispatcher => this;
        public bool IsMainThread => inner.Dispatcher.IsMainThread;
        public void DispatchOnMainThread(Action action) => inner.Dispatcher.DispatchOnMainThread(action);
        public void DispatchAfter(TimeSpan delay, Action action) => inner.Dispatcher.DispatchAfter(delay, action);
        public IPlatformTextSystem TextSystem => inner.TextSystem;
        public void Run(Action launched) => inner.Run(launched);
        public void Quit() => inner.Quit();
        public void Activate(bool ignoringOtherApps) => inner.Activate(ignoringOtherApps);
        public void Hide() => inner.Hide();
        public IPlatformWindow OpenWindow(WindowOptions options) => inner.OpenWindow(options);
        public void OnQuit(Action callback) => inner.OnQuit(callback);
        public void OnReopen(Action callback) => inner.OnReopen(callback);
        public void SetMenus(IReadOnlyList<PlatformMenu> menus) => inner.SetMenus(menus);
        public Action<IAction>? OnMenuAction { get => inner.OnMenuAction; set => inner.OnMenuAction = value; }
        public string? ReadClipboardText() => inner.ReadClipboardText();
        public void WriteClipboardText(string text) => inner.WriteClipboardText(text);
        public void SetCursorStyle(CursorStyle style) => inner.SetCursorStyle(style);
    }
}
