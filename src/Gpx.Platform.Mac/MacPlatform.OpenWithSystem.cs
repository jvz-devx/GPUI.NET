using System.Diagnostics;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Lane M4: open_with_system and display-change reports on macOS. Behaviour follows gpui_macos platform.rs @7c643f45
// (open_with_system runs `open -- <path>` on the background executor and logs a failure; onScreenParametersChange calls
// on_displays_changed on a later main-queue turn). Implementation is original.
public sealed unsafe partial class MacPlatform
{
    /// <summary>The program open_with_system runs (LaunchServices' command-line front end).</summary>
    internal const string OpenTool = "/usr/bin/open";

    /// <summary>Runs a program and returns its exit code; called on a background thread. Tests replace it to assert the exact call
    /// without opening anything. Default <see cref="RunProcess"/>.</summary>
    internal Func<string, IReadOnlyList<string>, int> OpenWithSystemLauncher { get; set; } = RunProcess;
    /// <summary>The background launch started by the last OpenWithSystem call (tests wait on it).</summary>
    internal Task? LastOpenWithSystem { get; private set; }
    /// <summary>Replaces the NSScreen list read by <see cref="Displays"/> (tests: simulate a display change without touching a real
    /// display). Null reads NSScreen.</summary>
    internal Func<IReadOnlyList<PlatformDisplay>>? DisplaysOverride { get; set; }

    /// <summary>Opens the file or directory with its default application: `open -- path` on a background thread, path passed verbatim
    /// (the "--" keeps a path that starts with '-' from being read as an option). Returns at once; a failure is logged, not thrown.</summary>
    void IPlatform.OpenWithSystem(string path)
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

    /// <summary>Starts <paramref name="file"/> with the arguments as separate argv entries (no shell), inherits stdio, waits for it to
    /// exit and returns the exit code.</summary>
    internal static int RunProcess(string file, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"could not start {file}");
        p.WaitForExit();
        return p.ExitCode;
    }

    /// <summary>Called on the main thread, on a main-queue turn after NSApplicationDidChangeScreenParametersNotification (display
    /// connected, disconnected, rearranged or mode/refresh change). <see cref="Displays"/> already reflects the change.</summary>
    void IPlatform.OnDisplaysChanged(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _onDisplays.Add(callback);
    }

    /// <summary>Posts NSApplicationDidChangeScreenParametersNotification in this process only (tests). Changes no display setting.</summary>
    internal static void PostScreenParametersChangedForTesting() => N.gpx_debug_post_screen_parameters();
}
