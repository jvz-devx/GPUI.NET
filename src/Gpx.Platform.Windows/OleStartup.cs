// Upstream calls OleInitialize on the thread that creates the platform. A .NET Main is MTA unless it carries [STAThread], so
// OleInitialize returns RPC_E_CHANGED_MODE: Gpx keeps the platform on that thread and falls back to WM_DROPFILES, naming the fix.
namespace Gpx.Platform.Windows;

internal static class OleStartup
{
    public const int RpcEChangedMode = unchecked((int)0x80010106);
    public const string Fix = "mark Main [STAThread] (or create the platform on a thread started with Thread.SetApartmentState(ApartmentState.STA))";

    public static string DragDropMode(int oleInitializeResult) =>
        oleInitializeResult >= 0 ? "ole"
        : oleInitializeResult == RpcEChangedMode ? $"wm-dropfiles (OleInitialize 0x{oleInitializeResult:X8}: the UI thread is not STA; {Fix})"
        : $"wm-dropfiles (OleInitialize 0x{oleInitializeResult:X8})";
}
