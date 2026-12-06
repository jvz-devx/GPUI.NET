using System.Diagnostics;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>
/// X2 / G8 (lane W4): the executor on the real Win32 dispatcher, no seeded scheduler; the Windows counterpart of the Mac
/// Render "dispatcher" group (tests/Gpx.Render.Tests/MacDispatcherTests.cs). Background work runs on real OS threads off the UI thread
/// (several at once), awaits marshal back to the UI thread through WM_GPX_DISPATCH on the message-only window, releasing the owning
/// entity cancels the task, timers fire on the real clock within bounds and in order, and a batch of cross-thread work posts one
/// wake-up message. Upstream: gpui_windows/src/dispatcher.rs (main-thread queue + one posted wake message per batch; background work and
/// timers on the Windows thread pool). Gpx's background work runs on the .NET thread pool (core BackgroundExecutor).
/// </summary>
#pragma warning disable CA1416 // every body runs only on Windows
static class DispatcherTests
{
    static WindowsPlatform P => Shared.Platform;
    sealed class Holder { }

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (Win32 message loop)");
    }

    static void PumpUntil(Func<bool> done, double seconds, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!done())
        {
            if (sw.Elapsed.TotalSeconds > seconds) Assert.Fail($"timed out after {seconds}s waiting for {what}");
            P.PumpMessages();
            Thread.Sleep(1);
        }
    }

    /// <summary>Removes and counts the WM_GPX_DISPATCH messages waiting for the message-only window.</summary>
    static unsafe int RemoveDispatchMessages(nint mw)
    {
        int n = 0;
        MSG msg;
        while (User32.PeekMessageW(&msg, mw, WindowsDispatcher.WM_GPX_DISPATCH, WindowsDispatcher.WM_GPX_DISPATCH, User32.PM_REMOVE) != 0) n++;
        return n;
    }

    public static void Register(TestRegistry t)
    {
        W(t, "dispatcher/X2: background work runs concurrently on real OS threads, never the UI thread (no seeded scheduler)", () =>
        {
            var app = Shared.Application.App;
            int uiTid = Environment.CurrentManagedThreadId;
            uint uiNative = Kernel32.GetCurrentThreadId();
            Assert.True(P.Dispatcher.IsMainThread, "the test runs on the UI thread");
            Assert.True(P.Dispatcher is not IDeterministicScheduler, "real dispatcher, not a seeded test scheduler");
            const int n = 4;
            using var barrier = new Barrier(n);
            var tasks = Enumerable.Range(0, n).Select(_ => app.BackgroundExecutor.Run(() =>
            {
                bool met = barrier.SignalAndWait(TimeSpan.FromSeconds(20)); // only passes when n threads run at the same time
                return (Tid: Environment.CurrentManagedThreadId, Native: Kernel32.GetCurrentThreadId(), Main: P.Dispatcher.IsMainThread,
                    Pool: Thread.CurrentThread.IsThreadPoolThread, Met: met);
            })).ToArray();
            Assert.True(Task.WaitAll(tasks, TimeSpan.FromSeconds(30)), "background items finished while the UI thread was blocked");
            var r = tasks.Select(x => x.Result).ToArray();
            Console.WriteLine($"[x2] threads: ui={uiTid}/{uiNative} bg=[{string.Join(",", r.Select(x => $"{x.Tid}/{x.Native}"))}] pool={r.All(x => x.Pool)}");
            Assert.True(r.All(x => x.Met), $"{n} items ran at the same time (barrier met)");
            Assert.Equal(n, r.Select(x => x.Native).Distinct().Count(), "one OS thread per concurrent item");
            Assert.True(r.All(x => x.Tid != uiTid && x.Native != uiNative && !x.Main), "never the UI thread (managed id, native id, dispatcher)");
            Assert.Equal(0, app.BackgroundExecutor.PendingCount);
        });

        W(t, "dispatcher/X2: awaiting background work inside Spawn resumes on the UI thread with the result", () =>
        {
            var app = Shared.Application.App;
            int uiTid = Environment.CurrentManagedThreadId;
            uint uiNative = Kernel32.GetCurrentThreadId();
            var task = app.Spawn(async a =>
            {
                int before = Environment.CurrentManagedThreadId;
                bool mainBefore = P.Dispatcher.IsMainThread;
                var (bgTid, bgNative, sum) = await a.BackgroundExecutor.Run(() =>
                {
                    long s = 0; for (int i = 1; i <= 1_000_000; i++) s += i;
                    return (Environment.CurrentManagedThreadId, Kernel32.GetCurrentThreadId(), s);
                });
                int after = Environment.CurrentManagedThreadId;
                bool mainAfter = P.Dispatcher.IsMainThread && Kernel32.GetCurrentThreadId() == uiNative;
                var asyncTid = await a.BackgroundExecutor.Run(async () => { await Task.Delay(5).ConfigureAwait(false); return Environment.CurrentManagedThreadId; });
                return (before, mainBefore, bgTid, bgNative, sum, after, mainAfter, asyncTid, end: Environment.CurrentManagedThreadId);
            });
            PumpUntil(() => task.IsCompleted, 10, "the spawned task");
            var r = task.Result;
            Console.WriteLine($"[x2] marshal: ui={uiTid} before={r.before} bg={r.bgTid}/{r.bgNative} after={r.after} asyncBg={r.asyncTid} end={r.end}");
            Assert.True(r.before == uiTid && r.mainBefore, "Spawn starts on the UI thread");
            Assert.True(r.bgTid != uiTid && r.bgNative != uiNative, "work ran off the UI thread");
            Assert.Equal(500000500000L, r.sum, "result carried back");
            Assert.True(r.after == uiTid && r.mainAfter, "continuation after await is on the UI thread");
            Assert.True(r.asyncTid != uiTid && r.end == uiTid, "async background work off the UI thread, continuation on it");
        });

        W(t, "dispatcher/X2: releasing the owning entity cancels the task; the continuation never runs; the token reaches running background work", () =>
        {
            var app = Shared.Application.App;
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
                    await a.BackgroundExecutor.Run(() => { started.Set(); gate.Wait(TimeSpan.FromSeconds(20)); bgFinished = true; });
                    resumed = true; // must never run: the entity was released while the work was in flight
                });
            });
            var watcher = app.BackgroundExecutor.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                while (!token.IsCancellationRequested && sw.Elapsed < TimeSpan.FromSeconds(20)) Thread.Sleep(1);
                sawCancel = token.IsCancellationRequested;
            });
            PumpUntil(() => started.IsSet, 10, "background work to start");
            e.Release(app);
            Assert.True(task!.IsCanceled, "task completes as cancelled at release (GPUI: dropping the Task cancels it)");
            Assert.True(watcher.Wait(TimeSpan.FromSeconds(20)) && sawCancel, "a running background thread observed the cancellation");
            gate.Set();
            var sw2 = Stopwatch.StartNew();
            while (!bgFinished && sw2.Elapsed < TimeSpan.FromSeconds(10)) { P.PumpMessages(); Thread.Sleep(1); }
            for (int i = 0; i < 20; i++) { P.PumpMessages(); Thread.Sleep(5); } // give a (wrong) continuation every chance to run
            Assert.True(bgFinished, "the in-flight work itself finished (threads are not killed)");
            Assert.False(resumed, "continuation after release never ran");
        });

        W(t, "dispatcher/X2: timers use the real clock: not early, within bounds, in order, on the UI thread; Now advances", () =>
        {
            var app = Shared.Application.App;
            int uiTid = Environment.CurrentManagedThreadId;
            var order = new List<int>();
            var fired = new List<(int Ms, double Actual, int Tid)>();
            var start = Stopwatch.GetTimestamp();
            var now0 = P.Dispatcher.Now;
            var tasks = new[] { 90, 30, 60 }.Select(ms => app.Spawn(async a =>
            {
                await a.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(ms));
                order.Add(ms);
                fired.Add((ms, Stopwatch.GetElapsedTime(start).TotalMilliseconds, Environment.CurrentManagedThreadId));
            })).ToArray();
            int afterTid = -1; double afterMs = -1;
            P.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(45), () => { afterTid = Environment.CurrentManagedThreadId; afterMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds; });
            PumpUntil(() => tasks.All(x => x.IsCompleted) && afterTid != -1, 10, "timers");
            var elapsedNow = (P.Dispatcher.Now - now0).TotalMilliseconds;
            Console.WriteLine($"[x2] timers: {string.Join(" ", fired.Select(f => $"{f.Ms}ms->{f.Actual:F1}"))} after45->{afterMs:F1} now+{elapsedNow:F1}");
            Assert.SequenceEqual(new[] { 30, 60, 90 }, order, "fire order follows the delays");
            foreach (var f in fired)
            {
                Assert.True(f.Actual >= f.Ms - 1, $"{f.Ms} ms timer not early ({f.Actual:F1} ms)");
                Assert.True(f.Actual <= f.Ms + 500, $"{f.Ms} ms timer within 500 ms ({f.Actual:F1} ms)");
                Assert.Equal(uiTid, f.Tid, "timer continuation on the UI thread");
            }
            Assert.True(afterTid == uiTid && afterMs >= 44 && afterMs <= 545, $"DispatchAfter on the UI thread, real clock ({afterMs:F1} ms)");
            Assert.True(elapsedNow >= 89, $"Dispatcher.Now is the real monotonic clock (+{elapsedNow:F1} ms)");
        });

        W(t, "dispatcher/X2: cross-thread work wakes the UI thread with one WM_GPX_DISPATCH posted to the message-only window per batch; nothing runs before the UI thread handles it", () =>
        {
            nint mw = P.WinDispatcher.MessageWindow;
            for (int i = 0; i < 4; i++) { P.PumpMessages(); Thread.Sleep(2); } // settle earlier work
            int ran = 0, wakes0 = P.WinDispatcher.WakeRequests;
            var producer = new Thread(() => { for (int i = 0; i < 50; i++) P.Dispatcher.DispatchOnMainThread(() => ran++); });
            producer.Start(); producer.Join();
            int posted = RemoveDispatchMessages(mw);
            Console.WriteLine($"[x2] 50 cross-thread items: {posted} WM_GPX_DISPATCH posted, wake requests +{P.WinDispatcher.WakeRequests - wakes0}");
            Assert.Equal(0, ran, "nothing ran on the producer thread or before the message was handled");
            Assert.Equal(1, posted, "exactly one WM_GPX_DISPATCH for the batch of 50");
            Assert.True(P.WinDispatcher.WakeRequests - wakes0 <= 1, "at most one wake-up request (none when an earlier one was still pending)");
            User32.PostMessageW(mw, WindowsDispatcher.WM_GPX_DISPATCH, 0, 0); // hand the removed wake-up back to the real window procedure
            P.PumpMessages();
            Assert.Equal(50, ran, "the window procedure drained the batch on the UI thread");
        });
    }
}
#pragma warning restore CA1416
