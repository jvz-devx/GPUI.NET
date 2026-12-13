// Main-thread async + background work (GPUI: ForegroundExecutor / BackgroundExecutor / Timer; gpui/src/executor.rs).
namespace Gpx;

/// <summary>Posts continuations to the platform main-thread dispatcher so awaits inside Spawn resume on the main thread.</summary>
internal sealed class MainThreadSynchronizationContext(IPlatformDispatcher dispatcher, AppCore core) : SynchronizationContext
{
    readonly CompletionContext? _completionContext = dispatcher is IDeterministicScheduler ? new(dispatcher) : null;
    Queue<Action>? _shutdownCleanup;

    internal bool FailOnSpawnFault { get; set; } = true;
    internal int PendingSpawnCount => _completionContext?.PendingSpawns ?? 0;

    internal void ThrowSpawnFault()
    {
        if (_completionContext?.TakeFault() is { } failure)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal void BeginShutdownCleanup() => _shutdownCleanup = new();

    internal void PostCancellationCleanup(Action cleanup)
    {
        if (dispatcher.IsMainThread && _shutdownCleanup is { } pending) pending.Enqueue(cleanup);
        else dispatcher.DispatchOnMainThread(cleanup);
    }

    internal void DrainShutdownCleanup()
    {
        var pending = _shutdownCleanup!;
        _shutdownCleanup = null;
        var errors = new CallbackErrors();
        while (pending.TryDequeue(out var cleanup)) errors.Run(cleanup);
        errors.ThrowPrimary();
    }

    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state)
        => dispatcher.DispatchOnMainThread(() => { if (!core.ShutDown) RunInside(() => d(state)); });

    /// <inheritdoc/>
    public override void Send(SendOrPostCallback d, object? state)
    {
        var appShutdown = core.ShutdownToken;
        var dispatcherShutdown = DispatcherLifecycle.ShutdownToken(dispatcher);
        bool Stopping() => appShutdown.IsCancellationRequested || dispatcherShutdown.IsCancellationRequested;

        if (Stopping()) return;
        if (dispatcher.IsMainThread) { RunInside(() => d(state)); return; }
        // Seeded background work runs on the only thread that could run the main-thread queue: blocking would deadlock.
        if (dispatcher is IDeterministicScheduler scheduler && scheduler.RunAsMainThread(() => RunInside(() => d(state)))) return;

        var send = new PendingSend(() => { if (!Stopping()) RunInside(() => d(state)); });
        using var appRegistration = appShutdown.UnsafeRegister(static value => ((PendingSend)value!).Cancel(), send);
        using var dispatcherRegistration = dispatcherShutdown.UnsafeRegister(static value => ((PendingSend)value!).Cancel(), send);
        if (!Stopping()) dispatcher.DispatchOnMainThread(send.Execute);
        send.Completion.GetAwaiter().GetResult();
    }

    sealed class PendingSend(Action callback)
    {
        Action? _callback = callback;
        readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Completion => _completion.Task;

        public void Cancel()
        {
            if (Interlocked.Exchange(ref _callback, null) is not null) _completion.SetResult();
        }

        public void Execute()
        {
            if (Interlocked.Exchange(ref _callback, null) is not { } work) return;
            try { work(); _completion.SetResult(); }
            catch (Exception error) { _completion.SetException(error); }
        }
    }

    /// <inheritdoc/>
    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs f with this context installed and effects flushed afterwards.</summary>
    public void RunInside(Action f) => RunInside(this, core, f);

    /// <summary>Runs f with context installed as the current SynchronizationContext, inside a batch of core.</summary>
    internal static void RunInside(SynchronizationContext context, AppCore core, Action f)
    {
        var prev = Current;
        SetSynchronizationContext(context);
        try { core.Batch(f); }
        finally { SetSynchronizationContext(prev); }
    }

    /// <summary>Runs async work on the main thread; cancelled with the scope.</summary>
    public Task Spawn(Func<Task> f, SpawnScope scope) => SpawnCore<Task, bool>(f, static _ => true, scope);

    /// <summary>Starts f on the next dispatcher turn inside scope (a cancellable SynchronizationContext). When the scope is
    /// cancelled (owner entity released, app quit), the returned task is cancelled and cooperative awaits unwind.</summary>
    public Task<R> Spawn<R>(Func<Task<R>> f, SpawnScope scope) => SpawnCore<Task<R>, R>(f, static task => task.Result, scope);

    Task<R> SpawnCore<TTask, R>(Func<TTask> start, Func<TTask, R> result, SpawnScope scope) where TTask : Task
    {
        RenderTaint.Note();
        var completion = new SpawnCompletion<TTask, R>(scope.Token, result, _completionContext, FailOnSpawnFault);
        try
        {
            dispatcher.DispatchOnMainThread(() =>
            {
                if (scope.IsCancelled) return;
                scope.RunInside(() =>
                {
                    try
                    {
                        completion.Observe(start(), _completionContext);
                    }
                    catch (Exception error) { completion.Fail(error); }
                });
            });
        }
        catch { completion.Abort(); throw; }
        return completion.Task;
    }

    sealed class CompletionContext(IPlatformDispatcher dispatcher) : SynchronizationContext
    {
        readonly WeakReference<IPlatformDispatcher> _dispatcher = new(dispatcher);
        Exception? _firstFault;
        int _pendingSpawns;

        internal void RecordFault(Exception failure) => Interlocked.CompareExchange(ref _firstFault, failure, null);
        internal Exception? TakeFault() => Interlocked.Exchange(ref _firstFault, null);
        internal int PendingSpawns => Volatile.Read(ref _pendingSpawns);
        internal void SpawnStarted() => Interlocked.Increment(ref _pendingSpawns);
        internal void SpawnFinished() => Interlocked.Decrement(ref _pendingSpawns);

        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (_dispatcher.TryGetTarget(out var target)) target.DispatchOnMainThread(() => callback(state));
            else base.Post(callback, state);
        }
    }

    static class SpawnFaults
    {
        internal static readonly object Marker = new();

        static SpawnFaults() => TaskScheduler.UnobservedTaskException += Report;

        static void Report(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            if (sender is not Task task || !ReferenceEquals(task.AsyncState, Marker)) return;
            args.SetObserved();
            var failure = args.Exception;
            CallbackDiagnostics.Report("gpx", "Spawn", failure.InnerExceptions.Count == 1 ? failure.InnerExceptions[0] : failure);
        }
    }

    sealed class SpawnCompletion<TTask, R> : TaskCompletionSource<R> where TTask : Task
    {
        readonly CancellationTokenRegistration _registration;
        readonly Func<TTask, R> _result;
        readonly CompletionContext? _headless;
        readonly bool _reportFaults;

        public SpawnCompletion(CancellationToken token, Func<TTask, R> result, CompletionContext? headless, bool reportFaults)
            : base(headless is null || !reportFaults ? SpawnFaults.Marker : null, TaskCreationOptions.RunContinuationsAsynchronously)
        {
            _result = result;
            _headless = headless;
            _reportFaults = reportFaults;
            _headless?.SpawnStarted();
            _registration = token.UnsafeRegister(static state => ((SpawnCompletion<TTask, R>)state!).Cancel(), this);
        }

        public void Abort()
        {
            if (_registration.Unregister()) Cancel();
        }

        public void Observe(TTask task, SynchronizationContext? context)
        {
            if (task.IsCompleted) { Finish(task); return; }
            var previous = Current;
            SetSynchronizationContext(context);
            try { task.GetAwaiter().UnsafeOnCompleted(() => Finish(task)); }
            finally { SetSynchronizationContext(previous); }
        }

        bool TryComplete()
        {
            if (!_registration.Unregister()) return false;
            if (!_registration.Token.IsCancellationRequested) return true;
            Cancel();
            return false;
        }

        void Cancel(CancellationToken token = default)
        {
            if (TrySetCanceled(token)) _headless?.SpawnFinished();
        }

        void RecordFault(Exception error)
        {
            if (_reportFaults) _headless?.RecordFault(error);
            _headless?.SpawnFinished();
        }

        public void Fail(Exception error)
        {
            if (typeof(TTask) == typeof(Task) && error is OperationCanceledException canceled)
            {
                if (TryComplete()) Cancel(canceled.CancellationToken);
                return;
            }
            if (!TryComplete()) return;
            RecordFault(error);
            SetException(error);
        }

        public void Finish(TTask done)
        {
            var failure = done.Exception;
            if (failure is not null)
            {
                if (failure.InnerExceptions.Count == 1 && typeof(TTask) == typeof(Task))
                    Fail(failure.InnerExceptions[0]);
                else if (TryComplete())
                {
                    RecordFault(failure.InnerExceptions.Count == 1 ? failure.InnerExceptions[0] : failure);
                    SetException(failure.InnerExceptions);
                }
            }
            else if (TryComplete())
            {
                // Keep the body's token (TaskCanceledException(Task) reads it without rethrowing), as Fail and BackgroundExecutor do.
                if (done.IsCanceled) Cancel(new TaskCanceledException(done).CancellationToken);
                else
                {
                    _headless?.SpawnFinished();
                    SetResult(_result(done));
                }
            }
        }
    }

    internal IPlatformDispatcher Dispatcher => dispatcher;
    internal AppCore Core => core;
}

/// <summary>
/// A cancellable main-thread execution scope for spawned tasks. Awaited work must observe the token to unwind promptly.
/// Context&lt;T&gt;.Spawn uses one scope per entity, cancelled when the entity is released; App.Spawn uses the app scope,
/// cancelled at quit.
/// </summary>
internal sealed class SpawnScope : SynchronizationContext
{
    readonly MainThreadSynchronizationContext _main;
    readonly CancellationTokenSource _cts = new();
    int _cancellingThread;
    internal SpawnScope(MainThreadSynchronizationContext main) { _main = main; }
    /// <summary>True once the scope was cancelled.</summary>
    public bool IsCancelled => _cts.IsCancellationRequested;
    /// <summary>A token cancelled together with the scope (pass it to awaited APIs to stop background work early).</summary>
    public CancellationToken Token => _cts.Token;
    /// <summary>Cancels the scope and the tasks returned by Spawn. Awaits woken by cancellation can unwind.</summary>
    public void Cancel()
    {
        if (IsCancelled || Interlocked.CompareExchange(ref _cancellingThread, Environment.CurrentManagedThreadId, 0) != 0) return;
        try { _cts.Cancel(); }
        finally { Volatile.Write(ref _cancellingThread, 0); }
    }
    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state)
    {
        if (IsCancelled)
        {
            if (Volatile.Read(ref _cancellingThread) == Environment.CurrentManagedThreadId)
                _main.PostCancellationCleanup(new Continuation(this, d, state).Execute);
        }
        else
            _main.Dispatcher.DispatchOnMainThread(new Continuation(this, d, state).ExecuteIfActive);
    }

    sealed class Continuation(SpawnScope scope, SendOrPostCallback callback, object? state)
    {
        public void ExecuteIfActive()
        {
            if (!scope.IsCancelled) Execute();
        }

        public void Execute()
        {
            var previous = Current;
            SetSynchronizationContext(scope);
            try { scope._main.Core.Batch(Invoke); }
            finally { SetSynchronizationContext(previous); }
        }

        bool Invoke()
        {
            callback(state);
            return true;
        }
    }

    /// <inheritdoc/>
    public override void Send(SendOrPostCallback d, object? state) => _main.Send(_ => { if (!IsCancelled) RunInside(() => d(state)); }, null);
    /// <inheritdoc/>
    public override SynchronizationContext CreateCopy() => this;

    internal static CancellationToken CurrentToken(IPlatformDispatcher dispatcher)
        => Current is SpawnScope scope && ReferenceEquals(dispatcher, scope._main.Dispatcher) ? scope.Token : default;

    internal void RunInside(Action f) => MainThreadSynchronizationContext.RunInside(this, _main.Core, f);
}

/// <summary>Runs work off the main thread (GPUI: BackgroundExecutor). Results are awaited back on the main thread
/// when awaited inside Spawn.</summary>
public sealed class BackgroundExecutor
{
    readonly IPlatformDispatcher _dispatcher;
    readonly IDeterministicScheduler? _det;
    int _pending;
    int _runnable;
    long _activity;
    internal BackgroundExecutor(IPlatformDispatcher dispatcher) { _dispatcher = dispatcher; _det = dispatcher as IDeterministicScheduler; }

    /// <summary>Number of background work items not yet finished (tests use this to run until parked).</summary>
    public int PendingCount => Volatile.Read(ref _pending);

    internal bool HasRunnableWork => Volatile.Read(ref _runnable) != 0;
    internal long Activity => Interlocked.Read(ref _activity);

    /// <summary>Runs work on a background thread. Cancelling the owning Spawn stops the wait, not work already running.
    /// Calls from an already-cancelled Spawn return a task that does not resume the caller.</summary>
    /// <typeparam name="T">The work's result type.</typeparam>
    /// <param name="work">Runs on a thread-pool thread; with a seeded headless dispatcher, on the test thread in seeded order, still
    /// counted as off the UI thread. It must not touch the app, entities or windows: their thread checks throw.</param>
    /// <returns>A task with the result or exception of <paramref name="work"/>. Awaited inside a Spawn, it is cancelled when that spawn's
    /// scope is (entity released or app quit) while <paramref name="work"/> keeps running. From an already cancelled Spawn,
    /// <paramref name="work"/> does not run and the task never completes.</returns>
    /// <example>
    /// From an entity's Spawn: compute off the UI thread, then apply the result on the UI thread.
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
    public Task<T> Run<T>(Func<T> work)
    {
        var token = SpawnScope.CurrentToken(_dispatcher);
        if (token.IsCancellationRequested) return new TaskCompletionSource<T>().Task;
        if (_det is not null) return RunPumpable(() => new ValueTask<T>(work()), cancelOnOperationCanceled: false).WaitAsync(token);
        Interlocked.Increment(ref _pending);
        return Task.Run(() => { try { token.ThrowIfCancellationRequested(); return work(); } finally { Interlocked.Decrement(ref _pending); } }).WaitAsync(token);
    }
    /// <summary>Runs work on a background thread.</summary>
    /// <param name="work">Runs off the UI thread, as for <see cref="Run{T}(Func{T})"/>.</param>
    /// <returns>A task that completes when <paramref name="work"/> returns or throws; cancellation as for
    /// <see cref="Run{T}(Func{T})"/>.</returns>
    public Task Run(Action work) => Run(() => { work(); return true; });
    /// <summary>Runs and awaits async work on a background thread. Cancelling the owning Spawn stops the wait, not work already running.
    /// Calls from an already-cancelled Spawn return a task that does not resume the caller.</summary>
    /// <param name="work">Started off the UI thread; its awaits continue off the UI thread too.</param>
    /// <returns>A task that completes with the task of <paramref name="work"/>. An OperationCanceledException from
    /// <paramref name="work"/> cancels it. Cancellation by the owning Spawn as for <see cref="Run{T}(Func{T})"/>.</returns>
    public Task Run(Func<Task> work) => Run<bool>(async () => { await work(); return true; });
    /// <summary>Runs async work on a background thread. Cancelling the owning Spawn stops the wait, not work already running.
    /// Calls from an already-cancelled Spawn return a task that does not resume the caller.</summary>
    /// <typeparam name="T">The work's result type.</typeparam>
    /// <param name="work">Started off the UI thread; its awaits continue off the UI thread too.</param>
    /// <returns>A task with the result of <paramref name="work"/>. An OperationCanceledException from <paramref name="work"/> cancels
    /// it. Cancellation by the owning Spawn as for <see cref="Run{T}(Func{T})"/>.</returns>
    public Task<T> Run<T>(Func<Task<T>> work) => Run(work, SpawnScope.CurrentToken(_dispatcher));

    /// <summary>Runs app-owned work (shared caches) that must not stop with the calling Spawn: pass CancellationToken.None.</summary>
    internal Task<T> Run<T>(Func<Task<T>> work, CancellationToken token)
    {
        if (token.IsCancellationRequested) return new TaskCompletionSource<T>().Task;
        if (_det is not null) return RunPumpable(() => new ValueTask<T>(work()), cancelOnOperationCanceled: true).WaitAsync(token);
        Interlocked.Increment(ref _pending);
        return Task.Run(async () => { try { token.ThrowIfCancellationRequested(); return await work().ConfigureAwait(false); } finally { Interlocked.Decrement(ref _pending); } }).WaitAsync(token);
    }

    Task<T> RunPumpable<T>(Func<ValueTask<T>> work, bool cancelOnOperationCanceled)
    {
        var completion = new TaskCompletionSource<T>();
        Interlocked.Increment(ref _pending);
        new PumpableBackgroundContext(this).Schedule(() => { _ = Complete(); });
        return completion.Task;

        async Task Complete()
        {
            T result;
            try { result = await work(); }
            catch (OperationCanceledException error) when (cancelOnOperationCanceled)
            {
                Interlocked.Decrement(ref _pending);
                completion.SetCanceled(error.CancellationToken);
                return;
            }
            catch (Exception error)
            {
                Interlocked.Decrement(ref _pending);
                completion.SetException(error);
                return;
            }
            Interlocked.Decrement(ref _pending);
            completion.SetResult(result);
        }
    }

    sealed class PumpableBackgroundContext(BackgroundExecutor executor) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
            => Schedule(() => callback(state));

        public void Schedule(Action work)
        {
            bool seeded = executor._det is { RunsBackgroundDeterministically: true };
            Interlocked.Increment(ref executor._runnable);
            Interlocked.Increment(ref executor._activity);
            if (seeded) executor._det!.DispatchBackground(Run);
            else ThreadPool.QueueUserWorkItem(_ => Run());

            void Run()
            {
                var previous = Current;
                SetSynchronizationContext(this);
                try { work(); }
                finally
                {
                    SetSynchronizationContext(previous);
                    Interlocked.Increment(ref executor._activity);
                    if (seeded) Retire();
                    else executor._dispatcher.DispatchOnMainThread(Retire);
                }
            }

            void Retire() => Interlocked.Decrement(ref executor._runnable);
        }

        public override void Send(SendOrPostCallback callback, object? state) => callback(state);
        public override SynchronizationContext CreateCopy() => this;
    }

    /// <summary>Completes after a platform delay (virtual time on headless). Cancelling the owning Spawn stops the wait.
    /// Calls from an already-cancelled Spawn return a task that does not resume the caller.</summary>
    /// <param name="delay">How long to wait, measured by the platform dispatcher's timer; on the headless platform, virtual time that the
    /// test advances.</param>
    /// <returns>A task that completes after <paramref name="delay"/>. Awaited inside a Spawn, it is cancelled when that spawn's scope is.
    /// From an already cancelled Spawn it never completes.</returns>
    public Task Timer(TimeSpan delay)
    {
        var token = SpawnScope.CurrentToken(_dispatcher);
        if (token.IsCancellationRequested) return new TaskCompletionSource().Task;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = token.UnsafeRegister(static (state, cancelled) => ((TaskCompletionSource)state!).TrySetCanceled(cancelled), tcs);
        try
        {
            _dispatcher.DispatchAfter(delay, () =>
            {
                registration.Unregister();
                if (token.IsCancellationRequested) tcs.TrySetCanceled(token);
                else tcs.TrySetResult();
            });
        }
        catch { registration.Unregister(); throw; }
        return tcs.Task;
    }
}

/// <summary>
/// Implemented by test dispatchers that run background work on the test thread in a seeded order (GPUI: TestDispatcher).
/// When <see cref="RunsBackgroundDeterministically"/> is true, <see cref="BackgroundExecutor"/> hands work to
/// <see cref="DispatchBackground"/> instead of the thread pool, and the main-thread checks treat that work as off the main thread.
/// </summary>
internal interface IDeterministicScheduler
{
    /// <summary>True when background work should go through <see cref="DispatchBackground"/> (seeded test runs).</summary>
    bool RunsBackgroundDeterministically { get; }
    /// <summary>True while a background item runs (it runs on the test thread, but counts as a background thread).</summary>
    bool InBackground { get; }
    /// <summary>Queues a background work item; the scheduler interleaves it with main-thread work.</summary>
    void DispatchBackground(Action work);
    /// <summary>On the scheduler's thread inside a background item: runs work as main-thread work and returns true.
    /// Elsewhere: returns false without running it.</summary>
    bool RunAsMainThread(Action work);
}
