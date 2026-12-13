// Focus handles (GPUI: FocusHandle / FocusId in gpui/src/window.rs).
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
    internal FocusHandle(object? appIdentity = null) { RenderTaint.Note(); AppIdentity = appIdentity; Id = new FocusId(Interlocked.Increment(ref s_next)); }

    /// <summary>Sets the tab index (GPUI: tab_index). Returns this handle.</summary>
    /// <remarks>Read when an element attaches the handle during a frame, so a change shows in the next frame's tab order.</remarks>
    /// <param name="index">Lower indices come first; equal indices keep tree order.</param>
    /// <returns>This handle, for chaining.</returns>
    public FocusHandle TabIndex(int index) { TabIndexValue = index; return this; }
    /// <summary>Sets whether this element is a tab stop (GPUI: tab_stop). Returns this handle.</summary>
    /// <param name="tabStop">True to include the element in Tab/Shift-Tab traversal.</param>
    /// <returns>This handle, for chaining.</returns>
    public FocusHandle TabStop(bool tabStop) { IsTabStop = tabStop; return this; }

    /// <summary>Moves focus to this element. Takes effect immediately; the window re-renders.</summary>
    /// <remarks>Same as <see cref="Window.Focus(FocusHandle)"/>.</remarks>
    /// <param name="window">A window of the application that created this handle.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or this handle belongs to another application than
    /// <paramref name="window"/>.</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="window"/> is closed.</exception>
    public void Focus(Window window) => window.Focus(this);
    /// <summary>Focuses the handle's element in window using its owning app context.</summary>
    /// <param name="window">A window of the application that created this handle.</param>
    /// <param name="cx">The context of the application that opened <paramref name="window"/>.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> or this handle belongs to
    /// another application than <paramref name="window"/>.</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="window"/> is closed.</exception>
    public void Focus(Window window, App cx) { window.CheckApp(cx); window.Focus(this); }
    /// <summary>True when this exact element has focus.</summary>
    /// <param name="window">A window of the application that created this handle.</param>
    /// <returns>True when <paramref name="window"/>'s focused handle has this id, whether or not the element was drawn.</returns>
    /// <exception cref="InvalidOperationException">This handle belongs to another application than <paramref name="window"/>.</exception>
    public bool IsFocused(Window window) { window.CheckFocusOwner(this); return window.FocusedHandle?.Id == Id; }
    /// <summary>True when the other handle is this handle or a descendant in the last rendered frame.</summary>
    /// <param name="other">The handle to look for.</param>
    /// <param name="window">A window of the application that created both handles.</param>
    /// <returns>True for the same handle. Distinct handles must both be attached in the window's last dispatch tree.</returns>
    /// <exception cref="InvalidOperationException">Either handle belongs to another application.</exception>
    public bool Contains(FocusHandle other, Window window)
    {
        ArgumentNullException.ThrowIfNull(other);
        window.CheckFocusOwner(other);
        return window.FocusContains(this, other);
    }
    /// <summary>True when this element or one of its descendants (last rendered frame) has focus.</summary>
    /// <param name="window">A window of the application that created this handle.</param>
    /// <returns>True when this handle is focused, or the focused element is below this one in the last drawn frame's dispatch
    /// tree; false when nothing is focused.</returns>
    /// <exception cref="InvalidOperationException">This handle belongs to another application than <paramref name="window"/>.</exception>
    public bool ContainsFocused(Window window) => window.FocusContains(this, window.FocusedHandle);
    /// <summary>True when this element is the focused element or inside it.</summary>
    /// <param name="window">A window of the application that created this handle.</param>
    /// <returns>True when this handle is focused, or this element is below the focused one in the last drawn frame's dispatch
    /// tree; false when nothing is focused.</returns>
    /// <exception cref="InvalidOperationException">This handle belongs to another application than <paramref name="window"/>.</exception>
    public bool WithinFocused(Window window)
    {
        window.CheckFocusOwner(this);
        return window.FocusedHandle is { } focused && window.FocusContains(focused, this);
    }
    /// <summary>True when this handle was attached to an element in the last rendered frame.</summary>
    /// <param name="window">A window of the application that created this handle.</param>
    /// <returns>True when an element drawn in <paramref name="window"/>'s last frame tracks this handle.</returns>
    /// <exception cref="InvalidOperationException">This handle belongs to another application than <paramref name="window"/>.</exception>
    public bool IsRendered(Window window) => window.IsFocusRendered(this);
    /// <summary>Dispatches an action as if it was triggered with this element focused.</summary>
    /// <remarks>Dispatches now, through the last drawn frame's listeners, from this element (or from the root when the handle
    /// was not drawn). Does nothing on a closed window.</remarks>
    /// <param name="action">The action to dispatch.</param>
    /// <param name="window">A window of the application that created this handle.</param>
    /// <param name="cx">The context of the application that opened <paramref name="window"/>.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> or this handle belongs to
    /// another application than <paramref name="window"/>.</exception>
    public void DispatchAction(IAction action, Window window, App cx) => window.DispatchActionFrom(this, action, cx, "FocusHandle.DispatchAction");

    /// <summary>Handles are equal when they have the same id.</summary>
    /// <param name="other">The handle to compare with.</param>
    /// <returns>True when <paramref name="other"/> is not null and has the same <see cref="Id"/>.</returns>
    public bool Equals(FocusHandle? other) => other is not null && other.Id == Id;
    /// <summary>Handles are equal when they have the same id.</summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns>True when <paramref name="obj"/> is a <see cref="FocusHandle"/> with the same <see cref="Id"/>.</returns>
    public override bool Equals(object? obj) => obj is FocusHandle f && Equals(f);
    /// <summary>Hash of the id.</summary>
    /// <returns>The hash code of <see cref="Id"/>.</returns>
    public override int GetHashCode() => Id.GetHashCode();
    /// <summary>Debug text.</summary>
    /// <returns><c>FocusHandle(n)</c>, where n is the id value.</returns>
    public override string ToString() => $"FocusHandle({Id.Value})";
}

/// <summary>Passed to focus-out listeners (GPUI: FocusOutEvent).</summary>
public sealed record FocusOutEvent(FocusHandle Blurred);
