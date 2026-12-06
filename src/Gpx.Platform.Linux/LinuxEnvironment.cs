// Environment facts for logs and results/linux/*.json (agent L). Hand-written JSON (no reflection serializer, AOT-safe).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Gpx.Platform.Linux;

/// <summary>Describes the process and host: OS, runtime, JIT vs Native AOT, display server variables.</summary>
public static class LinuxEnvironment
{
    /// <summary>"native-aot" when dynamic code is unsupported (Native AOT), else "jit".</summary>
    public static string BuildKind => RuntimeFeature.IsDynamicCodeSupported ? "jit" : "native-aot";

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

    /// <summary>One JSON object with the facts (strings escaped).</summary>
    public static string Json(IEnumerable<KeyValuePair<string, string>>? extra = null)
    {
        var f = new List<KeyValuePair<string, string>>
        {
            new("os", OsPrettyName()),
            new("os_description", RuntimeInformation.OSDescription),
            new("arch", RuntimeInformation.OSArchitecture.ToString()),
            new("runtime", RuntimeInformation.FrameworkDescription),
            new("rid", RuntimeInformation.RuntimeIdentifier),
            new("build_kind", BuildKind),
            new("processors", Environment.ProcessorCount.ToString()),
            new("DISPLAY", Environment.GetEnvironmentVariable("DISPLAY") ?? ""),
            new("WAYLAND_DISPLAY", Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? ""),
            new("XDG_SESSION_TYPE", Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? ""),
            new("GPX_RENDERER", Environment.GetEnvironmentVariable("GPX_RENDERER") ?? ""),
        };
        if (extra is not null) f.AddRange(extra);
        var sb = new StringBuilder("{");
        for (int i = 0; i < f.Count; i++) { if (i > 0) sb.Append(','); sb.Append(Q(f[i].Key)).Append(':').Append(Q(f[i].Value)); }
        return sb.Append('}').ToString();
    }

    /// <summary>JSON string literal.</summary>
    public static string Q(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default: if (c < 0x20) sb.Append($"\\u{(int)c:x4}"); else sb.Append(c); break;
            }
        }
        return sb.Append('"').ToString();
    }
}
