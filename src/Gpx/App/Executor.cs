// Main-thread async + background work (GPUI: ForegroundExecutor / BackgroundExecutor / Timer; gpui/src/executor.rs).
namespace Gpx;

/// <summary>Posts continuations to the platform main-thread dispatcher so awaits inside Spawn resume on the main thread.</summary>
internal sealed class MainThreadSynchronizationContext(IPlatformDispatcher dispatcher, AppCore core) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => dispatcher.DispatchOnMainThread(() => RunInside(() => d(state)));

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (dispatcher.IsMainThread) { RunInside(() => d(state)); return; }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        dispatcher.DispatchOnMainThread(() => { try { RunInside(() => d(state)); } catch (Exception e) { error = e; } finally { done.Set(); } });
        done.Wait();
        if (error is not null) throw error;
    }

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs f with this context installed and effects flushed afterwards.</summary>
    public void RunInside(Action f)
    {
        var prev = Current;
        SetSynchronizationContext(this);
        try { core.Batch(f); }
        finally { SetSynchronizationContext(prev); }
    }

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
    public override void Post(SendOrPostCallback d, object? state)
        => _main.Dispatcher.DispatchOnMainThread(() => { if (!IsCancelled) RunInside(() => d(state)); });
    public override void Send(SendOrPostCallback d, object? state) => _main.Send(_ => { if (!IsCancelled) RunInside(() => d(state)); }, null);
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
    int _pending;
    internal BackgroundExecutor(IPlatformDispatcher dispatcher) { _dispatcher = dispatcher; }

    /// <summary>Number of background work items not yet finished (tests use this to run until parked).</summary>
    public int PendingCount => Volatile.Read(ref _pending);

    public Task<T> Run<T>(Func<T> work)
    {
        Interlocked.Increment(ref _pending);
        return Task.Run(() => { try { return work(); } finally { Interlocked.Decrement(ref _pending); } });
    }
    public Task Run(Action work) => Run(() => { work(); return true; });
    public Task<T> Run<T>(Func<Task<T>> work)
    {
        Interlocked.Increment(ref _pending);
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
