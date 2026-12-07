namespace Gpx;

internal sealed class GatedRendererLifetime : IDisposable
{
    Action? _unsubscribe;
    internal IRenderer? Current { get; private set; }

    internal void Watch(Action<Action> post, Func<string, IRenderer?> createFallback, Action<string> replaced,
        Action<string, Exception> reportFailure, Action close, Action<IRenderer>? initialize = null)
    {
        if (Current is not IPresentGatedRenderer gated) return;
        var source = Current;
        int requested = 0;
        gated.FallbackRequested += DeferFallback;
        _unsubscribe = () => gated.FallbackRequested -= DeferFallback;

        void DeferFallback(string reason)
        {
            if (Interlocked.Exchange(ref requested, 1) != 0) return;
            post(() =>
            {
                if (!ReferenceEquals(Current, source)) return;
                try
                {
                    Dispose();
                    Replace(createFallback(reason));
                    if (Current is { } renderer) initialize?.Invoke(renderer);
                }
                catch (Exception error)
                {
                    try { reportFailure(reason, error); }
                    finally { close(); }
                    return;
                }
                replaced(reason);
            });
        }
    }

    internal void Replace(IRenderer? renderer)
    {
        var previous = Current;
        if (ReferenceEquals(previous, renderer)) return;
        Current = renderer;
        var unsubscribe = _unsubscribe;
        _unsubscribe = null;
        try { unsubscribe?.Invoke(); }
        finally { previous?.Dispose(); }
    }

    public void Dispose() => Replace(null);
}
