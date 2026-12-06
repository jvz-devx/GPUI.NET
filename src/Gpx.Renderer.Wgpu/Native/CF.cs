using System.Runtime.InteropServices;

namespace Gpx.Renderer.Wgpu.Native;

/// <summary>CoreFoundation run-loop timer calls (macOS only), used to present a skipped frame later on the main run loop.</summary>
internal static unsafe partial class CF
{
    const string Lib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [StructLayout(LayoutKind.Sequential)]
    public struct CFRunLoopTimerContext { public nint Version; public nint Info; public nint Retain; public nint Release; public nint CopyDescription; }

    [LibraryImport(Lib)] public static partial nint CFRunLoopGetMain();
    [LibraryImport(Lib)] public static partial double CFAbsoluteTimeGetCurrent();
    [LibraryImport(Lib)]
    public static partial nint CFRunLoopTimerCreate(nint allocator, double fireDate, double interval, nuint flags, nint order,
        delegate* unmanaged[Cdecl]<nint, nint, void> callout, CFRunLoopTimerContext* context);
    [LibraryImport(Lib)] public static partial void CFRunLoopAddTimer(nint runLoop, nint timer, nint mode);
    [LibraryImport(Lib)] public static partial void CFRunLoopTimerSetNextFireDate(nint timer, double fireDate);
    [LibraryImport(Lib)] public static partial void CFRunLoopTimerInvalidate(nint timer);
    [LibraryImport(Lib)] public static partial void CFRelease(nint cf);

    static nint s_commonModes;
    /// <summary>kCFRunLoopCommonModes (an exported CFStringRef), so the timer also fires during live resize and menu tracking.</summary>
    public static nint CommonModes
    {
        get
        {
            if (s_commonModes != 0) return s_commonModes;
            var lib = NativeLibrary.Load(Lib);
            s_commonModes = *(nint*)NativeLibrary.GetExport(lib, "kCFRunLoopCommonModes");
            return s_commonModes;
        }
    }
}
