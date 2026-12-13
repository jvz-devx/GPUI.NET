// Frame profile: where a frame's UI-thread time went (app code, render, layout, prepaint, paint, commit, scene batching, renderer,
// pipeline creation, atlas, surface acquire and present), plus GC pauses, allocations and work counters. Off by default; one static
// bool check per hook while off. See docs/RENDERING.md "Long frames".
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Gpx;

/// <summary>A part of a frame's UI-thread time in a <see cref="FrameProfile"/>. The phases do not overlap: time spent in a nested
/// phase (a view's Render during layout, an atlas upload during paint) counts only there.</summary>
public enum FrameProfilePhase
{
    /// <summary>App code between the previous frame and this one: input handlers, effects (observers, subscriptions, Defer),
    /// foreground tasks, timers and next-frame callbacks.</summary>
    App,
    /// <summary>Views' Render methods.</summary>
    Render,
    /// <summary>Building and computing the layout tree, without Render.</summary>
    Layout,
    /// <summary>Prepaint: bounds, hitboxes, scroll offsets, list rows.</summary>
    Prepaint,
    /// <summary>Paint: scene primitives, text shaping for paint.</summary>
    Paint,
    /// <summary>After paint, before the scene goes to the platform: element states, the text cache, input and accessibility trees.</summary>
    Commit,
    /// <summary>Settling the scene's draw order and batching it (Scene.Finish and batch collection in the renderer).</summary>
    Scene,
    /// <summary>The renderer's own work: buffer uploads, command encoding and submit (and the platform window's draw call).</summary>
    Renderer,
    /// <summary>Creating GPU pipelines (shader compilation) or waiting for one being created, on the UI thread.</summary>
    Pipeline,
    /// <summary>Rasterizing and uploading atlas tiles (glyphs, icons, images) and growing atlas textures.</summary>
    Atlas,
    /// <summary>Waiting for the next surface texture (blocks while the swap chain is full).</summary>
    Acquire,
    /// <summary>Handing the frame to the compositor, including the wait of a synchronous present during a live resize.</summary>
    Present,
}

/// <summary>Where one frame's UI-thread time went, from the end of the window's previous frame to the end of this one. Recorded
/// while <see cref="WindowDiagnostics.ProfileFrames"/> is on (or <c>GPX_TRACE_LONG_FRAMES</c> is set).</summary>
/// <remarks>Times are milliseconds of UI-thread work; idle time between frames is not counted. <see cref="Phase"/> values add up
/// to <see cref="TotalMs"/>. App time is the application's, so with several windows each window's next frame reports it.
/// Renderers without a split (Direct3D 11, Metal, the software renderers) report all their time as <see cref="FrameProfilePhase.Renderer"/>.</remarks>
public sealed class FrameProfile
{
    internal static readonly int PhaseCount = Enum.GetValues<FrameProfilePhase>().Length;
    readonly double[] _ms;

    internal FrameProfile(double[] ms) => _ms = ms;

    /// <summary>Window frame number (Window.FrameCount after the frame).</summary>
    public long Frame { get; init; }
    /// <summary>True when the frame reused the previous layout (prepaint and paint only).</summary>
    public bool PaintOnly { get; init; }
    /// <summary>The budget this frame was measured against (WindowDiagnostics.LongFrameBudget).</summary>
    public double BudgetMs { get; init; }
    /// <summary>All phases together.</summary>
    public double TotalMs { get; init; }
    /// <summary>True when <see cref="TotalMs"/> exceeded <see cref="BudgetMs"/>.</summary>
    public bool IsLong => TotalMs > BudgetMs;
    /// <summary>Garbage-collection pause time (all threads' collections) since the previous frame. It is part of whichever phases it
    /// interrupted, so it is not added to <see cref="TotalMs"/> again.</summary>
    public double GcPauseMs { get; init; }
    /// <summary>Bytes the UI thread allocated since the previous frame.</summary>
    public long AllocatedBytes { get; init; }
    /// <summary>Views whose Render ran.</summary>
    public int ViewsRendered { get; init; }
    /// <summary>True when the window's layout tree was computed (not reused, not a paint-only frame).</summary>
    public bool LayoutComputed { get; init; }
    /// <summary>Layout nodes in this frame's tree (including nested roots such as list rows).</summary>
    public int LayoutNodes { get; init; }
    /// <summary>Times the layout engine computed a node's size instead of taking it from its cache (measures and placements, in
    /// every layout pass of the frame). An incremental pass after a small change visits a few nodes; a full pass visits each node
    /// at least once.</summary>
    public int LayoutVisits { get; init; }
    /// <summary>Atlas tiles rasterized and uploaded (glyphs, icons, images).</summary>
    public int AtlasTiles { get; init; }
    /// <summary>Pixel bytes of those tiles.</summary>
    public long AtlasBytes { get; init; }
    /// <summary>Image tile pixel bytes kept for reuse across the app at the end of this frame.</summary>
    public long ImageTileCacheBytes { get; init; }
    /// <summary>The app's image tile budget in bytes, or null for unlimited.</summary>
    public long? ImageTileCacheBudget { get; init; }
    /// <summary>Total image tiles evicted since the app started, including explicit clears.</summary>
    public long ImageTileCacheEvictions { get; init; }
    /// <summary>Atlas textures created or grown.</summary>
    public int AtlasTextures { get; init; }
    /// <summary>GPU pipelines created on the UI thread (or waited for).</summary>
    public int Pipelines { get; init; }

    /// <summary>Milliseconds spent in one phase.</summary>
    public double Phase(FrameProfilePhase phase) => _ms[(int)phase];

    /// <summary>The phase with the most time (App on a tie with nothing measured).</summary>
    public FrameProfilePhase Slowest
    {
        get
        {
            int best = 0;
            for (int i = 1; i < _ms.Length; i++) if (_ms[i] > _ms[best]) best = i;
            return (FrameProfilePhase)best;
        }
    }

    /// <summary>One line: total and budget, then every phase with time, GC, allocations and counters.</summary>
    public override string ToString()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(160);
        sb.Append('#').Append(Frame).Append(' ').Append(TotalMs.ToString("F1", inv)).Append(" ms / ").Append(BudgetMs.ToString("F1", inv))
          .Append(" ms, slowest ").Append(Name(Slowest)).Append(':');
        for (int i = 0; i < _ms.Length; i++)
            if (_ms[i] >= 0.05) sb.Append(' ').Append(Name((FrameProfilePhase)i)).Append(' ').Append(_ms[i].ToString("F1", inv));
        if (GcPauseMs > 0) sb.Append("; gc ").Append(GcPauseMs.ToString("F1", inv)).Append(" ms");
        sb.Append("; alloc ").Append(AllocatedBytes).Append(" B; views ").Append(ViewsRendered)
          .Append(LayoutComputed ? ", layout " : PaintOnly ? ", paint-only " : ", layout reused ").Append(LayoutNodes).Append(" nodes");
        if (LayoutVisits > 0) sb.Append(", ").Append(LayoutVisits).Append(" visits");
        if (AtlasTiles > 0 || AtlasTextures > 0) sb.Append(", atlas ").Append(AtlasTiles).Append(" tiles ").Append(AtlasBytes).Append(" B ").Append(AtlasTextures).Append(" textures");
        if (Pipelines > 0) sb.Append(", pipelines ").Append(Pipelines);
        sb.Append(", image tiles ").Append(ImageTileCacheBytes).Append(" B / ")
          .Append(ImageTileCacheBudget?.ToString(inv) ?? "unlimited").Append(", evictions ").Append(ImageTileCacheEvictions);
        return sb.ToString();
    }

    /// <summary>The <c>GPX_LONG_FRAME</c> JSON payload.</summary>
    internal string ToJson()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(384);
        sb.Append("{\"n\":").Append(Frame).Append(",\"total_ms\":").Append(TotalMs.ToString("F3", inv))
          .Append(",\"budget_ms\":").Append(BudgetMs.ToString("F3", inv)).Append(",\"slowest\":\"").Append(Name(Slowest)).Append('"');
        for (int i = 0; i < _ms.Length; i++) sb.Append(",\"").Append(Name((FrameProfilePhase)i)).Append("_ms\":").Append(_ms[i].ToString("F3", inv));
        sb.Append(",\"gc_pause_ms\":").Append(GcPauseMs.ToString("F3", inv)).Append(",\"alloc_bytes\":").Append(AllocatedBytes)
          .Append(",\"views\":").Append(ViewsRendered).Append(",\"layout\":").Append(LayoutComputed ? "true" : "false")
          .Append(",\"paint_only\":").Append(PaintOnly ? "true" : "false").Append(",\"layout_nodes\":").Append(LayoutNodes)
          .Append(",\"layout_visits\":").Append(LayoutVisits)
          .Append(",\"atlas_tiles\":").Append(AtlasTiles).Append(",\"atlas_bytes\":").Append(AtlasBytes)
          .Append(",\"image_tile_cache_bytes\":").Append(ImageTileCacheBytes)
          .Append(",\"image_tile_cache_budget\":").Append(ImageTileCacheBudget?.ToString(inv) ?? "null")
          .Append(",\"image_tile_cache_evictions\":").Append(ImageTileCacheEvictions)
          .Append(",\"atlas_textures\":").Append(AtlasTextures).Append(",\"pipelines\":").Append(Pipelines).Append('}');
        return sb.ToString();
    }

    internal static string Name(FrameProfilePhase phase) => phase switch
    {
        FrameProfilePhase.App => "app", FrameProfilePhase.Render => "render", FrameProfilePhase.Layout => "layout",
        FrameProfilePhase.Prepaint => "prepaint", FrameProfilePhase.Paint => "paint", FrameProfilePhase.Commit => "commit",
        FrameProfilePhase.Scene => "scene", FrameProfilePhase.Renderer => "renderer", FrameProfilePhase.Pipeline => "pipeline",
        FrameProfilePhase.Atlas => "atlas", FrameProfilePhase.Acquire => "acquire", _ => "present",
    };
}

/// <summary>Work counters a frame profile reports besides time.</summary>
internal enum FrameCounter { Views, AtlasTiles, AtlasBytes, AtlasTextures, Pipelines, LayoutVisits }

/// <summary>Per-thread accumulators behind <see cref="FrameProfile"/>. Hooks call <see cref="Begin"/> and <see cref="End"/> around a
/// phase; time of a phase nested inside another counts only for the inner one. Everything is a no-op while no window profiles
/// (<see cref="On"/> is one static read). Windows read the totals at the end of each frame and report the difference.</summary>
internal static class FrameProfiler
{
    static int s_windows;
    /// <summary>True while at least one window profiles its frames.</summary>
    internal static bool On;
    internal const int CounterCount = 6;
    /// <summary>Test seam: a clock in Stopwatch ticks used instead of Stopwatch.GetTimestamp.</summary>
    internal static Func<long>? TestClock;

    [ThreadStatic] static long[]? t_ticks;
    [ThreadStatic] static long[]? t_counts;
    [ThreadStatic] static long t_nested;

    /// <summary>A started phase: its start time and the nested time recorded by then.</summary>
    internal readonly record struct Scope(long Start, long Nested);

    internal static void Enable(bool on)
    {
        int n = Interlocked.Add(ref s_windows, on ? 1 : -1);
        Volatile.Write(ref On, n > 0);
    }

    internal static long Now() => TestClock is { } clock ? clock() : Stopwatch.GetTimestamp();

    internal static Scope Begin() => On ? new Scope(Now(), t_nested) : default;

    internal static void End(FrameProfilePhase phase, Scope scope)
    {
        if (scope.Start == 0) return;
        long exclusive = Now() - scope.Start - (t_nested - scope.Nested);
        Add(phase, exclusive);
    }

    /// <summary>Adds time measured elsewhere (a renderer's own timestamps) to a phase. It counts as nested in the enclosing phase.</summary>
    internal static void Add(FrameProfilePhase phase, long ticks)
    {
        if (!On || ticks <= 0) return;
        (t_ticks ??= new long[FrameProfile.PhaseCount])[(int)phase] += ticks;
        t_nested += ticks;
    }

    internal static void Count(FrameCounter counter, long amount = 1)
    {
        if (!On) return;
        (t_counts ??= new long[CounterCount])[(int)counter] += amount;
    }

    /// <summary>Copies this thread's totals.</summary>
    internal static void Read(long[] ticks, long[] counts)
    {
        if (t_ticks is { } t) t.CopyTo(ticks, 0); else Array.Clear(ticks);
        if (t_counts is { } c) c.CopyTo(counts, 0); else Array.Clear(counts);
    }
}
