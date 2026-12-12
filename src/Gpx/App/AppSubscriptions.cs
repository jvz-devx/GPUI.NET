using System.Buffers;

namespace Gpx;

internal sealed class SubEntry(Action<object?, App> callback)
{
    public Action<object?, App>? Callback { get; private set; } = callback;
    public bool Active => Callback is not null;
    public bool Cancelled { get; private set; }
    public EntitySlot? Subscriber;
    public Action<SubEntry>? Unlink;

    public Action<object?, App>? Detach()
    {
        var detached = Callback;
        Callback = null;
        Subscriber = null;
        var unlink = Unlink;
        Unlink = null;
        unlink?.Invoke(this);
        return detached;
    }

    public void Cancel()
    {
        Cancelled = true;
        Detach();
    }
}

/// <summary>App-wide subscription indexes and delivery. A registration is linked by source and, when owned,
/// by subscriber. Cancelling either end unlinks both, including any window registration.</summary>
internal sealed class AppSubscriptions(AppCore core)
{
    readonly Dictionary<EntityId, List<SubEntry>> _observers = new();
    readonly Dictionary<EntityId, List<SubEntry>> _eventHandlers = new();
    readonly Dictionary<EntityId, List<SubEntry>> _releaseObservers = new();
    readonly Dictionary<EntitySlot, List<SubEntry>> _bySubscriber = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Type, List<SubEntry>> _globalObservers = new();
    readonly Dictionary<Type, List<SubEntry>> _newObservers = new();
    HashSet<SubEntry>? _failedEffectCallbacks;

    // Diagnostics count entity and global registrations, not creation or system callbacks.
    public int ActiveCount => CountActive(_observers) + CountActive(_eventHandlers)
        + CountActive(_releaseObservers) + CountActive(_globalObservers);

    static int CountActive<TKey>(Dictionary<TKey, List<SubEntry>> map) where TKey : notnull
    {
        int count = 0;
        foreach (var list in map.Values)
            foreach (var entry in list)
                if (entry.Active) count++;
        return count;
    }

    static void Link<TKey>(Dictionary<TKey, List<SubEntry>> map, TKey key, SubEntry entry) where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new();
        list.Add(entry);
        entry.Unlink += item =>
        {
            if (!map.TryGetValue(key, out var current) || !ReferenceEquals(current, list)) return;
            list.Remove(item);
            if (list.Count == 0) map.Remove(key);
        };
    }

    static void CancelEntries<TKey>(Dictionary<TKey, List<SubEntry>> map, TKey key) where TKey : notnull
    {
        if (map.Remove(key, out var list)) foreach (var entry in list) entry.Cancel();
    }

    public Subscription Track(SubEntry entry, EntitySlot? subscriber, Window? window = null)
    {
        if (subscriber is not null)
        {
            entry.Subscriber = subscriber;
            Link(_bySubscriber, subscriber, entry);
        }
        window?.TrackSubscription(entry);
        return new Subscription(core.Affinity, entry);
    }

    Subscription Add<TKey>(Dictionary<TKey, List<SubEntry>> map, TKey key, EntitySlot? subscriber, Action<object?, App> fn, Window? window = null)
        where TKey : notnull
    {
        if (subscriber is { Released: true } || window is { IsClosed: true }) return core.InactiveSubscription;
        var entry = new SubEntry(fn);
        Link(map, key, entry);
        return Track(entry, subscriber, window);
    }

    Subscription AddEntity(Dictionary<EntityId, List<SubEntry>> map, EntitySlot target, EntitySlot? subscriber, Action<object?, App> fn, Window? window)
    {
        core.CheckOwner(target);
        if (subscriber is not null) core.CheckOwner(subscriber);
        core.CheckThread("Subscribe");
        return target.Released ? core.InactiveSubscription : Add(map, target.Id, subscriber, fn, window);
    }

    public Subscription AddObserver(EntitySlot target, EntitySlot? subscriber, Action<App> fn, Window? window = null)
        => AddEntity(_observers, target, subscriber, (_, app) => fn(app), window);

    public Subscription AddEventHandler(EntitySlot emitter, EntitySlot? subscriber, Action<object?, App> fn, Window? window = null)
        => AddEntity(_eventHandlers, emitter, subscriber, fn, window);

    public Subscription AddReleaseObserver(EntitySlot target, EntitySlot? subscriber, Action<object?, App> fn, Window? window = null)
        => AddEntity(_releaseObservers, target, subscriber, fn, window);

    public Subscription AddGlobalObserver(Type type, Action<App> fn, EntitySlot? subscriber)
    {
        core.CheckThread(nameof(App.ObserveGlobal));
        return Add(_globalObservers, type, subscriber, (_, app) => fn(app));
    }

    // Global effects retain the list that existed when the change was queued. Replacing the last
    // observer before the flush must not redirect an old change to a new list.
    public List<SubEntry>? GlobalObservers(Type type) => _globalObservers.TryGetValue(type, out var list) ? list : null;

    sealed record Creation(AnyEntity Entity, Window? Window);

    public Subscription ObserveNew<T>(Action<T, Window?, Context<T>> fn, EntitySlot? subscriber) where T : class
    {
        core.CheckThread(nameof(App.ObserveNew));
        return Add(_newObservers, typeof(T), subscriber, (payload, app) =>
        {
            var creation = (Creation)payload!;
            ((Entity<T>)creation.Entity).UpdateWith(app, fn, creation.Window);
        });
    }

    public void EntityCreated(AnyEntity entity, Window? window)
    {
        // Registration, creation and disposal are UI-thread operations. EnqueueEffect never runs
        // user code, so queuing one effect per current entry captures the order without a list copy.
        if (_newObservers.TryGetValue(entity.EntityType, out var observers))
        {
            var creation = new Creation(entity, window);
            foreach (var entry in observers)
                core.EnqueueEffect(() => { if (!creation.Entity.IsReleased) entry.Callback?.Invoke(creation, core.Root); });
        }
    }

    public void Retire(EntitySlot slot)
    {
        CancelEntries(_observers, slot.Id);
        CancelEntries(_eventHandlers, slot.Id);
        CancelEntries(_bySubscriber, slot);
    }

    // Only after the entire tree has retired can we tell which release observers survived it.
    public void QueueRelease(EntityId id, object? value, List<Action<object, App>>? callbacks)
    {
        _releaseObservers.Remove(id, out var observers);
        if (value is null)
        {
            if (observers is not null) foreach (var observer in observers) observer.Cancel();
            return;
        }
        if (callbacks is null && observers is null) return;
        List<(SubEntry Entry, EntitySlot? Subscriber, Action<object?, App> Callback)>? release = null;
        if (observers is not null) foreach (var observer in observers)
        {
            var subscriber = observer.Subscriber;
            if (observer.Detach() is { } callback) (release ??= []).Add((observer, subscriber, callback));
        }
        core.EnqueueEffect(() =>
        {
            var errors = new CallbackErrors();
            if (callbacks is not null) foreach (var cb in callbacks) errors.Run(() => cb(value, core.Root));
            if (release is not null) foreach (var (entry, subscriber, callback) in release)
                if (!entry.Cancelled && subscriber is not { Released: true }) errors.Run(() => callback(value, core.Root));
            errors.Throw();
        });
    }

    public void DeliverNotify(EntityId id, ref CallbackErrors errors)
    {
        if (_observers.TryGetValue(id, out var list)) Deliver(list, null, ref errors);
    }

    public void DeliverEvent(EntityId emitter, object ev, ref CallbackErrors errors)
    {
        if (_eventHandlers.TryGetValue(emitter, out var list)) Deliver(list, ev, ref errors, skipReleasedSubscribers: true);
    }

    public void EndFlush() => _failedEffectCallbacks?.Clear();

    /// <summary>Delivers payload to the entries of list as they were when delivery started: entries added meanwhile wait for the
    /// next delivery, and entries cancelled meanwhile are skipped (their callback is gone). The snapshot is a pooled array.</summary>
    public void Deliver(List<SubEntry> list, object? payload, ref CallbackErrors errors, bool skipReleasedSubscribers = false)
    {
        int count = list.Count;
        if (count == 0) return;
        if (count == 1)
        {
            var only = list[0];
            if (!(skipReleasedSubscribers && only.Subscriber is { Released: true })) DeliverEffectCallback(only, payload, ref errors);
            return;
        }
        var snapshot = ArrayPool<SubEntry>.Shared.Rent(count);
        try
        {
            list.CopyTo(snapshot);
            for (int i = 0; i < count; i++)
            {
                var entry = snapshot[i];
                if (skipReleasedSubscribers && entry.Subscriber is { Released: true }) continue;
                DeliverEffectCallback(entry, payload, ref errors);
            }
        }
        finally { ArrayPool<SubEntry>.Shared.Return(snapshot, clearArray: true); } // cleared: the pool must not keep callbacks alive
    }

    void DeliverEffectCallback(SubEntry entry, object? payload, ref CallbackErrors errors)
    {
        var callback = entry.Callback;
        if (callback is null || _failedEffectCallbacks?.Contains(entry) == true) return;
        try { callback(payload, core.Root); }
        catch (Exception error)
        {
            (_failedEffectCallbacks ??= []).Add(entry);
            errors.Add(error);
        }
    }
}
