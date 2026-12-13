// Retained per-element state for Kit primitives, stored with Window.WithElementState so it lives exactly
// as long as the element keeps being rendered (GPUI: window.with_element_state / use_keyed_state).
namespace Gpx.ComponentKit.Base;

/// <summary>
/// Retained state for Kit behavior primitives. Keys are built from the view being rendered, the Kit scopes around the element
/// (overlays) and the id you pass, so ids only need to be unique within one view (and one overlay).
/// </summary>
public static class KitState
{
    [ThreadStatic] static List<ElementId>? t_prefix;
    [ThreadStatic] static List<KitFocusScopeState>? t_scopes;

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, FrameIds> s_claimed = new();
    sealed class FrameIds { public long Frame = -1; public readonly HashSet<GlobalElementId> Ids = []; }

    internal static void PushPrefix(ElementId id) => (t_prefix ??= []).Add(id);
    internal static void PopPrefix() => t_prefix!.RemoveAt(t_prefix.Count - 1);
    internal static void PushScope(KitFocusScopeState s) => (t_scopes ??= []).Add(s);
    internal static void PopScope() => t_scopes!.RemoveAt(t_scopes.Count - 1);

    static readonly ElementId s_root = "gpx-kit";

    // Kit components whose render a kept view may keep (Gpx's ComponentElement): their render effects go through
    // Window.RenderEffect. Every Kit component renders through KitState first. Copied source (gx add) is another type.
    static KitState() => Window.SetMemoRender(static c => c.GetType() is { IsGenericType: true } t && t.GetGenericTypeDefinition() == typeof(DataGrid<>));

    /// <summary>The state key for id in the current view/overlay scope.</summary>
    internal static GlobalElementId Key(Window window, ElementId id)
    {
        // Every Kit control builds at least one key per frame. Use inline arguments for the common cases.
        var prefix = t_prefix;
        int prefixCount = prefix?.Count ?? 0;
        var view = window.CurrentView;
        if (prefixCount == 0)
            return view is { } owner ? GlobalElementId.FromPath(s_root, new ElementId("view", (long)owner.Value), id)
                : GlobalElementId.FromPath(s_root, id);
        // The overlay token is unique in this window and was allocated under its parent's key.
        // Keeping the innermost token is sufficient even for nested overlays.
        var scope = prefix![^1];
        return view is { } v ? GlobalElementId.FromPath(s_root, new ElementId("view", (long)v.Value), scope, id)
            : GlobalElementId.FromPath(s_root, scope, id);
    }

    // Get and Claim run once or more per control per frame. The public Window.WithElementState takes no argument, so a
    // lambda that captures create would cost a closure and a delegate each time; one delegate per state type reads the
    // pending create from a thread-static instead.
    static class Slot<S> where S : class
    {
        [ThreadStatic] static Func<S>? t_create;

        static readonly Func<S?, Window, (S, S)> s_resolve = static (s, _) =>
        {
            s ??= t_create!();
            return (s, s);
        };

        public static S Resolve(Window window, GlobalElementId key, Func<S> create)
        {
            t_create = create;
            try { return window.WithElementState(key, s_resolve); }
            finally { t_create = null; }   // also when create or WithElementState throws, so the thread keeps nothing create captured
        }
    }

    /// <summary>Returns the retained state of type S for id, creating it with create on first use. The state type is
    /// part of the key, so pass the original structured id even when the control also retains a focus handle.</summary>
    public static S Get<S>(Window window, ElementId id, Func<S> create) where S : class
        => Slot<S>.Resolve(window, Key(window, id), create);

    /// <summary>
    /// Like <see cref="Get{S}"/>, but throws when two Kit controls of the same view claim the same id in one frame (their
    /// focus/press state would be shared, which shows up as "both buttons focus together").
    /// </summary>
    internal static S Claim<S>(Window window, ElementId id, Func<S> create, string what) where S : class
    {
        var key = Key(window, id);
        // A render effect: a kept render claims its ids again, so a duplicate rendered next to it still throws.
        window.RenderEffect((key, id, what), static (c, w, _) => ClaimKey(w, c.key, c.id, c.what));
        return Slot<S>.Resolve(window, key, create);
    }

    static void ClaimKey(Window window, GlobalElementId key, ElementId id, string what)
    {
        var ids = s_claimed.GetOrCreateValue(window);
        if (ids.Frame != window.FrameCount) { ids.Frame = window.FrameCount; ids.Ids.Clear(); }
        if (!ids.Ids.Add(key))
            throw new InvalidOperationException(
                $"Two Kit controls in the same view use the id '{id}' ({what}). Kit keeps focus and press state per id, so they would share it. " +
                $"Fix: give one of them a unique id, e.g. Kit.Button(\"Save\").Id(\"save-draft\").");
    }

    sealed class FocusHolder { public FocusHandle? Handle; }

    /// <summary>
    /// A focus handle retained for id (created on first use) and registered with every enclosing Kit focus scope, so focus traps
    /// and dialogs can cycle through it. Attach it with <c>.TrackFocus(handle)</c>.
    /// </summary>
    public static FocusHandle FocusHandle(Window window, App cx, ElementId id, string what = "focusable")
    {
        var h = Claim(window, id, static () => new FocusHolder(), what);
        h.Handle ??= cx.FocusHandle();
        RegisterFocusable(h.Handle);
        return h.Handle;
    }

    /// <summary>
    /// Registers a focus handle you own (e.g. a TextInput's) with the enclosing Kit focus scopes. Kit's TextField calls this;
    /// call it yourself for custom focusable elements inside a <see cref="FocusScope"/> so Tab can reach them.
    /// </summary>
    public static void RegisterFocusable(FocusHandle handle)
    {
        KitFocusScopeState.MarkFocusable(handle);
        if (t_scopes is null) return;
        foreach (var s in t_scopes) s.Register(handle);
    }
}

/// <summary>
/// Scope ordinary child layout and deferred layout inside cached views. Always unwind the current scope on failure.
/// </summary>
internal sealed class ScopeElement(Action enter, Action exit, AnyElement child, ElementId? scopeId = null) : Element<bool, bool>
{
    public override ElementId? ElementId => scopeId;
    public override (LayoutId LayoutId, bool State) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        enter();
        try { return (child.RequestLayout(window, cx), true); }
        finally { exit(); }
    }
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        enter();
        try { child.Prepaint(window, cx); return true; }
        finally { exit(); }
    }
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx) => child.Paint(window, cx);
}

/// <summary>Records an element's window bounds during prepaint (used to anchor overlays to their trigger).</summary>
public sealed class KitAnchor
{
    /// <summary>Bounds of the anchored element in the most recent prepaint, or null before it was laid out.</summary>
    public Bounds? Bounds { get; internal set; }
}

internal sealed class AnchorElement(KitAnchor anchor, AnyElement child) : Element<bool, bool>
{
    public override (LayoutId LayoutId, bool State) RequestLayout(GlobalElementId? id, Window window, App cx) => (child.RequestLayout(window, cx), true);
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        anchor.Bounds = bounds;
        child.Prepaint(window, cx);
        return true;
    }
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx) => child.Paint(window, cx);
}

/// <summary>Fluent helpers for anchoring.</summary>
public static class KitAnchorExtensions
{
    /// <summary>Wraps an element so its laid-out bounds are written to anchor every frame (in prepaint).</summary>
    public static IIntoElement AnchoredBy(this IIntoElement element, KitAnchor anchor) => new AnchorElement(anchor, element.IntoElement());
}
