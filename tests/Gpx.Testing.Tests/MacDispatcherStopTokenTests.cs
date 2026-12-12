using static Gpx.TestShared.DispatcherStopChecks;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Testing.Tests;

#pragma warning disable CA1416
static class MacDispatcherStopTokenTests
{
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
}
