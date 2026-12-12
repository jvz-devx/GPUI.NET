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

    readonly string _name;
    readonly AnyElement _child;

    Probe(string name, AnyElement child) { _name = name; _child = child; }

    /// <summary>Wraps child; while it is painted, <see cref="BoundsOf"/>(name) returns its last bounds.</summary>
    public static Probe Wrap(string name, IIntoElement child) => new(name, child.IntoElement());

    /// <summary>Last painted bounds (window logical px), or null if never painted.</summary>
    public static Bounds? BoundsOf(string name) => s_bounds.TryGetValue(name, out var b) ? b : null;
    public static Point CenterOf(string name) => RequireBounds(name).Center;
    public static Bounds RequireBounds(string name) => BoundsOf(name) ?? throw new InvalidOperationException($"probe '{name}' was not painted");

    /// <summary>Waits until the window has drawn n more frames (or ~1 s per frame passes: hidden windows may not tick).</summary>
    public static async Task Frames(Window window, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.OnNextFrame((_, _) => tcs.TrySetResult());
            await Task.WhenAny(tcs.Task, Task.Delay(1000));
        }
    }

    public override (LayoutId LayoutId, AnyElement State) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (_child.RequestLayout(window, cx), _child);

    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx)
    {
        s_bounds[_name] = bounds;
        child.Prepaint(window, cx);
        return true;
    }

    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool prepaint, Window window, App cx)
        => child.Paint(window, cx);
}
