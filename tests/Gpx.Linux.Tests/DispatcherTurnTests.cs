using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Interop;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>What one Drain turn of the Linux dispatcher runs, in which order, what Dispose drops, and which eventfd calls it makes
/// (counted through an injected descriptor; the last test uses the real eventfd under poll).</summary>
static class DispatcherTurnTests
{
    public static void Register(TestRegistry suite) => suite.Group("dispatcher/turn", tests =>
    {
        tests.LinuxTest("bursts of every size around the buffer growth points run once each in submission order, one eventfd write and one read per burst",
            () => { if (OperatingSystem.IsLinux()) Bursts(); });
        tests.LinuxTest("a turn with nothing queued and no wakeup pending makes no eventfd call",
            () => { if (OperatingSystem.IsLinux()) IdleTurn(); });
        tests.LinuxTest("pending counts work that has not started: the rest of the turn plus work submitted meanwhile",
            () => { if (OperatingSystem.IsLinux()) PendingCount(); });
        tests.LinuxTest("a drain inside a running item finishes the outer turn first, then newer work, each item once",
            () => { if (OperatingSystem.IsLinux()) NestedDrain(); });
        tests.LinuxTest("dispose from a running item drops the rest of the turn and later submissions, releases them and closes the eventfd once",
            () => { if (OperatingSystem.IsLinux()) DisposeFromItem(); });
        tests.LinuxTest("dispose from another thread stops the turn before its next item",
            () => { if (OperatingSystem.IsLinux()) DisposeFromOtherThread(); });
        tests.LinuxTest("the eventfd is readable exactly while work waits: four producers and a poll loop miss no wakeup and keep each producer's order",
            () => { if (OperatingSystem.IsLinux()) PollLoop(); });
    });

    [SupportedOSPlatform("linux")]
    static void Bursts()
    {
        var wake = new CountingWakeFd();
        using var dispatcher = new LinuxDispatcher(wake: wake);
        var ran = new List<int>();
        int next = 0, bursts = 0;
        foreach (int burst in new[] { 1, 2, 15, 16, 17, 31, 32, 33, 64, 1000, 3, 5000, 1 })
        {
            int first = next;
            for (int i = 0; i < burst; i++) { int id = next++; dispatcher.DispatchOnMainThread(() => ran.Add(id)); }
            bursts++;
            Assert.Equal(burst, dispatcher.Pending);
            Assert.Equal(bursts, wake.Writes, $"one eventfd write for a burst of {burst}");
            Assert.True(wake.Readable, "the eventfd is readable while the burst waits");
            dispatcher.Drain();
            Assert.Equal(0, dispatcher.Pending);
            Assert.Equal(bursts, wake.Reads, $"one eventfd read for a burst of {burst}");
            Assert.False(wake.Readable, "the turn cleared the wakeup");
            Assert.SequenceEqual(Enumerable.Range(first, burst), ran.Skip(first), $"burst of {burst} in submission order");
        }
        Assert.Equal(next, ran.Count);
        Assert.Equal(0, wake.ReadsWhileEmpty, "no read of an eventfd that had nothing to clear");
    }

    [SupportedOSPlatform("linux")]
    static void IdleTurn()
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

    [SupportedOSPlatform("linux")]
    static void PendingCount()
    {
        using var dispatcher = new LinuxDispatcher(wake: new CountingWakeFd());
        var seen = new List<int>();
        dispatcher.DispatchOnMainThread(() => seen.Add(dispatcher.Pending));
        dispatcher.DispatchOnMainThread(() =>
        {
            dispatcher.DispatchOnMainThread(() => seen.Add(dispatcher.Pending));
            dispatcher.DispatchOnMainThread(() => { });
            seen.Add(dispatcher.Pending);
        });
        dispatcher.DispatchOnMainThread(() => seen.Add(dispatcher.Pending));
        Assert.Equal(3, dispatcher.Pending);
        dispatcher.Drain();
        Assert.SequenceEqual(new[] { 2, 3, 2 }, seen, "inside the first turn");
        Assert.Equal(2, dispatcher.Pending, "work submitted during the turn waits for the next one");
        dispatcher.Drain();
        Assert.SequenceEqual(new[] { 2, 3, 2, 1 }, seen);
        Assert.Equal(0, dispatcher.Pending);
    }

    [SupportedOSPlatform("linux")]
    static void NestedDrain()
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

    [SupportedOSPlatform("linux")]
    static void DisposeFromItem()
    {
        var wake = new CountingWakeFd();
        var dispatcher = new LinuxDispatcher(wake: wake);
        int ran = 0;
        dispatcher.DispatchOnMainThread(() => ran++);
        dispatcher.DispatchOnMainThread(() => { ran++; dispatcher.Dispose(); dispatcher.DispatchOnMainThread(() => ran += 100); });
        var dropped = Enumerable.Range(0, 40).Select(_ => SubmitTracked(dispatcher, () => ran += 100)).ToArray();
        dispatcher.Drain();
        Assert.Equal(2, ran, "nothing after the item that disposed the dispatcher");
        Assert.Equal(0, dispatcher.Pending);
        Assert.Equal(-1, dispatcher.WakeFd);
        dispatcher.Drain();
        dispatcher.Dispose();
        Assert.Equal(2, ran);
        Assert.Equal(1, wake.Closes);
        Assert.Equal(0, wake.CallsAfterClose, "eventfd calls on the closed descriptor");
        GC.Collect();
        Assert.True(dropped.All(reference => !reference.IsAlive), "dropped work is no longer referenced");
        GC.KeepAlive(dispatcher);
    }

    [SupportedOSPlatform("linux")]
    static void DisposeFromOtherThread()
    {
        var wake = new CountingWakeFd();
        var dispatcher = new LinuxDispatcher(wake: wake);
        int ran = 0;
        using var started = new ManualResetEventSlim();
        using var stopped = new ManualResetEventSlim();
        dispatcher.DispatchOnMainThread(() =>
        {
            ran++;
            started.Set();
            Assert.True(stopped.Wait(TimeSpan.FromSeconds(10)), "the other thread did not dispose the dispatcher");
        });
        var dropped = Enumerable.Range(0, 40).Select(_ => SubmitTracked(dispatcher, () => ran += 100)).ToArray();
        var stopper = new Thread(() =>
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
            dispatcher.Dispose();
            stopped.Set();
        }) { IsBackground = true };
        stopper.Start();
        dispatcher.Drain();
        Assert.True(stopper.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, ran, "only the item that was already running");
        Assert.Equal(0, dispatcher.Pending);
        dispatcher.Drain();
        Assert.Equal(1, wake.Closes);
        Assert.Equal(0, wake.CallsAfterClose, "eventfd calls on the closed descriptor");
        GC.Collect();
        Assert.True(dropped.All(reference => !reference.IsAlive), "dropped work is no longer referenced");
        GC.KeepAlive(dispatcher);
    }

    /// <summary>The run loop's shape on the real eventfd: block in poll, drain, repeat. A wakeup that is lost shows as a poll that
    /// times out while work waits; a wakeup that is never cleared shows as a readable eventfd with nothing pending.</summary>
    [SupportedOSPlatform("linux")]
    static void PollLoop()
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
            Assert.True(Readable(dispatcher.WakeFd, 10_000), $"no wakeup within 10 s with {producers * each - ran} items outstanding");
            dispatcher.Drain();
            turns++;
            int before = dispatcher.Pending;
            bool readable = Readable(dispatcher.WakeFd, 0);
            int after = dispatcher.Pending;
            if (before > 0) Assert.True(readable, "work waits but the eventfd is not readable");
            if (readable) Assert.True(after > 0, "the eventfd is readable but nothing waits");
        }
        foreach (var thread in threads) Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(producers * each, ran);
        Assert.Equal(0, outOfOrder);
        Assert.Equal(0, dispatcher.Pending);
        Assert.False(Readable(dispatcher.WakeFd, 0), "idle again: the eventfd is clear");
        Assert.True(turns > 1, "the items arrived over more than one turn");
    }

    [SupportedOSPlatform("linux")]
    static unsafe bool Readable(int fd, int timeoutMs)
    {
        var poll = new LibC.PollFd { fd = fd, events = LibC.POLLIN };
        return LibC.poll(&poll, 1, timeoutMs) == 1 && (poll.revents & LibC.POLLIN) != 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [SupportedOSPlatform("linux")]
    static WeakReference SubmitTracked(LinuxDispatcher dispatcher, Action body)
    {
        var target = new object();
        dispatcher.DispatchOnMainThread(() => { GC.KeepAlive(target); body(); });
        return new WeakReference(target);
    }

    /// <summary>An eventfd model that counts the calls: a write makes it readable, a read clears it. The dispatcher calls it under its
    /// lock, so plain fields are enough.</summary>
    sealed class CountingWakeFd : IDispatcherWakeFd
    {
        public int Writes, Reads, ReadsWhileEmpty, Closes, CallsAfterClose;
        public bool Readable;

        public int Open() => 23;
        public void Signal(int fd) { Check(fd); Writes++; Readable = true; }
        public void Clear(int fd) { Check(fd); Reads++; if (!Readable) ReadsWhileEmpty++; Readable = false; }
        public void Close(int fd) { Check(fd); Closes++; }
        void Check(int fd) { if (Closes != 0 || fd != 23) CallsAfterClose++; }
    }
}
