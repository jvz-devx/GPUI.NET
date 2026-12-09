using System.Runtime.ExceptionServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>The headless Run loop blocks without a timeout when idle, so every way another thread hands it work must wake it.
/// Each case runs the loop on its own thread and fails, instead of hanging the suite, if Run does not return in time.</summary>
static class HeadlessIdleWakeTests
{
    static readonly TimeSpan Deadline = TimeSpan.FromSeconds(20);
    const int IdleMs = 100; // long enough for the loop to reach its blocking wait before the worker acts

    public static void Register(TestRegistry t) => t.Group("headless idle wake", t =>
    {
        t.Test("idle Application.Run wakes for DispatchOnMainThread from another thread, then quits", () => OnLoopThread(() =>
        {
            var platform = new HeadlessPlatform();
            var log = new List<string>();
            Application.New(platform).Run(app => Worker(() =>
            {
                Thread.Sleep(IdleMs);
                platform.Dispatcher.DispatchOnMainThread(() => log.Add("first"));
                Thread.Sleep(IdleMs);
                platform.Dispatcher.DispatchOnMainThread(() => log.Add("second"));
                Thread.Sleep(IdleMs);
                platform.Dispatcher.DispatchOnMainThread(app.Quit);
            }));
            Assert.SequenceEqual(["first", "second"], log);
            Assert.True(platform.IsQuit);
        }));

        t.Test("idle Application.Run wakes for DispatchAfter from another thread", () => OnLoopThread(() =>
        {
            var platform = new HeadlessPlatform();
            bool fired = false;
            var started = DateTime.UtcNow;
            Application.New(platform).Run(app => Worker(() =>
            {
                Thread.Sleep(IdleMs);
                platform.Dispatcher.DispatchAfter(TimeSpan.FromSeconds(30), () => { fired = true; app.Quit(); });
            }));
            Assert.True(fired, "the timer ran");
            Assert.True(platform.Dispatcher.Now >= TimeSpan.FromSeconds(30), "idle Run jumps the virtual clock to the timer");
            Assert.True(DateTime.UtcNow - started < Deadline, "virtual delay, not wall time");
        }));

        t.Test("idle Application.Run wakes when background work completes", () => OnLoopThread(() =>
        {
            var platform = new HeadlessPlatform();
            int result = 0;
            Application.New(platform).Run(app => app.Spawn(async a =>
            {
                result = await a.BackgroundExecutor.Run(() => { Thread.Sleep(IdleMs); return 42; });
                a.Quit();
            }));
            Assert.Equal(42, result);
            Assert.True(platform.IsQuit);
        }));

        t.Test("idle platform Run wakes for Quit from another thread", () => OnLoopThread(() =>
        {
            for (int i = 0; i < 3; i++)
            {
                var platform = new HeadlessPlatform();
                int quitCallbacks = 0;
                platform.OnQuit(() => Interlocked.Increment(ref quitCallbacks));
                Thread? worker = null;
                platform.Run(() => worker = Worker(() => { Thread.Sleep(IdleMs); platform.Quit(); }));
                Assert.True(platform.IsQuit);
                // Quit sets the flag before it runs the callbacks on the worker, so Run may return first: wait for the worker.
                Assert.True(worker!.Join(Deadline), "the worker's Quit returned");
                Assert.Equal(1, Volatile.Read(ref quitCallbacks));
            }
        }));

        t.Test("idle platform Run returns before an off-thread Quit finishes its OnQuit callbacks", () => OnLoopThread(() =>
        {
            var platform = new HeadlessPlatform();
            using var runReturned = new ManualResetEventSlim();
            bool sawReturn = false;
            // A callback that waits for Run would deadlock if Run woke only after the callbacks; cap the wait so a regression
            // fails here instead of at the loop deadline.
            platform.OnQuit(() => sawReturn = runReturned.Wait(TimeSpan.FromSeconds(5)));
            Thread? worker = null;
            platform.Run(() => worker = Worker(() => { Thread.Sleep(IdleMs); platform.Quit(); }));
            runReturned.Set();
            Assert.True(worker!.Join(Deadline), "the worker's Quit returned");
            Assert.True(sawReturn, "Run returned while the OnQuit callback was still waiting for it");
        }));

        t.Test("concurrent Quit calls run the OnQuit callbacks once", () =>
        {
            const int Threads = 8;
            for (int i = 0; i < 200; i++)
            {
                var platform = new HeadlessPlatform();
                int quitCallbacks = 0;
                platform.OnQuit(() => Interlocked.Increment(ref quitCallbacks));
                using var start = new Barrier(Threads);
                var callers = new Thread[Threads];
                for (int k = 0; k < Threads; k++)
                {
                    callers[k] = new Thread(() => { start.SignalAndWait(); platform.Quit(); }) { IsBackground = true };
                    callers[k].Start();
                }
                foreach (var caller in callers) Assert.True(caller.Join(Deadline), "a Quit caller returned");
                Assert.True(platform.IsQuit);
                Assert.Equal(1, Volatile.Read(ref quitCallbacks));
            }
        });
    });

    static Thread Worker(Action body)
    {
        var thread = new Thread(() => body()) { IsBackground = true, Name = "idle-wake-worker" };
        thread.Start();
        return thread;
    }

    /// <summary>Runs body (which creates the platform, so its thread is the main thread) on a fresh thread and waits for it.</summary>
    static void OnLoopThread(Action body)
    {
        Exception? error = null;
        var loop = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { error = e; }
        }) { IsBackground = true, Name = "idle-wake-loop" };
        loop.Start();
        if (!loop.Join(Deadline)) Assert.Fail($"the idle Run loop did not return within {Deadline.TotalSeconds:0} s (missed wakeup)");
        if (error is not null) ExceptionDispatchInfo.Throw(error);
    }
}
