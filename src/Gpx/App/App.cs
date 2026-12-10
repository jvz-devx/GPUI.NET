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
    public Entity<T> New<T>(Func<Context<T>, T> build) where T : class => Core.NewEntity(OwnerSlot, build);

    /// <summary>
    /// Creates an entity from a value that needs no context (.NET convenience: lets C# infer T,
    /// e.g. <c>cx.New(() =&gt; new Counter())</c>; use <c>cx.New&lt;Counter&gt;(c =&gt; ...)</c> when the builder needs the context).
    /// </summary>
    public Entity<T> New<T>(Func<T> build) where T : class => Core.NewEntity<T>(OwnerSlot, _ => build());

    /// <summary>Notifies observers of the entity with the given id (deferred to the end of the current update).</summary>
    /// <remarks>Raw IDs are local to this application. Use <see cref="Entity{T}.Notify(App)"/> when you have an entity handle so the owning application is checked.</remarks>
    public void Notify(EntityId id) => Core.Notify(id);

    /// <summary>Calls f when entity notifies. The subscription ends when either is released or it is disposed.</summary>
    public Subscription Observe<U>(Entity<U> entity, Action<Entity<U>, App> f) where U : class
        => Core.AddObserver(entity.Slot, OwnerSlot, app => f(entity, app));

    /// <summary>Calls f for every event of type E that entity emits.</summary>
    public Subscription Subscribe<U, E>(Entity<U> entity, Action<Entity<U>, E, App> f) where U : class, IEventEmitter<E>
        => Core.AddEventHandler(entity.Slot, OwnerSlot, (ev, app) => { if (ev is E e) f(entity, e, app); });

    /// <summary>Calls f with the entity's final state when it is released.</summary>
    public Subscription ObserveRelease<U>(Entity<U> entity, Action<U, App> f) where U : class
        => Core.AddReleaseObserver(entity.Slot, OwnerSlot, (v, app) => f((U)v!, app));

    /// <summary>Runs f after the current outermost update completes (GPUI: cx.defer).</summary>
    public void Defer(Action<App> f) => Core.Defer(f);

    /// <summary>Spawns async work on the main thread. Awaits resume on the main thread (SynchronizationContext over
    /// the platform dispatcher). The body starts on the next dispatcher turn.</summary>
    /// <remarks>Quitting cancels app-level tasks. Gpx timers and background waits observe scope cancellation automatically.
    /// Awaiting the returned task propagates faults to the caller. If the task is abandoned without observing its fault,
    /// <see cref="CallbackDiagnostics"/> reports it during garbage collection, on the finalizer thread.</remarks>
    public Task Spawn(Func<App, Task> f)
    {
        Core.CheckThread(nameof(Spawn));
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(app), Core.AppScope);
    }
    /// <summary>Spawns async work returning a value; see <see cref="Spawn(Func{App, Task})"/>.</summary>
    public Task<R> Spawn<R>(Func<App, Task<R>> f)
    {
        Core.CheckThread(nameof(Spawn));
        var app = Core.Root;
        return Core.SyncContext.Spawn(() => f(app), Core.AppScope);
    }

    /// <summary>Calls f(newState, window, cx) after every entity of type T is created (GPUI: observe_new). window is the
    /// window being built or drawn when the entity was created, or null.</summary>
    public Subscription ObserveNew<T>(Action<T, Window?, Context<T>> f) where T : class
        => Core.AddNewObserver(typeof(T), (entity, window, app) =>
            ((Entity<T>)entity).Update(app, (state, context) => f(state, window, context)), OwnerSlot);

    /// <summary>When the app quits by itself (GPUI: set_quit_mode / QuitMode).</summary>
    public void SetQuitMode(QuitMode mode) { Core.CheckThread(nameof(SetQuitMode)); Core.QuitMode = mode; }
    /// <summary>Calls f after a window closed. Dispose the subscription to stop listening.</summary>
    public Subscription OnWindowClosed(Action<App, WindowId> f)
    {
        Core.CheckThread(nameof(OnWindowClosed));
        return Core.Quitting ? Core.InactiveSubscription : Core.AddListObserver(Core.WindowClosedCallbacks, (id, app) => f(app, (WindowId)id!), OwnerSlot);
    }
    /// <summary>Handles of the open windows (GPUI: cx.windows()).</summary>
    public IReadOnlyList<AnyWindowHandle> WindowHandles => Core.Windows.Select(w => w.Handle).ToList();
    /// <summary>Removes every global (GPUI: clear_globals).</summary>
    public void ClearGlobals() => Core.ClearGlobals();

    // ---------------- globals (GPUI: cx.set_global / cx.global / cx.update_global) ----------------
    /// <summary>Sets (or replaces) the global of type G and notifies its observers.</summary>
    public void SetGlobal<G>(G value) where G : class => Core.SetGlobal(typeof(G), value);
    /// <summary>The global of type G; throws with a fix message when it was never set.</summary>
    public G Global<G>() where G : class
        => Core.TryGetGlobal(typeof(G), out var v) ? (G)v! : throw new InvalidOperationException($"no global of type {typeof(G).Name} is set. Fix: call cx.SetGlobal(new {typeof(G).Name}(..)) at startup, or use TryGlobal/GlobalOrDefault.");
    /// <summary>The global of type G, or null.</summary>
    public G? TryGlobal<G>() where G : class => Core.TryGetGlobal(typeof(G), out var v) ? (G)v! : null;
    /// <summary>True when a global of type G is set.</summary>
    public bool HasGlobal<G>() where G : class => Core.TryGetGlobal(typeof(G), out _);
    /// <summary>The global of type G, created with the factory when missing.</summary>
    public G GlobalOrDefault<G>(Func<G> create) where G : class
    {
        Core.CheckThread(nameof(GlobalOrDefault));
        if (Core.TryGetGlobal(typeof(G), out var v)) return (G)v!;
        var g = create(); Core.SetGlobal(typeof(G), g); return g;
    }
    /// <summary>Updates the global of type G and notifies its observers; returns the callback result.</summary>
    public R UpdateGlobal<G, R>(Func<G, App, R> f) where G : class
    {
        Core.CheckThread(nameof(UpdateGlobal));
        var g = Global<G>();
        var r = Core.Batch(() => f(g, this));
        Core.NotifyGlobal(typeof(G));
        return r;
    }
    /// <summary>Updates the global of type G and notifies its observers.</summary>
    public void UpdateGlobal<G>(Action<G, App> f) where G : class => UpdateGlobal<G, bool>((g, cx) => { f(g, cx); return true; });
    /// <summary>Removes the global of type G; true when one was set.</summary>
    public bool RemoveGlobal<G>() where G : class => Core.RemoveGlobal(typeof(G));
    /// <summary>Calls f whenever global G is set or updated.</summary>
    public Subscription ObserveGlobal<G>(Action<App> f) where G : class => Core.AddGlobalObserver(typeof(G), f, OwnerSlot);

    // ---------------- windows ----------------
    /// <summary>
    /// Opens a window whose root view is created by build (GPUI: cx.open_window). Entities created in build without an
    /// owner belong to the window and are released when it closes.
    /// </summary>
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
    public void RefreshWindows()
    {
        Core.CheckThread(nameof(RefreshWindows));
        foreach (var window in Core.Windows) window.Refresh();
    }
    /// <summary>.NET convenience alias of <see cref="RefreshWindows"/>.</summary>
    public void Refresh() => RefreshWindows();

    // ---------------- platform passthrough ----------------
    /// <summary>Quits: OnQuit callbacks run, windows close, all entities are released (reverse creation order), then the
    /// platform run loop stops. A call inside an update queues quit until the update releases its entity leases.</summary>
    public void Quit() => Core.Quit();
    /// <summary>Registers a callback run when the app quits, before entities are released. Dispose the subscription to cancel it.</summary>
    public Subscription OnQuit(Action<App> f)
    {
        Core.CheckThread(nameof(OnQuit));
        return Core.Quitting ? Core.InactiveSubscription : Core.AddListObserver(Core.QuitCallbacks, (_, app) => f(app), OwnerSlot);
    }
    /// <summary>Brings the application to the front.</summary>
    public void Activate(bool ignoringOtherApps) { Core.CheckThread(nameof(Activate)); Core.Platform.Activate(ignoringOtherApps); }
    /// <summary>Hides the application.</summary>
    public void Hide() { Core.CheckThread(nameof(Hide)); Core.Platform.Hide(); }
    /// <summary>Sets the application menus.</summary>
    public void SetMenus(IReadOnlyList<PlatformMenu> menus) { Core.CheckThread(nameof(SetMenus)); Core.Platform.SetMenus(menus); }
    /// <summary>Reads text from the clipboard adapter of the platform.</summary>
    public string? ReadClipboardText() { Core.CheckThread(nameof(ReadClipboardText)); return Core.Platform.ReadClipboardText(); }
    /// <summary>Writes text to the clipboard adapter of the platform.</summary>
    public void WriteClipboardText(string text) { Core.CheckThread(nameof(WriteClipboardText)); Core.Platform.WriteClipboardText(text); }
}
