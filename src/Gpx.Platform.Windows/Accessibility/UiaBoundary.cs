// HRESULT policy and fault log of the UIA COM boundary (UiaCom, UiaTextRange). A managed exception that leaves an
// [UnmanagedCallersOnly] method kills the process, so every entry point catches and reports here (tests read the counters).
using System.Runtime.Versioning;
using static Gpx.Platform.Windows.Interop.UiaIds;

namespace Gpx.Platform.Windows.Accessibility;

/// <summary>One COM vtable slot of the accessibility bridge: interface name, slot index, the managed method behind it.</summary>
internal readonly record struct UiaEntryPoint(string Interface, int InterfaceIndex, int Slot, string Method, Type Owner);

[SupportedOSPlatform("windows")]
internal static class UiaBoundary
{
    internal const int S_OK = 0, E_POINTER = unchecked((int)0x80004003), E_FAIL = unchecked((int)0x80004005),
        E_INVALIDARG = unchecked((int)0x80070057), E_OUTOFMEMORY = unchecked((int)0x8007000E);

    static long s_faults, s_rejected;
    static readonly object s_gate = new();
    static readonly Queue<string> s_recent = new();
    static readonly HashSet<string> s_logged = [];
    const int Keep = 64, LogLimit = 10; // Recent entries kept; stderr lines per process (counters keep counting after that)

    public static long Faults => Interlocked.Read(ref s_faults);
    /// <summary>Calls rejected before running any provider code (null out-pointer or null interface pointer).</summary>
    public static long Rejected => Interlocked.Read(ref s_rejected);
    public static IReadOnlyList<string> Recent { get { lock (s_gate) return [.. s_recent]; } }
    public static IReadOnlyList<UiaEntryPoint> EntryPoints => [.. UiaCom.EntryPoints, .. UiaTextRange.EntryPoints];

    /// <summary>A removed element answers UIA_E_ELEMENTNOTAVAILABLE (what clients expect); bad arguments E_INVALIDARG; else E_FAIL.</summary>
    internal static int HResultFor(Exception ex, bool elementGone) => elementGone ? UIA_E_ELEMENTNOTAVAILABLE : ex switch
    {
        ArgumentException => E_INVALIDARG,
        OutOfMemoryException or InsufficientExecutionStackException => E_OUTOFMEMORY,
        _ => E_FAIL,
    };

    internal static int Fault(string entry, Exception ex, bool elementGone)
    {
        int hr = HResultFor(ex, elementGone);
        Interlocked.Increment(ref s_faults);
        Record($"fault {entry}: {ex.GetType().Name}: {Short(ex.Message)} -> 0x{hr:X8}", entry);
        return hr;
    }

    internal static int Reject(string entry, int hr = E_INVALIDARG)
    {
        Interlocked.Increment(ref s_rejected);
        Record($"reject {entry}: null pointer argument -> 0x{hr:X8}", null);
        return hr;
    }

    /// <summary>A fault outside a vtable call (tree-change events, WM_GETOBJECT): recorded, never rethrown.</summary>
    internal static void Swallow(string where, Exception ex) => Fault(where, ex, elementGone: false);

    static string Short(string message)
    {
        int nl = message.IndexOfAny(['\r', '\n']);
        var s = nl >= 0 ? message[..nl] : message;
        return s.Length > 160 ? s[..160] + "…" : s;
    }

    static void Record(string line, string? logOnceKey)
    {
        try
        {
            bool log;
            lock (s_gate)
            {
                s_recent.Enqueue(line);
                while (s_recent.Count > Keep) s_recent.Dequeue();
                log = logOnceKey is not null && s_logged.Count < LogLimit && s_logged.Add(logOnceKey);
            }
            if (log) Console.Error.WriteLine("[gpx] uia: " + line);
        }
        catch (Exception) { } // diagnostics must never turn a handled fault into an escaping one
    }
}
