// Entities: app-owned state with handles (GPUI: Entity<T>, WeakEntity<T>, EntityId; gpui/src/app/entity_map.rs).
// Deliberate .NET mapping: entities are released deterministically (owner release, window close,
// app quit or explicit Release), never by the garbage collector.
using System.ComponentModel;

namespace Gpx;

/// <summary>Unique id of an entity within an application.</summary>
public readonly record struct EntityId(ulong Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"EntityId({Value})";
}

/// <summary>Thrown when a released entity is read or updated.</summary>
public sealed class EntityReleasedException(string message) : InvalidOperationException(message);

/// <summary>Thrown when an entity is read or updated while it is already being updated (re-entrant update).</summary>
public sealed class EntityAlreadyBorrowedException(string message) : InvalidOperationException(message);

internal static class SynchronousCallback
{
    internal const string UseSpawn = "This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. "
        + "If this lambda always throws, cast it to the matching Action<...> delegate.";
}

/// <summary>Type-erased entity handle (GPUI: AnyEntity).</summary>
public abstract class AnyEntity
{
    internal readonly EntitySlot Slot;
    internal AnyEntity(EntitySlot slot) { Slot = slot; }
    /// <summary>The entity's id.</summary>
    public EntityId Id => Slot.Id;
    /// <summary>True after the entity was released (explicitly, with its owner, its window, or at app quit).</summary>
    public bool IsReleased => Slot.Released;
    /// <summary>The CLR type of the entity's state.</summary>
    public abstract Type EntityType { get; }
    /// <summary>Releases this entity now: it and the entities it owns are released (reverse creation order) and their
    /// OnRelease callbacks run after the current outermost update completes.</summary>
    /// <remarks>From this call on, <see cref="IsReleased"/> is true and <see cref="WeakEntity{T}.Upgrade"/> returns null. Observers
    /// of the released entities and the subscriptions they held are cancelled, and tasks spawned from their contexts are
    /// cancelled. Releasing an entity that is already released does nothing.</remarks>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public void Release(App cx) => cx.Core.ReleaseEntity(Slot);
    /// <inheritdoc/>
    public override string ToString() => $"{EntityType.Name}#{Id.Value}";
}

/// <summary>
/// A strong handle to app-owned state of type T (GPUI: Entity&lt;T&gt;). Read it with <see cref="Read"/>, mutate it with
/// <see cref="Update(App, Action{T, Context{T}})"/>. There is exactly one handle object per entity, so reference equality is entity equality.
/// When T implements <see cref="IRender{T}"/> the entity is also a view and can be used as a child element.
/// </summary>
public sealed class Entity<T> : AnyEntity, IIntoElement where T : class
{
    Context<T>? _context;
    WeakEntity<T>? _weakHandle;

    internal Entity(EntitySlot slot) : base(slot) { }

    /// <summary>The context passed to this entity's callbacks. A context holds only the app core and this entity, and the lease
    /// rules out a second update of the same entity while one runs, so every update reuses one instance. It adds no retention:
    /// the entity already references the core through its slot.</summary>
    internal Context<T> CachedContext => _context ??= new Context<T>(Slot.Core, this);

    /// <summary>A weak handle for framework closures that never hand it to user code (listeners, deferred and next-frame callbacks).
    /// <see cref="Downgrade"/> still returns a new handle for callers.</summary>
    internal WeakEntity<T> WeakHandle => _weakHandle ??= new WeakEntity<T>(this);

    /// <inheritdoc/>
    public override Type EntityType => typeof(T);

    /// <summary>Returns the entity's state. Throws if released or currently being updated.</summary>
    /// <remarks>A read made while a window draws is recorded as a dependency of that frame, so cached views that read the entity
    /// render again after it notifies. Change the state only inside <see cref="Update(App, Action{T, Context{T}})"/>: a change
    /// made through the returned object notifies nobody.</remarks>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <returns>The state object itself, not a copy.</returns>
    /// <exception cref="EntityReleasedException">The entity was released.</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is being updated or its builder is still running. Inside its
    /// Update callback, use the state parameter instead.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    /// <example>
    /// Reading state after an update:
    /// <code>
    /// Entity&lt;TodoList&gt; todos = cx.New(() =&gt; new TodoList());
    /// todos.Update(cx, (list, cx) =&gt;
    /// {
    ///     list.Items.Add("Write docs");
    ///     cx.Notify();
    /// });
    /// int count = todos.Read(cx).Items.Count;
    /// </code>
    /// </example>
    public T Read(App cx)
    {
        var core = cx.Core;
        core.CheckReadable(Slot);
        core.RecordAccess(Slot);
        return (T)Slot.Value!;
    }

    /// <summary>Reads the state through a projection.</summary>
    /// <typeparam name="R">The projected value's type.</typeparam>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <param name="f">Called once, synchronously, with the state and <paramref name="cx"/>.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="EntityReleasedException">The entity was released.</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is being updated or its builder is still running.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public R Read<R>(App cx, Func<T, App, R> f) => f(Read(cx), cx);

    /// <summary>Mutates the entity. Notifications and events emitted inside are delivered after the outermost update completes.
    /// Updating an entity that is already being updated throws <see cref="EntityAlreadyBorrowedException"/>.</summary>
    /// <remarks>The callback must be synchronous. The state and context must not escape the callback into an async continuation.
    /// Await work in <c>Spawn</c>, then call <c>Update</c> again to apply the result.
    /// <para>When this is the outermost update, the effects it queued (observers, subscribers, deferred callbacks) run before it
    /// returns. An exception thrown by one of them propagates from this call; several are wrapped in an
    /// <see cref="AggregateException"/>. An exception thrown by <paramref name="f"/> propagates unchanged and the update is
    /// still closed.</para></remarks>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <param name="f">Called once, synchronously, with the state and this entity's <see cref="Context{T}"/>; call
    /// <c>cx.Notify()</c> on that context after changing what views render.</param>
    /// <exception cref="EntityReleasedException">The entity was released.</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is already being updated (a re-entrant update) or its
    /// <see cref="App.New{T}(Func{Context{T}, T})"/> builder is still running.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    /// <example>
    /// Update leases the state for the callback; Notify tells observers and windows that it changed:
    /// <code>
    /// Entity&lt;TodoList&gt; todos = cx.New(() =&gt; new TodoList());
    /// todos.Update(cx, (list, cx) =&gt;
    /// {
    ///     list.Items.Add("Write docs");
    ///     cx.Notify();
    /// });
    /// int count = todos.Read(cx).Items.Count;
    /// </code>
    /// </example>
    public void Update(App cx, Action<T, Context<T>> f)
    {
        var core = BeginUpdate(cx);
        Exception? primary = null;
        try { f((T)Slot.Value!, CachedContext); }
        catch (Exception error) { primary = error; throw; }
        finally { EndUpdate(core, primary); }
    }

    /// <summary>Rejects async callbacks. Use <c>cx.Spawn</c> inside a synchronous <c>Update</c>.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public ValueTask Update(App cx, Func<T, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects async callbacks that return a result. Use <c>cx.Spawn</c> inside a synchronous <c>Update</c>.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public ValueTask<R> Update<R>(App cx, Func<T, Context<T>, ValueTask<R>> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Mutates the entity and returns a value.</summary>
    /// <remarks>Do not pass an async callback. The entity lease ends when the callback returns, not when a returned task finishes.
    /// Await work in <c>Spawn</c> instead, then use a synchronous <c>Update</c> to apply the result.
    /// <para>Effects and errors are handled as in <see cref="Update(App, Action{T, Context{T}})"/>.</para></remarks>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <param name="f">Called once, synchronously, with the state and this entity's <see cref="Context{T}"/>.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="EntityReleasedException">The entity was released.</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is already being updated (a re-entrant update) or its
    /// <see cref="App.New{T}(Func{Context{T}, T})"/> builder is still running.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public R Update<R>(App cx, Func<T, Context<T>, R> f)
    {
        var core = BeginUpdate(cx);
        Exception? primary = null;
        try { return f((T)Slot.Value!, CachedContext); }
        catch (Exception error) { primary = error; throw; }
        finally { EndUpdate(core, primary); }
    }

    // Update variants that pass the callback's extra arguments instead of capturing them, so framework callbacks (observers,
    // subscriptions, listeners) don't allocate a closure per delivery. Same lease, ordering and unwinding as Update.
    internal void UpdateWith<A>(App cx, Action<T, A, Context<T>> f, A a)
    {
        var core = BeginUpdate(cx);
        Exception? primary = null;
        try { f((T)Slot.Value!, a, CachedContext); }
        catch (Exception error) { primary = error; throw; }
        finally { EndUpdate(core, primary); }
    }

    internal void UpdateWith<A, B>(App cx, Action<T, A, B, Context<T>> f, A a, B b)
    {
        var core = BeginUpdate(cx);
        Exception? primary = null;
        try { f((T)Slot.Value!, a, b, CachedContext); }
        catch (Exception error) { primary = error; throw; }
        finally { EndUpdate(core, primary); }
    }

    internal void UpdateWith<A, B, C>(App cx, Action<T, A, B, C, Context<T>> f, A a, B b, C c)
    {
        var core = BeginUpdate(cx);
        Exception? primary = null;
        try { f((T)Slot.Value!, a, b, c, CachedContext); }
        catch (Exception error) { primary = error; throw; }
        finally { EndUpdate(core, primary); }
    }

    /// <summary>Takes the lease (throws if released, already updating, off-thread or from another app), then opens an update.</summary>
    AppCore BeginUpdate(App cx)
    {
        var core = cx.Core;
        core.Lease(Slot);
        core.RecordAccess(Slot);
        core.UpdateDepth++;
        return core;
    }

    void EndUpdate(AppCore core, Exception? primary)
    {
        Slot.Leased = false;
        core.FinishUpdate(primary);
    }

    /// <summary>Creates a weak handle (GPUI: downgrade).</summary>
    /// <returns>A new weak handle on every call; it does not keep the entity alive. Works on a released entity too (its
    /// <see cref="WeakEntity{T}.Upgrade"/> then returns null).</returns>
    public WeakEntity<T> Downgrade() => new(this);

    /// <summary>Marks the entity changed: observers run and windows that rendered it redraw (deferred to end of update).</summary>
    /// <remarks>When no update or effect delivery is in progress, observers run before this call returns and an observer's
    /// exception propagates from it. A notify made while a window draws, for an entity only that window displayed on its last frame, only invalidates
    /// its cached views for the next frame and runs no observers (GPUI parity).</remarks>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread; <paramref name="cx"/> belongs to another application;
    /// or observers kept re-notifying each other past the effect-depth limit (an observer that notifies what it observes).</exception>
    public void Notify(App cx) => cx.Core.Notify(Slot);

    /// <summary>Wraps the entity as an element without rendering it.</summary>
    /// <remarks>
    /// If <typeparamref name="T"/> does not implement <see cref="IRender{T}"/>, conversion succeeds but the first layout pass
    /// throws <see cref="InvalidOperationException"/>. Pass the model entity to a view that implements <see cref="IRender{T}"/>
    /// for its own type, and use that view as the child element instead.
    /// </remarks>
    /// <returns>A new element that renders this entity's view when the frame lays it out.</returns>
    public AnyElement IntoElement() => new AnyElement(new ViewElement<T>(this));

    /// <summary>Type-erased view handle.</summary>
    /// <returns>A new <see cref="AnyView"/> over this entity.</returns>
    public AnyView ToAnyView() => new(this, () => new ViewElement<T>(this), style => new CachedViewElement<T>(this, style));
}

/// <summary>A weak entity handle (GPUI: WeakEntity&lt;T&gt;): does not keep the entity alive. Upgrade returns null after release.</summary>
public sealed class WeakEntity<T> where T : class
{
    readonly WeakReference<Entity<T>> _entity;
    readonly object _identity;
    internal WeakEntity(Entity<T> entity) { Id = entity.Id; _entity = new(entity); _identity = entity.Slot.Core.Identity; }
    /// <summary>Id of the entity.</summary>
    public EntityId Id { get; }
    /// <summary>The strong handle, or null when the entity was released.</summary>
    /// <returns>The entity's one <see cref="Entity{T}"/> handle while it is alive; null once it was released.</returns>
    public Entity<T>? Upgrade() => _entity.TryGetTarget(out var entity) && !entity.IsReleased ? entity : null;
    /// <summary>Updates the entity; throws <see cref="EntityReleasedException"/> if it was released.</summary>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <param name="f">Called once, synchronously, with the state and the entity's <see cref="Context{T}"/>.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="EntityReleasedException">The entity was released. Use <see cref="TryUpdate(App, Action{T, Context{T}})"/>
    /// where that is expected.</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is already being updated or its builder is still running.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public R Update<R>(App cx, Func<T, Context<T>, R> f) => RequireLive(cx).Update(cx, f);
    /// <summary>Updates the entity if it is still alive; throws EntityReleasedException otherwise.</summary>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <param name="f">Called once, synchronously, with the state and the entity's <see cref="Context{T}"/>.</param>
    /// <exception cref="EntityReleasedException">The entity was released. Use <see cref="TryUpdate(App, Action{T, Context{T}})"/>
    /// where that is expected.</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is already being updated or its builder is still running.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public void Update(App cx, Action<T, Context<T>> f) => RequireLive(cx).Update(cx, f);
    /// <summary>Rejects async callbacks. Use <c>cx.Spawn</c> inside a synchronous <c>Update</c>.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public ValueTask Update(App cx, Func<T, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects async callbacks that return a result. Use <c>cx.Spawn</c> inside a synchronous <c>Update</c>.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public ValueTask<R> Update<R>(App cx, Func<T, Context<T>, ValueTask<R>> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Rejects async callbacks. Use <c>cx.Spawn</c> inside a synchronous <c>TryUpdate</c>.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public bool TryUpdate(App cx, Func<T, Context<T>, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);
    /// <summary>Updates the entity if it is still alive. Returns false if it was released.</summary>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <param name="f">Called once, synchronously, with the state and the entity's <see cref="Context{T}"/>; not called when the
    /// entity was released.</param>
    /// <returns>True if <paramref name="f"/> ran; false if the entity was released.</returns>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is already being updated or its builder is still running.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    /// <example>
    /// In async work started with Spawn, the entity may be released while the work awaits:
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
    public bool TryUpdate(App cx, Action<T, Context<T>> f)
    {
        cx.Core.CheckEntityIdentity(_identity);
        var e = Upgrade(); if (e is null) return false;
        e.Update(cx, f); return true;
    }
    /// <summary>Reads the entity if it is still alive; throws EntityReleasedException otherwise.</summary>
    /// <typeparam name="R">The projected value's type.</typeparam>
    /// <param name="cx">The context of the application that created the entity.</param>
    /// <param name="f">Called once, synchronously, with the state and <paramref name="cx"/>.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="EntityReleasedException">The entity was released.</exception>
    /// <exception cref="EntityAlreadyBorrowedException">The entity is being updated or its builder is still running.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public R Read<R>(App cx, Func<T, App, R> f) => RequireLive(cx).Read(cx, f);

    Entity<T> RequireLive(App cx)
    {
        cx.Core.CheckEntityIdentity(_identity);
        return Upgrade() ?? throw AppCore.ReleasedError(typeof(T), Id);
    }
}

/// <summary>Bookkeeping for one entity (owner tree, release callbacks).</summary>
internal sealed class EntitySlot(AppCore core)
{
    public readonly AppCore Core = core;
    public EntityId Id;
    public object? Value;
    public AnyEntity? Handle;
    public Type? Type;
    public bool Leased;
    public bool Released;
    public ulong NotifyRevision;
    public long Seq;
    public EntitySlot? Owner;
    public Window? OwnerWindow;
    public List<EntitySlot>? Children;
    public List<Action<object, App>>? ReleaseCallbacks;
    /// <summary>Scope of tasks spawned from this entity's context (cancelled on release).</summary>
    public SpawnScope? Scope;
}
