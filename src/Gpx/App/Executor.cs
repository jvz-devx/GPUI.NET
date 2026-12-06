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
        if (dispatcher.IsMainThread) { RunInside(() => d(state)); return; }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        dispatcher.DispatchOnMainThread(() => { try { RunInside(() => d(state)); } catch (Exception e) { error = e; } finally { done.Set(); } });
        done.Wait();
        if (error is not null) throw error;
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
    public Task Spawn(Func<Task> f, SpawnScope? scope = null) => Spawn<bool>(async () => { await f(); return true; }, scope);

    /// <summary>Starts f on the next dispatcher turn inside scope (a cancellable SynchronizationContext). When the scope is
    /// cancelled (owner entity released, app quit) pending continuations are dropped and the returned task is cancelled
    /// (GPUI: dropping a Task cancels the future).</summary>
    public Task<R> Spawn<R>(Func<Task<R>> f, SpawnScope? scope = null)
    {
        scope ??= new SpawnScope(this);
        var tcs = new TaskCompletionSource<R>(TaskCreationOptions.RunContinuationsAsynchronously);
        scope.OnCancel(() => tcs.TrySetCanceled());
        dispatcher.DispatchOnMainThread(() =>
        {
            if (scope.IsCancelled) return;
            scope.RunInside(() =>
            {
                Task<R> t;
                try { t = f(); }
                catch (Exception e) { tcs.TrySetException(e); return; }
                t.ContinueWith(static (done, o) =>
                {
                    var s = (TaskCompletionSource<R>)o!;
                    if (done.IsFaulted) s.TrySetException(done.Exception!.InnerExceptions);
                    else if (done.IsCanceled) s.TrySetCanceled();
                    else s.TrySetResult(done.Result);
                }, tcs, TaskContinuationOptions.ExecuteSynchronously);
            });
        });
        return tcs.Task;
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
    List<Action>? _onCancel;
    internal SpawnScope(MainThreadSynchronizationContext main) { _main = main; }
    /// <summary>True once the scope was cancelled.</summary>
    public bool IsCancelled { get; private set; }
    /// <summary>A token cancelled together with the scope (pass it to awaited APIs to stop background work early).</summary>
    public CancellationToken Token => (_cts ??= new()).Token;
    CancellationTokenSource? _cts;

    internal void OnCancel(Action a) { if (IsCancelled) a(); else (_onCancel ??= new()).Add(a); }
    /// <summary>Cancels the scope: pending continuations are dropped, spawned tasks complete as cancelled.</summary>
    public void Cancel()
    {
        if (IsCancelled) return;
        IsCancelled = true;
        _cts?.Cancel();
        if (_onCancel is { } l) foreach (var a in l) a();
        _onCancel = null;
    }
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
