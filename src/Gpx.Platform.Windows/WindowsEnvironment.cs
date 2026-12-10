// Facts about the process environment that decide what can be tested (for results/windows/*.json).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

/// <summary>Facts about the process environment that decide what can be tested (execution mode, session kind, window station), written
/// into results/windows/*.json as evidence.</summary>
public static unsafe class WindowsEnvironment
{
    /// <summary>"aot" (Native AOT, no JIT), "jit-selfcontained" (runtime files next to the app, e.g. a win-x64 self-contained
    /// publish) or "jit-framework" (shared runtime from DOTNET_ROOT).</summary>
    internal static string ExecutionMode
    {
        get
        {
            if (!RuntimeFeature.IsDynamicCodeSupported) return "aot";
            // A self-contained publish carries the runtime (System.Private.CoreLib.dll) next to the app.
            return File.Exists(Path.Combine(AppContext.BaseDirectory, "System.Private.CoreLib.dll")) ? "jit-selfcontained" : "jit-framework";
        }
    }

    /// <summary>Remote Desktop Services session id of this process (0 for services).</summary>
    [SupportedOSPlatform("windows")]
    internal static uint SessionId { get { uint s = 0; Kernel32.ProcessIdToSessionId((uint)Environment.ProcessId, &s); return s; } }

    /// <summary>Session id attached to the physical console; equals <see cref="SessionId"/> when this process runs on the visible desktop.</summary>
    [SupportedOSPlatform("windows")]
    internal static uint ActiveConsoleSessionId => Kernel32.WTSGetActiveConsoleSessionId();

    /// <summary>True when this process's window station is visible (an interactive desktop a user can see). OpenSSH sessions
    /// run on a non-visible window station: windows can be created and driven with messages, but nobody sees them and DWM
    /// does not compose them to a display.</summary>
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

    /// <summary>"interactive-console" | "ssh" | "service-or-other", from the session and window-station facts.</summary>
    [SupportedOSPlatform("windows")]
    internal static string SessionKind =>
        WindowStationVisible && SessionId == ActiveConsoleSessionId ? "interactive-console"
        : Environment.GetEnvironmentVariable("SSH_CONNECTION") is { Length: > 0 } ? "ssh" : "service-or-other";

    /// <summary>The environment facts as one JSON object: OS, .NET runtime and RID, execution mode ("aot", "jit-selfcontained" or
    /// "jit-framework"), processor count and, on Windows, session and window-station facts (session kind "interactive-console", "ssh" or
    /// "service-or-other"), followed by <paramref name="extra"/> (for example <see cref="WindowsPlatform.DesktopFacts"/>). Built by hand
    /// (no reflection serialization).</summary>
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
        if (extra is not null)
            foreach (var (key, value) in extra) P(key, value);
        P("utc", DateTime.UtcNow.ToString("O"), last: true);
        return sb.Append('}').ToString();
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");
}
