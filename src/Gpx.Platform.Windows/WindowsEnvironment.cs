using System.Runtime;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

/// <summary>Facts about the process environment (execution mode, session kind, window station), written into test evidence.</summary>
public static unsafe class WindowsEnvironment
{
    // "aot", "jit-selfcontained" (System.Private.CoreLib.dll next to the app) or "jit-framework". A Native AOT process has JIT-compiled
    // no method; RuntimeFeature.IsDynamicCodeSupported cannot tell, because PublishAot=true turns it off in the JIT build too.
    internal static string ExecutionMode => JitInfo.GetCompiledMethodCount() == 0 ? "aot"
        : File.Exists(Path.Combine(AppContext.BaseDirectory, "System.Private.CoreLib.dll")) ? "jit-selfcontained" : "jit-framework";

    [SupportedOSPlatform("windows")]
    internal static uint SessionId { get { uint s = 0; Kernel32.ProcessIdToSessionId((uint)Environment.ProcessId, &s); return s; } }

    [SupportedOSPlatform("windows")]
    internal static uint ActiveConsoleSessionId => Kernel32.WTSGetActiveConsoleSessionId();

    // False on OpenSSH and service window stations: windows still work with messages, but nothing reaches a display.
    [SupportedOSPlatform("windows")]
    internal static bool WindowStationVisible
    {
        get
        {
            USEROBJECTFLAGS f; uint needed;
            nint ws = User32.GetProcessWindowStation();
            return ws != 0 && User32.GetUserObjectInformationW(ws, 1 /* UOI_FLAGS */, &f, (uint)sizeof(USEROBJECTFLAGS), &needed) != 0 && (f.dwFlags & 1) != 0;
        }
    }

    [SupportedOSPlatform("windows")]
    internal static string SessionKind =>
        WindowStationVisible && SessionId == ActiveConsoleSessionId ? "interactive-console"
        : Environment.GetEnvironmentVariable("SSH_CONNECTION") is { Length: > 0 } ? "ssh" : "service-or-other";

    /// <summary>The environment facts as one JSON object (OS, runtime, RID, execution mode, processors and, on Windows, session and
    /// window-station facts), followed by <paramref name="extra"/>, e.g. <see cref="WindowsPlatform.DesktopFacts"/>.</summary>
    public static string Json(IEnumerable<KeyValuePair<string, string>>? extra = null)
    {
        var sb = new System.Text.StringBuilder("{");
        void P(string k, string? v, bool last = false) => sb.Append('"').Append(k).Append("\":").Append(v is null ? "null" : "\"" + Esc(v) + "\"").Append(last ? "" : ",");
        P("os", RuntimeInformation.OSDescription);
        P("os_version", Environment.OSVersion.VersionString);
        P("machine", Environment.MachineName);
        P("arch", RuntimeInformation.ProcessArchitecture.ToString());
        P("dotnet", RuntimeInformation.FrameworkDescription);
        P("rid", RuntimeInformation.RuntimeIdentifier);
        P("mode", ExecutionMode);
        P("execution_mode", ExecutionMode);
        P("processors", Environment.ProcessorCount.ToString());
        if (OperatingSystem.IsWindows())
        {
            P("session_id", SessionId.ToString());
            P("console_session_id", ActiveConsoleSessionId.ToString());
            P("window_station_visible", WindowStationVisible ? "true" : "false");
            P("session", SessionKind);
        }
        if (extra is not null) foreach (var (key, value) in extra) P(key, value);
        P("utc", DateTime.UtcNow.ToString("O"), last: true);
        return sb.Append('}').ToString();
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");
}
