// Explicit implementations of the internal backend contracts. The members they forward to are internal, so the
// public type exposes no backend SPI.
namespace Gpx.Headless;

public sealed partial class HeadlessDispatcher
{
    bool IPlatformDispatcher.IsMainThread => IsMainThread;
    void IPlatformDispatcher.DispatchOnMainThread(Action action) => DispatchOnMainThread(action);
    void IPlatformDispatcher.DispatchAfter(TimeSpan delay, Action action) => DispatchAfter(delay, action);
    TimeSpan IPlatformDispatcher.Now => Now;
}
