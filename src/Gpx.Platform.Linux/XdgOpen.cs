// Opening a path with the user's default application (lane L4). Upstream gpui_linux platform.rs open_with_system @7c643f45 runs
// `xdg-open <path>` on the background executor with the connection's graphical environment applied (DISPLAY etc.) and only logs a
// failure; it does not use the portal for this call. This is an original implementation of that behaviour: the command is built by
// StartInfo, run off the UI thread by Launch, and the launcher is a seam so tests assert the exact call without opening anything.
using System.ComponentModel;
using System.Diagnostics;

namespace Gpx.Platform.Linux;

/// <summary>xdg-open invocation for IPlatform.OpenWithSystem (portable: no Linux-only calls, so tests run on every OS).</summary>
internal static class XdgOpen
{
    /// <summary>The program upstream runs.</summary>
    public const string Program = "xdg-open";

    /// <summary>The process to start: xdg-open with the path as its only argument (no shell, no quoting), stdio inherited as upstream,
    /// and DISPLAY set to the X display this platform is connected to (upstream applies the connection's graphical environment).</summary>
    public static ProcessStartInfo StartInfo(string path, string? x11Display, string? waylandDisplay = null, string? activationToken = null)
    {
        var psi = new ProcessStartInfo(Program) { UseShellExecute = false };
        psi.ArgumentList.Add(path);
        if (!string.IsNullOrEmpty(x11Display)) psi.Environment["DISPLAY"] = x11Display;
        if (waylandDisplay != null)
        {
            psi.Environment.Remove("WAYLAND_SOCKET");
            psi.Environment.Remove("XDG_ACTIVATION_TOKEN");
            if (waylandDisplay.Length > 0) psi.Environment["WAYLAND_DISPLAY"] = waylandDisplay;
            if (activationToken != null) psi.Environment["XDG_ACTIVATION_TOKEN"] = activationToken;
        }
        return psi;
    }

    /// <summary>Runs launcher with StartInfo(path, x11Display) on a thread-pool thread (upstream: background executor; the UI thread never
    /// waits for xdg-open). The task gives the exit code, or null when the program could not run; exceptions are logged, never thrown.</summary>
    public static Task<int?> Launch(string path, string? x11Display, Func<ProcessStartInfo, int?> launcher, string? waylandDisplay = null, string? activationToken = null)
    {
        var psi = StartInfo(path, x11Display, waylandDisplay, activationToken);
        return Task.Run(() =>
        {
            try { return launcher(psi); }
            catch (Exception e) { Log("invoking " + psi.FileName + ": " + e); return (int?)null; }
        });
    }

    /// <summary>The real launcher: starts the process, waits for it to exit (on the calling background thread) and returns its exit code;
    /// a missing program gives null with a log line, as upstream logs "invoking xdg-open" and carries on.</summary>
    public static int? Run(ProcessStartInfo psi)
    {
        try
        {
            using var p = Process.Start(psi);
            if (p is null) { Log("invoking " + psi.FileName + ": no process started"); return null; }
            p.WaitForExit();
            if (p.ExitCode != 0) Log(psi.FileName + " exited " + p.ExitCode);
            return p.ExitCode;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            Log("invoking " + psi.FileName + ": " + e.Message);
            return null;
        }
    }

    static void Log(string message) => Console.Error.WriteLine("[gpx-linux] OpenWithSystem: " + message);
}
