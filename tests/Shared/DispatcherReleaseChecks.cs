using System.Diagnostics;
using Gpx.Testing;

namespace Gpx.TestShared;

static class DispatcherReleaseChecks
{
    sealed class Holder { }

    // Each platform must keep pumping its native queue after the worker finishes:
    // an incorrectly resumed continuation may already be queued.
    public static void ReleaseCancels(App app, Action<Func<bool>, double, string> pumpUntil, Action drain)
    {
        var e = app.New(() => new Holder());
        using var gate = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        bool resumed = false, sawCancel = false, bgFinished = false;
        Task? task = null; CancellationToken token = default;
        e.Update(app, (h, cx) =>
        {
            token = cx.SpawnToken;
            task = cx.Spawn(async (weak, a) =>
            {
                await a.BackgroundExecutor.Run(() => { started.Set(); gate.Wait(TimeSpan.FromSeconds(20)); Volatile.Write(ref bgFinished, true); });
                resumed = true; // must never run: the entity was released while the work was in flight
            });
        });
        var watcher = app.BackgroundExecutor.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            while (!token.IsCancellationRequested && sw.Elapsed < TimeSpan.FromSeconds(20)) Thread.Sleep(1);
            sawCancel = token.IsCancellationRequested;
        });
        pumpUntil(() => started.IsSet, 10, "background work to start");
        e.Release(app);
        Assert.True(task!.IsCanceled, "task completes as cancelled at release (GPUI: dropping the Task cancels it)");
        Assert.True(watcher.Wait(TimeSpan.FromSeconds(20)) && sawCancel, "a running background thread observed the cancellation");
        gate.Set();
        pumpUntil(() => Volatile.Read(ref bgFinished), 10, "in-flight background work to finish");
        drain();
        Assert.True(bgFinished, "the in-flight work itself finished (threads are not killed)");
        Assert.False(resumed, "continuation after release never ran");
    }
}
