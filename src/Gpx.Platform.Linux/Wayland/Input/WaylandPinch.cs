using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Input;

internal sealed class WaylandPinchState(IWaylandInputHost host)
{
    nint _surface;
    float _scale;
    internal void Begin(nint surface, Point position, Modifiers modifiers)
    {
        _surface = surface;
        _scale = 1;
        Dispatch(position, modifiers, 0, TouchPhase.Started);
    }
    internal void Update(float scale, Point position, Modifiers modifiers)
    {
        var delta = scale - _scale;
        _scale = scale;
        Dispatch(position, modifiers, delta, TouchPhase.Moved);
    }
    internal void End(Point position, Modifiers modifiers)
    {
        Dispatch(position, modifiers, 0, TouchPhase.Ended);
        _surface = 0;
    }
    void Dispatch(Point position, Modifiers modifiers, float delta, TouchPhase phase)
    {
        if (_surface != 0 && host.TryFindTarget(_surface) is { IsBlockedByModal: false } target)
            target.DispatchInput(new PinchEvent(position, delta, modifiers, phase));
    }
}

// libwayland retains these descriptors for the lifetime of every proxy created with them.
internal static unsafe class WaylandGesturesProtocol
{
    internal static readonly WlInterface* Manager, Pinch;
    static WaylandGesturesProtocol()
    {
        var begin = Message("begin", "uuou", 0, 0, (nint)WaylandInterfaces.WlSurface, 0);
        var end = Message("end", "uui", 0, 0, 0);
        var destroy = Message("destroy", "");
        var swipe = Interface("zwp_pointer_gesture_swipe_v1", [destroy], [begin, Message("update", "uff", 0, 0, 0), end]);
        Pinch = Interface("zwp_pointer_gesture_pinch_v1", [destroy], [begin, Message("update", "uffff", 0, 0, 0, 0, 0), end]);
        Manager = Interface("zwp_pointer_gestures_v1", [
            Message("get_swipe_gesture", "no", (nint)swipe, (nint)WaylandInterfaces.WlPointer),
            Message("get_pinch_gesture", "no", (nint)Pinch, (nint)WaylandInterfaces.WlPointer),
            Message("release", "2")], []);
    }

    static T* Copy<T>(ReadOnlySpan<T> items) where T : unmanaged
    {
        if (items.IsEmpty) return null;
        var ptr = (T*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WaylandGesturesProtocol), items.Length * sizeof(T));
        items.CopyTo(new Span<T>(ptr, items.Length));
        return ptr;
    }
    static byte* Name(string value) => Copy<byte>(Encoding.ASCII.GetBytes(value + "\0"));
    static WlMessage Message(string name, string signature, params nint[] types) =>
        new() { Name = Name(name), Signature = Name(signature), Types = (WlInterface**)Copy<nint>(types) };
    static WlInterface* Interface(string name, WlMessage[] methods, WlMessage[] events) =>
        Copy<WlInterface>([new() { Name = Name(name), Version = 2, MethodCount = methods.Length,
            Methods = Copy<WlMessage>(methods), EventCount = events.Length, Events = Copy<WlMessage>(events) }]);
}
