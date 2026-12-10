using System.Diagnostics;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Behaviour follows gpui_macos platform.rs @7c643f45; implementation is original.
public sealed unsafe partial class MacPlatform
{
    internal const string OpenTool = "/usr/bin/open";

    /// <summary>Called on a background thread; tests replace it to assert the exact call.</summary>
    internal Func<string, IReadOnlyList<string>, int> OpenWithSystemLauncher { get; set; } = RunProcess;
    internal Task? LastOpenWithSystem { get; private set; }
    /// <summary>Replaces the NSScreen list read by <see cref="Displays"/> (tests); null reads NSScreen.</summary>
    internal Func<IReadOnlyList<PlatformDisplay>>? DisplaysOverride { get; set; }

    // The "--" keeps a path that starts with '-' from being read as an option. A failure is logged, not thrown.
    void IPlatformBackend.OpenWithSystem(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var launcher = OpenWithSystemLauncher;
        string[] args = ["--", path];
        LastOpenWithSystem = Task.Run(() =>
        {
            try
            {
                int rc = launcher(OpenTool, args);
                if (rc != 0) Console.Error.WriteLine($"[gpx] open_with_system: '{OpenTool} -- {path}' exited with {rc}");
            }
            catch (Exception e) { Console.Error.WriteLine($"[gpx] open_with_system: could not run {OpenTool}: {e.Message}"); }
        });
    }

    internal static int RunProcess(string file, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"could not start {file}");
        p.WaitForExit();
        return p.ExitCode;
    }

    /// <summary>Posts NSApplicationDidChangeScreenParametersNotification in this process only.</summary>
    internal static void PostScreenParametersChangedForTesting() => N.gpx_debug_post_screen_parameters();
}
