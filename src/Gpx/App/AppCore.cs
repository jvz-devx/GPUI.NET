// Shared application state behind every App / Context<T> facade (GPUI: App's fields; gpui/src/app.rs).
// Effect queue semantics mirror GPUI's flush_effects: notifications, events and release callbacks queued during an
// update are delivered after the outermost update completes, in FIFO order (callbacks may enqueue more).
namespace Gpx;

internal sealed class SubEntry
{
    public bool Active = true;
    public EntitySlot? Subscriber;
    public required Action<object?, App> Fn;
}

internal sealed class AppCore
{
    public readonly IPlatform Platform;
    public readonly App Root;
    public readonly TextSystem TextSystem;
    public readonly BackgroundExecutor Background;
    public readonly MainThreadSynchronizationContext SyncContext;
    public int UpdateDepth;
    public Window? DrawingWindow;
    public bool Quitting, ShutDown;

    ulong _nextEntityId = 1;
    long _seq;
    readonly Dictionary<EntityId, EntitySlot> _slots = new();
    readonly Queue<Action> _effects = new();
    readonly HashSet<EntityId> _pendingNotify = new();
    bool _flushing;
    readonly Dictionary<EntityId, List<SubEntry>> _observers = new();
    readonly Dictionary<EntityId, List<SubEntry>> _eventHandlers = new();
    readonly Dictionary<EntityId, List<SubEntry>> _releaseObservers = new();
    readonly Dictionary<EntitySlot, List<SubEntry>> _bySubscriber = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Type, object> _globals = new();
    readonly Dictionary<Type, List<SubEntry>> _globalObservers = new();
    public readonly List<Window> Windows = new();
    public readonly List<Action<App>> QuitCallbacks = new();
    public readonly List<Action<App, WindowId>> WindowClosedCallbacks = new();
    public QuitMode QuitMode = QuitMode.Default;
    public SpawnScope AppScope = null!;
    /// <summary>Custom in-window prompt renderer (App.SetPromptBuilder); null = native prompt, else the built-in fallback.</summary>
    public PromptBuilder? PromptBuilder;
    readonly Dictionary<Type, List<Action<object, AnyEntity, Window?, App>>> _newObservers = new();

    public void AddNewObserver(Type t, Action<object, AnyEntity, Window?, App> f)
    {
        if (!_newObservers.TryGetValue(t, out var l)) _newObservers[t] = l = new();
        l.Add(f);
    }
    ulong _nextWindowId = 1;
    /// <summary>Set while an OpenWindow builder runs: unowned entities created then belong to that window.</summary>
    public Window? BuildingWindow;

    /// <summary>Shared clock origin for Animation.RepeatSynced.</summary>
    public TimeSpan AnimationEpoch;
    public bool ReduceMotion;
    /// <summary>Counter for Window.StackSeq (window_stack order).</summary>
    public long StackCounter;

    // Thread that owns all UI state; -1 when the app was created off the platform main thread (checks disabled).
    readonly int _mainThreadId;
    readonly IDeterministicScheduler? _detScheduler; // seeded tests: background items run on the test thread but count as background

    /// <summary>Throws with a fix when called off the main thread (GPUI asserts the same through its foreground executor).</summary>
    public void CheckThread(string what)
    {
        if (_mainThreadId >= 0 && (Environment.CurrentManagedThreadId != _mainThreadId || _detScheduler is { InBackground: true }))
            throw new InvalidOperationException($"{what} was called from thread {Environment.CurrentManagedThreadId}, not the main (UI) thread. Fix: run only pure work off the main thread (cx.Background.Run(...)) and apply its result on the main thread, e.g. await it inside cx.Spawn(async (weak, cx) => ...), whose continuations run on the main thread.");
    }

    public AppCore(IPlatform platform)
    {
        Platform = platform;
        _mainThreadId = platform.Dispatcher.IsMainThread ? Environment.CurrentManagedThreadId : -1;
        _detScheduler = platform.Dispatcher as IDeterministicScheduler;
        Root = new App(this);
        TextSystem = new TextSystem(platform.TextSystem);
        Background = new BackgroundExecutor(platform.Dispatcher);
        SyncContext = new MainThreadSynchronizationContext(platform.Dispatcher, this);
        AppScope = new SpawnScope(SyncContext);
        AnimationEpoch = platform.Dispatcher.Now;
        HotReload.Register(this);
        platform.OnMenuAction = a => Batch(() => Root.HandleMenuAction(a));
        platform.OnAppearanceChange(() => Batch(AppearanceChanged));
        platform.OnValidateMenuAction = a => !ShutDown && Root.IsMenuActionAvailable(a);
        platform.OnKeyboardLayoutChange(() => Batch(() => RunListObservers(KeyboardLayoutObservers)));
    }

    // ---- assets and images (Assets.cs, Elements/Img.cs)
    public IAssetSource? Assets;
    public IHttpClient? Http;
    public readonly ImageCache Images = new();
    public readonly Dictionary<string, byte[]?> SvgData = new(StringComparer.Ordinal);
    public byte[]? LoadAsset(string path)
    {
        if (Assets?.Load(path) is { } d) return d;
        try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // ---- system service observers (App.System.cs)
    public readonly List<SubEntry> AppearanceObservers = new(), KeyboardLayoutObservers = new();
    public Subscription AddListObserver(List<SubEntry> list, Action<App> f)
    {
        CheckThread("Observe");
        var e = new SubEntry { Fn = (_, app) => f(app) };
        list.Add(e);
        return new Subscription(e);
    }
    void RunListObservers(List<SubEntry> list)
    {
        if (ShutDown) return;
        list.RemoveAll(e => !e.Active);
        foreach (var e in list.ToArray()) if (e.Active) e.Fn(null, Root);
    }
    void AppearanceChanged()
    {
        foreach (var w in Windows.ToArray()) w.PlatformAppearanceChanged();
        RunListObservers(AppearanceObservers);
    }

    public ulong NextWindowId() => _nextWindowId++;
    public int LiveEntityCount => _slots.Count;
    public Type? EntityTypeOf(EntityId id) => _slots.TryGetValue(id, out var s) ? s.Type : null;
    /// <summary>Active observers, event handlers, release observers and global observers.</summary>
    public int ActiveSubscriptionCount()
    {
        int n = 0;
        foreach (var d in new[] { _observers, _eventHandlers, _releaseObservers }) foreach (var l in d.Values) foreach (var e in l) if (e.Active) n++;
        foreach (var l in _globalObservers.Values) foreach (var e in l) if (e.Active) n++;
        return n;
    }
    public int PendingEffectCount => _effects.Count;

    // ---------------- entities ----------------
    public Entity<T> NewEntity<T>(EntitySlot? owner, Func<Context<T>, T> build) where T : class
    {
        if (ShutDown) throw new InvalidOperationException("the application has quit");
        CheckThread($"New<{typeof(T).Name}>");
        var slot = new EntitySlot { Id = new EntityId(_nextEntityId++), Seq = _seq++, Type = typeof(T) };
        var entity = new Entity<T>(slot);
        slot.Handle = entity;
        if (owner is not null && !owner.Released) { slot.Owner = owner; (owner.Children ??= new()).Add(slot); }
        else if (BuildingWindow is { } w) { slot.OwnerWindow = w; w.OwnedEntities.Add(slot); }
        _slots[slot.Id] = slot;
        slot.Leased = true;
        UpdateDepth++;
        try
        {
            var value = build(new Context<T>(this, entity));
            slot.Value = value ?? throw new InvalidOperationException($"entity builder for {typeof(T).Name} returned null");
        }
        catch
        {
            slot.Leased = false;
            ReleaseEntity(slot, runCallbacks: false);
            throw;
        }
        finally
        {
            slot.Leased = false;
            UpdateDepth--;
            if (UpdateDepth == 0) FlushEffects();
        }
        if (_newObservers.TryGetValue(typeof(T), out var obs) && obs.Count > 0)
        {
            var window = BuildingWindow ?? DrawingWindow;
            var value = slot.Value;
            foreach (var o in obs.ToArray()) _effects.Enqueue(() => { if (!slot.Released) o(value, entity, window, Root); });
            if (UpdateDepth == 0) FlushEffects();
        }
        return entity;
    }

    public void CheckReadable(EntitySlot slot)
    {
        CheckThread($"Read of {slot.Type?.Name}");
        if (slot.Released) throw ReleasedError(slot);
        if (slot.Leased) throw new EntityAlreadyBorrowedException(
            $"cannot read {slot.Type?.Name}#{slot.Id.Value} while it is being updated. Fix: inside its Update callback use the state parameter you were given instead of calling Read on the same entity.");
    }

    public void Lease(EntitySlot slot)
    {
        CheckThread($"Update of {slot.Type?.Name}");
        if (slot.Released) throw ReleasedError(slot);
        if (slot.Leased) throw new EntityAlreadyBorrowedException(
            $"cannot update {slot.Type?.Name}#{slot.Id.Value} while it is already being updated (re-entrant Update). Fix: use the state and Context<T> passed to the outer Update callback, or schedule the nested change with cx.Defer(...).");
        slot.Leased = true;
    }

    public static EntityReleasedException ReleasedError(EntitySlot slot) => new(
        $"{slot.Type?.Name}#{slot.Id.Value} was released (Release was called, or its owner entity/window was released, or the app quit). Fix: keep a WeakEntity and check Upgrade() != null before using it, or keep the owner alive.");

    public void RecordAccess(EntityId id) => DrawingWindow?.RecordEntityAccess(id);

    public bool IsAlive(EntityId id) => _slots.TryGetValue(id, out var s) && !s.Released;

    /// <summary>Releases slot and everything it owns (reverse creation order). Released immediately (Upgrade → null);
    /// OnRelease/ObserveRelease callbacks run as an effect.</summary>
    public void ReleaseEntity(EntitySlot slot, bool runCallbacks = true)
    {
        if (slot.Released) return;
        var order = new List<EntitySlot>();
        Collect(slot, order);
        if (slot.Owner is { } o) o.Children?.Remove(slot);
        if (slot.OwnerWindow is { } w) w.OwnedEntities.Remove(slot);
        foreach (var s in order)
        {
            s.Released = true;
            s.Scope?.Cancel();
            _slots.Remove(s.Id);
            _observers.Remove(s.Id);
            _eventHandlers.Remove(s.Id);
            _pendingNotify.Remove(s.Id);
            if (_bySubscriber.Remove(s, out var subs)) foreach (var e in subs) e.Active = false;
        }
        if (!runCallbacks) return;
        foreach (var s in order)
        {
            var callbacks = s.ReleaseCallbacks;
            _releaseObservers.Remove(s.Id, out var observers);
            if (callbacks is null && observers is null) continue;
            var value = s.Value;
            if (value is null) continue;
            _effects.Enqueue(() =>
            {
                if (callbacks is not null) foreach (var cb in callbacks) cb(value, Root);
                if (observers is not null) foreach (var ob in observers) if (ob.Active) ob.Fn(value, Root);
            });
        }
        if (UpdateDepth == 0) FlushEffects();
    }

    static void Collect(EntitySlot slot, List<EntitySlot> order)
    {
        if (slot.Released) return;
        if (slot.Children is { } kids)
            for (int i = kids.Count - 1; i >= 0; i--) Collect(kids[i], order);
        order.Add(slot);
    }

    public void ReleaseAll()
    {
        var all = _slots.Values.Where(s => s.Owner is null || s.Owner.Released).OrderByDescending(s => s.Seq).ToList();
        foreach (var s in all) ReleaseEntity(s);
    }

    // ---------------- subscriptions ----------------
    SubEntry Add(Dictionary<EntityId, List<SubEntry>> map, EntityId key, EntitySlot? subscriber, Action<object?, App> fn)
    {
        var e = new SubEntry { Subscriber = subscriber, Fn = fn };
        if (!map.TryGetValue(key, out var list)) map[key] = list = new();
        list.Add(e);
        if (subscriber is not null)
        {
            if (!_bySubscriber.TryGetValue(subscriber, out var l2)) _bySubscriber[subscriber] = l2 = new();
            l2.Add(e);
        }
        return e;
    }

    public Subscription AddObserver(EntitySlot target, EntitySlot? subscriber, Action<App> fn)
    {
        if (target.Released) return Subscription.Inactive;
        return new Subscription(Add(_observers, target.Id, subscriber, (_, app) => fn(app)));
    }
    public Subscription AddEventHandler(EntitySlot emitter, EntitySlot? subscriber, Action<object?, App> fn)
    {
        if (emitter.Released) return Subscription.Inactive;
        return new Subscription(Add(_eventHandlers, emitter.Id, subscriber, fn));
    }
    public Subscription AddReleaseObserver(EntitySlot target, EntitySlot? subscriber, Action<object?, App> fn)
    {
        if (target.Released) return Subscription.Inactive;
        return new Subscription(Add(_releaseObservers, target.Id, subscriber, fn));
    }
    public Subscription AddGlobalObserver(Type t, Action<App> fn)
    {
        var e = new SubEntry { Fn = (_, app) => fn(app) };
        if (!_globalObservers.TryGetValue(t, out var l)) _globalObservers[t] = l = new();
        l.Add(e);
        return new Subscription(e);
    }

    // ---------------- effects ----------------
    public void Notify(EntityId id)
    {
        CheckThread("Notify");
        if (!_pendingNotify.Add(id)) return;
        _effects.Enqueue(() => ProcessNotify(id));
        if (UpdateDepth == 0) FlushEffects();
    }

    void ProcessNotify(EntityId id)
    {
        _pendingNotify.Remove(id);
        if (!IsAlive(id)) return;
        if (_observers.TryGetValue(id, out var list))
        {
            foreach (var e in list.ToArray()) if (e.Active && e.Subscriber is not { Released: true }) e.Fn(null, Root);
            list.RemoveAll(e => !e.Active);
        }
        foreach (var w in Windows.ToArray()) w.OnEntityNotified(id);
    }

    public void Emit(EntityId emitter, object ev)
    {
        CheckThread("Emit");
        _effects.Enqueue(() =>
        {
            if (!IsAlive(emitter) || !_eventHandlers.TryGetValue(emitter, out var list)) return;
            foreach (var e in list.ToArray()) if (e.Active && e.Subscriber is not { Released: true }) e.Fn(ev, Root);
            list.RemoveAll(e => !e.Active);
        });
        if (UpdateDepth == 0) FlushEffects();
    }

    public void Defer(Action<App> f)
    {
        _effects.Enqueue(() => f(Root));
        if (UpdateDepth == 0) FlushEffects();
    }

    public void FlushEffects()
    {
        if (_flushing) return;
        _flushing = true;
        try
        {
            while (_effects.TryDequeue(out var effect))
            {
                UpdateDepth++;
                try { effect(); }
                finally { UpdateDepth--; }
            }
        }
        finally { _flushing = false; }
    }

    /// <summary>Runs f as an outermost operation: effects are flushed afterwards.</summary>
    public R Batch<R>(Func<R> f)
    {
        UpdateDepth++;
        try { return f(); }
        finally { UpdateDepth--; if (UpdateDepth == 0) FlushEffects(); }
    }
    public void Batch(Action f) => Batch(() => { f(); return 0; });

    // ---------------- globals ----------------
    public void SetGlobal(Type t, object value) { _globals[t] = value; NotifyGlobal(t); }
    public bool TryGetGlobal(Type t, out object? value) => _globals.TryGetValue(t, out value);
    public void ClearGlobals() { var keys = _globals.Keys.ToList(); _globals.Clear(); foreach (var k in keys) NotifyGlobal(k); }
    public bool RemoveGlobal(Type t) { var r = _globals.Remove(t); if (r) NotifyGlobal(t); return r; }
    public void NotifyGlobal(Type t)
    {
        if (!_globalObservers.TryGetValue(t, out var list)) return;
        _effects.Enqueue(() => { foreach (var e in list.ToArray()) if (e.Active) e.Fn(null, Root); list.RemoveAll(e => !e.Active); });
        if (UpdateDepth == 0) FlushEffects();
    }

    // ---------------- lifecycle ----------------
    /// <summary>Runs on_window_closed callbacks and applies the quit mode (GPUI: QuitMode::LastWindowClosed).</summary>
    public void OnWindowClosed(Window w)
    {
        if (Quitting) return;
        var id = w.Id;
        Defer(app =>
        {
            foreach (var cb in WindowClosedCallbacks.ToArray()) cb(app, id);
            if (QuitMode == QuitMode.LastWindowClosed && Windows.Count == 0 && !Quitting) app.Quit();
        });
    }

    public void Shutdown()
    {
        if (ShutDown) return;
        Quitting = true;
        Batch(() =>
        {
            foreach (var cb in QuitCallbacks.ToArray()) cb(Root);
            foreach (var w in Windows.ToArray()) w.CloseInternal(fromPlatform: false);
            ReleaseAll();
        });
        ShutDown = true;
        AppScope.Cancel();
        HotReload.Unregister(this);
    }
}
