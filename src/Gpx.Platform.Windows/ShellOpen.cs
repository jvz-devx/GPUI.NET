// open_with_system on Windows (lane W4; GPUI Platform::open_with_system, gpui_windows/src/platform.rs at the pinned zed revision:
// an empty path does nothing; otherwise ShellExecuteW(no owner, "open", path, no parameters, no directory, SW_SHOWDEFAULT) runs on a
// background thread and a failure (return value <= 32) is logged, never thrown). Own implementation. Differences in mechanism: the call
// runs on a short-lived STA thread rather than a thread-pool worker (ShellExecute may load shell extensions, which Microsoft documents
// as needing an initialized single-threaded apartment); the result is also kept in WindowsPlatform.LastShellError on the UI thread.
// The launcher is a seam: tests pass a recording launcher, so nothing is ever opened on a test machine.
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

/// <summary>The exact ShellExecuteW arguments of one open request.</summary>
/// <param name="Owner">Owner HWND (0 = none, as upstream).</param>
/// <param name="Verb">The verb ("open").</param>
/// <param name="File">The path, passed through unchanged.</param>
/// <param name="Parameters">Command-line parameters (null).</param>
/// <param name="Directory">Working directory (null).</param>
/// <param name="ShowCommand">SW_* value (SW_SHOWDEFAULT = 10, as upstream).</param>
internal readonly record struct ShellExecuteRequest(nint Owner, string Verb, string File, string? Parameters, string? Directory, int ShowCommand);

/// <summary>Starts open_with_system requests off the UI thread. Portable: only <see cref="Execute"/> calls Win32.</summary>
internal static class ShellOpen
{
    internal const int SW_SHOWDEFAULT = 10;
    internal const string ThreadName = "gpx-open-with-system";

    /// <summary>The request upstream makes for <paramref name="path"/>.</summary>
    internal static ShellExecuteRequest RequestFor(string path) => new(0, "open", path, null, null, SW_SHOWDEFAULT);

    /// <summary>Error text for a ShellExecuteW return value (null when it is a success, i.e. > 32).</summary>
    internal static string? ErrorFor(ShellExecuteRequest request, nint result) =>
        result > 32 ? null : $"ShellExecuteW({request.Verb}, {request.File}) failed with code {result}";

    /// <summary>Runs <paramref name="launch"/> for <paramref name="path"/> on a new background thread (STA on Windows) and then calls
    /// <paramref name="completed"/> on that thread with the error text (null on success). An empty path starts nothing and returns
    /// false, as upstream. An exception from the launcher is reported as the error, never rethrown.</summary>
    internal static bool Start(string path, Func<ShellExecuteRequest, nint> launch, Action<ShellExecuteRequest, string?> completed)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var request = RequestFor(path);
        var thread = new Thread(() =>
        {
            string? error;
            try { error = ErrorFor(request, launch(request)); }
            catch (Exception e) { error = $"ShellExecuteW({request.Verb}, {request.File}) threw {e.GetType().Name}: {e.Message}"; }
            try { completed(request, error); }
            catch (Exception e) { try { Console.Error.WriteLine("[gpx-windows] open_with_system completion: " + e); } catch { } }
        }) { IsBackground = true, Name = ThreadName };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return true;
    }

    /// <summary>The real call: ShellExecuteW with the request's arguments.</summary>
    [SupportedOSPlatform("windows")]
    internal static unsafe nint Execute(ShellExecuteRequest r)
    {
        fixed (char* verb = r.Verb) fixed (char* file = r.File) fixed (char* parameters = r.Parameters) fixed (char* dir = r.Directory)
            return Shell32.ShellExecuteW(r.Owner, verb, file, parameters, dir, r.ShowCommand);
    }
}
