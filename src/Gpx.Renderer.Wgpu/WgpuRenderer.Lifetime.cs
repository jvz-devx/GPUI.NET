namespace Gpx.Renderer.Wgpu;

internal sealed unsafe partial class WgpuRenderer
{
    readonly object _operationGate = new();
    volatile bool _disposed;
    bool _callerCleanupFinished;
    int _activeOperations;
    int _activeAtlasMutations;

    internal bool IsDisposed => _disposed;

    internal readonly ref struct OperationLease(WgpuRenderer? owner, bool atlasMutation)
    {
        public bool Acquired => owner is not null;
        public void Dispose() => owner?.LeaveOperation(atlasMutation);
    }

    OperationLease EnterOperation(bool windowOperation = false)
    {
        var operation = TryEnterOperation(windowOperation);
        ObjectDisposedException.ThrowIf(!operation.Acquired, this);
        return operation;
    }

    internal OperationLease TryEnterAtlasMutation() => TryEnterOperation(atlasMutation: true);

    OperationLease TryEnterOperation(bool windowOperation = false, bool atlasMutation = false)
    {
        lock (_operationGate)
        {
            if (_disposed) return default;
            if (windowOperation) CheckWindowThread();
            if (atlasMutation) _activeAtlasMutations++;
            else _activeOperations++;
            return new(this, atlasMutation);
        }
    }

    void CheckWindowThread()
    {
        if (_windowThread is not null && _windowThread != Thread.CurrentThread)
            throw new InvalidOperationException("Use and dispose a window renderer on its window thread.");
    }

    void LeaveOperation(bool atlasMutation)
    {
        lock (_operationGate)
        {
            if (atlasMutation) _activeAtlasMutations--;
            else _activeOperations--;
            if (_activeOperations != 0 || _activeAtlasMutations != 0 || !_callerCleanupFinished) return;
        }
        StartCleanup(waitForCleanup: false);
    }

    /// <summary>Closes renderer, atlas and target access. A window renderer must be disposed on its window thread so the borrowed
    /// platform handles outlive the swapchain. GPU cleanup can continue after this method returns.</summary>
    public void Dispose()
    {
        bool disposeSurfaces;
        lock (_operationGate)
        {
            if (_disposed) return;
            CheckWindowThread();
            _disposed = true;
            disposeSurfaces = _activeOperations == 0;
        }
        try
        {
            try { if (disposeSurfaces) _surfaces?.Dispose(); }
            finally
            {
                StopRetry();
                _backend?.Dispose();
            }
        }
        finally
        {
            _backend = null;
            _configured = false;
            bool ready;
            lock (_operationGate)
            {
                _callerCleanupFinished = true;
                ready = _activeOperations == 0 && _activeAtlasMutations == 0;
            }
            if (ready) StartCleanup(waitForCleanup: true, disposeSurfaces: !disposeSurfaces);
        }
    }

    void StartCleanup(bool waitForCleanup, bool disposeSurfaces = true)
    {
        try { if (disposeSurfaces) _surfaces?.Dispose(); }
        finally
        {
            var cleanup = new Thread(FinishCleanup) { IsBackground = true, Name = "gpx-wgpu-cleanup" };
            cleanup.Start();
            if (waitForCleanup && !cleanup.Join(250)) Console.Error.WriteLine("[gpx] wgpu cleanup continuing in background");
        }
    }

    void FinishCleanup()
    {
        try
        {
            StopTimingWorker();
            _ctx.WaitIdle();
            while (!TimingCallbacksDrained())
            {
                _ctx.ProcessPendingEvents();
                Thread.Sleep(1);
            }
            ReleaseTimingResources();
            ReleaseFrameResources();
            _ctx.Release();
        }
        catch (Exception error) { Console.Error.WriteLine("[gpx] wgpu cleanup failed: " + error.Message); }
    }
}
