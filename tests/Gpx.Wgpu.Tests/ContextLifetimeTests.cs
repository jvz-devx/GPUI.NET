using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

static class ContextLifetimeTests
{
    public static void Register(TestRegistry tests) => tests.Group("context-lifetime", group =>
    {
        group.Test("device loss replaces a shared context with live holders", () => ReleaseInOrder(lostFirst: true));
        group.Test("replacement can be released before the lost context", () => ReleaseInOrder(lostFirst: false));
        group.Test("concurrent acquisition and release tear down each context once", ConcurrentAcquireRelease);
    });

    // WgpuContext.Acquire returns the process-wide shared context while a healthy one is alive, so these tests need an empty shared
    // slot to get their tracked contexts. The suite's long-lived offscreen renderer (H.WR, used by the style tests registered before
    // this group) holds the real context; marking it lost and releasing it here would tear its device down under that renderer.
    static void StartWithoutSharedContext()
    {
        H.ResetWgpu();
        Assert.Null(WgpuContext.Current, "no shared wgpu context may be alive when the test starts");
        Assert.Equal(0, WgpuContext.References, "no shared wgpu context may be alive when the test starts");
    }

    static void ReleaseInOrder(bool lostFirst)
    {
        StartWithoutSharedContext();
        var lost = new TrackedContext();
        var replacement = new TrackedContext();
        var first = WgpuContext.Acquire(() => lost.Context);
        var second = WgpuContext.Acquire(() => replacement.Context);
        first.SimulateDeviceLost();
        var next = WgpuContext.Acquire(() => replacement.Context);
        int releasesOnAcquire = lost.Releases;

        first.Release();
        int releasesAfterOneHolder = lost.Releases;
        WgpuContext releaseFirst = lostFirst ? second : next;
        WgpuContext releaseLast = lostFirst ? next : second;
        releaseFirst.Release();
        var currentAfterFirst = WgpuContext.Current;
        int refsAfterFirst = WgpuContext.References;
        var releasesAfterFirst = (lost.Releases, replacement.Releases);
        releaseFirst.Release();
        releaseLast.Release();
        releaseLast.Release();

        Assert.True(ReferenceEquals(first, second), "the two initial holders share a context");
        Assert.False(ReferenceEquals(first, next), "new holders must not get the lost context");
        Assert.False(next.DeviceLost, "the replacement must be healthy");
        Assert.Equal(0, releasesOnAcquire, "replacement must not tear down the lost context");
        Assert.Equal(0, releasesAfterOneHolder, "the lost context still has a holder");
        Assert.True(ReferenceEquals(lostFirst ? next : null, currentAfterFirst));
        Assert.Equal(lostFirst ? 1 : 0, refsAfterFirst);
        Assert.Equal(lostFirst ? (1, 0) : (0, 1), releasesAfterFirst);
        Assert.Equal((1, 1), (lost.Releases, replacement.Releases));
        Assert.Null(WgpuContext.Current);
        Assert.Equal(0, WgpuContext.References);
    }

    static void ConcurrentAcquireRelease()
    {
        StartWithoutSharedContext();
        var lost = new TrackedContext();
        var first = WgpuContext.Acquire(() => lost.Context);
        first.SimulateDeviceLost();
        var replacements = new List<TrackedContext>();
        WgpuContext Create()
        {
            var replacement = new TrackedContext();
            replacements.Add(replacement);
            return replacement.Context;
        }

        using var start = new Barrier(3);
        void WaitForStart() => Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(5)), "concurrent participants did not reach the barrier");
        Task<WgpuContext> AcquireAfterStart() => Task.Run(() => { WaitForStart(); return WgpuContext.Acquire(Create); });
        var acquireFirst = AcquireAfterStart();
        var acquireSecond = AcquireAfterStart();
        WaitForStart();
        first.Release();
        var next = acquireFirst.GetAwaiter().GetResult();
        var other = acquireSecond.GetAwaiter().GetResult();
        int refsAfterAcquire = WgpuContext.References;
        int oldReleases = lost.Releases;
        Parallel.Invoke(next.Release, other.Release);
        next.Release();

        Assert.Equal(1, oldReleases);
        Assert.False(ReferenceEquals(first, next));
        Assert.False(next.DeviceLost);
        Assert.True(ReferenceEquals(next, other), "concurrent acquirers share one replacement");
        Assert.Equal(2, refsAfterAcquire);
        Assert.Equal(1, replacements.Count);
        Assert.Equal(1, replacements[0].Releases);
        Assert.Equal(1, lost.Releases);
        Assert.Null(WgpuContext.Current);
        Assert.Equal(0, WgpuContext.References);
    }

    sealed class TrackedContext
    {
        int _releases;

        public TrackedContext() => Context = new WgpuContext(() => { }, () => Interlocked.Increment(ref _releases));

        public WgpuContext Context { get; }
        public int Releases => Volatile.Read(ref _releases);
    }
}
