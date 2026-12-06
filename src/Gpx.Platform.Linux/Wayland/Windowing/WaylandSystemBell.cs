using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Windowing;

[SupportedOSPlatform("linux")]
internal static unsafe class WaylandSystemBell
{
    // Stable for the lifetime of the assembly, just like generated protocol descriptors in a C client.
    static readonly WlInterface* Interface = Descriptor();
    static WlInterface* Descriptor()
    {
        var iface = (WlInterface*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WaylandSystemBell), sizeof(WlInterface));
        var methods = (WlMessage*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WaylandSystemBell), 2 * sizeof(WlMessage));
        var args = (WlInterface**)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WaylandSystemBell), sizeof(nint));
        *args = WaylandInterfaces.WlSurface;
        methods[0] = new() { Name = Text("destroy"u8), Signature = Text(""u8) };
        methods[1] = new() { Name = Text("ring"u8), Signature = Text("?o"u8), Types = args };
        *iface = new() { Name = Text("xdg_system_bell_v1"u8), Version = 1, Methods = methods, MethodCount = 2 };
        return iface;
    }

    static byte* Text(ReadOnlySpan<byte> utf8)
    {
        var p = (byte*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WaylandSystemBell), utf8.Length + 1);
        utf8.CopyTo(new Span<byte>(p, utf8.Length));
        p[utf8.Length] = 0;
        return p;
    }

    internal static void Ring(WaylandGlobals globals, nint surface)
    {
        foreach (var global in globals.Globals.Values)
        {
            if (global.Interface != "xdg_system_bell_v1") continue;
            var bell = globals.Bind(global.Name, Interface, global.AdvertisedVersion, 1);
            try { bell.MarshalVoid(1, [WlArgument.FromObject(surface)]); }
            finally { bell.MarshalDestroy(0); }
            return;
        }
    }
}
