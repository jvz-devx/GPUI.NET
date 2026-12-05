// GPUI: deferred() in gpui/src/elements/deferred.rs (behavior mirrored, code written fresh).
namespace Gpx;

/// <summary>
/// Keeps its child's layout in place but draws the child after everything else in the window, so it appears on top
/// (GPUI: Deferred). Use it for popovers, menus and tooltips, usually around <see cref="Anchored"/>.
/// </summary>
public sealed class Deferred : Element<bool, object?>
{
    readonly AnyElement _child;
    int _priority;
    /// <summary>Wraps child.</summary>
    public Deferred(IIntoElement child) { _child = child.IntoElement(); }

    /// <summary>Draw order among deferred elements: higher draws on top (GPUI: with_priority).</summary>
    public Deferred WithPriority(int priority) { _priority = priority; return this; }
    /// <summary>Alias of <see cref="WithPriority"/> (GPUI: priority).</summary>
    public Deferred Priority(int priority) => WithPriority(priority);

    /// <inheritdoc/>
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx) => (_child.RequestLayout(window, cx), true);
    /// <inheritdoc/>
    public override object? Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
        => window.DeferDrawTracked(_child, window.ElementOffset, _priority);
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref object? entry, Window window, App cx)
    {
        if (entry is not null) window.RecordDeferredDispatchParent(entry);
    }
}
