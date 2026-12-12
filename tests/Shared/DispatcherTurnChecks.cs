using System.Runtime.CompilerServices;
using Gpx.Testing;

namespace Gpx.TestShared;

/// <summary>The native dispatchers expose different wake-up mechanisms but share these turn and ownership rules.</summary>
sealed class DispatcherTurnChecks(IPlatformDispatcher dispatcher, Action drain, Func<int> pending, Action stop)
{
    public void Bursts(Action<int, int> beforeDrain, Action<int, int>? afterDrain = null)
    {
        var ran = new List<int>();
        int next = 0, bursts = 0;
        foreach (int burst in new[] { 1, 2, 15, 16, 17, 31, 32, 33, 64, 1000, 3, 5000, 1 })
        {
            int first = next;
            for (int i = 0; i < burst; i++)
            {
                int id = next++;
                dispatcher.DispatchOnMainThread(() => ran.Add(id));
            }
            Assert.Equal(burst, pending());
            beforeDrain(++bursts, burst);
            drain();
            Assert.Equal(0, pending());
            afterDrain?.Invoke(bursts, burst);
            Assert.SequenceEqual(Enumerable.Range(first, burst), ran.Skip(first), $"burst of {burst} in submission order");
        }
        Assert.Equal(next, ran.Count);
    }

    public void StopFromItem(Action afterDrain, Action? afterIdle = null, Action? beforeDrain = null)
    {
        int ran = 0;
        dispatcher.DispatchOnMainThread(() => ran++);
        dispatcher.DispatchOnMainThread(() =>
        {
            ran++;
            stop();
            dispatcher.DispatchOnMainThread(() => ran += 100);
        });
        var dropped = TrackDropped(() => ran += 100);
        beforeDrain?.Invoke();
        drain();
        Assert.Equal(2, ran, "nothing after the item that stopped the dispatcher");
        Assert.Equal(0, pending());
        afterDrain();
        drain();
        afterIdle?.Invoke();
        Assert.Equal(2, ran);
        AssertReleased(dropped);
    }

    public void StopFromOtherThread(Action? afterDrain = null)
    {
        int ran = 0;
        using var started = new ManualResetEventSlim();
        using var stopped = new ManualResetEventSlim();
        dispatcher.DispatchOnMainThread(() =>
        {
            ran++;
            started.Set();
            Assert.True(stopped.Wait(TimeSpan.FromSeconds(10)), "the other thread did not stop the dispatcher");
        });
        var dropped = TrackDropped(() => ran += 100);
        var stopper = new Thread(() =>
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
            stop();
            stopped.Set();
        }) { IsBackground = true };
        stopper.Start();
        drain();
        Assert.True(stopper.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, ran, "only the item that was already running");
        Assert.Equal(0, pending());
        afterDrain?.Invoke();
        AssertReleased(dropped);
    }

    WeakReference[] TrackDropped(Action body) => Enumerable.Range(0, 40).Select(_ => SubmitTracked(body)).ToArray();

    [MethodImpl(MethodImplOptions.NoInlining)]
    WeakReference SubmitTracked(Action body)
    {
        var target = new object();
        dispatcher.DispatchOnMainThread(() =>
        {
            GC.KeepAlive(target);
            body();
        });
        return new WeakReference(target);
    }

    void AssertReleased(WeakReference[] dropped)
    {
        GC.Collect();
        Assert.True(dropped.All(reference => !reference.IsAlive), "dropped work is no longer referenced");
        GC.KeepAlive(dispatcher);
    }
}
