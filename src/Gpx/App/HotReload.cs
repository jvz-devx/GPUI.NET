// dotnet watch / Hot Reload hook: after a metadata update every window of every live app redraws (dev loop).
using System.Reflection.Metadata;

[assembly: MetadataUpdateHandler(typeof(Gpx.HotReload))]

namespace Gpx;

/// <summary>Hot Reload integration: refreshes all windows after code changes are applied (dotnet watch).</summary>
public static class HotReload
{
    static readonly List<WeakReference<AppCore>> Apps = new();
    static readonly Lock Gate = new();

    /// <summary>Raised on the main thread after windows were refreshed for an update.</summary>
    public static event Action<Type[]?>? Updated;

    internal static void Register(AppCore core) { lock (Gate) Apps.Add(new(core)); }
    internal static void Unregister(AppCore core) { lock (Gate) Apps.RemoveAll(w => !w.TryGetTarget(out var c) || c == core); }

    /// <summary>Called by the runtime (MetadataUpdateHandler).</summary>
    public static void ClearCache(Type[]? updatedTypes) { }

    /// <summary>Called by the runtime (MetadataUpdateHandler): redraws every window.</summary>
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        // Trace line for the dev-loop benchmark (internal design notes): stderr, one line, same clock as Stopwatch.
        try
        {
            var types = updatedTypes is null ? "" : string.Join(",", updatedTypes.Select(t => "\"" + (t.FullName ?? t.Name).Replace("\"", "") + "\""));
            Console.Error.WriteLine($"GPX_HOT_RELOAD {{\"uptime_ns\":{System.Diagnostics.Stopwatch.GetTimestamp()},\"types\":[{types}]}}");
        }
        catch { }
        List<AppCore> cores = new();
        lock (Gate) foreach (var w in Apps) if (w.TryGetTarget(out var c)) cores.Add(c);
        foreach (var c in cores)
            c.Platform.Dispatcher.DispatchOnMainThread(() =>
            {
                if (c.ShutDown) return;
                c.Batch(() => { foreach (var win in c.Windows.ToArray()) win.RefreshForHotReload(); });
                Updated?.Invoke(updatedTypes);
            });
    }
}
