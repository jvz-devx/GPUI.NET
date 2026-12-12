// Shared application state behind every App / Context<T> facade (GPUI: App's fields; gpui/src/app.rs).
// Effect queue semantics mirror GPUI's flush_effects: notifications, events and release callbacks queued during an
// update are delivered after the outermost update completes, in FIFO order (callbacks may enqueue more).
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Gpx;

internal struct CallbackErrors
{
    List<Exception>? _errors;
    public bool HasErrors => _errors is not null;

    public void Add(Exception error) => (_errors ??= []).Add(error);

    public void Run(Action callback)
    {
        try { callback(); }
        catch (Exception error) { Add(error); }
    }

    public void Throw()
    {
        if (_errors is not { } errors) return;
        if (errors.Count == 1) ExceptionDispatchInfo.Throw(errors[0]);
        throw new AggregateException(errors);
    }

    public void ThrowPrimary()
    {
        if (_errors is not { } errors) return;
        var primary = errors[0];
        for (int index = 1; index < errors.Count; index++) PreservePrimary(primary, errors[index]);
        ExceptionDispatchInfo.Throw(primary);
    }

    public void PreserveAsSecondary(Exception primary)
    {
        if (_errors is not { } errors) return;
        foreach (var error in errors) PreservePrimary(primary, error);
    }

    public static void PreservePrimary(Exception primary, Exception cleanup)
    {
        if (!ReferenceEquals(primary, cleanup))
        {
            const string key = "Gpx.CleanupErrors";
            if (primary.Data[key] is not List<Exception> errors) primary.Data[key] = errors = [];
            errors.Add(cleanup);
        }
    }
}

internal readonly struct ThreadAffinity(IDeterministicScheduler? scheduler)
{
    readonly int _threadId = Environment.CurrentManagedThreadId;

    bool IsCurrent
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Environment.CurrentManagedThreadId == _threadId && scheduler is not { InBackground: true };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Check(string operation)
    {
        if (!IsCurrent) ThrowWrongThread(operation);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CheckEntity(string operation, Type? type, string suffix = "")
    {
        if (!IsCurrent) ThrowWrongEntityThread(operation, type, suffix);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CheckSubscription(bool standalone)
    {
        if (IsCurrent) return;
        if (standalone) ThrowWrongSubscriptionThread(_threadId);
        else ThrowWrongThread("Subscription.Dispose");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowWrongSubscriptionThread(int ownerThreadId) => throw new InvalidOperationException(
        $"Subscription.Dispose was called from thread {Environment.CurrentManagedThreadId}, not the thread that created this subscription ({ownerThreadId}). Dispose it on its creating thread.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowWrongEntityThread(string operation, Type? type, string suffix) => ThrowWrongThread($"{operation}{type?.Name}{suffix}");

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowWrongThread(string operation) => throw new InvalidOperationException(
        $"{operation} was called from thread {Environment.CurrentManagedThreadId}, not the main (UI) thread. Fix: run only pure work off the main thread (cx.BackgroundExecutor.Run(...)). Await it inside cx.Spawn, then apply the result in a synchronous Update on the main thread.");
}

internal sealed class AppCore
{
    public readonly IPlatformBackend Platform;
    public readonly App Root;
    public readonly TextSystem TextSystem;
    public readonly BackgroundExecutor Background;
    public readonly MainThreadSynchronizationContext SyncContext;
    readonly CancellationTokenSource _shutdown = new();
    internal CancellationToken ShutdownToken => _shutdown.Token;
    internal int UpdateDepth { get; private set; }
    internal void BeginUpdate() => UpdateDepth++;
    internal bool Quitting { get; private set; }
    internal bool ShutDown { get; private set; }
    bool _quitRequested;

    ulong _nextEntityId = 1;
    internal ulong NextEntityId => _nextEntityId;
    long _seq;
    internal readonly object Identity = new();
    readonly Dictionary<EntityId, EntitySlot> _slots = new();
    readonly Queue<Effect> _effects = new();
    readonly HashSet<EntityId> _pendingNotify = new();
    bool _flushing;
    // Causal depth of the effect FlushEffects is running, plus one (0 outside it): the depth an effect queued now gets.
    int _effectDepth;
    CallbackErrors _effectErrors;
    public readonly AppSubscriptions Subscriptions;
    public readonly AppGlobals Globals;
    internal readonly AppWindows WindowRegistry = new();
    internal IReadOnlyList<Window> Windows => WindowRegistry.Snapshot;
    readonly List<SubEntry> _quitCallbacks = new();
    readonly List<SubEntry> _windowClosedCallbacks = new();
    internal int QuitCallbackCount => _quitCallbacks.Count;
    internal int WindowClosedCallbackCount => _windowClosedCallbacks.Count;
    internal Subscription OnQuit(Action<App> callback, EntitySlot? owner) =>
        Quitting ? InactiveSubscription : AddListObserver(_quitCallbacks, callback, owner);
    internal Subscription OnWindowClosed(Action<App, WindowId> callback, EntitySlot? owner) =>
        Quitting ? InactiveSubscription : AddListObserver(_windowClosedCallbacks, (id, app) => callback(app, (WindowId)id!), owner);

    internal QuitMode QuitMode { get; private set; } = QuitMode.Default;
    internal void SetQuitMode(QuitMode mode) { CheckThread(nameof(SetQuitMode)); QuitMode = mode; }
    /// <summary>Which platform family decides what <see cref="QuitMode.Default"/> means (set from the platform in the constructor;
    /// tests override it to check every family on one host).</summary>
    internal QuitPlatformKind QuitPlatform { get; private set; }
    internal void SetQuitPlatformForTest(QuitPlatformKind kind) => QuitPlatform = kind;
    public readonly SpawnScope AppScope;
    /// <summary>Custom in-window prompt renderer (App.SetPromptBuilder); null = native prompt, else the built-in fallback.</summary>
    internal PromptBuilder? PromptBuilder { get; private set; }
    internal void SetPromptBuilder(PromptBuilder? builder) => PromptBuilder = builder;

    /// <summary>Shared clock origin for Animation.RepeatSynced.</summary>
    public readonly TimeSpan AnimationEpoch;
    internal bool ReduceMotion { get; private set; }
    internal void SetReduceMotion(bool value)
    {
        CheckThread(nameof(ReduceMotion));
        if (ReduceMotion == value) return;
        ReduceMotion = value;
        Root.RefreshWindows();
    }
    /// <summary>App-wide record of native window tab groups (App.SystemWindowTabs).</summary>
    public readonly SystemWindowTabController WindowTabs;
    /// <summary>Whether windows apply their frame-rate limits (WindowOptions.InactiveFrameInterval and the others). Off on the headless
    /// test platform, as upstream's test mode draws without platform frame throttling; tests that check throttling turn it on.</summary>
    internal bool FrameThrottling { get; private set; }
    internal void SetFrameThrottlingForTest(bool enabled) => FrameThrottling = enabled;

    internal readonly ThreadAffinity Affinity;
    internal Subscription InactiveSubscription => new(Affinity, (SubEntry?)null);

    /// <summary>Throws with a fix when called off the main thread (GPUI asserts the same through its foreground executor).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CheckThread(string what) => Affinity.Check(what);

    public AppCore(IPlatformBackend platform)
    {
        if (!platform.Dispatcher.IsMainThread)
            throw new InvalidOperationException($"Application.New was called from thread {Environment.CurrentManagedThreadId}, not the platform's " +
                "main (UI) thread, which owns every window and entity. Fix: call Application.New(...).Run(...) from Main on the thread that " +
                "started the process (on macOS the first thread; don't wrap it in Task.Run).");
        Platform = platform;
        Affinity = new ThreadAffinity(platform.Dispatcher as IDeterministicScheduler);
        QuitPlatform = QuitPolicy.KindOf(platform);
        Subscriptions = new AppSubscriptions(this);
        Globals = new AppGlobals(this);
        Root = new App(this);
        WindowTabs = new SystemWindowTabController(this);
        // GPX_FRAME_THROTTLE=0 turns the inactive/low-power/thermal frame limits off process-wide (the bench driver sets it so
        // background benchmark windows measure the renderer, not the 30 fps inactive cap).
        FrameThrottling = platform.ThrottlesFramesByDefault && Environment.GetEnvironmentVariable("GPX_FRAME_THROTTLE") != "0";
        TextSystem = new TextSystem(platform.TextSystem, Affinity);
        Background = new BackgroundExecutor(platform.Dispatcher);
        SyncContext = new MainThreadSynchronizationContext(platform.Dispatcher, this);
        AppScope = new SpawnScope(SyncContext);
        AnimationEpoch = platform.Dispatcher.Now;
        HotReload.Register(this);
        platform.OnMenuAction = a => { if (!ShutDown) Batch(() => Root.DispatchMenuAction(a)); };
        platform.OnAppearanceChange(() => Batch(() => NotifyWindowsThenObservers(static w => w.PlatformAppearanceChanged(), AppearanceObservers)));
        platform.OnValidateMenuAction = a => !ShutDown && Root.IsMenuActionAvailable(a);
        platform.OnKeyboardLayoutChange(() => Batch(() => RunListObservers(KeyboardLayoutObservers)));
        platform.OnThermalStateChange(() => Batch(() => NotifyWindowsThenObservers(static w => w.RetryDeferredFrameNow(), ThermalStateObservers)));
        platform.OnPowerModeChange(() => Batch(() => NotifyWindowsThenObservers(static w => w.RetryDeferredFrameNow(), PowerModeObservers)));
        _displays = ReadDisplays(platform);
        platform.OnDisplaysChange(() => Batch(DisplaysChanged));
    }

    /// <summary>An app-wide platform change: each window handles it, then the app's observers run. On a thermal or power-mode
    /// change, frames waiting out a limit are re-checked at once (a lifted limit must not delay them).</summary>
    void NotifyWindowsThenObservers(Action<Window> notify, List<SubEntry> observers)
    {
        var errors = new CallbackErrors();
        foreach (var window in WindowRegistry.Open) errors.Run(() => notify(window));
        RunListObservers(observers, null, ref errors);
        errors.ThrowPrimary();
    }

    // ---- assets and images (Assets.cs, Elements/Img.cs)
    internal IAssetSource? Assets { get; private set; }
    internal IHttpClient? Http { get; private set; }
    internal void SetAssetSource(IAssetSource? source) { CheckThread(nameof(App.AssetSource)); Assets = source; }
    internal void SetHttpClient(IHttpClient? client) { CheckThread(nameof(App.HttpClient)); Http = client; }
    public readonly ImageCache Images = new();
    SvgSourceCache? _svg;
    internal SvgSourceCache Svg => _svg ??= new(this);
    internal void ClearSvg()
    {
        _svg?.Clear();
        _svg = null;
    }
    public byte[]? LoadAsset(string path)
    {
        if (Assets?.Load(path) is { } d) return d;
        try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // ---- system service observers (App.System.cs)
    readonly List<SubEntry> AppearanceObservers = new(), KeyboardLayoutObservers = new(), ThermalStateObservers = new(), PowerModeObservers = new();
    readonly List<SubEntry> DisplayObservers = new();
    internal Subscription ObserveAppearance(Action<App> f, EntitySlot? owner) => AddListObserver(AppearanceObservers, f, owner);
    internal Subscription ObserveKeyboardLayout(Action<App> f, EntitySlot? owner) => AddListObserver(KeyboardLayoutObservers, f, owner);
    internal Subscription OnThermalStateChange(Action<App> f, EntitySlot? owner) => AddListObserver(ThermalStateObservers, f, owner);
    internal Subscription OnPowerModeChange(Action<App> f, EntitySlot? owner) => AddListObserver(PowerModeObservers, f, owner);
    internal Subscription ObserveDisplays(Action<DisplayEvent, App> f, EntitySlot? owner) =>
        AddListObserver(DisplayObservers, (arg, app) => f((DisplayEvent)arg!, app), owner);
    List<(uint Id, Bounds Bounds, float RefreshHz)> _displays;
    static List<(uint Id, Bounds Bounds, float RefreshHz)> ReadDisplays(IPlatformBackend p) => [.. p.Displays.Select(d => (d.Id, d.Bounds, d.RefreshHz))];
    /// <summary>Compares the platform's displays with the last snapshot and reports removed, then added or changed displays to the
    /// display observers (GPUI: App::displays_changed / display_events). Bounds and refresh rate count as changes, as upstream.</summary>
    internal void DisplaysChanged()
    {
        var previous = _displays;
        var current = ReadDisplays(Platform);
        _displays = current;
        var events = new List<DisplayEvent>();
        foreach (var p in previous) if (!current.Exists(c => c.Id == p.Id)) events.Add(new DisplayEvent(DisplayEventKind.Removed, p.Id));
        foreach (var c in current)
        {
            int i = previous.FindIndex(p => p.Id == c.Id);
            if (i < 0) { events.Add(new DisplayEvent(DisplayEventKind.Added, c.Id)); continue; }
            var changes = DisplayChanges.None;
            if (previous[i].Bounds != c.Bounds) changes |= DisplayChanges.Bounds;
            if (previous[i].RefreshHz != c.RefreshHz) changes |= DisplayChanges.RefreshRate;
            if (changes != DisplayChanges.None) events.Add(new DisplayEvent(DisplayEventKind.Changed, c.Id, changes));
        }
        var errors = new CallbackErrors();
        foreach (var change in events) RunListObservers(DisplayObservers, change, ref errors);
        errors.ThrowPrimary();
    }
    public Subscription AddListObserver(List<SubEntry> list, Action<App> f, EntitySlot? subscriber = null)
        => AddListObserver(list, (_, app) => f(app), subscriber);

    internal Subscription AddListObserver(List<SubEntry> list, Action<object?, App> callback, EntitySlot? subscriber = null, Window? window = null)
    {
        CheckThread("Observe");
        if (subscriber is { Released: true } || window is { IsClosed: true }) return InactiveSubscription;
        var entry = new SubEntry(callback) { Unlink = item => list.Remove(item) };
        list.Add(entry);
        return Subscriptions.Track(entry, subscriber, window);
    }
    internal void RunListObservers(List<SubEntry> list)
    {
        var errors = new CallbackErrors();
        RunListObservers(list, null, ref errors);
        errors.ThrowPrimary();
    }
    internal void RunListObservers(List<SubEntry> list, object? payload, ref CallbackErrors errors, Window? window = null)
    {
        if (ShutDown) return;
        list.RemoveAll(entry => !entry.Active);
        foreach (var entry in list.ToArray())
        {
            if (window is { IsClosed: true }) break;
            if (entry.Callback is not { } callback) continue;
            try { callback(payload, Root); }
            catch (Exception error) { errors.Add(error); }
        }
    }

    public int LiveEntityCount => _slots.Count;
    public Type? EntityTypeOf(EntityId id) => _slots.TryGetValue(id, out var s) ? s.Type : null;
    public int PendingEffectCount => _effects.Count;

    // ---------------- entities ----------------
    internal void CheckCanCreate()
    {
        if (Quitting) throw new InvalidOperationException("Cannot create an entity or open a window: the application is quitting or has " +
            "quit (App.Quit ran), and everything created now would be released at once. Fix: create it before calling Quit; in OnQuit " +
            "and release callbacks, finish or drop the work instead of creating new state.");
    }

    public Entity<T> NewEntity<T>(EntitySlot? owner, Func<Context<T>, T> build, Window? ownerWindow = null) where T : class
    {
        Affinity.CheckEntity("New<", typeof(T), ">");
        CheckCanCreate();
        if (owner is not null)
        {
            CheckOwner(owner);
            if (owner.Released) throw ReleasedError(owner);
        }
        var window = ownerWindow ?? WindowRegistry.Building;
        if (owner is null && window is { IsClosed: true }) throw new InvalidOperationException(
            $"Cannot create {typeof(T).Name} for window {window.Id.Value}: the window is closed, and the entity would be released with it at once. " +
            "Fix: check window.IsClosed first, or create the entity from a live window or with App.New outside the window's callbacks.");
        return Batch(() => BuildEntity(owner, window, build));
    }

    Entity<T> BuildEntity<T>(EntitySlot? owner, Window? window, Func<Context<T>, T> build) where T : class
    {
        var slot = new EntitySlot(this) { Id = new EntityId(_nextEntityId++), Seq = _seq++, Type = typeof(T) };
        var entity = new Entity<T>(slot);
        slot.Handle = entity;
        if (owner is not null) { slot.Owner = owner; (owner.Children ??= new()).Add(slot); }
        else if (window is not null) { slot.OwnerWindow = window; window.OwnEntity(slot); }
        _slots[slot.Id] = slot;
        slot.Leased = true;
        try
        {
            var value = build(entity.CachedContext);
            if (slot.Released) throw ReleasedError(slot);
            slot.Value = value ?? throw new InvalidOperationException(
                $"New<{typeof(T).Name}>: the builder returned null, but an entity needs a state object. Fix: return a new {typeof(T).Name} from the builder.");
        }
        catch (Exception error)
        {
            slot.Leased = false;
            try { ReleaseEntity(slot); }
            catch (Exception cleanup) { CallbackErrors.PreservePrimary(error, cleanup); }
            throw;
        }
        finally { slot.Leased = false; }
        Subscriptions.EntityCreated(entity, window ?? WindowRegistry.Drawing);
        return entity;
    }

    public void CheckReadable(EntitySlot slot)
    {
        CheckOwner(slot);
        Affinity.CheckEntity("Read of ", slot.Type);
        if (slot.Released) throw ReleasedError(slot);
        if (slot.Leased) throw new EntityAlreadyBorrowedException(
            $"cannot read {slot.Type?.Name}#{slot.Id.Value} while it is being updated. Fix: inside its Update callback use the state parameter you were given instead of calling Read on the same entity.");
    }

    public void Lease(EntitySlot slot)
    {
        CheckOwner(slot);
        Affinity.CheckEntity("Update of ", slot.Type);
        if (slot.Released) throw ReleasedError(slot);
        if (slot.Leased) throw new EntityAlreadyBorrowedException(
            $"cannot update {slot.Type?.Name}#{slot.Id.Value} while it is already being updated (re-entrant Update). Fix: use the state and Context<T> passed to the outer Update callback, or schedule the nested change with cx.Defer(...).");
        slot.Leased = true;
    }

    public static EntityReleasedException ReleasedError(EntitySlot slot) => ReleasedError(slot.Type, slot.Id);

    public static EntityReleasedException ReleasedError(Type? type, EntityId id) => new(
        $"{type?.Name}#{id.Value} was released (Release was called, or its owner entity/window was released, or the app quit). Fix: where it may already be gone, hold a WeakEntity<T> and call TryUpdate (or check entity.IsReleased first), or keep its owner alive.");

    public void RecordAccess(EntitySlot slot) => WindowRegistry.Drawing?.RecordEntityAccess(slot.Id, slot.NotifyRevision);

    internal ulong DependencyRevision { get; private set; }
    internal bool IsCurrentDependency(EntityId id, ulong revision) =>
        _slots.TryGetValue(id, out var slot) && slot.NotifyRevision == revision;

    internal void CheckOwner(EntitySlot slot) => CheckEntityIdentity(slot.Core.Identity);

    internal void CheckEntityIdentity(object identity)
    {
        if (!ReferenceEquals(identity, Identity))
            throw new InvalidOperationException("This entity belongs to a different application (another Application or TestAppContext), " +
                "so this App cannot read, update or own it. Fix: use the App or Context of the application that created the entity.");
    }

    public bool IsAlive(EntityId id) => _slots.TryGetValue(id, out var s) && !s.Released;

    /// <summary>Releases slot and everything it owns (reverse creation order). Released immediately (Upgrade → null);
    /// OnRelease/ObserveRelease callbacks run as an effect.</summary>
    public void ReleaseEntity(EntitySlot slot)
    {
        CheckOwner(slot);
        CheckThread("Release");
        if (slot.Released) return;
        Batch(() => ReleaseEntityTree(slot));
    }

    void ReleaseEntityTree(EntitySlot slot)
    {
        var order = new List<EntitySlot>();
        Collect(slot, order);
        if (slot.Owner is { } o) o.Children?.Remove(slot);
        if (slot.OwnerWindow is { } w) w.ForgetEntity(slot);
        foreach (var s in order)
        {
            s.Released = true;
            _slots.Remove(s.Id);
            Subscriptions.Retire(s);
            _pendingNotify.Remove(s.Id);
            s.Owner = null;
            s.OwnerWindow = null;
            s.Children = null;
        }
        foreach (var s in order)
        {
            Subscriptions.QueueRelease(s.Id, s.Value, s.ReleaseCallbacks);
            s.Value = null;
            s.ReleaseCallbacks = null;
        }
        var errors = new CallbackErrors();
        DependencyRevision++;
        if (Windows.Count != 0)
        {
            foreach (var window in WindowRegistry.Open)
                errors.Run(() => window.OnEntitiesRetired(order));
        }
        foreach (var s in order)
            if (s.Scope is { } scope) errors.Run(scope.Cancel);
        errors.Throw();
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
        var errors = new CallbackErrors();
        foreach (var slot in all) errors.Run(() => ReleaseEntity(slot));
        errors.Throw();
    }

    public void Notify(EntitySlot slot)
    {
        CheckOwner(slot);
        Notify(slot.Id);
    }

    // ---------------- effects ----------------
    enum EffectKind : byte { Callback, Notify, Emit, NotifyGlobal, Defer }

    /// <summary>A queued effect. Notify, Emit, NotifyGlobal and Defer carry their data instead of a closure, so queuing them does
    /// not allocate. Payload: the callback (Callback: Action, Defer: Action&lt;App&gt;), the event (Emit) or the observer list (NotifyGlobal).</summary>
    readonly struct Effect(EffectKind kind, EntityId entity, object? payload, int depth)
    {
        public readonly EffectKind Kind = kind;
        public readonly int Depth = depth;
        public readonly EntityId Entity = entity;
        public readonly object? Payload = payload;
    }

    /// <summary>Longest chain of effects queued by effects (an observer that notifies, whose observer notifies, ...) before
    /// queuing another throws. An observer that unconditionally re-triggers its own source never ends the chain and would
    /// otherwise spin inside FlushEffects forever.</summary>
    internal const int MaxEffectDepth = 10_000;

    internal void EnqueueEffect(Action callback) => _effects.Enqueue(new Effect(EffectKind.Callback, default, callback, _effectDepth));

    void Enqueue(EffectKind kind, EntityId entity, object? payload, object? subject)
    {
        if (_effectDepth > MaxEffectDepth) ThrowEffectLoop(kind, entity, subject);
        _effects.Enqueue(new Effect(kind, entity, payload, _effectDepth));
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    void ThrowEffectLoop(EffectKind kind, EntityId entity, object? subject)
    {
        string what = kind switch
        {
            EffectKind.Notify => $"Notify of {(_slots.TryGetValue(entity, out var slot) ? slot.Type?.Name : null)}#{entity.Value}",
            EffectKind.Emit => $"Emit of {subject?.GetType().Name} from #{entity.Value}",
            EffectKind.NotifyGlobal => $"a change of the global {(subject as Type)?.Name}",
            _ => "cx.Defer",
        };
        throw new InvalidOperationException($"Effects kept triggering more effects past {MaxEffectDepth} steps (last: {what}). An observer, subscriber " +
            "or deferred callback re-triggers what it reacts to (it notifies the entity it observes, emits to itself or sets the global it " +
            "observes), which would hang the UI thread. Fix: notify, emit or set only when the state actually changed (if (changed) cx.Notify();).");
    }

    void RunEffect(in Effect effect)
    {
        switch (effect.Kind)
        {
            case EffectKind.Notify: ProcessNotify(effect.Entity); break;
            case EffectKind.Emit:
                if (IsAlive(effect.Entity)) Subscriptions.DeliverEvent(effect.Entity, effect.Payload!, ref _effectErrors);
                break;
            case EffectKind.NotifyGlobal: Subscriptions.Deliver((List<SubEntry>)effect.Payload!, null, ref _effectErrors); break;
            case EffectKind.Defer: ((Action<App>)effect.Payload!)(Root); break;
            default: ((Action)effect.Payload!)(); break;
        }
    }

    public void Notify(EntityId id)
    {
        CheckThread("Notify");
        // GPUI parity (App::notify + WindowInvalidator::invalidate_view): during render, prepaint or paint a notify of an entity
        // the drawing window displays only invalidates it for the next frame. It schedules no frame and runs no observers.
        if (WindowRegistry.Drawing is { } drawing && drawing.InvalidateDuringDraw(id, Windows)) return;
        if (_effectDepth > MaxEffectDepth && !_pendingNotify.Contains(id)) ThrowEffectLoop(EffectKind.Notify, id, null);
        if (!_pendingNotify.Add(id)) return;
        _effects.Enqueue(new Effect(EffectKind.Notify, id, null, _effectDepth));
        if (UpdateDepth == 0) FlushEffects();
    }

    void ProcessNotify(EntityId id)
    {
        _pendingNotify.Remove(id);
        if (!_slots.TryGetValue(id, out var slot)) return;
        Subscriptions.DeliverNotify(id, ref _effectErrors);
        if (!slot.Released) slot.NotifyRevision = ++DependencyRevision;
        // Opening or closing a window publishes a new snapshot without changing this walk.
        var windows = Windows;
        for (int i = 0; i < windows.Count; i++)
        {
            try { windows[i].OnEntityNotified(id); }
            catch (Exception error) { _effectErrors.Add(error); }
        }
    }

    public void Emit(EntityId emitter, object ev)
    {
        CheckThread("Emit");
        Enqueue(EffectKind.Emit, emitter, ev, ev);
        if (UpdateDepth == 0) FlushEffects();
    }

    public void Defer(Action<App> f)
    {
        CheckThread("Defer");
        Enqueue(EffectKind.Defer, default, f, null);
        if (UpdateDepth == 0) FlushEffects();
    }

    /// <summary>True while deferred effects (cx.Defer, observers, subscriptions) run: work the app does in reaction to something else
    /// The recorder does not record these focus changes; replay repeats them through the app code.</summary>
    internal bool FlushingEffects => _flushing;

    public void FlushEffects()
    {
        if (_flushing) return;
        _flushing = true;
        try { RunQueuedEffects(); }
        finally { _flushing = false; Subscriptions.EndFlush(); }
        var errors = _effectErrors;
        _effectErrors = default;
        errors.Throw();
    }

    void RunQueuedEffects()
    {
        int outer = _effectDepth;   // 0 for the outermost flush; Shutdown drains nested inside an effect
        try
        {
            while (_effects.TryDequeue(out var effect))
            {
                _effectDepth = effect.Depth + 1;
                UpdateDepth++;
                try { RunEffect(effect); }
                catch (Exception error) { _effectErrors.Add(error); }
                finally { UpdateDepth--; }
            }
        }
        finally { _effectDepth = outer; }
    }

    /// <summary>Runs f as an outermost operation: effects are flushed afterwards.</summary>
    public R Batch<R>(Func<R> f) => Batch(f, static callback => callback());
    public void Batch(Action f) => Batch(f, static callback => { callback(); return 0; });

    internal void Batch<T>(T state, Action<T> f) => Batch((state, f), static call => { call.f(call.state); return 0; });

    internal R Batch<T, R>(T state, Func<T, R> f)
    {
        UpdateDepth++;
        Exception? primary = null;
        try { return f(state); }
        catch (Exception error) { primary = error; throw; }
        finally { FinishUpdate(primary); }
    }

    internal void FinishUpdate(Exception? primary)
    {
        if (--UpdateDepth != 0) return;
        try { FlushEffects(); }
        catch (Exception cleanup) when (primary is not null) { CallbackErrors.PreservePrimary(primary, cleanup); }
    }

    /// <summary>Counts global sets, updates and removals. Reading a global records nothing, so a frame after a change renders every
    /// plain view again (see Window.ViewReuse), as it would without view reuse.</summary>
    internal ulong GlobalRevision { get; private set; }

    public void NotifyGlobal(Type t)
    {
        GlobalRevision++;
        if (Subscriptions.GlobalObservers(t) is not { } list) return;
        Enqueue(EffectKind.NotifyGlobal, default, list, t);
        if (UpdateDepth == 0) FlushEffects();
    }

    // ---------------- lifecycle ----------------
    /// <summary>Runs on_window_closed callbacks, then applies the quit mode (GPUI: the window-removal path in app.rs: observers first,
    /// then quit when no window is left and the mode asks for it). A callback that opens a new window keeps the app running.</summary>
    public void OnWindowClosed(Window w)
    {
        if (Quitting) return;
        object id = w.Id;
        Defer(app =>
        {
            var errors = new CallbackErrors();
            RunListObservers(_windowClosedCallbacks, id, ref errors);
            if (QuitPolicy.QuitsWhenLastWindowCloses(QuitMode, QuitPlatform) && Windows.Count == 0 && !Quitting) errors.Run(app.Quit);
            errors.ThrowPrimary();
        });
    }

    public void Shutdown()
    {
        if (Quitting) return;
        Quitting = true;
        SyncContext.BeginShutdownCleanup();
        var errors = new CallbackErrors();
        errors.Run(_shutdown.Cancel);
        errors.Run(() => Batch(() =>
        {
            RunListObservers(_quitCallbacks, null, ref errors);
            while (_quitCallbacks.Count > 0) _quitCallbacks[^1].Cancel();
            while (_windowClosedCallbacks.Count > 0) _windowClosedCallbacks[^1].Cancel();
            foreach (var w in WindowRegistry.Open) errors.Run(() => w.CloseInternal(fromPlatform: false));
            errors.Run(ReleaseAll);
        }));
        // A quit queued inside an update runs as an effect, so the Batch above could not flush: run the release callbacks
        // (and effects queued after Quit) now, before the app counts as shut down and the platform stops.
        if (_flushing) RunQueuedEffects();
        ShutDown = true;
        errors.Run(AppScope.Cancel);
        errors.Run(SyncContext.DrainShutdownCleanup);
        HotReload.Unregister(this);
        errors.ThrowPrimary();
    }

    public void Quit()
    {
        CheckThread("Quit");
        if (Quitting || _quitRequested) return;
        if (UpdateDepth != 0)
        {
            _quitRequested = true;
            EnqueueEffect(QuitNow);
            return;
        }
        QuitNow();
    }

    void QuitNow()
    {
        _quitRequested = false;
        if (Quitting) return;
        var errors = new CallbackErrors();
        errors.Run(Shutdown);
        errors.Run(Platform.Quit);
        errors.ThrowPrimary();
    }
}

/// <summary>Platform families that decide what <see cref="QuitMode.Default"/> means.</summary>
internal enum QuitPlatformKind
{
    /// <summary>macOS (AppKit): Default keeps the app running after the last window closes.</summary>
    MacOS,
    /// <summary>Windows (Win32): Default quits after the last window closes.</summary>
    Windows,
    /// <summary>Linux and other non-macOS desktops (X11/Wayland): Default quits after the last window closes.</summary>
    Linux,
    /// <summary>The headless test platform: Default keeps running (upstream's test platform ignores quit).</summary>
    Headless,
}

/// <summary>Quit-on-last-window policy (GPUI: <c>QuitMode</c> handling when a window is removed, crates/gpui/src/app.rs).</summary>
internal static class QuitPolicy
{
    /// <summary>True when closing the last window should quit the app for this mode on this platform family.</summary>
    public static bool QuitsWhenLastWindowCloses(QuitMode mode, QuitPlatformKind kind) => mode switch
    {
        QuitMode.Explicit => false,
        QuitMode.LastWindowClosed => true,
        _ => kind is QuitPlatformKind.Windows or QuitPlatformKind.Linux,
    };

    /// <summary>Use the host desktop's quit behavior unless the platform keeps running after the last window closes.</summary>
    public static QuitPlatformKind KindOf(IPlatformBackend platform) =>
        !platform.UsesDesktopQuitPolicy ? QuitPlatformKind.Headless
        : OperatingSystem.IsMacOS() ? QuitPlatformKind.MacOS
        : OperatingSystem.IsWindows() ? QuitPlatformKind.Windows
        : QuitPlatformKind.Linux;
}
