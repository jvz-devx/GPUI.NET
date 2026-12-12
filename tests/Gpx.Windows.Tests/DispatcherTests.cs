using System.Diagnostics;
using Gpx.TestShared;

namespace Gpx.Windows.Tests;

/// <summary>The executor on the real Win32 dispatcher (no seeded scheduler), the Windows counterpart of MacDispatcherTests: real
/// background threads, awaits marshalled back through WM_GPX_DISPATCH, cancellation, real-clock timers, one wake-up per batch.</summary>
#pragma warning disable CA1416 // every body runs only on Windows
static class DispatcherTests
{
    static WindowsPlatform P => Shared.Platform;

    static void W(TestRegistry t, string name, Action body) => t.WindowsOnly(name, "Windows only (Win32 message loop)", body);

    static ExecutorChecks Executor() => new(Shared.Application.App, P.Dispatcher, PumpUntil, nativeId: Kernel32.GetCurrentThreadId);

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
        W(t, "dispatcher/X2: background work runs concurrently on real OS threads, never the UI thread (no seeded scheduler)", () => Executor().Concurrency());

        W(t, "dispatcher/X2: awaiting background work inside Spawn resumes on the UI thread with the result", () => Executor().Marshal());

        W(t, "dispatcher/X2: releasing the owning entity cancels the task; the continuation never runs; the token reaches running background work", () =>
        {
            var app = Shared.Application.App;
            DispatcherReleaseChecks.ReleaseCancels(app, PumpUntil, () =>
            {
                for (int i = 0; i < 20; i++) { P.PumpMessages(); Thread.Sleep(5); }
            });
        });

        W(t, "dispatcher/X2: timers use the real clock: not early, within bounds, in order, on the UI thread; Now advances", () => Executor().Timers());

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
