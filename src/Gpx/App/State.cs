namespace Gpx;

// Render records can outlive a released model. Keep the stamp, never its value or its owner.
internal sealed class StateInput
{
    internal ulong Version;
}

/// <summary>A UI-thread value. Assign a different value to redraw the views that read it.</summary>
/// <remarks>Create once on the UI thread. The first draw binds the cell to one application.
/// Writes schedule frames, not entity observer callbacks. Use Notify for those.</remarks>
/// <typeparam name="T">The type of the stored value.</typeparam>
/// <param name="initial">The initial value.</param>
/// <param name="name">Optional label for the inspector's frame reasons. Values are never logged.</param>
public sealed class State<T>(T initial, string? name = null)
{
    readonly ThreadAffinity _thread = new(null);
    readonly StateInput _input = new();
    T _value = initial;
    WeakReference<AppCore>? _owner;

    /// <summary>The current value. Reads during drawing register a dependency. Assignments equal under
    /// <see cref="EqualityComparer{T}.Default"/> do nothing. Changes inside a referenced object are not tracked.</summary>
    /// <exception cref="InvalidOperationException">Accessed off the creating UI thread, read while drawing
    /// another application, or assigned during drawing.</exception>
    public T Value
    {
        get
        {
            _thread.Check("State.Value");
            if (WindowViewCache.Drawing is { } cache)
            {
                _owner ??= cache.StateOwner;
                if (_owner != cache.StateOwner)
                    throw new InvalidOperationException("A State belongs to the first app that drew it.");
                cache.ReadState(_input);
            }
            else if (_owner is { } owner && owner.TryGetTarget(out var app)) app.CheckThread("State.Value");
            return _value;
        }
        set
        {
            if (WindowViewCache.Drawing is not null)
                throw new InvalidOperationException("Do not change State while drawing. Write in a handler or defer the change.");
            _thread.Check("State.Value");
            AppCore? app = null;
            _owner?.TryGetTarget(out app);
            app?.CheckThread("State.Value");
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            _value = value;
            _input.Version++;
            if (app is null) return;
            foreach (var window in app.WindowRegistry.Open)
                window.ViewCache.StateChanged(_input, name);
        }
    }
}
