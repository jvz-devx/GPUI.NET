using System.Text;

namespace Gpx.Platform.Linux;

internal static class X11WindowHints
{
    internal const nint WM_CLASS = 67;

    // Both the instance and class fields use the application's ID.
    internal static byte[]? WmClass(string? appId) =>
        string.IsNullOrEmpty(appId) ? null : Encoding.UTF8.GetBytes($"{appId}\0{appId}\0");

    // Xlib expects native long slots for format 32. Only the decorations field is flagged.
    internal static nuint[] Motif(WindowDecorations decorations) =>
        [2, 0, decorations == WindowDecorations.Client ? (nuint)0 : 1, 0, 0];
}
