using static Gpx.TestShared.DispatcherStopChecks;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
static class DispatcherStopTokenTests
{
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
}
