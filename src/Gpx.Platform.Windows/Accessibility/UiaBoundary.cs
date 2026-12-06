// Diagnostics and HRESULT policy for the UI Automation COM boundary (UiaCom, UiaTextRange). Every [UnmanagedCallersOnly] entry point
// catches managed exceptions itself: a managed exception that leaves an UnmanagedCallersOnly method kills the process (Native AOT
// always; JIT when the caller is native code such as UIAutomationCore). The guards report what they caught here, so tests and the
// DevTools/diagnostics layer can see faults that clients only saw as an HRESULT.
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
    const int Keep = 64;

    /// <summary>Managed exceptions caught at the boundary since process start (each one became a failure HRESULT).</summary>
    public static long Faults => Interlocked.Read(ref s_faults);
    /// <summary>Calls rejected before running any provider code (null out-pointer or null interface pointer).</summary>
    public static long Rejected => Interlocked.Read(ref s_rejected);
    /// <summary>The most recent faults and rejections, oldest first: "fault &lt;entry&gt;: &lt;exception type&gt;: &lt;message&gt; -&gt; 0x&lt;hr&gt;".</summary>
    public static IReadOnlyList<string> Recent { get { lock (s_gate) return [.. s_recent]; } }

    /// <summary>Every vtable slot of every provider object (UiaCom interfaces, then ITextRangeProvider).</summary>
    public static IReadOnlyList<UiaEntryPoint> EntryPoints => [.. UiaCom.EntryPoints, .. UiaTextRange.EntryPoints];

    /// <summary>HRESULT for an exception caught at the boundary. A provider whose element went away while it ran answers
    /// UIA_E_ELEMENTNOTAVAILABLE (what UIA clients expect for a removed element); bad arguments E_INVALIDARG; else E_FAIL.</summary>
    internal static int HResultFor(Exception ex, bool elementGone) => elementGone ? UIA_E_ELEMENTNOTAVAILABLE : ex switch
    {
        ArgumentException => E_INVALIDARG,
        OutOfMemoryException or InsufficientExecutionStackException => E_OUTOFMEMORY,
        _ => E_FAIL,
    };

    /// <summary>Records a caught exception and returns the HRESULT to hand to the client. Never throws.</summary>
    internal static int Fault(string entry, Exception ex, bool elementGone)
    {
        int hr = HResultFor(ex, elementGone);
        Interlocked.Increment(ref s_faults);
        Record($"fault {entry}: {ex.GetType().Name}: {Short(ex.Message)} -> 0x{hr:X8}", entry);
        return hr;
    }

    /// <summary>Records a call rejected for a null pointer argument; returns E_INVALIDARG (E_POINTER for QueryInterface's ppv).</summary>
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

    const int LogLimit = 10; // stderr lines per process; the counters and Recent keep counting after that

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
