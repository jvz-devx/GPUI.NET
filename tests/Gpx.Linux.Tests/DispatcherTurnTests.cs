using Gpx.TestShared;

namespace Gpx.Linux.Tests;

/// <summary>What one Drain turn of the Linux dispatcher runs, what Dispose drops, and which eventfd calls it makes (counted through an
/// injected descriptor; the last test uses the real eventfd under poll). The shared turn queue's own ordering is tested in
/// tests/Gpx.Core.Tests/DispatchTurnsTests.cs.</summary>
static class DispatcherTurnTests
{
    public static void Register(TestRegistry suite) => suite.Group("dispatcher/turn", tests =>
    {
        tests.LinuxTest("bursts of every size around the buffer growth points run once each in submission order, one eventfd write and one read per burst",
            Env.IsLinux ? DispatcherTurnCases.Bursts : null);
        tests.LinuxTest("a turn with nothing queued and no wakeup pending makes no eventfd call",
            Env.IsLinux ? DispatcherTurnCases.IdleTurn : null);
        tests.LinuxTest("a drain inside a running item finishes the outer turn first, then newer work, each item once",
            Env.IsLinux ? DispatcherTurnCases.NestedDrain : null);
        tests.LinuxTest("dispose from a running item drops the rest of the turn and later submissions, releases them and closes the eventfd once",
            Env.IsLinux ? DispatcherTurnCases.DisposeFromItem : null);
        tests.LinuxTest("dispose from another thread stops the turn before its next item",
            Env.IsLinux ? DispatcherTurnCases.DisposeFromOtherThread : null);
        tests.LinuxTest("the eventfd is readable exactly while work waits: four producers and a poll loop miss no wakeup and keep each producer's order",
            Env.IsLinux ? DispatcherTurnCases.PollLoop : null);
    });
}

[SupportedOSPlatform("linux")]
static class DispatcherTurnCases
{
    internal static void Bursts()
    {
        var wake = new CountingWakeFd();
        using var dispatcher = new LinuxDispatcher(wake: wake);
        Checks(dispatcher).Bursts((bursts, burst) =>
        {
            Assert.Equal(bursts, wake.Writes, $"one eventfd write for a burst of {burst}");
            Assert.True(wake.Readable, "the eventfd is readable while the burst waits");
        }, (bursts, burst) =>
        {
            Assert.Equal(bursts, wake.Reads, $"one eventfd read for a burst of {burst}");
            Assert.False(wake.Readable, "the turn cleared the wakeup");
        });
        Assert.Equal(0, wake.ReadsWhileEmpty, "no read of an eventfd that had nothing to clear");
    }

    internal static void IdleTurn()
    {
        var wake = new CountingWakeFd();
        using var dispatcher = new LinuxDispatcher(wake: wake);
        for (int i = 0; i < 100; i++) dispatcher.Drain();
        Assert.Equal(0, wake.Reads + wake.Writes, "eventfd calls of 100 idle turns before any work");
        int ran = 0;
        dispatcher.DispatchOnMainThread(() => ran++);
        dispatcher.Drain();
        Assert.Equal(1, ran);
        for (int i = 0; i < 100; i++) dispatcher.Drain();
        Assert.Equal(1, wake.Writes);
        Assert.Equal(1, wake.Reads, "eventfd reads of one busy turn and 100 idle turns");
        // Work queued during a turn re-arms the wakeup once; the turn that runs it clears it once.
        dispatcher.DispatchOnMainThread(() => dispatcher.DispatchOnMainThread(() => ran++));
        dispatcher.Drain();
        Assert.True(wake.Readable, "work queued during the turn keeps the eventfd readable");
        Assert.Equal(3, wake.Writes);
        dispatcher.Drain();
        Assert.Equal(2, ran);
        Assert.False(wake.Readable);
        for (int i = 0; i < 100; i++) dispatcher.Drain();
        Assert.Equal(3, wake.Reads);
        Assert.Equal(0, wake.ReadsWhileEmpty);
    }

    internal static void NestedDrain()
    {
        var wake = new CountingWakeFd();
        using var dispatcher = new LinuxDispatcher(wake: wake);
        var log = new List<string>();
        dispatcher.DispatchOnMainThread(() =>
        {
            log.Add("a:start");
            dispatcher.DispatchOnMainThread(() => log.Add("d"));
            dispatcher.Drain();
            log.Add("a:end");
        });
        dispatcher.DispatchOnMainThread(() => log.Add("b"));
        dispatcher.DispatchOnMainThread(() => { log.Add("c"); dispatcher.DispatchOnMainThread(() => log.Add("e")); });
        dispatcher.Drain();
        Assert.SequenceEqual(new[] { "a:start", "b", "c", "d", "a:end" }, log.Take(5));
        if (dispatcher.Pending > 0) Assert.True(wake.Readable, "work waits, so the eventfd is readable");
        while (dispatcher.Pending > 0) dispatcher.Drain();
        Assert.SequenceEqual(new[] { "a:start", "b", "c", "d", "a:end", "e" }, log);
        Assert.False(wake.Readable);
    }

    static DispatcherTurnChecks Checks(LinuxDispatcher dispatcher) =>
        new(dispatcher, dispatcher.Drain, () => dispatcher.Pending, dispatcher.Dispose);

    internal static void DisposeFromItem()
    {
        var wake = new CountingWakeFd();
        var dispatcher = new LinuxDispatcher(wake: wake);
        Checks(dispatcher).StopFromItem(() => Assert.Equal(-1, dispatcher.WakeFd), () =>
        {
            dispatcher.Dispose();
            wake.AssertClosed();
        });
    }

    internal static void DisposeFromOtherThread()
    {
        var wake = new CountingWakeFd();
        var dispatcher = new LinuxDispatcher(wake: wake);
        Checks(dispatcher).StopFromOtherThread(() =>
        {
            dispatcher.Drain();
            wake.AssertClosed();
        });
    }

    /// <summary>The run loop's shape on the real eventfd: block in poll, drain, repeat. A wakeup that is lost shows as a poll that
    /// times out while work waits; a wakeup that is never cleared shows as a readable eventfd with nothing pending.</summary>
    internal static void PollLoop()
    {
        using var dispatcher = new LinuxDispatcher();
        const int producers = 4, each = 5_000;
        var last = new int[producers];
        Array.Fill(last, -1);
        int ran = 0, outOfOrder = 0, turns = 0;
        using var start = new ManualResetEventSlim();
        var threads = Enumerable.Range(0, producers).Select(producer => new Thread(() =>
        {
            start.Wait();
            for (int i = 0; i < each; i++)
            {
                int item = i;
                dispatcher.DispatchOnMainThread(() => { if (last[producer] != item - 1) outOfOrder++; last[producer] = item; ran++; });
                // Uneven pacing, so some submissions land in an idle loop and some in a running turn.
                if ((i + producer) % 64 == 0) Thread.Sleep(1);
                else if ((i & 7) == 0) Thread.Yield();
            }
        }) { IsBackground = true }).ToArray();
        foreach (var thread in threads) thread.Start();
        start.Set();
        while (ran < producers * each)
        {
            Assert.True(Env.Readable(dispatcher.WakeFd, 10_000), $"no wakeup within 10 s with {producers * each - ran} items outstanding");
            dispatcher.Drain();
            turns++;
            int before = dispatcher.Pending;
            bool readable = Env.Readable(dispatcher.WakeFd, 0);
            int after = dispatcher.Pending;
            if (before > 0) Assert.True(readable, "work waits but the eventfd is not readable");
            if (readable) Assert.True(after > 0, "the eventfd is readable but nothing waits");
        }
        foreach (var thread in threads) Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(producers * each, ran);
        Assert.Equal(0, outOfOrder);
        Assert.Equal(0, dispatcher.Pending);
        Assert.False(Env.Readable(dispatcher.WakeFd, 0), "idle again: the eventfd is clear");
        Assert.True(turns > 1, "the items arrived over more than one turn");
    }

    /// <summary>An eventfd model that counts the calls: a write makes it readable, a read clears it. The dispatcher calls it under its
    /// lock, so plain fields are enough.</summary>
    sealed class CountingWakeFd : IDispatcherWakeFd
    {
        public int Writes, Reads, ReadsWhileEmpty, Closes, CallsAfterClose;
        public bool Readable;

        public void AssertClosed()
        {
            Assert.Equal(1, Closes);
            Assert.Equal(0, CallsAfterClose, "eventfd calls on the closed descriptor");
        }

        public int Open() => 23;
        public void Signal(int fd) { Check(fd); Writes++; Readable = true; }
        public void Clear(int fd) { Check(fd); Reads++; if (!Readable) ReadsWhileEmpty++; Readable = false; }
        public void Close(int fd) { Check(fd); Closes++; }
        void Check(int fd) { if (Closes != 0 || fd != 23) CallsAfterClose++; }
    }
}
