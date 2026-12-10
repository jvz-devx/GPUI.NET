using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// R11 race hunt: cross-thread entry points of the executor, deterministic and fast enough for the portable gate.
static class HazardThreadTests
{
    public static void Register(TestRegistry tests)
    {
        // fix "R11-HAZ: Run Send from seeded background work instead of deadlocking the test thread"
        tests.Test("regress/threads: Send from seeded background work runs on the main thread and never deadlocks", () =>
            Prop.ForAll(g => (Seed: g.Int(0, 1000), Sends: g.Int(1, 4), Scoped: g.Bool()), input =>
            {
                Exception? failure = null;
                var worker = new Thread(() =>
                {
                    try
                    {
                        using var test = TestAppContext.New(seed: input.Seed);
                        var model = test.New(() => new Counter());
                        int sent = 0;
                        Task? work = null;
                        test.Update(app => app.Spawn(async a =>
                        {
                            var context = SynchronizationContext.Current!;
                            var target = input.Scoped ? context : a.Core.SyncContext;
                            work = a.BackgroundExecutor.Run(() =>
                            {
                                for (int i = 0; i < input.Sends; i++)
                                    target.Send(_ => model.Update(test.App, (state, _) => { state.Count++; sent++; }), null);
                            });
                            await work;
                        }));
                        test.RunUntilParked();
                        Assert.True(work is { IsCompletedSuccessfully: true }, $"background Send work finished: {work?.Status} {work?.Exception?.InnerException?.Message}");
                        Assert.Equal(input.Sends, sent, "every Send ran");
                        Assert.Equal(input.Sends, test.Read(model).Count);
                    }
                    catch (Exception error) { failure = error; }
                }) { IsBackground = true };
                worker.Start();
                Assert.True(worker.Join(TimeSpan.FromSeconds(10)), "Send from seeded background work deadlocked the test thread");
                if (failure is not null) throw failure;
            }, cases: 30));
    }
}
