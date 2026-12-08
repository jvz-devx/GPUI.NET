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
    });
}
