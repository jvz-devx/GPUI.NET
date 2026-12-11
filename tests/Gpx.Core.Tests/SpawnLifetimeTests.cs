using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class SpawnLifetimeTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("spawn lifetime/terminal spawns are collectible before quit", CollectTerminalSpawns);
        tests.Test("entity Spawn and SpawnToken reject workers before creating a scope", RejectWorker);
        tests.Test("spawn faults/headless pump rethrows the original first fault once", ReportSpawnFault);
        tests.Test("spawn faults/headless pump reports a worker-thread update", ReportWorkerFault);
    }

    static void CollectTerminalSpawns()
    {
        using var harness = TestAppContext.New();
        harness.FailOnSpawnFault = false;
        var pending = harness.App.Spawn(_ => new TaskCompletionSource().Task);
        var references = FinishSpawns(harness);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Assert.Equal(0, references.Count(reference => reference.IsAlive), "retained result or terminal tasks");
        Assert.False(pending.IsCompleted);
        harness.Quit();
        Assert.True(pending.IsCanceled);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference[] FinishSpawns(TestAppContext harness)
    {
        var success = harness.App.Spawn(_ => Task.FromResult(new byte[65536]));
        var faulted = harness.App.Spawn(_ => Task.FromException<int>(new FormatException()));
        var thrown = harness.App.Spawn<int>(_ => throw new FormatException());
        var canceled = harness.App.Spawn(_ => Task.FromCanceled<int>(new CancellationToken(true)));
        harness.RunUntilParked();
        Assert.True(faulted.Exception?.InnerException is FormatException);
        Assert.True(thrown.Exception?.InnerException is FormatException);
        Assert.True(canceled.IsCanceled);
        return [new(success.GetAwaiter().GetResult()), new(faulted), new(thrown), new(canceled)];
    }
    static void RejectWorker()
    {
        using var harness = TestAppContext.New();
        var entity = harness.New(() => new object());
        var context = entity.Update(harness.App, (_, context) => context);
        bool started = false;
        Task.Run(() =>
        {
            Assert.True(Assert.Throws<InvalidOperationException>(() => _ = context.SpawnToken).Message.Contains("not the main (UI) thread"));
            Assert.True(Assert.Throws<InvalidOperationException>(() => context.Spawn((_, _) =>
            {
                started = true;
                return Task.CompletedTask;
            })).Message.Contains("not the main (UI) thread"));
            Assert.True(Assert.Throws<InvalidOperationException>(() => context.Spawn((_, _) => Task.FromResult(1)))
                .Message.Contains("not the main (UI) thread"));
        }).GetAwaiter().GetResult();

        Assert.Null(entity.Slot.Scope);
        harness.RunUntilParked();
        Assert.False(started);
    }

    static void ReportSpawnFault()
    {
        using var harness = TestAppContext.New();
        var entity = harness.New(() => new object());
        var failure = new FormatException("spawn regression: boom");
        entity.Update(harness.App, (value, context) =>
        {
            _ = context.Spawn(async (weak, app) =>
            {
                await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(10));
                throw failure;
            });
        });
        harness.AdvanceClock(TimeSpan.FromMilliseconds(9));
        Assert.Equal(failure, Assert.Throws<FormatException>(() => harness.AdvanceClock(TimeSpan.FromMilliseconds(1))));
        harness.RunUntilParked();
    }

    static void ReportWorkerFault()
    {
        using var harness = TestAppContext.New();
        using var releaseWorker = new ManualResetEventSlim();
        var entity = harness.New(() => new object());
        entity.Update(harness.App, (value, context) =>
        {
            _ = context.Spawn(async (weak, app) =>
            {
                await Task.Run(releaseWorker.Wait).ConfigureAwait(false);
#pragma warning disable GPX3002 // the test resumes off the main thread on purpose to check that the worker fault is reported
                weak.TryUpdate(app, (_, _) => { });
#pragma warning restore GPX3002
            });
        });
        try { harness.RunUntilParked(); }
        finally { releaseWorker.Set(); }
        Assert.True(SpinWait.SpinUntil(() => harness.Dispatcher.QueuedCount > 0, TimeSpan.FromSeconds(5)), "worker did not post completion");
        var error = Assert.Throws<InvalidOperationException>(harness.RunUntilParked);
        Assert.True(error.Message.Contains("not the main (UI) thread", StringComparison.Ordinal), error.Message);
        harness.RunUntilParked();
    }
}
