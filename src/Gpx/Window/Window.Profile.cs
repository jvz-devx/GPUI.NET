// Frame profiles (FrameProfile.cs): the window opens a scope per frame phase, reads the profiler's per-thread totals at the end of each
// frame and reports the difference since its previous frame. Unlike the inspector it changes nothing about how frames are drawn (views
// are still reused), so a profiled frame costs what an unprofiled one does plus a few clock reads.
namespace Gpx;

public sealed partial class Window
{
    // Set from GPX_TRACE_LONG_FRAMES: "1" (or any non-number) profiles every window against its refresh interval and logs long frames;
    // a number is the budget in milliseconds.
    static readonly string? s_traceLongFrames = Environment.GetEnvironmentVariable("GPX_TRACE_LONG_FRAMES") is { Length: > 0 } v && v != "0" ? v : null;
    internal static readonly TimeSpan? EnvironmentLongFrameBudget =
        double.TryParse(s_traceLongFrames, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms) && ms > 0
            ? TimeSpan.FromMilliseconds(ms) : null;
    internal static bool TraceLongFrames => s_traceLongFrames is not null;

    FrameProfiler.Scope _frameScope;
    long[]? _profileTicks, _profileCounts, _profileNow, _profileCountsNow;
    long _profileAlloc;
    TimeSpan _profileGc;
    uint _budgetDisplay = uint.MaxValue;
    double _displayBudgetMs;

    internal void CheckProfileThread() => _core.CheckThread("WindowDiagnostics.ProfileFrames");

    internal void ProfilingChanged(bool on)
    {
        FrameProfiler.Enable(on);
        if (!on) { _profileTicks = _profileCounts = _profileNow = _profileCountsNow = null; return; }
        _profileTicks = new long[FrameProfile.PhaseCount]; _profileNow = new long[FrameProfile.PhaseCount];
        _profileCounts = new long[FrameProfiler.CounterCount]; _profileCountsNow = new long[FrameProfiler.CounterCount];
        ProfileBaseline();
    }

    void ProfileBaseline()
    {
        FrameProfiler.Read(_profileTicks!, _profileCounts!);
        _profileAlloc = GC.GetAllocatedBytesForCurrentThread();
        _profileGc = GC.GetTotalPauseDuration();
    }

    /// <summary>Starts the frame's catch-all scope: frame time no inner phase claims counts as Commit.</summary>
    void ProfileBeginFrame() { if (_profileTicks is not null) _frameScope = FrameProfiler.Begin(); }

    /// <summary>Ends the catch-all scope before the scene goes to the platform.</summary>
    void ProfileBeforePlatformDraw()
    {
        FrameProfiler.End(FrameProfilePhase.Commit, _frameScope);
        _frameScope = default;
    }

    void ProfileEndFrame(bool paintOnly, bool layoutComputed)
    {
        if (_profileTicks is not { } before || IsClosed) return;
        long alloc = GC.GetAllocatedBytesForCurrentThread();
        var gc = GC.GetTotalPauseDuration();
        var now = _profileNow!;
        var counts = _profileCountsNow!;
        FrameProfiler.Read(now, counts);
        var ms = new double[FrameProfile.PhaseCount];
        double total = 0;
        for (int i = 0; i < ms.Length; i++) { ms[i] = (now[i] - before[i]) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; total += ms[i]; }
        var c0 = _profileCounts!;
        var profile = new FrameProfile(ms)
        {
            Frame = FrameCount,
            PaintOnly = paintOnly,
            BudgetMs = BudgetMs(),
            TotalMs = total,
            GcPauseMs = (gc - _profileGc).TotalMilliseconds,
            AllocatedBytes = alloc - _profileAlloc,
            ViewsRendered = (int)(counts[(int)FrameCounter.Views] - c0[(int)FrameCounter.Views]),
            LayoutComputed = layoutComputed,
            LayoutNodes = _layout.NodeCount + ViewCache.RowLayoutNodes,
            LayoutVisits = (int)(counts[(int)FrameCounter.LayoutVisits] - c0[(int)FrameCounter.LayoutVisits]),
            AtlasTiles = (int)(counts[(int)FrameCounter.AtlasTiles] - c0[(int)FrameCounter.AtlasTiles]),
            AtlasBytes = counts[(int)FrameCounter.AtlasBytes] - c0[(int)FrameCounter.AtlasBytes],
            ImageTileCacheBytes = _core.ImageTiles.Bytes,
            ImageTileCacheBudget = _core.ImageTiles.ByteBudget,
            ImageTileCacheEvictions = _core.ImageTiles.Evictions,
            AtlasTextures = (int)(counts[(int)FrameCounter.AtlasTextures] - c0[(int)FrameCounter.AtlasTextures]),
            Pipelines = (int)(counts[(int)FrameCounter.Pipelines] - c0[(int)FrameCounter.Pipelines]),
        };
        (_profileTicks, _profileNow) = (now, before);
        (_profileCounts, _profileCountsNow) = (counts, c0);
        Diagnostics.RecordProfile(profile);
        if (profile.IsLong && TraceLongFrames) Console.Error.WriteLine("GPX_LONG_FRAME " + profile.ToJson());
        // What the bookkeeping above allocated belongs to no frame.
        _profileAlloc = GC.GetAllocatedBytesForCurrentThread();
        _profileGc = gc;
    }

    double BudgetMs()
    {
        if (Diagnostics.LongFrameBudget is { } budget) return budget.TotalMilliseconds;
        uint id = PlatformWindow.DisplayId;
        if (id != _budgetDisplay)
        {
            _budgetDisplay = id;
            float hz = _core.Root.FindDisplay(id)?.RefreshHz ?? 0;
            _displayBudgetMs = hz > 0 ? 1000.0 / hz : 1000.0 / 60;
        }
        return _displayBudgetMs;
    }
}

public sealed partial class WindowDiagnostics
{
    const int LongFrameCapacity = 32;
    bool _profile;
    FrameProfile? _lastProfile;
    readonly Queue<FrameProfile> _longFrames = new();

    /// <summary>
    /// Records a <see cref="FrameProfile"/> for every frame: where its UI-thread time went, GC pauses, allocations and work counters.
    /// Frames over <see cref="LongFrameBudget"/> are also kept in <see cref="LongFrames"/>. Off by default (a static check per hook
    /// while off); <c>GPX_TRACE_LONG_FRAMES</c> turns it on for every window and logs each long frame as a <c>GPX_LONG_FRAME</c>
    /// JSON line on stderr. Unlike <see cref="Enabled"/> and the inspector it does not change how frames are drawn.
    /// </summary>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public bool ProfileFrames
    {
        get => _profile;
        set
        {
            Owner?.CheckProfileThread();
            if (_profile == value) return;
            _profile = value;
            if (!value) { _lastProfile = null; _longFrames.Clear(); }
            Owner?.ProfilingChanged(value);
        }
    }

    /// <summary>The time a frame may take before it counts as long. Null (the default) means one refresh interval of the window's
    /// display (16.7 ms when the platform reports no rate). <c>GPX_TRACE_LONG_FRAMES=&lt;ms&gt;</c> sets it for every window.</summary>
    public TimeSpan? LongFrameBudget { get; set; }

    /// <summary>The last frame's profile while <see cref="ProfileFrames"/> is on.</summary>
    public FrameProfile? LastProfile => _lastProfile;

    /// <summary>The most recent frames that exceeded <see cref="LongFrameBudget"/> (up to 32, oldest first).</summary>
    public IReadOnlyList<FrameProfile> LongFrames => _longFrames.ToArray();

    internal void RecordProfile(FrameProfile profile)
    {
        _lastProfile = profile;
        if (!profile.IsLong) return;
        if (_longFrames.Count == LongFrameCapacity) _longFrames.Dequeue();
        _longFrames.Enqueue(profile);
    }
}
