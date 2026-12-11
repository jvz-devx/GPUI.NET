using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.3 test scheduling (GPUI: TestDispatcher seed / #[gpui::test(iterations)]): seeded deterministic interleaving of
// main-thread and background-executor work on the test thread.
static class SchedulerTests
{
    static string Interleave(int seed)
    {
        using var cx = TestAppContext.New(seed: seed);
        var log = new List<string>();
        for (int i = 1; i <= 3; i++) { var n = i; cx.Dispatcher.DispatchOnMainThread(() => log.Add("f" + n)); }
        for (int i = 1; i <= 3; i++) { var n = i; _ = cx.App.BackgroundExecutor.Run(() => log.Add("b" + n)); }
        cx.RunUntilParked();
        return string.Join(",", log);
    }

    public static void Register(TestRegistry t) => t.Group("scheduler", t =>
    {
        t.Test("same seed gives the same interleaving; seeds explore different orders; main-thread items stay FIFO", () =>
        {
            Assert.Equal(Interleave(7), Interleave(7), "deterministic per seed");
            var orders = new HashSet<string>();
            for (int s = 0; s < 32; s++)
            {
                var o = Interleave(s);
                orders.Add(o);
                var f = o.Split(',').Where(x => x[0] == 'f').ToArray();
                Assert.SequenceEqual(new[] { "f1", "f2", "f3" }, f, "FIFO main thread, seed " + s);
                Assert.Equal(6, o.Split(',').Length, "everything ran, seed " + s);
            }
            Assert.True(orders.Count >= 4, "seeds explore orders: " + orders.Count);
        });

        t.Test("seeded background work runs on the test thread but counts as off the main thread; async awaits stay deterministic", () =>
        {
            using var cx = TestAppContext.New(seed: 3);
            var counter = cx.New<Counter>(c => new Counter());
            bool sawBackground = false;
#pragma warning disable GPX3001 // this test reads the entity from background work on purpose to check that the thread guard throws
            var touch = cx.App.BackgroundExecutor.Run(() => { sawBackground = !cx.Dispatcher.IsMainThread; counter.Read(cx.App); return 0; });
#pragma warning restore GPX3001
            cx.RunUntilParked();
            Assert.True(sawBackground, "IsMainThread is false inside background work");
            Assert.True(touch.IsFaulted && touch.Exception!.InnerException!.Message.Contains("not the main (UI) thread"), "entity read from background work throws the DX2 error");
            var steps = new List<int>();
            var job = cx.App.BackgroundExecutor.Run(async () => { steps.Add(1); await Task.Yield(); steps.Add(2); await Task.Yield(); steps.Add(3); return 42; });
            cx.RunUntilParked();
            Assert.True(job.IsCompletedSuccessfully, "async background work completed within RunUntilParked");
            Assert.Equal(42, job.Result);
            Assert.SequenceEqual(new[] { 1, 2, 3 }, steps);
            Assert.Equal(0, cx.App.BackgroundExecutor.PendingCount);
        });

        t.Test("Iterations runs each seed on a fresh app and names the failing seed", () =>
        {
            var seen = new List<int>();
            TestAppContext.Iterations(4, cx => seen.Add(cx.Dispatcher.Seed!.Value), firstSeed: 10);
            if (Environment.GetEnvironmentVariable("GPX_TEST_SEED") is null) Assert.SequenceEqual(new[] { 10, 11, 12, 13 }, seen);
            var ex = Assert.Throws<SeedFailedException>(() => TestAppContext.Iterations(5, cx => Assert.True(cx.Dispatcher.Seed != 2, "boom")));
            if (Environment.GetEnvironmentVariable("GPX_TEST_SEED") is null)
            {
                Assert.Equal(2, ex.Seed);
                Assert.True(ex.Message.Contains("GPX_TEST_SEED=2") && ex.Message.Contains("boom"), ex.Message);
            }
        });
    });
}
