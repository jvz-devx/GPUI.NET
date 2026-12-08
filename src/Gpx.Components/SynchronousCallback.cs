namespace Gpx.Components;

internal static class SynchronousCallback
{
    internal const string UseSpawn = "This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. "
        + "If this lambda always throws, cast it to the matching Action<...> delegate.";
}
