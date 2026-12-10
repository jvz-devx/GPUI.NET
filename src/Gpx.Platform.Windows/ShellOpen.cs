// open_with_system (upstream gpui_windows platform.rs): an empty path does nothing; otherwise ShellExecuteW(no owner, "open", path,
// SW_SHOWDEFAULT) runs off the UI thread and a result <= 32 is reported, never thrown. The thread is STA because ShellExecute may load
// shell extensions. The launcher is a seam, so tests never open anything.
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

internal readonly record struct ShellExecuteRequest(nint Owner, string Verb, string File, string? Parameters, string? Directory, int ShowCommand);

internal static class ShellOpen
{
    internal const int SW_SHOWDEFAULT = 10;
    internal const string ThreadName = "gpx-open-with-system";

    internal static ShellExecuteRequest RequestFor(string path) => new(0, "open", path, null, null, SW_SHOWDEFAULT);

    internal static string? ErrorFor(ShellExecuteRequest request, nint result) =>
        result > 32 ? null : $"ShellExecuteW({request.Verb}, {request.File}) failed with code {result}";

    // Runs launch on a new background thread, then completed there with the error (null on success). False for an empty path.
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

    [SupportedOSPlatform("windows")]
    internal static unsafe nint Execute(ShellExecuteRequest r)
    {
        fixed (char* verb = r.Verb) fixed (char* file = r.File) fixed (char* parameters = r.Parameters) fixed (char* dir = r.Directory)
            return Shell32.ShellExecuteW(r.Owner, verb, file, parameters, dir, r.ShowCommand);
    }
}
