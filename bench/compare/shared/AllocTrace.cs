// CMP_ALLOCTRACE=1 in a JIT build (-p:PublishAot=false; Native AOT has no runtime EventSource): samples the runtime's
// GCAllocationTick events (one per ~100 KB allocated) by type during the workload and prints CMP_ALLOC at the end. Used to find
// where a framework allocates; never part of a measured run, because the listener itself costs CPU.
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Text;

namespace Compare;

public sealed class AllocTrace : EventListener
{
    static AllocTrace? s_trace;
    readonly object _lock = new();
    readonly Dictionary<string, (long Bytes, int Ticks)> _types = new();
    volatile bool _on;

    public static void Start()
    {
        if (Environment.GetEnvironmentVariable("CMP_ALLOCTRACE") != "1") return;
        s_trace ??= new AllocTrace();
        s_trace._on = true;
    }

    public static void Report()
    {
        var t = s_trace;
        if (t is null) return;
        t._on = false;
        lock (t._lock)
        {
            long total = t._types.Values.Sum(v => v.Bytes);
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"\"sampled_bytes\":{total},\"types\":[");
            sb.Append(string.Join(",", t._types.OrderByDescending(k => k.Value.Bytes).Take(30)
                .Select(k => string.Create(CultureInfo.InvariantCulture, $"{{\"type\":\"{k.Key.Replace("\"", "'")}\",\"bytes\":{k.Value.Bytes},\"ticks\":{k.Value.Ticks}}}"))));
            sb.Append(']');
            Bench.Mark("ALLOC", sb.ToString());
        }
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (!_on || e.Payload is null || e.PayloadNames is null) return;
        if (e.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true) return;
        var names = e.PayloadNames;
        object? P(string n) { int i = names.IndexOf(n); return i >= 0 ? e.Payload[i] : null; }
        long bytes = Convert.ToInt64(P("AllocationAmount64") ?? P("AllocationAmount") ?? 0L, CultureInfo.InvariantCulture);
        string k = P("TypeName") as string ?? "?";
        lock (_lock) { var v = _types.GetValueOrDefault(k); _types[k] = (v.Bytes + bytes, v.Ticks + 1); }
    }
}
