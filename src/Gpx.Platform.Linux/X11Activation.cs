using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

internal static unsafe class X11Activation
{
    internal static uint CorePressTime(ref XEvent ev) =>
        !ev.SendEvent && ev.Type is XEvent.KeyPress or XEvent.ButtonPress ? ev.U32(XOff.Key_time) : 0;

    internal static uint DevicePressTime(int type, byte* data) =>
        type == XEvent.DeviceButtonPress && *(int*)(data + XOff.Any_send_event) == 0 ? *(uint*)(data + XOff.XIDev_time) : 0;

    internal static XEvent Request(nint target, nint atom, uint lastPress, nint activeWindow) =>
        XEvent.ClientMessage(target, atom, 1, (nint)lastPress, activeWindow, 0);
}
