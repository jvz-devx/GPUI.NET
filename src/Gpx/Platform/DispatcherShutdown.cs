namespace Gpx;

internal static class DispatcherShutdown
{
    // Close admission and drop any unclaimed work as one step. Cancellation can run app code, so it
    // must wait for the outermost post to leave the gate, even when that post initiated shutdown.
    internal static void Shutdown(this DispatcherTimers timers, IPlatformDispatcher dispatcher, DispatchTurns? turns = null)
    {
        try
        {
            lock (timers.Gate)
            {
                try { timers.Close(); }
                finally { turns?.Close(dispatcher.IsMainThread); }
            }
        }
        finally
        {
            if (!timers.Gate.IsHeldByCurrentThread) DispatcherLifecycle.Stop(dispatcher);
            else ThreadPool.UnsafeQueueUserWorkItem(static state =>
            {
                lock (state.Gate) { }
                DispatcherLifecycle.Stop(state.Dispatcher);
            }, (timers.Gate, Dispatcher: dispatcher), preferLocal: false);
        }
    }
}
