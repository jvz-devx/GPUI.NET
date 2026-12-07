// Main-thread async + background work (GPUI: ForegroundExecutor / BackgroundExecutor / Timer; gpui/src/executor.rs).
namespace Gpx;

/// <summary>Posts continuations to the platform main-thread dispatcher so awaits inside Spawn resume on the main thread.</summary>
internal sealed class MainThreadSynchronizationContext(IPlatformDispatcher dispatcher, AppCore core) : SynchronizationContext
{
    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state) => dispatcher.DispatchOnMainThread(() => RunInside(() => d(state)));

    /// <inheritdoc/>
    public override void Send(SendOrPostCallback d, object? state)
    {
        var appShutdown = core.ShutdownToken;
        var dispatcherShutdown = (dispatcher as IDispatcherLifecycle)?.ShutdownToken ?? default;
        bool Stopping() => appShutdown.IsCancellationRequested || dispatcherShutdown.IsCancellationRequested;

        if (Stopping()) return;
        if (dispatcher.IsMainThread) { RunInside(() => d(state)); return; }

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
    public void RunInside(Action f)
    {
        var prev = Current;
        SetSynchronizationContext(this);
        try { core.Batch(f); }
        finally { SetSynchronizationContext(prev); }
    }

    /// <summary>Runs async work on the main thread; cancelled with the scope.</summary>
    public Task Spawn(Func<Task> f, SpawnScope? scope = null) => SpawnCore<Task, bool>(f, static _ => true, scope);

    /// <summary>Starts f on the next dispatcher turn inside scope (a cancellable SynchronizationContext). When the scope is
    /// cancelled (owner entity released, app quit) pending continuations are dropped and the returned task is cancelled
    /// (GPUI: dropping a Task cancels the future).</summary>
    public Task<R> Spawn<R>(Func<Task<R>> f, SpawnScope? scope = null) => SpawnCore<Task<R>, R>(f, static task => task.Result, scope);

    Task<R> SpawnCore<TTask, R>(Func<TTask> start, Func<TTask, R> result, SpawnScope? scope) where TTask : Task
    {
        scope ??= new SpawnScope(this);
        var completion = new SpawnCompletion<TTask, R>(scope.Token, result);
        try
        {
            dispatcher.DispatchOnMainThread(() =>
            {
                if (scope.IsCancelled) return;
                scope.RunInside(() =>
                {
                    try
                    {
                        start().ContinueWith(static (done, state) => ((SpawnCompletion<TTask, R>)state!).Finish((TTask)done), completion,
                            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    }
                    catch (Exception error) { completion.Fail(error); }
                });
            });
        }
        catch { completion.Unregister(); throw; }
        return completion.Task;
    }

    sealed class SpawnCompletion<TTask, R> : TaskCompletionSource<R> where TTask : Task
    {
        readonly CancellationTokenRegistration _registration;
        readonly Func<TTask, R> _result;

        public SpawnCompletion(CancellationToken token, Func<TTask, R> result) : base(TaskCreationOptions.RunContinuationsAsynchronously)
        {
            _result = result;
            _registration = token.UnsafeRegister(static state => ((SpawnCompletion<TTask, R>)state!).TrySetCanceled(), this);
        }

        public bool Unregister() => _registration.Unregister();

        bool TryComplete()
        {
            if (!Unregister()) return false;
            if (!_registration.Token.IsCancellationRequested) return true;
            TrySetCanceled();
            return false;
        }

        public void Fail(Exception error)
        {
            if (TryComplete()) SetFailure(error);
        }

        void SetFailure(Exception error)
        {
            if (typeof(TTask) == typeof(Task) && error is OperationCanceledException) TrySetCanceled();
            else TrySetException(error);
        }

        public void Finish(TTask done)
        {
            var failure = done.Exception;
            if (!TryComplete()) return;
            if (failure is not null)
            {
                if (typeof(TTask) == typeof(Task)) SetFailure(failure.InnerExceptions[0]);
                else TrySetException(failure.InnerExceptions);
            }
            else if (done.IsCanceled) TrySetCanceled();
            else TrySetResult(_result(done));
        }
    }

    internal IPlatformDispatcher Dispatcher => dispatcher;
    internal AppCore Core => core;
}

/// <summary>
/// A cancellable main-thread execution scope for spawned tasks. Continuations posted after cancellation never run.
/// Context&lt;T&gt;.Spawn uses one scope per entity, cancelled when the entity is released; App.Spawn uses the app scope,
/// cancelled at quit.
/// </summary>
public sealed class SpawnScope : SynchronizationContext
{
    readonly MainThreadSynchronizationContext _main;
    readonly CancellationTokenSource _cts = new();
    internal SpawnScope(MainThreadSynchronizationContext main) { _main = main; }
    /// <summary>True once the scope was cancelled.</summary>
    public bool IsCancelled => _cts.IsCancellationRequested;
    /// <summary>A token cancelled together with the scope (pass it to awaited APIs to stop background work early).</summary>
    public CancellationToken Token => _cts.Token;
    /// <summary>Cancels the scope: pending continuations are dropped, spawned tasks complete as cancelled.</summary>
    public void Cancel() => _cts.Cancel();
    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state)
        => _main.Dispatcher.DispatchOnMainThread(() => { if (!IsCancelled) RunInside(() => d(state)); });
    /// <inheritdoc/>
    public override void Send(SendOrPostCallback d, object? state) => _main.Send(_ => { if (!IsCancelled) RunInside(() => d(state)); }, null);
    /// <inheritdoc/>
    public override SynchronizationContext CreateCopy() => this;
    internal void RunInside(Action f)
    {
        var prev = Current;
        SetSynchronizationContext(this);
        try { _main.Core.Batch(f); }
        finally { SetSynchronizationContext(prev); }
    }
}

/// <summary>Runs work off the main thread (GPUI: BackgroundExecutor). Results are awaited back on the main thread
/// when awaited inside Spawn.</summary>
public sealed class BackgroundExecutor
{
    readonly IPlatformDispatcher _dispatcher;
    readonly IDeterministicScheduler? _det;
    int _pending;
    internal BackgroundExecutor(IPlatformDispatcher dispatcher) { _dispatcher = dispatcher; _det = dispatcher as IDeterministicScheduler; }
    bool Deterministic => _det is { RunsBackgroundDeterministically: true };

    /// <summary>Number of background work items not yet finished (tests use this to run until parked).</summary>
    public int PendingCount => Volatile.Read(ref _pending);

    /// <summary>Runs work on a background thread.</summary>
    public Task<T> Run<T>(Func<T> work)
    {
        Interlocked.Increment(ref _pending);
        if (Deterministic)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _det!.DispatchBackground(() =>
            {
                try { tcs.SetResult(work()); }
                catch (Exception e) { tcs.SetException(e); }
                finally { Interlocked.Decrement(ref _pending); }
            });
            return tcs.Task;
        }
        return Task.Run(() => { try { return work(); } finally { Interlocked.Decrement(ref _pending); } });
    }
    /// <summary>Runs work on a background thread.</summary>
    public Task Run(Action work) => Run(() => { work(); return true; });
    /// <summary>Runs async work on a background thread.</summary>
    public Task<T> Run<T>(Func<Task<T>> work)
    {
        Interlocked.Increment(ref _pending);
        if (Deterministic)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var ctx = new DeterministicBackgroundContext(_det!);
            _det!.DispatchBackground(() =>
            {
                var prev = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(ctx); // awaits inside work resume as background items
                Task<T> t;
                try { t = work(); }
                catch (Exception e) { Interlocked.Decrement(ref _pending); tcs.SetException(e); return; }
                finally { SynchronizationContext.SetSynchronizationContext(prev); }
                t.ContinueWith(c =>
                {
                    Interlocked.Decrement(ref _pending);
                    if (c.IsFaulted) tcs.SetException(c.Exception!.InnerExceptions);
                    else if (c.IsCanceled) tcs.SetCanceled();
                    else tcs.SetResult(c.Result);
                }, TaskContinuationOptions.ExecuteSynchronously);
            });
            return tcs.Task;
        }
        return Task.Run(async () => { try { return await work().ConfigureAwait(false); } finally { Interlocked.Decrement(ref _pending); } });
    }

    /// <summary>Completes after delay, scheduled through the platform dispatcher (virtual time on the headless platform).</summary>
    public Task Timer(TimeSpan delay)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.DispatchAfter(delay, () => tcs.TrySetResult());
        return tcs.Task;
    }
}

/// <summary>
/// Implemented by test dispatchers that run background work on the test thread in a seeded order (GPUI: TestDispatcher).
/// When <see cref="RunsBackgroundDeterministically"/> is true, <see cref="BackgroundExecutor"/> hands work to
/// <see cref="DispatchBackground"/> instead of the thread pool, and the main-thread checks treat that work as off the main thread.
/// </summary>
public interface IDeterministicScheduler
{
    /// <summary>True when background work should go through <see cref="DispatchBackground"/> (seeded test runs).</summary>
    bool RunsBackgroundDeterministically { get; }
    /// <summary>True while a background item runs (it runs on the test thread, but counts as a background thread).</summary>
    bool InBackground { get; }
    /// <summary>Queues a background work item; the scheduler interleaves it with main-thread work.</summary>
    void DispatchBackground(Action work);
}

/// <summary>Resumes awaits inside deterministic background work as further background items.</summary>
sealed class DeterministicBackgroundContext(IDeterministicScheduler scheduler) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => scheduler.DispatchBackground(() =>
    {
        var prev = Current;
        SetSynchronizationContext(this);
        try { d(state); } finally { SetSynchronizationContext(prev); }
    });
    public override void Send(SendOrPostCallback d, object? state) => d(state);
    public override SynchronizationContext CreateCopy() => this;
}
