using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class WeakEntityTests
{
    public static void Register(TestRegistry tests)
    {
        foreach (bool inherited in new[] { false, true })
        foreach (bool generic in new[] { false, true })
            tests.Test($"weak entity/pending spawn does not retain payload, app overload={inherited}, generic={generic}", () =>
            {
                using var harness = TestAppContext.New();
                var pending = new TaskCompletionSource<int>();
                var (payload, result) = StartAndRelease(harness, pending.Task, inherited, generic);
                Collect();
                Assert.False(payload.IsAlive, "pending spawn retained released payload");
                Assert.Equal(!inherited, result.IsCanceled);
                pending.SetResult(1);
                harness.RunUntilParked();
            });

        foreach (bool generic in new[] { false, true })
            tests.Test($"weak entity/pending external task does not retain a quit app, generic={generic}", () =>
            {
                var pending = new TaskCompletionSource<int>();
                var (app, result) = StartAndQuit(pending.Task, generic);
                Assert.True(result.IsCanceled);
                Collect();
                Assert.False(app.IsAlive, "pending external task retained the quit app");
                pending.SetResult(1);
            });

        tests.Test("weak entity/registry roots a live entity but weak handle does not retain released payload", () =>
        {
            using var harness = TestAppContext.New();
            var weak = Create(harness.App, out var payload);
            var id = weak.Id;
            Collect();
            Release(weak, harness.App);
            Collect();
            Assert.Null(weak.Upgrade());
            Assert.Equal(id, weak.Id);
            Assert.Throws<EntityReleasedException>(() => weak.Read(harness.App, (value, _) => value.Length));
            Assert.False(payload.IsAlive, "weak handle retained the released payload");
            GC.KeepAlive(weak);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference, Task) StartAndRelease(TestAppContext harness, Task<int> pending, bool inherited, bool generic)
    {
        var entity = harness.New(() => new byte[65536]);
        var payload = new WeakReference(entity.Read(harness.App));
        var result = entity.Update(harness.App, (_, context) => inherited
            ? generic ? (Task)((App)context).Spawn<int>(_ => pending) : ((App)context).Spawn(_ => (Task)pending)
            : generic ? (Task)context.Spawn<int>((_, _) => pending) : context.Spawn((_, _) => (Task)pending));
        harness.RunUntilParked();
        entity.Release(harness.App);
        return (payload, result);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference, Task) StartAndQuit(Task<int> pending, bool generic)
    {
        using var harness = TestAppContext.New();
        var entity = harness.New(() => new object());
        var result = entity.Update(harness.App, (_, context) => generic
            ? (Task)context.Spawn<int>((_, _) => pending) : context.Spawn((_, _) => (Task)pending));
        harness.RunUntilParked();
        harness.Quit();
        return (new(harness.App), result);
    }

    static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakEntity<byte[]> Create(App app, out WeakReference payload)
    {
        var entity = app.New(() => new byte[65536]);
        payload = new(entity.Read(app));
        return entity.Downgrade();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Release(WeakEntity<byte[]> weak, App app) => Assert.NotNull(weak.Upgrade()).Release(app);
}
