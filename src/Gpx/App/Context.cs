// Entity-scoped context (GPUI: Context<T> in gpui/src/app/context.rs).
using System.ComponentModel;

namespace Gpx;

/// <summary>Marker for entities that emit events of type E (GPUI: EventEmitter&lt;E&gt;).</summary>
public interface IEventEmitter<E> { }

/// <summary>
/// The context passed to an entity's update/render callbacks (GPUI: Context&lt;T&gt;). It is an <see cref="App"/>,
/// plus operations scoped to the entity being updated: Notify, Emit, Observe, Subscribe, Listener, Spawn.
/// Entities created through it are owned by T and are released with T.
/// </summary>
public sealed class Context<T> : App where T : class
{
    readonly Entity<T> _entity;
    internal Context(AppCore core, Entity<T> entity) : base(core) { _entity = entity; }

    internal override EntitySlot? OwnerSlot => _entity.Slot;

    /// <summary>The entity being updated (GPUI: cx.entity()).</summary>
    public Entity<T> Entity => _entity;
    /// <summary>Id of the entity this context belongs to.</summary>
    public EntityId EntityId => _entity.Id;
    /// <summary>A weak handle to the entity this context belongs to.</summary>
    public WeakEntity<T> WeakEntity => _entity.Downgrade();

    /// <summary>Marks this entity changed: observers run and windows that rendered it redraw. Exception (as in GPUI): called while
    /// a window renders, prepaints or paints, for an entity that window displayed on its last frame and no other window did, it only
    /// marks the entity for that window's next frame. No frame is scheduled and no observer runs.</summary>
    public void Notify() => Core.Notify(_entity.Slot);

    /// <summary>Calls f(this, entity, cx) when entity notifies. Cancelled when either entity is released.</summary>
    public Subscription Observe<U>(Entity<U> entity, Action<T, Entity<U>, Context<T>> f) where U : class
    {
        var self = _entity;
        return Core.AddObserver(entity.Slot, self.Slot, app => { if (!self.IsReleased) self.UpdateWith(app, f, entity); });
    }

    /// <summary>Like Observe, but also passes the window (skipped once the window has closed).</summary>
    public Subscription ObserveIn<U>(Entity<U> entity, Window window, Action<T, Entity<U>, Window, Context<T>> f) where U : class
    {
        window.CheckApp(this);
        var self = _entity;
        return Core.AddObserver(entity.Slot, self.Slot, app => self.UpdateWith(app, f, entity, window), window);
    }

    /// <summary>Calls f(this, emitter, event, cx) for every event E the emitter emits.</summary>
    public Subscription Subscribe<U, E>(Entity<U> emitter, Action<T, Entity<U>, E, Context<T>> f) where U : class, IEventEmitter<E>
    {
        var self = _entity;
        return Core.AddEventHandler(emitter.Slot, self.Slot, (ev, app) =>
        {
            if (ev is E e && !self.IsReleased) self.UpdateWith(app, f, emitter, e);
        });
    }

    /// <summary>Like Subscribe, but also passes the window (skipped once the window has closed).</summary>
    public Subscription SubscribeIn<U, E>(Entity<U> emitter, Window window, Action<T, Entity<U>, E, Window, Context<T>> f) where U : class, IEventEmitter<E>
    {
        window.CheckApp(this);
        var self = _entity;
        return Core.AddEventHandler(emitter.Slot, self.Slot, (ev, app) =>
        {
            if (ev is E e) self.UpdateWith(app, f, emitter, e, window);
        }, window);
    }

    /// <summary>Calls f with this entity's final state when it is released.</summary>
    public void OnRelease(Action<T, App> f)
    {
        Core.CheckThread(nameof(OnRelease));
        (_entity.Slot.ReleaseCallbacks ??= new()).Add((v, app) => f((T)v, app));
    }

    /// <summary>Calls f(this, releasedState, cx) when other is released (unless this entity was released first).</summary>
    public Subscription ObserveRelease<U>(Entity<U> other, Action<T, U, App> f) where U : class => ObserveRelease(other, f, null);

    Subscription ObserveRelease<U>(Entity<U> other, Action<T, U, App> f, Window? window) where U : class
    {
        var self = _entity;
        return Core.AddReleaseObserver(other.Slot, self.Slot, (v, app) =>
        {
            if (self.IsReleased) return;
            // The observer must not be leased here: release callbacks run as effects outside any update.
            Core.CheckReadable(self.Slot);
            f((T)self.Slot.Value!, (U)v!, app);
        }, window);
    }

    /// <summary>Wraps a callback so it updates this entity when invoked (GPUI: cx.listener). Ignored once released.</summary>
    /// <remarks>The listener must be synchronous. For async work, start it with <c>Spawn</c> and apply the result in a separate
    /// synchronous <c>Update</c>; do not retain the state or context across an await.</remarks>
    public Action<E, Window, App> Listener<E>(Action<T, E, Window, Context<T>> f)
    {
        var weak = _entity.WeakHandle;
        return (e, window, app) => { window.CheckApp(app); weak.Upgrade()?.UpdateWith(app, f, e, window); };
    }

    /// <summary>Rejects async listeners. Start async work with <c>cx.Spawn</c> inside a synchronous listener.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Action<E, Window, App> Listener<E>(Func<T, E, Window, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription Observe<U>(Entity<U> entity, Func<T, Entity<U>, Context<T>, ValueTask> f) where U : class => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveIn<U>(Entity<U> entity, Window window, Func<T, Entity<U>, Window, Context<T>, ValueTask> f) where U : class => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription Subscribe<U, E>(Entity<U> emitter, Func<T, Entity<U>, E, Context<T>, ValueTask> f) where U : class, IEventEmitter<E> => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription SubscribeIn<U, E>(Entity<U> emitter, Window window, Func<T, Entity<U>, E, Window, Context<T>, ValueTask> f) where U : class, IEventEmitter<E> => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnRelease(Func<T, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveRelease<U>(Entity<U> other, Func<T, U, App, ValueTask> f) where U : class => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveSelf(Func<T, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription SubscribeSelf<E>(Func<T, E, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void DeferIn(Window window, Func<T, Window, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnNextFrame(Window window, Func<T, Window, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnReleaseIn(Window window, Func<T, Window, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveReleaseIn<U>(Entity<U> other, Window window, Func<T, U, Window, App, ValueTask> f) where U : class => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveWindowBounds(Window window, Func<T, Window, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveWindowActivation(Window window, Func<T, Window, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveWindowAppearance(Window window, Func<T, Window, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnAppQuit(Func<T, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    SpawnScope Scope
    {
        get
        {
            var slot = _entity.Slot;
            if (slot.Scope is { } existing) return existing;
            var scope = slot.Scope = new SpawnScope(Core.SyncContext);
            if (slot.Released) scope.Cancel();
            return scope;
        }
    }

    const string EntitySpawnArguments = "Use cx.Spawn(async (weak, app) => ...) for entity-scoped work. For app-scoped work, call Spawn on an App.";

    /// <summary>Rejects accidental app-scoped work on an entity context.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(EntitySpawnArguments, error: true)]
    public new Task Spawn(Func<App, Task> f) => throw new NotSupportedException(EntitySpawnArguments);

    /// <summary>Rejects accidental app-scoped work on an entity context.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(EntitySpawnArguments, error: true)]
    public new Task<R> Spawn<R>(Func<App, Task<R>> f) => throw new NotSupportedException(EntitySpawnArguments);

    /// <summary>
    /// Spawns async work on the main thread with a weak handle to this entity (GPUI: cx.spawn). The task is tied to the
    /// entity: release cancels the returned task and <see cref="SpawnToken"/>. Gpx timers and background waits observe
    /// cancellation automatically. Pass <see cref="SpawnToken"/> to other awaited APIs so they can unwind on release.
    /// Awaiting the returned task propagates faults to the caller. If the task is abandoned without observing its fault,
    /// <see cref="CallbackDiagnostics"/> reports it during garbage collection, on the finalizer thread.
    /// </summary>
    public Task Spawn(Func<WeakEntity<T>, App, Task> f)
    {
        Core.CheckThread(nameof(Spawn));
        var weak = _entity.Downgrade();
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(weak, app), Scope);
    }
    /// <summary>Spawns async work returning a value; see <see cref="Spawn(Func{WeakEntity{T}, App, Task})"/>.</summary>
    public Task<R> Spawn<R>(Func<WeakEntity<T>, App, Task<R>> f)
    {
        Core.CheckThread(nameof(Spawn));
        var weak = _entity.Downgrade();
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(weak, app), Scope);
    }
    /// <summary>Cancelled when this entity is released (.NET convenience for passing to awaited APIs).</summary>
    public CancellationToken SpawnToken
    {
        get { Core.CheckThread(nameof(SpawnToken)); return Scope.Token; }
    }

    /// <summary>Calls f whenever this entity notifies (GPUI: observe_self).</summary>
    public Subscription ObserveSelf(Action<T, Context<T>> f)
    {
        var self = _entity;
        return Core.AddObserver(self.Slot, self.Slot, app => { if (!self.IsReleased) self.Update(app, f); });
    }

    /// <summary>Calls f for every event E this entity emits (GPUI: subscribe_self).</summary>
    public Subscription SubscribeSelf<E>(Action<T, E, Context<T>> f)
    {
        var self = _entity;
        return Core.AddEventHandler(self.Slot, self.Slot, (ev, app) => { if (ev is E e && !self.IsReleased) self.UpdateWith(app, f, e); });
    }

    /// <summary>Runs f with this entity and the window after the current update (GPUI: defer_in).</summary>
    public void DeferIn(Window window, Action<T, Window, Context<T>> f)
    {
        window.CheckApp(this);
        var weak = _entity.WeakHandle;
        Core.Defer(app => { if (!window.IsClosed) weak.Upgrade()?.UpdateWith(app, f, window); });
    }

    /// <summary>Runs f before the window's next frame (GPUI: on_next_frame).</summary>
    public void OnNextFrame(Window window, Action<T, Window, Context<T>> f)
    {
        window.CheckApp(this);
        var weak = _entity.WeakHandle;
        window.OnNextFrame((w, app) => weak.Upgrade()?.UpdateWith(app, f, w));
    }

    /// <summary>Calls f with the window when this entity is released, if the window is still open (GPUI: on_release_in).</summary>
    public void OnReleaseIn(Window window, Action<T, Window, App> f)
    {
        Core.CheckThread(nameof(OnReleaseIn));
        window.CheckApp(this);
        if (window.IsClosed || _entity.IsReleased) return;
        var entry = new SubEntry { Fn = (value, app) => f((T)value!, window, app) };
        window.TrackSubscription(entry);
        // The release callback holds only the entry, and closing the window removes it from the entity: a long-lived entity
        // keeps neither a growing list nor every window it was ever registered in.
        var slot = _entity.Slot;
        var callback = ReleaseInCallback(entry);
        (slot.ReleaseCallbacks ??= new()).Add(callback);
        entry.Unlink += _ => slot.ReleaseCallbacks?.Remove(callback);
    }

    static Action<object, App> ReleaseInCallback(SubEntry entry) => (value, app) => entry.Detach()?.Invoke(value, app);

    /// <summary>Calls f when other is released while the window is open (GPUI: observe_release_in).</summary>
    public Subscription ObserveReleaseIn<U>(Entity<U> other, Window window, Action<T, U, Window, App> f) where U : class
    {
        window.CheckApp(this);
        return ObserveRelease(other, (t, u, app) => { if (!window.IsClosed) f(t, u, window, app); }, window);
    }

    /// <summary>Calls f after the window's size or scale factor changed (GPUI: observe_window_bounds).</summary>
    public Subscription ObserveWindowBounds(Window window, Action<T, Window, Context<T>> f) => window.AddBoundsObserver(Wrap(window, f), OwnerSlot!);
    /// <summary>Calls f after the window became active or inactive (GPUI: observe_window_activation).</summary>
    public Subscription ObserveWindowActivation(Window window, Action<T, Window, Context<T>> f) => window.AddActivationObserver(Wrap(window, f), OwnerSlot!);
    /// <summary>Calls f after the window's light/dark appearance changed (GPUI: observe_window_appearance).</summary>
    public Subscription ObserveWindowAppearance(Window window, Action<T, Window, Context<T>> f) => window.AddAppearanceObserver(Wrap(window, f), OwnerSlot!);

    Action<Window, App> Wrap(Window window, Action<T, Window, Context<T>> f)
    {
        window.CheckApp(this);
        var weak = _entity.WeakHandle;
        return (w, app) => weak.Upgrade()?.UpdateWith(app, f, w);
    }

    /// <summary>Calls f when the app quits. Entity release or subscription disposal cancels the callback.</summary>
    public Subscription OnAppQuit(Action<T, App> f)
    {
        Core.CheckThread(nameof(OnAppQuit));
        var weak = _entity.Downgrade();
        return OnQuit(app => { if (weak.Upgrade() is { } e) f(e.Read(app), app); });
    }
}

/// <summary>Event helpers for contexts of entities that emit events.</summary>
public static class ContextExtensions
{
    /// <summary>Emits an event to subscribers of this entity (delivered after the outermost update; GPUI: cx.emit).</summary>
    /// <typeparam name="T">The emitting entity's state type.</typeparam>
    /// <typeparam name="E">The event type; subscribers to this event type receive it.</typeparam>
    /// <param name="cx">The emitting entity's context.</param>
    /// <param name="ev">The event.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or called from an effect chain more than 10,000
    /// effects deep (a subscriber or observer that keeps re-triggering what it reacts to).</exception>
    /// <remarks>A subscriber's exception propagates from the call that flushes effects (this one when no update is running,
    /// otherwise the outermost update); several are wrapped in an <see cref="AggregateException"/>.</remarks>
    public static void Emit<T, E>(this Context<T> cx, E ev) where T : class, IEventEmitter<E> where E : notnull
        => cx.Core.Emit(cx.EntityId, ev);
}

/// <summary>
/// A registration that can be cancelled (GPUI: Subscription). Dispose unsubscribes. It is also cancelled automatically
/// when the observed or the observing entity is released. Detach() documents that it should live until then.
/// </summary>
public sealed class Subscription : IDisposable
{
    readonly ThreadAffinity _affinity;
    readonly SubEntry? _entry;
    readonly bool _standalone;
    Action? _onDispose;
    internal static Subscription Inactive => new(new ThreadAffinity(null), (SubEntry?)null);
    internal Subscription(ThreadAffinity affinity, SubEntry? entry) { _affinity = affinity; _entry = entry; }
    internal Subscription(ThreadAffinity affinity, Action onDispose) { _affinity = affinity; _onDispose = onDispose; }
    /// <summary>Creates a subscription that runs <paramref name="onDispose"/> when disposed. You must dispose it on the thread that created it.</summary>
    public Subscription(Action onDispose) : this(new ThreadAffinity(null), onDispose) { _standalone = true; }
    /// <summary>True until disposed or until the subscriber or target is released.</summary>
    public bool IsActive => _entry?.Active ?? (Volatile.Read(ref _onDispose) is not null);
    /// <summary>Stops the subscription. Dispose app registrations on the UI thread and standalone subscriptions on their creating thread.</summary>
    public void Dispose()
    {
        _affinity.CheckSubscription(_standalone);
        _entry?.Cancel();
        Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
    /// <summary>Keeps the subscription active until one side is released (GPUI: detach). No-op in .NET (no drop).</summary>
    public void Detach() { }
}
