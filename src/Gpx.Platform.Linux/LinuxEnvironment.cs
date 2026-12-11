// Environment facts for logs and results/linux/*.json, written with the shared JsonText (System.Text.Json escaping, AOT-safe).
using System.Runtime.InteropServices;

namespace Gpx.Platform.Linux;

/// <summary>Describes the process and host: OS, runtime, JIT vs Native AOT, display server variables.</summary>
public static class LinuxEnvironment
{
    /// <summary>"native-aot" in a Native AOT process, else "jit" (see <see cref="ProcessCompilation.IsNativeAot"/>).</summary>
    internal static string BuildKind => ProcessCompilation.IsNativeAot ? "native-aot" : "jit";

    static int s_wayland, s_x11;
    static string? s_lastBackend;

    internal static void Connected(string name, bool recordLast = true)
    {
        if (name == "linux-wayland") Interlocked.Increment(ref s_wayland);
        else Interlocked.Increment(ref s_x11);
        if (recordLast) Volatile.Write(ref s_lastBackend, name);
    }

    internal static void Disconnected(string name)
    {
        if (name == "linux-wayland") Interlocked.Decrement(ref s_wayland);
        else Interlocked.Decrement(ref s_x11);
    }

    static string ActiveBackend => (Volatile.Read(ref s_wayland) > 0, Volatile.Read(ref s_x11) > 0) switch
    {
        (true, true) => "linux-wayland,linux-x11",
        (true, false) => "linux-wayland",
        (false, true) => "linux-x11",
        _ => ""
    };

    static string OsPrettyName()
    {
        try
        {
            foreach (var l in File.ReadAllLines("/etc/os-release"))
                if (l.StartsWith("PRETTY_NAME=", StringComparison.Ordinal)) return l[12..].Trim('"');
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
        return RuntimeInformation.OSDescription;
    }

    /// <summary>One JSON object with the facts, then <paramref name="extra"/> (escaped by <see cref="JsonText"/>).</summary>
    public static string Json(IEnumerable<KeyValuePair<string, string>>? extra = null)
    {
        var f = new List<KeyValuePair<string, string?>>
        {
            new("os", OsPrettyName()),
            new("os_description", RuntimeInformation.OSDescription),
            new("arch", RuntimeInformation.OSArchitecture.ToString()),
            new("runtime", RuntimeInformation.FrameworkDescription),
            new("rid", RuntimeInformation.RuntimeIdentifier),
            new("build_kind", BuildKind),
            new("processors", Environment.ProcessorCount.ToString()),
            new("GPX_LINUX_BACKEND", Environment.GetEnvironmentVariable("GPX_LINUX_BACKEND") ?? "auto"),
            new("active_backend", ActiveBackend),
            new("last_connected_backend", Volatile.Read(ref s_lastBackend) ?? ""),
            new("DISPLAY", Environment.GetEnvironmentVariable("DISPLAY") ?? ""),
            new("WAYLAND_DISPLAY", Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? ""),
            new("XDG_SESSION_TYPE", Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? ""),
            new("GPX_RENDERER", Environment.GetEnvironmentVariable("GPX_RENDERER") ?? ""),
        };
        if (extra is not null) foreach (var (key, value) in extra) f.Add(new(key, value));
        return JsonText.Object(f);
    }
}
