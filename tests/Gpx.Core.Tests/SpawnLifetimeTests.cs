using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class SpawnLifetimeTests
{
    public static void Register(TestRegistry tests) => tests.Test("spawn lifetime/terminal spawns are collectible before quit", () =>
    {
        using var harness = TestAppContext.New();
        var pending = harness.App.Spawn(_ => new TaskCompletionSource().Task);
        var references = FinishSpawns(harness);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Assert.Equal(0, references.Count(reference => reference.IsAlive), "retained result or terminal tasks");
        Assert.False(pending.IsCompleted);
        harness.Quit();
        Assert.True(pending.IsCanceled);
    });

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
}
