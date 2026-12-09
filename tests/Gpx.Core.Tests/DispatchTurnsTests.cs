using System.Runtime.CompilerServices;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>The turn queue the Linux and Windows dispatchers share: what one drain runs, in which order, and what closing drops. The
/// drain here is the shape both dispatchers use (take under the gate, run without it); their wake-ups are tested in
/// tests/Gpx.Linux.Tests and tests/Gpx.Windows.Tests DispatcherTurnTests.</summary>
static class DispatchTurnsTests
{
    sealed class Queue
    {
        public readonly Lock Gate = new();
        public readonly List<Exception> Reported = [];
        public readonly DispatchTurns Turns;
        public Queue() => Turns = new DispatchTurns(Gate, Reported.Add);
        public void Submit(Action action) { lock (Gate) Turns.Add(action); }
        public int Pending { get { lock (Gate) return Turns.Count; } }
        public bool HasWaiting { get { lock (Gate) return Turns.HasWaiting; } }
        public void Drain()
        {
            lock (Gate) if (!Turns.Take()) return;
            Turns.Run();
        }
        public void Close(bool onUiThread) { lock (Gate) Turns.Close(onUiThread); }
    }

    public static void Register(TestRegistry suite) => suite.Group("dispatch turns", tests =>
    {
        tests.Test("bursts of every size around the buffer growth points run once each in submission order", () =>
        {
            var queue = new Queue();
            var ran = new List<int>();
            int next = 0;
            foreach (int burst in new[] { 1, 2, 15, 16, 17, 31, 32, 33, 64, 1000, 3, 5000, 1 })
            {
                int first = next;
                for (int i = 0; i < burst; i++) { int id = next++; queue.Submit(() => ran.Add(id)); }
                Assert.Equal(burst, queue.Pending);
                Assert.True(queue.HasWaiting, "the burst waits for a turn");
                queue.Drain();
                Assert.Equal(0, queue.Pending);
                Assert.False(queue.HasWaiting);
                Assert.SequenceEqual(Enumerable.Range(first, burst), ran.Skip(first), $"burst of {burst} in submission order");
            }
            Assert.Equal(next, ran.Count);
            lock (queue.Gate) Assert.False(queue.Turns.Take(), "an idle turn has nothing to run");
        });

        tests.Test("pending counts work that has not started: the rest of the turn plus work submitted meanwhile", () =>
        {
            var queue = new Queue();
            var seen = new List<int>();
            queue.Submit(() => seen.Add(queue.Pending));
            queue.Submit(() =>
            {
                queue.Submit(() => seen.Add(queue.Pending));
                queue.Submit(() => { });
                seen.Add(queue.Pending);
            });
            queue.Submit(() => seen.Add(queue.Pending));
            Assert.Equal(3, queue.Pending);
            queue.Drain();
            Assert.SequenceEqual(new[] { 2, 3, 2 }, seen, "inside the first turn");
            Assert.Equal(2, queue.Pending, "work submitted during the turn waits for the next one");
            Assert.True(queue.HasWaiting);
            queue.Drain();
            Assert.SequenceEqual(new[] { 2, 3, 2, 1 }, seen);
            Assert.Equal(0, queue.Pending);
        });

        tests.Test("a drain inside a running item finishes the outer turn first, then newer work, each item once", () =>
        {
            var queue = new Queue();
            var log = new List<string>();
            queue.Submit(() =>
            {
                log.Add("a:start");
                queue.Submit(() => log.Add("d"));
                queue.Drain();
                log.Add("a:end");
            });
            queue.Submit(() => log.Add("b"));
            queue.Submit(() => { log.Add("c"); queue.Submit(() => log.Add("e")); });
            queue.Drain();
            Assert.SequenceEqual(new[] { "a:start", "b", "c", "d", "a:end" }, log.Take(5));
            while (queue.Pending > 0) queue.Drain();
            Assert.SequenceEqual(new[] { "a:start", "b", "c", "d", "a:end", "e" }, log);
        });

        tests.Test("a throwing item is reported and the rest of the turn still runs", () =>
        {
            var queue = new Queue();
            var ran = new List<int>();
            var error = new InvalidOperationException("item 1");
            queue.Submit(() => ran.Add(0));
            queue.Submit(() => throw error);
            queue.Submit(() => ran.Add(2));
            queue.Drain();
            Assert.SequenceEqual(new[] { 0, 2 }, ran);
            Assert.Equal(1, queue.Reported.Count);
            Assert.True(ReferenceEquals(error, queue.Reported[0]), "the item's own exception is reported");
        });

        tests.Test("closing from a running item drops the rest of the turn and the waiting work, and releases them", () =>
        {
            var queue = new Queue();
            int ran = 0;
            queue.Submit(() => ran++);
            queue.Submit(() => { ran++; queue.Close(onUiThread: true); });
            var dropped = Enumerable.Range(0, 40).Select(_ => SubmitTracked(queue, () => ran += 100)).ToArray();
            queue.Drain();
            Assert.Equal(2, ran, "nothing after the item that closed the queue");
            Assert.Equal(0, queue.Pending);
            var late = Enumerable.Range(0, 40).Select(_ => SubmitTracked(queue, () => ran += 100)).ToArray();
            queue.Close(onUiThread: true);
            Assert.Equal(0, queue.Pending, "closing drops the waiting work");
            queue.Drain();
            Assert.Equal(2, ran);
            GC.Collect();
            Assert.True(dropped.Concat(late).All(reference => !reference.IsAlive), "dropped work is no longer referenced");
            GC.KeepAlive(queue);
        });

        tests.Test("closing from another thread stops the turn before its next item", () =>
        {
            var queue = new Queue();
            int ran = 0;
            using var started = new ManualResetEventSlim();
            using var stopped = new ManualResetEventSlim();
            queue.Submit(() =>
            {
                ran++;
                started.Set();
                Assert.True(stopped.Wait(TimeSpan.FromSeconds(10)), "the other thread did not close the queue");
            });
            var dropped = Enumerable.Range(0, 40).Select(_ => SubmitTracked(queue, () => ran += 100)).ToArray();
            var stopper = new Thread(() =>
            {
                Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
                queue.Close(onUiThread: false);
                stopped.Set();
            }) { IsBackground = true };
            stopper.Start();
            queue.Drain();
            Assert.True(stopper.Join(TimeSpan.FromSeconds(10)));
            Assert.Equal(1, ran, "only the item that was already running");
            Assert.Equal(0, queue.Pending);
            GC.Collect();
            Assert.True(dropped.All(reference => !reference.IsAlive), "dropped work is no longer referenced");
            GC.KeepAlive(queue);
        });

        tests.Test("producers on four threads racing the draining thread lose nothing and keep their own order", () =>
        {
            var queue = new Queue();
            const int producers = 4, each = 20_000;
            var last = new int[producers];
            Array.Fill(last, -1);
            int ran = 0, outOfOrder = 0;
            using var start = new ManualResetEventSlim();
            var threads = Enumerable.Range(0, producers).Select(producer => new Thread(() =>
            {
                start.Wait();
                for (int i = 0; i < each; i++)
                {
                    int item = i;
                    queue.Submit(() => { if (last[producer] != item - 1) outOfOrder++; last[producer] = item; ran++; });
                }
            }) { IsBackground = true }).ToArray();
            foreach (var thread in threads) thread.Start();
            start.Set();
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (ran < producers * each && DateTime.UtcNow < deadline) queue.Drain();
            foreach (var thread in threads) Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
            while (queue.Pending > 0) queue.Drain();
            Assert.Equal(producers * each, ran);
            Assert.Equal(0, outOfOrder);
        });
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference SubmitTracked(Queue queue, Action body)
    {
        var target = new object();
        queue.Submit(() => { GC.KeepAlive(target); body(); });
        return new WeakReference(target);
    }
}
