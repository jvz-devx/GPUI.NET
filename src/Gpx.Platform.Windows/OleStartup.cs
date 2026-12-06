// OLE start-up on the UI thread (lane W2). Upstream (crates/gpui_windows/src/platform.rs) calls OleInitialize on the thread that
// creates the platform and fails if it cannot; a Rust thread has no COM apartment yet, so that succeeds there. A .NET Main thread
// is MTA unless Main carries [STAThread], so OleInitialize returns RPC_E_CHANGED_MODE and OLE drag and drop is unavailable.
// Gpx keeps the platform on the caller's thread (as upstream) and falls back to WM_DROPFILES with a message naming the fix.
namespace Gpx.Platform.Windows;

/// <summary>Turns the OleInitialize result of the UI thread into the drag-and-drop mode text (pure; portable tests).</summary>
internal static class OleStartup
{
    /// <summary>RPC_E_CHANGED_MODE: the thread already joined the multithreaded apartment.</summary>
    public const int RpcEChangedMode = unchecked((int)0x80010106);

    /// <summary>What an app must do so the UI thread is STA.</summary>
    public const string Fix = "mark Main [STAThread] (or create the platform on a thread started with Thread.SetApartmentState(ApartmentState.STA))";

    /// <summary>"ole" when OleInitialize succeeded (S_OK or S_FALSE); otherwise "wm-dropfiles (...)" with the HRESULT and, for an MTA
    /// thread, the fix.</summary>
    public static string DragDropMode(int oleInitializeResult) =>
        oleInitializeResult >= 0 ? "ole"
        : oleInitializeResult == RpcEChangedMode ? $"wm-dropfiles (OleInitialize 0x{oleInitializeResult:X8}: the UI thread is not STA; {Fix})"
        : $"wm-dropfiles (OleInitialize 0x{oleInitializeResult:X8})";
}
