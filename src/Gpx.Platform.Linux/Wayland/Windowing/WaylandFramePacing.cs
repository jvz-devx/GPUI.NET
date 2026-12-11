namespace Gpx.Platform.Linux.Wayland.Windowing;

/// <summary>
/// Chooses how many presented GPU frames may wait for <c>wl_callback.done</c> at once (<see cref="WaylandFrameLoop.Depth"/>).
/// Depth 1 starts a frame only after the compositor showed the previous one: the lowest latency, but a frame whose CPU and GPU
/// work does not fit between the late <c>done</c> and the next latch misses a refresh. Depth 2 starts the next frame while
/// the previous one waits, which keeps every refresh fed at the cost of about one refresh of latency.
/// </summary>
/// <remarks>
/// The controller starts at depth 1 and moves to depth 2 only after <see cref="MissesToGoAhead"/> missed latches among the last
/// <see cref="MissWindow"/> continuous frames. A frame whose own CPU time exceeds the refresh is a stall (a garbage collection,
/// a page fault): depth 2 cannot hide it, so its late <c>done</c> is not counted as a miss. It probes depth 1 again only after
/// it has held depth 2 for <see cref="HoldFrames"/> frames (doubling after every failed probe, up to
/// <see cref="MaxHoldFrames"/>) and at least <see cref="FitShare"/> of the last <see cref="FitFrames"/> frames kept their CPU
/// time within <see cref="FitFraction"/> of the refresh. A share rather than a streak, because the occasional slow frame
/// (allocation, a collection) would otherwise keep a fast app at depth 2 for good. A probe that misses again goes back to
/// depth 2 at once; one that lasts <see cref="ProbeSettledFrames"/> frames resets the hold. So costs that alternate around the
/// threshold cannot make it flap. The fit test uses CPU time only: GPU time needs timestamp queries, which are off by default,
/// so the 0.25 fraction leaves the rest of the refresh for the GPU work and the late <c>done</c>.
/// The refresh is the output's mode when the compositor reported one, otherwise the shortest interval between continuous
/// <c>done</c> events seen recently. Pure state machine: the window feeds it times; tests drive it directly
/// (docs/WAYLAND-BACKEND.md section 7.3, bench/compare/REPORT.md).
/// </remarks>
internal sealed class WaylandFramePacing
{
    internal const int MissWindow = 60, MissesToGoAhead = 6;
    internal const int FitFrames = 60, HoldFrames = 120, MaxHoldFrames = 120 * 16, ProbeSettledFrames = 600;
    internal const double FitFraction = 0.25, FitShare = 0.8, MissFactor = 1.5;
    const long DefaultRefreshNs = 16_666_667, MinRefreshNs = 2_000_000, MaxRefreshNs = 100_000_000;
    const int RefreshWindow = 120;

    readonly bool[] _misses = new bool[MissWindow];
    readonly bool[] _fits = new bool[FitFrames];
    readonly long[] _intervals = new long[RefreshWindow];
    int _missIndex, _missCount, _intervalCount, _intervalIndex;
    long _lastDoneNs = -1;
    int _framesAtDepth, _fitIndex, _fitCount, _hold = HoldFrames;
    long _maxCpuSinceDone;
    bool _probing;

    /// <summary>1 or 2.</summary>
    internal int Depth { get; private set; } = 1;
    /// <summary>Times the depth changed (diagnostics and tests).</summary>
    internal int Switches { get; private set; }
    long _observedRefreshNs = DefaultRefreshNs;
    /// <summary>The refresh interval of the window's output from its <c>wl_output</c> mode, or 0 when unknown.</summary>
    internal long OutputRefreshNs { get; set; }
    /// <summary>The refresh interval used to judge misses and frame cost, in nanoseconds.</summary>
    internal long RefreshNs => OutputRefreshNs is >= MinRefreshNs and <= MaxRefreshNs ? OutputRefreshNs : _observedRefreshNs;

    /// <summary>A presented frame's CPU time, from the start of its tick to the end of its present.</summary>
    internal void FramePresented(long cpuNs)
    {
        _framesAtDepth++;
        _maxCpuSinceDone = Math.Max(_maxCpuSinceDone, cpuNs);
        if (Depth == 2)
        {
            bool fits = cpuNs <= FitFraction * RefreshNs;
            if (_fits[_fitIndex]) _fitCount--;
            _fits[_fitIndex] = fits;
            if (fits) _fitCount++;
            _fitIndex = (_fitIndex + 1) % FitFrames;
            if (_framesAtDepth >= _hold && _framesAtDepth >= FitFrames && _fitCount >= FitShare * FitFrames) SetDepth(1, probing: true);
        }
        else if (_probing && _framesAtDepth >= ProbeSettledFrames)
        {
            _probing = false;
            _hold = HoldFrames;
        }
    }

    /// <summary>A presented frame's <c>wl_callback.done</c> arrived at <paramref name="nowNs"/>. <paramref name="continuous"/>
    /// is true when frames were requested without a break since the previous <c>done</c>, so the interval measures pacing.</summary>
    internal void CallbackDone(long nowNs, bool continuous)
    {
        long previous = _lastDoneNs, frameCpuNs = _maxCpuSinceDone;
        _lastDoneNs = nowNs;
        _maxCpuSinceDone = 0;
        if (!continuous || previous < 0 || nowNs <= previous) return;
        long interval = nowNs - previous;
        if (interval < MinRefreshNs || interval > MaxRefreshNs * 4) return;
        if (interval <= MaxRefreshNs)
        {
            _intervals[_intervalIndex] = interval;
            _intervalIndex = (_intervalIndex + 1) % RefreshWindow;
            if (_intervalCount < RefreshWindow) _intervalCount++;
            long min = long.MaxValue;
            for (int i = 0; i < _intervalCount; i++) min = Math.Min(min, _intervals[i]);
            _observedRefreshNs = min;
        }
        if (Depth != 1) return;
        bool missed = interval >= MissFactor * RefreshNs && frameCpuNs <= RefreshNs;
        if (_misses[_missIndex]) _missCount--;
        _misses[_missIndex] = missed;
        if (missed) _missCount++;
        _missIndex = (_missIndex + 1) % MissWindow;
        if (_missCount >= MissesToGoAhead)
        {
            if (_probing) _hold = Math.Min(_hold * 2, MaxHoldFrames);
            SetDepth(2, probing: false);
        }
    }

    void SetDepth(int depth, bool probing)
    {
        Depth = depth;
        Switches++;
        _probing = probing;
        _framesAtDepth = 0;
        Array.Clear(_fits);
        _fitCount = 0;
        _fitIndex = 0;
        Array.Clear(_misses);
        _missCount = 0;
        _missIndex = 0;
    }
}
