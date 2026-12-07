using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class DispatcherCloseTests
{
    public static void Register(TestRegistry suite) => suite.Group("x2/dispatcher/close", tests =>
    {
        tests.LinuxTest("drops direct and delayed submissions after close", () => { if (OperatingSystem.IsLinux()) AfterClose(); });
        tests.LinuxTest("waits for an in-flight eventfd write before close", () => { if (OperatingSystem.IsLinux()) DuringWrite(); });
        tests.LinuxTest("waits for an in-flight timer arm and ignores its stale callback", () => { if (OperatingSystem.IsLinux()) DuringArm(); });
    });

    [SupportedOSPlatform("linux")]
    static void AfterClose()
    {
        var clock = new ManualDispatcherClock();
        using var wake = new FakeWakeFd();
        using var dispatcher = new LinuxDispatcher(clock, wake);
        dispatcher.DispatchOnMainThread(() => { });
        dispatcher.Dispose();
        dispatcher.Dispose();
        dispatcher.DispatchOnMainThread(() => { });
        dispatcher.DispatchAfter(TimeSpan.Zero, () => { });
        dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(1), () => { });
        Assert.Equal(-1, dispatcher.WakeFd);
        Assert.Equal(0, dispatcher.Pending);
        Assert.Equal(0, clock.ActiveCount);
        Assert.Equal(1, wake.CloseCount);
        dispatcher.Drain();
        Assert.Equal(0, wake.IOAfterClose);
    }

    [SupportedOSPlatform("linux")]
    static void DuringWrite()
    {
        using var wake = new FakeWakeFd();
        using var dispatcher = new LinuxDispatcher(wake: wake);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        wake.BeforeWrite = () => Hold(entered, release);
        var submit = Task.Run(() => dispatcher.DispatchOnMainThread(() => { }));
        RaceClose(dispatcher, wake, entered, release, submit);
        Assert.Equal(0, wake.IOAfterClose, "an eventfd write used a closed descriptor");
    }

    [SupportedOSPlatform("linux")]
    static void DuringArm()
    {
        using var wake = new FakeWakeFd();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var clock = new ManualDispatcherClock { Arming = () => Hold(entered, release) };
        using var dispatcher = new LinuxDispatcher(clock, wake);
        var submit = Task.Run(() => dispatcher.DispatchAfter(TimeSpan.FromSeconds(1), () => { }));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        var staleWake = clock.CaptureCreatedWake();
        RaceClose(dispatcher, wake, entered, release, submit);
        staleWake();
        Assert.Equal(0, clock.ActiveCount);
        Assert.Equal(0, dispatcher.Pending);
        Assert.Equal(0, wake.IOAfterClose);
    }

    [SupportedOSPlatform("linux")]
    static void RaceClose(LinuxDispatcher dispatcher, FakeWakeFd wake, ManualResetEventSlim entered, ManualResetEventSlim release, Task submit)
    {
        using var disposing = new ManualResetEventSlim();
        Task? dispose = null;
        bool closedWhileBusy;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            dispose = Task.Run(() => { disposing.Set(); dispatcher.Dispose(); });
            Assert.True(disposing.Wait(TimeSpan.FromSeconds(5)));
            closedWhileBusy = wake.Closed.Wait(TimeSpan.FromMilliseconds(250));
        }
        finally
        {
            release.Set();
            Assert.True(Task.WaitAll(dispose is null ? [submit] : [submit, dispose], TimeSpan.FromSeconds(5)));
        }
        Assert.False(closedWhileBusy, $"close overtook an in-flight operation; I/O after close: {wake.IOAfterClose}");
        Assert.Equal(1, wake.CloseCount);
    }

    static void Hold(ManualResetEventSlim entered, ManualResetEventSlim release)
    {
        entered.Set();
        Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
    }

    sealed class FakeWakeFd : IDispatcherWakeFd, IDisposable
    {
        public ManualResetEventSlim Closed { get; } = new();
        public Action? BeforeWrite { get; set; }
        public int CloseCount;
        public int IOAfterClose;

        public int Open() => 23;
        public void Signal(int fd) { BeforeWrite?.Invoke(); CheckOpen(); }
        public void Clear(int fd) => CheckOpen();
        public void Close(int fd) { Interlocked.Increment(ref CloseCount); Closed.Set(); }
        void CheckOpen() { if (Closed.IsSet) Interlocked.Increment(ref IOAfterClose); }
        public void Dispose() => Closed.Dispose();
    }
}
