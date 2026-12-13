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

    /// <summary>Marks this entity changed: observers run and windows that rendered it redraw.</summary>
    /// <remarks>Inside an update, observers run after the outermost update completes; with no update running they run before
    /// this returns, and an observer's exception propagates from here. Exception (as in GPUI): called while a window renders,
    /// prepaints or paints, for an entity that window displayed on its last frame and no other window did, it only marks the
    /// entity for that window's next frame. No frame is scheduled and no observer runs.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or observers kept re-notifying each other past the
    /// effect-depth limit.</exception>
    /// <example>
    /// Inside a view's Render: change the state, then notify so the window renders the view again.
    /// <code>
    /// .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("Increment").Child("+")
    ///     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, e, window, cx) =&gt;
    ///     {
    ///         self.Count++;
    ///         cx.Notify();
    ///     })));
    /// </code>
    /// </example>
    public void Notify() => Core.Notify(_entity.Slot);

    /// <summary>Calls f(this, entity, cx) when entity notifies. Cancelled when either entity is released.</summary>
    /// <typeparam name="U">The observed entity's state type.</typeparam>
    /// <param name="entity">The entity to observe.</param>
    /// <param name="f">Called on the UI thread after each notify of <paramref name="entity"/>, inside an update of this entity, with this
    /// entity's state, the observed entity and this entity's context.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when either entity is released, and is inactive from the start
    /// when either is already released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="entity"/> belongs to another
    /// application.</exception>
    /// <example>
    /// In the constructor of a view that displays a <c>todos</c> entity:
    /// <code>
    /// // Re-render whenever the list notifies. The subscription ends when either entity is released.
    /// cx.Observe(todos, (self, todos, cx) =&gt;
    /// {
    ///     self.Changes++;
    ///     cx.Notify();
    /// }).Detach();
    /// </code>
    /// </example>
    public Subscription Observe<U>(Entity<U> entity, Action<T, Entity<U>, Context<T>> f) where U : class
    {
        var self = _entity;
        return Core.Subscriptions.AddObserver(entity.Slot, self.Slot, app => { if (!self.IsReleased) self.UpdateWith(app, f, entity); });
    }

    /// <summary>Like Observe, but also passes the window (skipped once the window has closed).</summary>
    /// <typeparam name="U">The observed entity's state type.</typeparam>
    /// <param name="entity">The entity to observe.</param>
    /// <param name="window">The window passed to <paramref name="f"/>; the subscription ends when it closes.</param>
    /// <param name="f">Called on the UI thread after each notify of <paramref name="entity"/>, inside an update of this entity.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when either entity is released or the window closes, and is
    /// inactive from the start when one of them already is.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="entity"/> or <paramref name="window"/>
    /// belongs to another application.</exception>
    public Subscription ObserveIn<U>(Entity<U> entity, Window window, Action<T, Entity<U>, Window, Context<T>> f) where U : class
    {
        window.CheckApp(this);
        var self = _entity;
        return Core.Subscriptions.AddObserver(entity.Slot, self.Slot, app => self.UpdateWith(app, f, entity, window), window);
    }

    /// <summary>Calls f(this, emitter, event, cx) for every event E the emitter emits.</summary>
    /// <typeparam name="U">The emitting entity's state type.</typeparam>
    /// <typeparam name="E">The event type.</typeparam>
    /// <param name="emitter">The emitting entity.</param>
    /// <param name="f">Called on the UI thread for each event of type <typeparamref name="E"/>, after the emitting update completes,
    /// inside an update of this entity.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when either entity is released, and is inactive from the start
    /// when either is already released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="emitter"/> belongs to another
    /// application.</exception>
    /// <example>
    /// In the constructor of an entity that reacts to a <c>SearchBox</c> entity's <c>SearchChanged</c> events:
    /// <code>
    /// cx.Subscribe&lt;SearchBox, SearchChanged&gt;(search, (self, search, e, cx) =&gt;
    /// {
    ///     self.LastQuery = e.Query;
    ///     cx.Notify();
    /// }).Detach();
    /// </code>
    /// </example>
    public Subscription Subscribe<U, E>(Entity<U> emitter, Action<T, Entity<U>, E, Context<T>> f) where U : class, IEventEmitter<E>
    {
        var self = _entity;
        return Core.Subscriptions.AddEventHandler(emitter.Slot, self.Slot, (ev, app) =>
        {
            if (ev is E e && !self.IsReleased) self.UpdateWith(app, f, emitter, e);
        });
    }

    /// <summary>Like Subscribe, but also passes the window (skipped once the window has closed).</summary>
    /// <typeparam name="U">The emitting entity's state type.</typeparam>
    /// <typeparam name="E">The event type.</typeparam>
    /// <param name="emitter">The emitting entity.</param>
    /// <param name="window">The window passed to <paramref name="f"/>; the subscription ends when it closes.</param>
    /// <param name="f">Called on the UI thread for each event of type <typeparamref name="E"/>, inside an update of this entity.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when either entity is released or the window closes.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="emitter"/> or <paramref name="window"/>
    /// belongs to another application.</exception>
    public Subscription SubscribeIn<U, E>(Entity<U> emitter, Window window, Action<T, Entity<U>, E, Window, Context<T>> f) where U : class, IEventEmitter<E>
    {
        window.CheckApp(this);
        var self = _entity;
        return Core.Subscriptions.AddEventHandler(emitter.Slot, self.Slot, (ev, app) =>
        {
            if (ev is E e) self.UpdateWith(app, f, emitter, e, window);
        }, window);
    }

    /// <summary>Calls f with this entity's final state when it is released.</summary>
    /// <param name="f">Called once on the UI thread with this entity's last state, as an effect after the release. There is no way
    /// to remove it.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void OnRelease(Action<T, App> f)
    {
        Core.CheckThread(nameof(OnRelease));
        (_entity.Slot.ReleaseCallbacks ??= new()).Add((v, app) => f((T)v, app));
    }

    /// <summary>Calls f(this, releasedState, cx) when other is released (unless this entity was released first).</summary>
    /// <typeparam name="U">The other entity's state type.</typeparam>
    /// <param name="other">The entity to watch.</param>
    /// <param name="f">Called once on the UI thread with this entity's state and <paramref name="other"/>'s last state, after the update
    /// that released <paramref name="other"/> completes.</param>
    /// <returns>A subscription: dispose it to cancel. It ends when this entity is released, and is inactive from the start when either
    /// entity is already released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="other"/> belongs to another
    /// application.</exception>
    public Subscription ObserveRelease<U>(Entity<U> other, Action<T, U, App> f) where U : class => ObserveRelease(other, f, null);

    Subscription ObserveRelease<U>(Entity<U> other, Action<T, U, App> f, Window? window) where U : class
    {
        var self = _entity;
        return Core.Subscriptions.AddReleaseObserver(other.Slot, self.Slot, (v, app) =>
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
    /// <typeparam name="E">The event type the listener receives.</typeparam>
    /// <param name="f">Called with this entity's state, the event, the window and this entity's context, inside an update of this
    /// entity, each time the returned listener is invoked while the entity is alive.</param>
    /// <returns>An element event handler (for OnClick, OnAction and the like). It holds the entity weakly. Invoked after the entity was
    /// released it does nothing; invoked while the entity is being updated it throws <see cref="EntityAlreadyBorrowedException"/>; invoked
    /// with a window of another application it throws InvalidOperationException.</returns>
    /// <example>
    /// Inside a view's Render: the listener updates the view when the element is clicked.
    /// <code>
    /// .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("Increment").Child("+")
    ///     .OnClick(cx.Listener&lt;ClickEvent&gt;((self, e, window, cx) =&gt;
    ///     {
    ///         self.Count++;
    ///         cx.Notify();
    ///     })));
    /// </code>
    /// </example>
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
    /// <param name="f">Started on the next dispatcher turn on the UI thread with a weak handle to this entity; its awaits resume on the
    /// UI thread. Update the entity through the weak handle (<c>weak.TryUpdate</c>), since it may be released while f awaits.</param>
    /// <returns>A task that completes with <paramref name="f"/>'s task. It is cancelled when this entity is released (at once, without
    /// running f, when it already is) and when f throws OperationCanceledException.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    /// <example>
    /// Inside an update of a <c>WordCount</c> entity that holds <c>text</c>:
    /// <code>
    /// cx.Spawn(async (weak, app) =&gt;
    /// {
    ///     // Count off the UI thread, then apply the result if the entity is still alive.
    ///     int words = await app.BackgroundExecutor.Run(() =&gt; text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
    ///     weak.TryUpdate(app, (self, cx) =&gt;
    ///     {
    ///         self.Words = words;
    ///         cx.Notify();
    ///     });
    /// });
    /// </code>
    /// </example>
    public Task Spawn(Func<WeakEntity<T>, App, Task> f)
    {
        Core.CheckThread(nameof(Spawn));
        var weak = _entity.Downgrade();
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(weak, app), Scope);
    }
    /// <summary>Spawns async work returning a value; see <see cref="Spawn(Func{WeakEntity{T}, App, Task})"/>.</summary>
    /// <typeparam name="R">The task's result type.</typeparam>
    /// <param name="f">Started on the next dispatcher turn on the UI thread with a weak handle to this entity.</param>
    /// <returns>A task that completes with <paramref name="f"/>'s result. It is cancelled when this entity is released (at once, without
    /// running f, when it already is).</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Task<R> Spawn<R>(Func<WeakEntity<T>, App, Task<R>> f)
    {
        Core.CheckThread(nameof(Spawn));
        var weak = _entity.Downgrade();
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(weak, app), Scope);
    }
    /// <summary>Cancelled when this entity is released (.NET convenience for passing to awaited APIs).</summary>
    /// <exception cref="InvalidOperationException">Read off the UI thread.</exception>
    public CancellationToken SpawnToken
    {
        get { Core.CheckThread(nameof(SpawnToken)); return Scope.Token; }
    }

    /// <summary>Calls f whenever this entity notifies (GPUI: observe_self).</summary>
    /// <param name="f">Called on the UI thread after each notify of this entity, inside a new update of it.</param>
    /// <returns>A subscription: dispose it to stop. It ends when this entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveSelf(Action<T, Context<T>> f)
    {
        var self = _entity;
        return Core.Subscriptions.AddObserver(self.Slot, self.Slot, app => { if (!self.IsReleased) self.Update(app, f); });
    }

    /// <summary>Calls f for every event E this entity emits (GPUI: subscribe_self).</summary>
    /// <typeparam name="E">The event type.</typeparam>
    /// <param name="f">Called on the UI thread for each event of type <typeparamref name="E"/> this entity emits, inside a new update
    /// of it.</param>
    /// <returns>A subscription: dispose it to stop. It ends when this entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription SubscribeSelf<E>(Action<T, E, Context<T>> f)
    {
        var self = _entity;
        return Core.Subscriptions.AddEventHandler(self.Slot, self.Slot, (ev, app) => { if (ev is E e && !self.IsReleased) self.UpdateWith(app, f, e); });
    }

    /// <summary>Runs f with this entity and the window after the current update (GPUI: defer_in).</summary>
    /// <param name="window">The window passed to <paramref name="f"/>.</param>
    /// <param name="f">Called once on the UI thread inside an update of this entity; skipped when the window closed or the entity was
    /// released in the meantime.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="window"/> belongs to another
    /// application.</exception>
    public void DeferIn(Window window, Action<T, Window, Context<T>> f)
    {
        window.CheckApp(this);
        var weak = _entity.WeakHandle;
        Core.Defer(app => { if (!window.IsClosed) weak.Upgrade()?.UpdateWith(app, f, window); });
    }

    /// <summary>Runs f before the window's next frame (GPUI: on_next_frame).</summary>
    /// <param name="window">The window whose next frame runs <paramref name="f"/>; a frame is requested.</param>
    /// <param name="f">Called once on the UI thread before that frame draws, inside an update of this entity; skipped when the entity
    /// was released. Dropped when the window is closed.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="window"/> belongs to another
    /// application.</exception>
    public void OnNextFrame(Window window, Action<T, Window, Context<T>> f)
    {
        window.CheckApp(this);
        var weak = _entity.WeakHandle;
        window.OnNextFrame((w, app) => weak.Upgrade()?.UpdateWith(app, f, w));
    }

    /// <summary>Calls f with the window when this entity is released, if the window is still open (GPUI: on_release_in).</summary>
    /// <param name="window">The window passed to <paramref name="f"/>.</param>
    /// <param name="f">Called once with this entity's last state when it is released, unless the window closed first. Nothing is
    /// registered when the window is already closed or the entity already released.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="window"/> belongs to another
    /// application.</exception>
    public void OnReleaseIn(Window window, Action<T, Window, App> f)
    {
        Core.CheckThread(nameof(OnReleaseIn));
        window.CheckApp(this);
        if (window.IsClosed || _entity.IsReleased) return;
        var entry = new SubEntry((value, app) => f((T)value!, window, app));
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
    /// <typeparam name="U">The other entity's state type.</typeparam>
    /// <param name="other">The entity to watch.</param>
    /// <param name="window">The window passed to <paramref name="f"/>; the subscription ends when it closes.</param>
    /// <param name="f">Called once with this entity's state and <paramref name="other"/>'s last state when <paramref name="other"/> is
    /// released, unless the window closed first.</param>
    /// <returns>A subscription: dispose it to cancel. It ends when this entity is released or the window closes.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="other"/> or <paramref name="window"/>
    /// belongs to another application.</exception>
    public Subscription ObserveReleaseIn<U>(Entity<U> other, Window window, Action<T, U, Window, App> f) where U : class
    {
        window.CheckApp(this);
        return ObserveRelease(other, (t, u, app) => { if (!window.IsClosed) f(t, u, window, app); }, window);
    }

    /// <summary>Calls f after the window moved on screen or its size or scale factor changed (GPUI: observe_window_bounds).</summary>
    /// <param name="window">The window to observe.</param>
    /// <param name="f">Called on the UI thread after each bounds change, inside an update of this entity; skipped once the entity was
    /// released.</param>
    /// <returns>A subscription: dispose it to stop. It ends when this entity is released or the window closes.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="window"/> belongs to another
    /// application.</exception>
    public Subscription ObserveWindowBounds(Window window, Action<T, Window, Context<T>> f) => window.AddBoundsObserver(Wrap(window, f), OwnerSlot!);
    /// <summary>Calls f after the window became active or inactive (GPUI: observe_window_activation).</summary>
    /// <param name="window">The window to observe; read <see cref="Window.IsActive"/> inside <paramref name="f"/>.</param>
    /// <param name="f">Called on the UI thread after each activation change, inside an update of this entity.</param>
    /// <returns>A subscription: dispose it to stop. It ends when this entity is released or the window closes.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="window"/> belongs to another
    /// application.</exception>
    public Subscription ObserveWindowActivation(Window window, Action<T, Window, Context<T>> f) => window.AddActivationObserver(Wrap(window, f), OwnerSlot!);
    /// <summary>Calls f after the window's light/dark appearance changed (GPUI: observe_window_appearance).</summary>
    /// <param name="window">The window to observe.</param>
    /// <param name="f">Called on the UI thread after each appearance change of the window, inside an update of this entity.</param>
    /// <returns>A subscription: dispose it to stop. It ends when this entity is released or the window closes.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="window"/> belongs to another
    /// application.</exception>
    public Subscription ObserveWindowAppearance(Window window, Action<T, Window, Context<T>> f) => window.AddAppearanceObserver(Wrap(window, f), OwnerSlot!);

    Action<Window, App> Wrap(Window window, Action<T, Window, Context<T>> f)
    {
        window.CheckApp(this);
        var weak = _entity.WeakHandle;
        return (w, app) => weak.Upgrade()?.UpdateWith(app, f, w);
    }

    /// <summary>Calls f when the app quits. Entity release or subscription disposal cancels the callback.</summary>
    /// <param name="f">Called once on the UI thread with this entity's state when the app quits, before entities are released.</param>
    /// <returns>A subscription: dispose it to cancel. It ends when this entity is released, and is inactive when the app is already
    /// quitting.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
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
    /// <example>
    /// An entity that emits an event when its query changes:
    /// <code>
    /// public sealed record SearchChanged(string Query);
    ///
    /// public sealed class SearchBox : IEventEmitter&lt;SearchChanged&gt;
    /// {
    ///     public string Query { get; private set; } = "";
    ///
    ///     public void SetQuery(string query, Context&lt;SearchBox&gt; cx)
    ///     {
    ///         Query = query;
    ///         cx.Emit(new SearchChanged(query));
    ///     }
    /// }
    /// </code>
    /// </example>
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
    internal Subscription(ThreadAffinity affinity, SubEntry? entry) { RenderTaint.Note(); _affinity = affinity; _entry = entry; }
    internal Subscription(ThreadAffinity affinity, Action onDispose) { RenderTaint.Note(); _affinity = affinity; _onDispose = onDispose; }
    /// <summary>Creates a subscription that runs <paramref name="onDispose"/> when disposed. You must dispose it on the thread that created it.</summary>
    /// <param name="onDispose">Run once, by the first <see cref="Dispose"/>; later calls do nothing.</param>
    public Subscription(Action onDispose) : this(new ThreadAffinity(null), onDispose) { _standalone = true; }
    /// <summary>True until disposed or until the subscriber or target is released.</summary>
    public bool IsActive => _entry?.Active ?? (Volatile.Read(ref _onDispose) is not null);
    /// <summary>Stops the subscription. Dispose app registrations on the UI thread and standalone subscriptions on their creating thread.</summary>
    /// <remarks>Disposing twice, or disposing a subscription that already ended, does nothing.</remarks>
    /// <exception cref="InvalidOperationException">A subscription from the app or a context was disposed off the UI thread, or a
    /// standalone subscription off the thread that created it.</exception>
    public void Dispose()
    {
        _affinity.CheckSubscription(_standalone);
        _entry?.Cancel();
        Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
    /// <summary>Keeps the subscription active until one side is released (GPUI: detach). No-op in .NET (no drop).</summary>
    public void Detach() { }
}
