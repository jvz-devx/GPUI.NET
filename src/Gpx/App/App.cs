// The application context (GPUI: App in gpui/src/app.rs). Every Context<T> is an App, so a Context<T> can be passed
// wherever an App is expected (GPUI: Context<T> derefs to App).
namespace Gpx;

/// <summary>Snapshot of app lifecycle counters (.NET extension for leak checks and self-tests).</summary>
/// <param name="LiveEntities">Entities not yet released.</param>
/// <param name="OpenWindows">Windows not yet closed.</param>
/// <param name="ActiveSubscriptions">Active observe/subscribe/observe_release/observe_global registrations.</param>
/// <param name="PendingEffects">Effects queued for the end of the current update.</param>
/// <param name="PendingBackgroundWork">Background executor work items not yet finished.</param>
public readonly record struct AppDiagnostics(int LiveEntities, int OpenWindows, int ActiveSubscriptions, int PendingEffects, int PendingBackgroundWork);

/// <summary>When the application quits by itself (GPUI: QuitMode).</summary>
public enum QuitMode
{
    /// <summary>Platform default, as upstream (GPUI: <c>cfg!(not(target_os = "macos"))</c>): on macOS the app keeps running when the
    /// last window closes (like <see cref="Explicit"/>); on Windows and Linux it quits (like <see cref="LastWindowClosed"/>). On the
    /// headless test platform it keeps running, matching upstream's test platform, whose quit is a no-op.</summary>
    Default,
    /// <summary>Quit when the last window closes.</summary>
    LastWindowClosed,
    /// <summary>Quit only when App.Quit is called.</summary>
    Explicit,
}

/// <summary>
/// Application context: creates entities and windows, owns globals and the effect queue, and gives access to platform
/// services (GPUI: App). Single-threaded: use it only on the main thread (see <see cref="Spawn(Func{App, Task})"/> for async work).
/// </summary>
public partial class App
{
    internal readonly AppCore Core;
    internal App(AppCore core) { Core = core; }

    /// <summary>Owner used for entities created through this context (null = app-owned or window-owned).</summary>
    internal virtual EntitySlot? OwnerSlot => null;

    /// <summary>The platform this app runs on, as the handle passed to <see cref="Application.New(IPlatform)"/>.</summary>
    public IPlatform Platform => Core.Platform;
    /// <summary>The platform's backend contract (in-tree platform packages and tests).</summary>
    internal IPlatformBackend Backend => Core.Platform;
    /// <summary>True on the app's main (UI) thread. Entity, window and context calls must happen there; from another thread,
    /// hand work back with <see cref="Spawn(Func{App, Task})"/> or an awaited <see cref="BackgroundExecutor"/> call.</summary>
    public bool IsMainThread => Core.Platform.Dispatcher.IsMainThread;
    /// <summary>Monotonic time from the platform dispatcher (virtual in headless tests; advance it with
    /// TestAppContext.AdvanceClock). Animations read it.</summary>
    public TimeSpan Now => Core.Platform.Dispatcher.Now;
    /// <summary>
    /// When true, an animation chain draws its last animation at a fixed progress, 1 if that animation is one-shot and 0 if it
    /// loops, and schedules no further frames; springs jump to their target (GPUI: reduce_motion). Changing it refreshes every window.
    /// </summary>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public bool ReduceMotion
    {
        get => Core.ReduceMotion;
        set
        {
            Core.CheckThread(nameof(ReduceMotion));
            if (Core.ReduceMotion == value) return;
            Core.ReduceMotion = value;
            RefreshWindows();
        }
    }
    /// <summary>Shared text system (font cache, line layout cache, wrapping).</summary>
    public TextSystem TextSystem => Core.TextSystem;
    /// <summary>Runs work on thread-pool threads (GPUI: BackgroundExecutor).</summary>
    public BackgroundExecutor BackgroundExecutor => Core.Background;
    /// <summary>Number of live (not released) entities. Useful in tests.</summary>
    public int EntityCount => Core.LiveEntityCount;
    /// <summary>Lifecycle counters for leak checks (live entities, open windows, active subscriptions, pending effects and background work).</summary>
    public AppDiagnostics Diagnostics => new(Core.LiveEntityCount, Core.Windows.Count, Core.ActiveSubscriptionCount(), Core.PendingEffectCount, Core.Background.PendingCount);

    /// <summary>
    /// Creates an entity (GPUI: cx.new). When called on a Context&lt;T&gt; the new entity is owned by T and is released
    /// with it. Created inside an OpenWindow builder without an owner it belongs to that window.
    /// </summary>
    /// <typeparam name="T">The entity's state type.</typeparam>
    /// <param name="build">Called once, synchronously, with the new entity's context; returns the state object (not null). The entity
    /// cannot be read or updated until it returns.</param>
    /// <returns>The strong handle to the new entity.</returns>
    /// <remarks>If <paramref name="build"/> throws, the half-built entity (and anything it created) is released and the exception
    /// propagates.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread; the application is quitting; <paramref name="build"/>
    /// returned null; or, inside a window builder, the window is already closed.</exception>
    /// <exception cref="EntityReleasedException">Called on a <see cref="Context{T}"/> whose entity was released.</exception>
    public Entity<T> New<T>(Func<Context<T>, T> build) where T : class => Core.NewEntity(OwnerSlot, build);

    /// <summary>
    /// Creates an entity from a value that needs no context (.NET convenience: lets C# infer T,
    /// e.g. <c>cx.New(() =&gt; new Counter())</c>; use <c>cx.New&lt;Counter&gt;(c =&gt; ...)</c> when the builder needs the context).
    /// </summary>
    /// <typeparam name="T">The entity's state type.</typeparam>
    /// <param name="build">Called once, synchronously; returns the state object (not null).</param>
    /// <returns>The strong handle to the new entity.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread; the application is quitting; <paramref name="build"/>
    /// returned null; or, inside a window builder, the window is already closed.</exception>
    /// <exception cref="EntityReleasedException">Called on a <see cref="Context{T}"/> whose entity was released.</exception>
    /// <example>
    /// Creating a model entity, changing it, and reading it back:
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
    public Entity<T> New<T>(Func<T> build) where T : class => Core.NewEntity<T>(OwnerSlot, _ => build());

    /// <summary>Notifies observers of the entity with the given id (deferred to the end of the current update).</summary>
    /// <remarks>Raw IDs are local to this application. Use <see cref="Entity{T}.Notify(App)"/> when you have an entity handle so the owning application is checked.</remarks>
    /// <param name="id">The entity's id. An id with no live entity is ignored.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or observers kept re-notifying each other past the
    /// effect-depth limit.</exception>
    public void Notify(EntityId id) => Core.Notify(id);

    /// <summary>Calls f when entity notifies. The subscription ends when either is released or it is disposed.</summary>
    /// <typeparam name="U">The observed entity's state type.</typeparam>
    /// <param name="entity">The entity to observe.</param>
    /// <param name="f">Called on the UI thread after each notify of <paramref name="entity"/>, with the entity and the app.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when <paramref name="entity"/> is released and, when made through a
    /// <see cref="Context{T}"/>, when that entity is released. It is inactive from the start when either is already released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="entity"/> belongs to another
    /// application.</exception>
    public Subscription Observe<U>(Entity<U> entity, Action<Entity<U>, App> f) where U : class
        => Core.AddObserver(entity.Slot, OwnerSlot, app => f(entity, app));

    /// <summary>Calls f for every event of type E that entity emits.</summary>
    /// <typeparam name="U">The emitting entity's state type.</typeparam>
    /// <typeparam name="E">The event type.</typeparam>
    /// <param name="entity">The emitting entity.</param>
    /// <param name="f">Called on the UI thread for each event of type <typeparamref name="E"/> that <paramref name="entity"/> emits, after
    /// the emitting update completes.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when <paramref name="entity"/> is released and, when made through a
    /// <see cref="Context{T}"/>, when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="entity"/> belongs to another
    /// application.</exception>
    public Subscription Subscribe<U, E>(Entity<U> entity, Action<Entity<U>, E, App> f) where U : class, IEventEmitter<E>
        => Core.AddEventHandler(entity.Slot, OwnerSlot, (ev, app) => { if (ev is E e) f(entity, e, app); });

    /// <summary>Calls f with the entity's final state when it is released.</summary>
    /// <typeparam name="U">The observed entity's state type.</typeparam>
    /// <param name="entity">The entity to watch.</param>
    /// <param name="f">Called once on the UI thread with the entity's last state, after the update that released it completes.</param>
    /// <returns>A subscription: dispose it to cancel. Inactive from the start when <paramref name="entity"/> is already released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="entity"/> belongs to another
    /// application.</exception>
    public Subscription ObserveRelease<U>(Entity<U> entity, Action<U, App> f) where U : class
        => Core.AddReleaseObserver(entity.Slot, OwnerSlot, (v, app) => f((U)v!, app));

    /// <summary>Runs f after the current outermost update completes (GPUI: cx.defer).</summary>
    /// <param name="f">Called once on the UI thread. Inside an update it runs after the outermost update completes; with no update or
    /// effect delivery in progress it runs before this call returns.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or deferred callbacks kept deferring more work past the
    /// effect-depth limit.</exception>
    public void Defer(Action<App> f) => Core.Defer(f);

    /// <summary>Spawns async work on the main thread. Awaits resume on the main thread (SynchronizationContext over
    /// the platform dispatcher). The body starts on the next dispatcher turn.</summary>
    /// <remarks>Quitting cancels app-level tasks. Gpx timers and background waits observe scope cancellation automatically.
    /// Awaiting the returned task propagates faults to the caller. If the task is abandoned without observing its fault,
    /// <see cref="CallbackDiagnostics"/> reports it during garbage collection, on the finalizer thread.</remarks>
    /// <param name="f">Started on the next dispatcher turn on the UI thread; its awaits resume on the UI thread.</param>
    /// <returns>A task that completes with <paramref name="f"/>'s task. It is cancelled when the app quits, and when <paramref name="f"/>
    /// throws OperationCanceledException.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Task Spawn(Func<App, Task> f)
    {
        Core.CheckThread(nameof(Spawn));
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(app), Core.AppScope);
    }
    /// <summary>Spawns async work returning a value; see <see cref="Spawn(Func{App, Task})"/>.</summary>
    /// <typeparam name="R">The task's result type.</typeparam>
    /// <param name="f">Started on the next dispatcher turn on the UI thread; its awaits resume on the UI thread.</param>
    /// <returns>A task that completes with <paramref name="f"/>'s result. It is cancelled when the app quits.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Task<R> Spawn<R>(Func<App, Task<R>> f)
    {
        Core.CheckThread(nameof(Spawn));
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(app), Core.AppScope);
    }

    /// <summary>Calls f(newState, window, cx) after every entity of type T is created (GPUI: observe_new). window is the
    /// window being built or drawn when the entity was created, or null.</summary>
    /// <typeparam name="T">The state type to watch for. Exact type match: entities of derived types don't count.</typeparam>
    /// <param name="f">Called on the UI thread after each new entity's creating update completes, inside an update of that entity; not
    /// called when the entity was released first.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveNew<T>(Action<T, Window?, Context<T>> f) where T : class
        => Core.AddNewObserver(typeof(T), (entity, window, app) =>
            ((Entity<T>)entity).Update(app, (state, context) => f(state, window, context)), OwnerSlot);

    /// <summary>When the app quits by itself (GPUI: set_quit_mode / QuitMode).</summary>
    /// <param name="mode">When the app quits by itself; see <see cref="QuitMode"/>.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetQuitMode(QuitMode mode) { Core.CheckThread(nameof(SetQuitMode)); Core.QuitMode = mode; }
    /// <summary>Calls f after a window closed. Dispose the subscription to stop listening.</summary>
    /// <param name="f">Called on the UI thread with the closed window's id, after the window and the entities it owned were released and
    /// before the quit mode is applied.</param>
    /// <returns>A subscription: dispose it to stop. Inactive when the app is already quitting. Made through a <see cref="Context{T}"/>, it
    /// also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription OnWindowClosed(Action<App, WindowId> f)
    {
        Core.CheckThread(nameof(OnWindowClosed));
        return Core.Quitting ? Core.InactiveSubscription : Core.AddListObserver(Core.WindowClosedCallbacks, (id, app) => f(app, (WindowId)id!), OwnerSlot);
    }
    /// <summary>Handles of the open windows (GPUI: cx.windows()).</summary>
    public IReadOnlyList<AnyWindowHandle> WindowHandles => Core.Windows.Select(w => w.Handle).ToList();
    /// <summary>Removes every global (GPUI: clear_globals).</summary>
    /// <remarks>Observers of each removed global run.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void ClearGlobals() => Core.ClearGlobals();

    // ---------------- globals (GPUI: cx.set_global / cx.global / cx.update_global) ----------------
    /// <summary>Sets (or replaces) the global of type G and notifies its observers.</summary>
    /// <typeparam name="G">The global's key type: one global per type.</typeparam>
    /// <param name="value">The new value.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetGlobal<G>(G value) where G : class => Core.SetGlobal(typeof(G), value);
    /// <summary>The global of type G; throws with a fix message when it was never set.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <returns>The value set for <typeparamref name="G"/>.</returns>
    /// <exception cref="InvalidOperationException">No global of type <typeparamref name="G"/> is set.</exception>
    public G Global<G>() where G : class
        => Core.TryGetGlobal(typeof(G), out var v) ? (G)v! : throw new InvalidOperationException($"no global of type {typeof(G).Name} is set. Fix: call cx.SetGlobal(new {typeof(G).Name}(..)) at startup, or use TryGlobal/GlobalOrDefault.");
    /// <summary>The global of type G, or null.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <returns>The value set for <typeparamref name="G"/>, or null when none is set.</returns>
    public G? TryGlobal<G>() where G : class => Core.TryGetGlobal(typeof(G), out var v) ? (G)v! : null;
    /// <summary>True when a global of type G is set.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <returns>True when a value is set for <typeparamref name="G"/>.</returns>
    public bool HasGlobal<G>() where G : class => Core.TryGetGlobal(typeof(G), out _);
    /// <summary>The global of type G, created with the factory when missing.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <param name="create">Called only when no global of type <typeparamref name="G"/> is set; its result is set as the global, which
    /// notifies the global's observers.</param>
    /// <returns>The existing or newly created global.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public G GlobalOrDefault<G>(Func<G> create) where G : class
    {
        Core.CheckThread(nameof(GlobalOrDefault));
        if (Core.TryGetGlobal(typeof(G), out var v)) return (G)v!;
        var g = create(); Core.SetGlobal(typeof(G), g); return g;
    }
    /// <summary>Updates the global of type G and notifies its observers; returns the callback result.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="f">Called once with the global and this app; mutate the global in place.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <remarks>The global's observers run after <paramref name="f"/> returns, even when it changed nothing.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or no global of type <typeparamref name="G"/> is set.</exception>
    public R UpdateGlobal<G, R>(Func<G, App, R> f) where G : class
    {
        Core.CheckThread(nameof(UpdateGlobal));
        var g = Global<G>();
        var r = Core.Batch(() => f(g, this));
        Core.NotifyGlobal(typeof(G));
        return r;
    }
    /// <summary>Updates the global of type G and notifies its observers.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <param name="f">Called once with the global and this app; mutate the global in place.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or no global of type <typeparamref name="G"/> is set.</exception>
    public void UpdateGlobal<G>(Action<G, App> f) where G : class => UpdateGlobal<G, bool>((g, cx) => { f(g, cx); return true; });
    /// <summary>Removes the global of type G; true when one was set.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <returns>True when a global was set and removed (its observers then run); false when none was set.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public bool RemoveGlobal<G>() where G : class => Core.RemoveGlobal(typeof(G));
    /// <summary>Calls f whenever global G is set or updated.</summary>
    /// <typeparam name="G">The global's key type.</typeparam>
    /// <param name="f">Called on the UI thread after the global is set, updated, removed or cleared.</param>
    /// <returns>A subscription: dispose it to stop. Made through a <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveGlobal<G>(Action<App> f) where G : class => Core.AddGlobalObserver(typeof(G), f, OwnerSlot);

    // ---------------- windows ----------------
    /// <summary>
    /// Opens a window whose root view is created by build (GPUI: cx.open_window). Entities created in build without an
    /// owner belong to the window and are released when it closes.
    /// </summary>
    /// <typeparam name="V">The root view's state type.</typeparam>
    /// <param name="options">Bounds, title, decorations and frame-rate settings of the new window.</param>
    /// <param name="build">Called once, synchronously, with the new window and the app; returns the root view entity (usually created
    /// inside it with <c>cx.New</c>).</param>
    /// <returns>A typed handle to the window and its root view.</returns>
    /// <remarks>If <paramref name="build"/> throws, the window is closed again and the exception propagates.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread; the application is quitting; or the root entity belongs to
    /// another application.</exception>
    /// <exception cref="EntityReleasedException">The root entity was released while <paramref name="build"/> ran.</exception>
    /// <example>
    /// Opening the first window at startup, with a <c>CounterView</c> (see <see cref="IRender{T}"/>) as its root view:
    /// <code>
    /// Application.New(platform).Run(cx =&gt;
    /// {
    ///     cx.OpenWindow(
    ///         new WindowOptions { Title = "Counter", Bounds = new Bounds(200, 200, 360, 240) },
    ///         (window, cx) =&gt; cx.New(() =&gt; new CounterView()));
    ///     cx.Activate(true);
    /// });
    /// </code>
    /// </example>
    public WindowHandle<V> OpenWindow<V>(WindowOptions options, Func<Window, App, Entity<V>> build) where V : class, IRender<V>
        => Window.Open(Core, options, build);

    /// <summary>Open windows, in opening order.</summary>
    public IReadOnlyList<Window> Windows => Core.WindowSnapshot;
    /// <summary>The active (key) window, if any.</summary>
    public Window? ActiveWindow => Core.Windows.FirstOrDefault(w => w.IsActive);
    /// <summary>Open windows front to back (GPUI: window_stack). Gpx orders by the most recent activation or opening, which
    /// matches the platform z-order unless windows were reordered without activating them.</summary>
    public IReadOnlyList<AnyWindowHandle> WindowStack => Core.Windows.OrderByDescending(w => w.StackSeq).Select(w => w.Handle).ToList();
    /// <summary>Marks every window dirty so it redraws on the next frame (GPUI: refresh_windows).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RefreshWindows()
    {
        Core.CheckThread(nameof(RefreshWindows));
        foreach (var window in Core.Windows) window.Refresh();
    }

    // ---------------- platform passthrough ----------------
    /// <summary>Quits: OnQuit callbacks run, windows close, all entities are released (reverse creation order), then the
    /// platform run loop stops. A call inside an update queues quit until the update releases its entity leases.</summary>
    /// <remarks>A second call while quitting does nothing. An exception from an OnQuit callback propagates from this call (or, when it
    /// was queued, from the update that ends).</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Quit() => Core.Quit();
    /// <summary>Registers a callback run when the app quits, before entities are released. Dispose the subscription to cancel it.</summary>
    /// <param name="f">Called once on the UI thread when the app quits, before windows close and entities are released.</param>
    /// <returns>A subscription: dispose it to cancel. Inactive when the app is already quitting. Made through a
    /// <see cref="Context{T}"/>, it also ends when that entity is released.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription OnQuit(Action<App> f)
    {
        Core.CheckThread(nameof(OnQuit));
        return Core.Quitting ? Core.InactiveSubscription : Core.AddListObserver(Core.QuitCallbacks, (_, app) => f(app), OwnerSlot);
    }
    /// <summary>Brings the application to the front.</summary>
    /// <param name="ignoringOtherApps">macOS: activate even when another app is frontmost (NSApplication activateIgnoringOtherApps).
    /// Ignored elsewhere: Windows activates the first open window, Linux asks the compositor, headless does nothing.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Activate(bool ignoringOtherApps) { Core.CheckThread(nameof(Activate)); Core.Platform.Activate(ignoringOtherApps); }
    /// <summary>Hides the application.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Hide() { Core.CheckThread(nameof(Hide)); Core.Platform.Hide(); }
    /// <summary>Sets the application menus.</summary>
    /// <param name="menus">The menu bar's menus, in order; choosing an item dispatches its action.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetMenus(IReadOnlyList<PlatformMenu> menus) { Core.CheckThread(nameof(SetMenus)); Core.Platform.SetMenus(menus); }
    /// <summary>Reads text from the clipboard adapter of the platform.</summary>
    /// <returns>The clipboard's text, or null when it holds no text.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public string? ReadClipboardText() { Core.CheckThread(nameof(ReadClipboardText)); return Core.Platform.ReadClipboardText(); }
    /// <summary>Writes text to the clipboard adapter of the platform.</summary>
    /// <param name="text">The new clipboard text.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WriteClipboardText(string text) { Core.CheckThread(nameof(WriteClipboardText)); Core.Platform.WriteClipboardText(text); }
}
