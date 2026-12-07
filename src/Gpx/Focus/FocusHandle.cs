// Owner: agent C. Focus handles (GPUI: FocusHandle / FocusId in gpui/src/window.rs). Clean-room implementation.
namespace Gpx;

/// <summary>Identity of a focusable element.</summary>
public readonly record struct FocusId(long Value)
{
    /// <summary>Debug text.</summary>
    public override string ToString() => $"FocusId({Value})";
}

/// <summary>
/// A handle to a focusable element (GPUI: FocusHandle). Create with <c>cx.FocusHandle()</c>, attach to an element with
/// <c>.TrackFocus(handle)</c>, move focus with <c>handle.Focus(window)</c>. Handles are plain .NET objects; equality is by id.
/// <para>Tab order: elements with <c>TabStop(true)</c> take part in Tab/Shift-Tab traversal, sorted by <c>TabIndex</c>
/// then tree (paint) order. Like GPUI, a new handle is <b>not</b> a tab stop until <c>TabStop(true)</c> is set.</para>
/// </summary>
public sealed class FocusHandle : IEquatable<FocusHandle>
{
    static long s_next;
    /// <summary>Identity of the handle (stable for its lifetime).</summary>
    public FocusId Id { get; }
    /// <summary>Position in the tab order (lower first; equal indices keep tree order).</summary>
    public int TabIndexValue { get; private set; }
    /// <summary>Whether Tab/Shift-Tab can move focus here.</summary>
    public bool IsTabStop { get; private set; }

    internal readonly object? AppIdentity;
    internal FocusHandle(object? appIdentity = null) { AppIdentity = appIdentity; Id = new FocusId(Interlocked.Increment(ref s_next)); }

    /// <summary>Sets the tab index (GPUI: tab_index). Returns this handle.</summary>
    public FocusHandle TabIndex(int index) { TabIndexValue = index; return this; }
    /// <summary>Sets whether this element is a tab stop (GPUI: tab_stop). Returns this handle.</summary>
    public FocusHandle TabStop(bool tabStop) { IsTabStop = tabStop; return this; }

    /// <summary>Moves focus to this element. Takes effect immediately; the window re-renders.</summary>
    public void Focus(Window window) => window.Focus(this);
    /// <summary>Focuses the handle's element in window using its owning app context.</summary>
    public void Focus(Window window, App cx) { window.CheckApp(cx); window.Focus(this); }
    /// <summary>True when this exact element has focus.</summary>
    public bool IsFocused(Window window) { window.CheckFocusOwner(this); return window.FocusedHandle?.Id == Id; }
    /// <summary>True when this element or one of its descendants (last rendered frame) has focus.</summary>
    public bool ContainsFocused(Window window) => window.FocusContains(this, window.FocusedHandle);
    /// <summary>True when the handle's element or a descendant is focused.</summary>
    public bool ContainsFocused(Window window, App cx) { window.CheckApp(cx); return ContainsFocused(window); }
    /// <summary>True when this element is the focused element or inside it.</summary>
    public bool WithinFocused(Window window)
    {
        window.CheckFocusOwner(this);
        return window.FocusedHandle is { } focused && window.FocusContains(focused, this);
    }
    /// <summary>True when the handle's element is focused or contains the focused element.</summary>
    public bool WithinFocused(Window window, App cx) { window.CheckApp(cx); return WithinFocused(window); }
    /// <summary>True when this handle was attached to an element in the last rendered frame.</summary>
    public bool IsRendered(Window window) => window.IsFocusRendered(this);
    /// <summary>Dispatches an action as if it was triggered with this element focused.</summary>
    public void DispatchAction(IAction action, Window window, App cx) => window.DispatchActionFrom(this, action, cx);

    /// <summary>Handles are equal when they have the same id.</summary>
    public bool Equals(FocusHandle? other) => other is not null && other.Id == Id;
    /// <summary>Handles are equal when they have the same id.</summary>
    public override bool Equals(object? obj) => obj is FocusHandle f && Equals(f);
    /// <summary>Hash of the id.</summary>
    public override int GetHashCode() => Id.GetHashCode();
    /// <summary>Debug text.</summary>
    public override string ToString() => $"FocusHandle({Id.Value})";
}

/// <summary>Passed to focus-out listeners (GPUI: FocusOutEvent).</summary>
public sealed record FocusOutEvent(FocusHandle Blurred);
