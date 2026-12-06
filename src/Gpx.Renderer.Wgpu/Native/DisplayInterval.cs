using System.Runtime.InteropServices;

namespace Gpx.Renderer.Wgpu.Native;

/// <summary>
/// Nominal refresh interval of the display a CAMetalLayer is on (macOS), for the GPX_FRAME <c>interval_ns</c> field that the bench
/// driver uses to count dropped frames. Reads <c>layer.delegate.window.screen.maximumFramesPerSecond</c> (the layer's view is its
/// delegate for AppKit backing layers), falling back to <c>NSScreen.mainScreen</c>. Plain objc_msgSend calls, no ObjC bridge.
/// Returns 0 on other platforms or when anything is missing.
/// </summary>
internal static unsafe partial class DisplayInterval
{
    const string ObjC = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(ObjC, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)] private static partial nint GetClass(string name);
    [LibraryImport(ObjC, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)] private static partial nint Sel(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint self, nint sel);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial long SendLong(nint self, nint sel);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial byte SendBool(nint self, nint sel, nint arg);

    static bool Responds(nint obj, string selector) => obj != 0 && SendBool(obj, Sel("respondsToSelector:"), Sel(selector)) != 0;

    public static ulong ForMetalLayer(PlatformSurface surface)
    {
        if (!OperatingSystem.IsMacOS() || surface.Kind != SurfaceKind.MetalLayer || surface.Handle0 == 0) return 0;
        try
        {
            nint screen = 0;
            nint del = Responds(surface.Handle0, "delegate") ? Send(surface.Handle0, Sel("delegate")) : 0;
            if (Responds(del, "window"))
            {
                nint window = Send(del, Sel("window"));
                if (Responds(window, "screen")) screen = Send(window, Sel("screen"));
            }
            if (screen == 0) screen = Send(GetClass("NSScreen"), Sel("mainScreen"));
            if (!Responds(screen, "maximumFramesPerSecond")) return 0;
            long fps = SendLong(screen, Sel("maximumFramesPerSecond"));
            return fps > 0 ? (ulong)Math.Round(1e9 / fps) : 0;
        }
        catch (Exception) { return 0; }
    }
}
