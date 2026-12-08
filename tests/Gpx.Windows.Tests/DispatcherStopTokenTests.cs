using Gpx.Headless;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
static class DispatcherStopTokenTests
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static void Register(TestRegistry tests)
    {
        tests.Test("windows dispatcher: Windows stop releases pending and future Send", () =>
        {
            using var posted = new ManualResetEventSlim();
            var dispatcher = new WindowsDispatcher(postWake: _ => posted.Set()) { MessageWindow = 1 };
            VerifyStop(dispatcher, dispatcher.Shutdown, dispatcher.Drain, posted);
        });

        tests.Test("windows dispatcher: shutdown during injected Windows wake signals outside the queue lock", () =>
        {
            WindowsDispatcher windows = null!;
            windows = new WindowsDispatcher(postWake: _ => StopWhilePosting(windows, windows.Shutdown)) { MessageWindow = 1 };
            VerifyReentrantStop(windows, windows.Drain);
        });
    }

    static void StopWhilePosting(IPlatformDispatcher dispatcher, Action stop)
    {
        stop();
        Assert.False(DispatcherLifecycle.ShutdownToken(dispatcher).IsCancellationRequested, "stop signaled while the post held the queue lock");
    }

    static void VerifyReentrantStop(IPlatformDispatcher dispatcher, Action deliver)
    {
        var token = DispatcherLifecycle.ShutdownToken(dispatcher);
        using var stopped = new ManualResetEventSlim();
        using var registration = token.Register(() => stopped.Set());
        dispatcher.DispatchOnMainThread(() => throw new Exception("discarded callback ran"));
        Assert.True(stopped.Wait(Timeout), "dispatcher did not signal after the post released the lock");
        Assert.True(token.IsCancellationRequested);
        deliver();
    }

    static void VerifyStop(IPlatformDispatcher dispatcher, Action stop, Action deliver, ManualResetEventSlim posted)
    {
        var core = new AppCore(new HeadlessPlatform());
        var context = new MainThreadSynchronizationContext(dispatcher, core);
        var token = DispatcherLifecycle.ShutdownToken(dispatcher);
        int calls = 0;
        var pending = Task.Run(() => context.Send(_ => Interlocked.Increment(ref calls), null));
        try
        {
            Assert.True(posted.Wait(Timeout), "Send did not reach the dispatcher");
            stop();
            Assert.True(pending.Wait(TimeSpan.FromMilliseconds(500)), "pending Send did not return after dispatcher stop");
            Assert.True(token.IsCancellationRequested);
            var future = Task.Run(() => context.Send(_ => Interlocked.Increment(ref calls), null));
            Assert.True(future.Wait(Timeout), "future Send did not return after dispatcher stop");
            context.Send(_ => Interlocked.Increment(ref calls), null);
            deliver();
            Assert.Equal(0, calls);
            Assert.False(core.ShutdownToken.IsCancellationRequested);
        }
        finally { DispatcherLifecycle.Stop(dispatcher); }
    }
}
