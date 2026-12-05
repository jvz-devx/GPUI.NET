namespace Gpx.Examples;

/// <summary>
/// Records the window-space bounds of a wrapped element each frame, keyed by name, so a self-test can click
/// "the + button" without hardcoding coordinates. A small custom <see cref="Element{TLayout,TPrepaint}"/>: it reuses
/// the child's layout node, so its bounds are exactly the child's.
/// (GPUI has `debug_selector` for the same purpose in tests; this is the Gpx example-side equivalent.)
/// </summary>
public sealed class Probe : Element<AnyElement, bool>
{
    static readonly Dictionary<string, Bounds> s_bounds = [];
    static readonly Dictionary<string, long> s_frame = [];
    static long s_paints;
    static readonly Dictionary<string, long> s_paintEnd = [];

    readonly string _name;
    readonly AnyElement _child;

    Probe(string name, AnyElement child) { _name = name; _child = child; }

    /// <summary>Wraps child; while it is painted, <see cref="BoundsOf"/>(name) returns its last bounds.</summary>
    public static Probe Wrap(string name, IIntoElement child) => new(name, child.IntoElement());

    /// <summary>Last painted bounds (window logical px), or null if never painted.</summary>
    public static Bounds? BoundsOf(string name) => s_bounds.TryGetValue(name, out var b) ? b : null;
    public static Point CenterOf(string name) => BoundsOf(name)?.Center ?? throw new InvalidOperationException($"probe '{name}' was not painted");
    /// <summary>Number of probe paints so far (any name); lets tests see that a frame actually painted.</summary>
    public static long PaintCount => s_paints;
    /// <summary>Stopwatch timestamp taken right after the wrapped subtree finished painting (0 if never).</summary>
    public static long PaintEndTimestamp(string name) => s_paintEnd.TryGetValue(name, out var t) ? t : 0;

    public override (LayoutId LayoutId, AnyElement State) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (_child.RequestLayout(window, cx), _child);

    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx)
    {
        s_bounds[_name] = bounds;
        child.Prepaint(window, cx);
        return true;
    }

    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool prepaint, Window window, App cx)
    {
        s_paints++;
        s_frame[_name] = window.FrameCount;
        child.Paint(window, cx);
        s_paintEnd[_name] = System.Diagnostics.Stopwatch.GetTimestamp();
    }
}
