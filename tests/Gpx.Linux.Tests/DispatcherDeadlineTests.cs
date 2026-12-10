using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class DispatcherDeadlineTests
{
    public static void Register(TestRegistry suite)
    {
        // 9cddd45
        suite.LinuxTest("regress/dispatcher: timers run in (deadline, submission) order through one alarm despite late newest-first delivery",
            () => { if (OperatingSystem.IsLinux()) Order(); });
        suite.Group("x2/dispatcher/DispatchAfter", Cases);
    }

    static void Cases(TestRegistry tests)
    {
        tests.LinuxTest("an early alarm does not deliver a callback", () => { if (OperatingSystem.IsLinux()) Early(); });
        tests.LinuxTest("delivers an outstanding deadline across signed timestamp wrap", () => { if (OperatingSystem.IsLinux()) Wrap(); });
        tests.LinuxTest("shared real alarm does not retain a completed caller's execution context", () => { if (OperatingSystem.IsLinux()) Context(); });
        tests.LinuxTest("can create the first real alarm when context flow is already suppressed", () => { if (OperatingSystem.IsLinux()) Suppressed(); });
        tests.LinuxTest("dispose drops future and already posted timer callbacks", () => { if (OperatingSystem.IsLinux()) Cancel(); });
        tests.LinuxTest("rejects over-range delays and delivers the maximum without shortening it", () => { if (OperatingSystem.IsLinux()) DelayRange(); });
    }

    // Late: a zero-delay timer registered after the final advance, when every earlier deadline is overdue. The pinned case is
    // the x2 test 90823d8 replaced: 90, 30, 60 and 30 ms at once, then zero delay after 100 ms runs first, tie, middle, last, now.
    [SupportedOSPlatform("linux")]
    static void Order()
    {
        OrderCase([(0, 90), (0, 30), (0, 60), (0, 30)], late: true);
        Prop.ForAll(g => (Steps: g.List(1, 12, s => (Advance: s.Int(0, 40), Delay: s.Pick(0, 0, s.Int(0, 90)))), Late: g.Bool()),
            x => OrderCase(x.Steps, x.Late));
    }

    [SupportedOSPlatform("linux")]
    static void OrderCase(List<(int Advance, int Delay)> steps, bool late)
    {
        var clock = new ManualDispatcherClock();
        using var dispatcher = new LinuxDispatcher(clock);
        var order = new List<int>();
        var expected = new List<(int Deadline, int Id)>();
        int now = 0;
        for (int id = 0; id < steps.Count; id++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(steps[id].Advance));
            now += steps[id].Advance;
            int captured = id;
            dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(steps[id].Delay), () => order.Add(captured));
            expected.Add((now + steps[id].Delay, id));
            Assert.Equal(steps.Take(id + 1).Any(step => step.Delay > 0) ? 1 : 0, clock.ActiveCount, "every deadline shares one alarm");
        }
        clock.Advance(TimeSpan.FromMilliseconds(100));
        if (late)
        {
            dispatcher.DispatchAfter(TimeSpan.Zero, () => order.Add(steps.Count));
            expected.Add((now + 100, steps.Count));
        }
        clock.DeliverDueNewestFirst();
        dispatcher.Drain();
        Assert.SequenceEqual(expected.OrderBy(e => e.Deadline).ThenBy(e => e.Id).Select(e => e.Id), order);
    }

    [SupportedOSPlatform("linux")]
    static void Early()
    {
        var clock = new ManualDispatcherClock();
        using var dispatcher = new LinuxDispatcher(clock);
        dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(10), () => { });
        clock.FireEarly();
        Assert.Equal(0, dispatcher.Pending);
        Assert.Equal(1, clock.ArmedCount);
    }

    [SupportedOSPlatform("linux")]
    static void Wrap()
    {
        var clock = new ManualDispatcherClock(long.MaxValue - 5_000_000);
        using var dispatcher = new LinuxDispatcher(clock);
        bool ran = false;
        dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(10), () => ran = true);
        clock.Advance(TimeSpan.FromMilliseconds(10));
        clock.DeliverDueNewestFirst();
        dispatcher.Drain();
        Assert.True(ran, "the deadline has passed even though the timestamp wrapped");
    }

    [SupportedOSPlatform("linux")]
    static void Context()
    {
        using var dispatcher = new LinuxDispatcher();
        bool ran = false;
        var marker = RegisterWithAmbientValue(dispatcher, () => ran = true);
        using (ExecutionContext.SuppressFlow())
            dispatcher.DispatchAfter(TimeSpan.FromDays(1), () => { });
        Assert.True(SpinWait.SpinUntil(() => { dispatcher.Drain(); return ran; }, TimeSpan.FromSeconds(5)));
        Assert.True(SpinWait.SpinUntil(() =>
        {
            GC.Collect();
            return !marker.IsAlive;
        }, TimeSpan.FromSeconds(2)), "the unrelated alarm must not root the first caller's AsyncLocal value");
    }

    [SupportedOSPlatform("linux")]
    static void Cancel()
    {
        var clock = new ManualDispatcherClock();
        using var dispatcher = new LinuxDispatcher(clock);
        int calls = 0;
        var posted = RegisterTarget(dispatcher, TimeSpan.FromMilliseconds(10), () => calls++);
        var future = RegisterTarget(dispatcher, TimeSpan.FromDays(1), () => calls++);
        var staleWake = clock.CaptureWake();
        dispatcher.DispatchOnMainThread(dispatcher.Dispose);
        clock.Advance(TimeSpan.FromMilliseconds(10));
        clock.DeliverDueNewestFirst();
        dispatcher.Drain();
        staleWake();
        Assert.Equal(0, calls);
        Assert.Equal(0, clock.ActiveCount);
        Assert.Equal(0, dispatcher.Pending);
        GC.Collect();
        Assert.False(posted.IsAlive);
        Assert.False(future.IsAlive);
    }

    [SupportedOSPlatform("linux")]
    static void Suppressed()
    {
        using var dispatcher = new LinuxDispatcher();
        bool ran = false;
        using (ExecutionContext.SuppressFlow())
        {
            dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(1), () => ran = true);
            Assert.True(ExecutionContext.IsFlowSuppressed());
        }
        Assert.True(SpinWait.SpinUntil(() => { dispatcher.Drain(); return ran; }, TimeSpan.FromSeconds(5)));
    }

    [SupportedOSPlatform("linux")]
    static void DelayRange()
    {
        var clock = new ManualDispatcherClock();
        using var dispatcher = new LinuxDispatcher(clock);
        Assert.Throws<ArgumentOutOfRangeException>(() => dispatcher.DispatchAfter(TimeSpan.MaxValue, () => { }));
        Assert.Equal(0, clock.ActiveCount);
        bool ran = false;
        dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(4_294_967_294), () => ran = true);
        clock.Advance(TimeSpan.FromMilliseconds(int.MaxValue));
        clock.DeliverDueNewestFirst();
        Assert.Equal(0, dispatcher.Pending);
        clock.Advance(TimeSpan.FromMilliseconds(int.MaxValue));
        clock.DeliverDueNewestFirst();
        dispatcher.Drain();
        Assert.True(ran);
    }

    [SupportedOSPlatform("linux")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference RegisterTarget(LinuxDispatcher dispatcher, TimeSpan delay, Action called)
    {
        var target = new object();
        dispatcher.DispatchAfter(delay, () => { GC.KeepAlive(target); called(); });
        return new WeakReference(target);
    }

    [SupportedOSPlatform("linux")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference RegisterWithAmbientValue(LinuxDispatcher dispatcher, Action action)
    {
        var ambient = new AsyncLocal<object?> { Value = new object() };
        var marker = new WeakReference(ambient.Value);
        dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(75), action);
        ambient.Value = null;
        return marker;
    }
}
