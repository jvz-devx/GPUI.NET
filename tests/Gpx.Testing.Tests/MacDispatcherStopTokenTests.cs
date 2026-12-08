using Gpx.Headless;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Testing.Tests;

#pragma warning disable CA1416
static class MacDispatcherStopTokenTests
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static void Register(TestRegistry tests)
    {
        tests.Test("mac dispatcher: Mac shutdown cancels the dispatcher token and discards posts", () =>
        {
            using var wake = new ManualResetEventSlim();
            Action? posted = null;
            int mainThread = Environment.CurrentManagedThreadId;
            var dispatcher = new MacDispatcher(post: action => { posted = action; wake.Set(); },
                isMainThread: () => Environment.CurrentManagedThreadId == mainThread);
            VerifyStop(dispatcher, dispatcher.Shutdown, () => posted!.Invoke(), wake);
        });

        tests.Test("mac dispatcher: shutdown during injected Mac post signals outside the queue lock", () =>
        {
            MacDispatcher mac = null!;
            Action? posted = null;
            mac = new MacDispatcher(post: action => { posted = action; StopWhilePosting(mac, mac.Shutdown); });
            VerifyReentrantStop(mac, () => posted!.Invoke());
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
