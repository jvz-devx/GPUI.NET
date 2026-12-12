namespace Gpx;

/// <summary>Owns window-scoped registrations, including entity subscriptions. Native callbacks
/// are installed on first use and detached when the window closes.</summary>
internal sealed class WindowSubscriptions(Window window, AppCore core)
{
    readonly HashSet<SubEntry> _scoped = [];
    List<SubEntry>? _bounds, _activation, _appearance, _visibility, _tabs;

    internal void Track(SubEntry entry)
    {
        _scoped.Add(entry);
        entry.Unlink += item => _scoped.Remove(item);
    }

    internal void Close(ref CallbackErrors errors)
    {
        foreach (var subscription in _scoped.ToArray()) subscription.Cancel();
        errors.Run(() => window.PlatformWindow.OnVisibilityChange = null);
        if (window.NativeTabs is { } tabs) errors.Run(() => tabs.OnSystemWindowTabAction = null);
    }

    Subscription Observe(ref List<SubEntry>? list, Action<Window, App> callback, EntitySlot? owner) =>
        core.AddListObserver(list ??= [], (_, app) => callback(window, app), owner, window);

    internal Subscription ObserveBounds(Action<Window, App> f, EntitySlot? owner = null) => Observe(ref _bounds, f, owner);
    internal Subscription ObserveActivation(Action<Window, App> f, EntitySlot? owner = null) => Observe(ref _activation, f, owner);
    internal Subscription ObserveAppearance(Action<Window, App> f, EntitySlot? owner = null) => Observe(ref _appearance, f, owner);

    internal Subscription ObserveVisibility(Action<WindowVisibility, Window, App> f)
    {
        if (window.IsClosed) return core.InactiveSubscription;
        if (_visibility is null) window.PlatformWindow.OnVisibilityChange = OnVisibilityChanged;
        return core.AddListObserver(_visibility ??= [], (_, app) => f(window.Visibility, window, app), window: window);
    }

    internal Subscription ObserveTabActions(Action<SystemWindowTabAction, Window, App> f)
    {
        if (window.IsClosed) return core.InactiveSubscription;
        if (_tabs is null && window.NativeTabs is { } tabs)
            tabs.OnSystemWindowTabAction = OnTabAction;
        // Pass the action through the dispatch, never a shared "last action": callbacks can nest.
        return core.AddListObserver(_tabs ??= [], (payload, app) => f((SystemWindowTabAction)payload!, window, app), window: window);
    }

    // Keep platform hooks outside the registration closures: they outlive individual observers.
    void OnVisibilityChanged(WindowVisibility _) => core.Batch(() => Notify(_visibility));
    void OnTabAction(SystemWindowTabAction action) => core.Batch(() => Notify(_tabs, action));

    internal void Activated(ref CallbackErrors errors)
    {
        if (_activation is not null) core.RunListObservers(_activation, null, ref errors, window);
    }

    internal void BoundsChanged() => Notify(_bounds);
    internal void AppearanceChanged() => Notify(_appearance);

    void Notify(List<SubEntry>? list, object? payload = null)
    {
        if (list is null || window.IsClosed) return;
        var errors = new CallbackErrors();
        core.RunListObservers(list, payload, ref errors, window);
        errors.ThrowPrimary();
    }
}
