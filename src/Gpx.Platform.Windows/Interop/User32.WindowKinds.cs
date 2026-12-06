// Lane W5: user32 entry points for WindowKind.Dialog ownership (modal owner disable/enable) and style read-back in tests.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[SupportedOSPlatform("windows")]
internal static unsafe partial class User32
{
    public const uint GW_OWNER = 4;
    [LibraryImport("user32.dll")] public static partial nint GetActiveWindow();
    [LibraryImport("user32.dll")] public static partial int EnableWindow(nint hwnd, int enable);
    [LibraryImport("user32.dll")] public static partial nint GetWindow(nint hwnd, uint cmd);
}
