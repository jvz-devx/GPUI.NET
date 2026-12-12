using System.Collections.ObjectModel;

namespace Gpx;

/// <summary>Logical focus survives deactivation. Only a painted, active handle contributes to frame notifications.</summary>
internal sealed class WindowFocus
{
    internal FocusHandle? Current { get; private set; }
    internal long Generation { get; private set; }
    internal bool Enabled { get; private set; } = true;
    internal bool Active { get; private set; } = true;

    internal bool MoveTo(FocusHandle? handle)
    {
        if (!Enabled || Current?.Id == handle?.Id) return false;
        Current = handle;
        Generation++;
        return true;
    }

    internal void Disable() => Enabled = false;
    internal void SetActive(bool active) => Active = active;
    internal void Close() => Current = null;

    internal FocusHandle? Next(TabStopMap stops) => Enabled ? stops.Next(Current?.Id) : null;
    internal FocusHandle? Previous(TabStopMap stops) => Enabled ? stops.Prev(Current?.Id) : null;

    internal void Capture(InputFrame frame)
    {
        frame.WindowActive = Active;
        frame.Focus = Current is { } handle && frame.Dispatch.FocusableNode(handle.Id) is not null ? handle : null;
    }

    internal static List<FocusHandle> Path(InputFrame frame) =>
        frame.WindowActive && frame.Focus is { } handle ? frame.Dispatch.FocusPath(handle.Id) : [];
}

/// <summary>Registrations are ordered. A callback can unsubscribe a later listener, add one for the next frame,
/// change focus, or close the window.</summary>
internal sealed class WindowFocusListeners() : ReadOnlyCollection<WindowFocusListeners.Listener>(new List<WindowFocusListeners.Listener>())
{
    internal sealed class Listener
    {
        readonly WindowFocusListeners _owner;
        internal readonly FocusHandle Handle;
        internal readonly Subscription Subscription;
        internal Action<Window, App>? OnIn { get; init; }
        internal Action<FocusOutEvent, Window, App>? OnOut { get; init; }

        internal Listener(WindowFocusListeners owner, FocusHandle handle, ThreadAffinity affinity)
        {
            _owner = owner;
            Handle = handle;
            Subscription = new(affinity, Remove);
        }

        void Remove()
        {
            // Close disposes from the end so releasing all listeners is linear.
            if (_owner.Items[^1] == this) _owner.Items.RemoveAt(_owner.Count - 1);
            else _owner.Items.Remove(this);
        }
    }

    internal Subscription Subscribe(FocusHandle handle, ThreadAffinity affinity, Action<Window, App>? onIn = null,
        Action<FocusOutEvent, Window, App>? onOut = null)
    {
        var listener = new Listener(this, handle, affinity) { OnIn = onIn, OnOut = onOut };
        Items.Add(listener);
        return listener.Subscription;
    }

    internal void Close()
    {
        while (Count != 0) Items[^1].Subscription.Dispose();
    }

    internal void Notify(List<FocusHandle> previous, List<FocusHandle> current, Window window, App cx, ref CallbackErrors errors)
    {
        if (Count == 0 || previous.SequenceEqual(current)) return;
        var before = window.FocusedHandle;
        foreach (var listener in Items.ToArray())
        {
            if (window.IsClosed) break;
            if (!listener.Subscription.IsActive) continue;
            bool wasFocused = previous.Contains(listener.Handle), focused = current.Contains(listener.Handle);
            try
            {
                if (!wasFocused && focused) listener.OnIn?.Invoke(window, cx);
                else if (wasFocused && !focused) listener.OnOut?.Invoke(new FocusOutEvent(previous[^1]), window, cx);
            }
            catch (Exception error) { errors.Add(error); }
        }
        if (window.FocusedHandle != before) window.Refresh();
    }
}
