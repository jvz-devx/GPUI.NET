using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Input;

internal sealed class WaylandDragSession(IWaylandInputHost host)
{
    internal void ForgetSurface(nint handle) { if (_surface == handle) Leave(); }

    internal long Generation { get; private set; }
    nint _surface;
    Point _position;
    bool _entered, _moved, _dropped;
    Action<bool>? _finish;

    internal long Start(nint surface, Point position, Action<bool> finish)
    {
        Leave();
        _surface = surface;
        _position = position;
        _finish = finish;
        return Generation;
    }

    IWaylandInputTarget? Target => host.TryFindTarget(_surface) is { IsBlockedByModal: false } target ? target : null;

    internal void Received(long generation, byte[]? bytes)
    {
        if (generation != Generation || _finish == null) return;
        var target = Target;
        var paths = bytes == null ? null : UriList.ParsePaths(Encoding.UTF8.GetString(bytes));
        if (target == null || paths is not { Count: > 0 }) { Leave(); return; }
        _entered = true;
        target.DispatchInput(new FileDropEvent(FileDropPhase.Entered, _position, new(paths)));
        if (generation != Generation) return;
        if (_moved) target.DispatchInput(new FileDropEvent(FileDropPhase.Pending, _position));
        if (generation == Generation && _dropped) Drop();
    }

    internal void Motion(Point position)
    {
        if (_finish == null || _dropped) return;
        _position = position;
        _moved = true;
        if (_entered) Target?.DispatchInput(new FileDropEvent(FileDropPhase.Pending, position));
    }

    internal void Drop()
    {
        _dropped = true;
        if (!_entered) return;
        var target = Target;
        var finish = Reset();
        try { target?.DispatchInput(new FileDropEvent(FileDropPhase.Submit, _position)); }
        finally { finish?.Invoke(target != null); }
    }

    internal void Leave()
    {
        var target = _entered ? Target : null;
        var finish = Reset();
        try { target?.DispatchInput(new FileDropEvent(FileDropPhase.Exited, _position)); }
        finally { finish?.Invoke(false); }
    }

    Action<bool>? Reset()
    {
        Generation++;
        _surface = 0;
        _entered = _dropped = _moved = false;
        var finish = _finish;
        _finish = null;
        return finish;
    }
}

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandDnd(WaylandConnection connection, IWaylandInputHost host)
{
    readonly WaylandDragSession _session = new(host);
    const string Mime = "text/uri-list";

    internal void Enter(uint serial, nint surface, Point position, WaylandOffer? offer)
    {
        if (offer == null) { Leave(); return; }
        bool accept = offer.Types.Contains(Mime) && host.TryFindTarget(surface) is { IsBlockedByModal: false };
        var proxy = offer.Proxy;
        fixed (byte* mime = accept ? new Utf8Z(Mime).Bytes : null)
            proxy.MarshalVoid(WlDataOfferOp.Accept, [FromUInt(serial), FromString(mime)]);
        if (!accept) { Leave(); offer.Dispose(); return; }
        if (proxy.Version >= 3) proxy.MarshalVoid(WlDataOfferOp.SetActions, [FromUInt(1), FromUInt(1)]);
        var cancel = new CancellationTokenSource();
        var cancellation = cancel.Token;
        long generation = _session.Start(surface, position, success =>
        {
            cancel.Cancel();
            cancel.Dispose();
            if (success && proxy.Version >= 3 && offer.Action == 1) proxy.MarshalVoid(WlDataOfferOp.Finish);
            offer.Dispose();
        });
        int fd = WaylandTransfer.Receive(connection, proxy, false, Mime);
        _ = Task.Run(() =>
        {
            var bytes = WaylandTransfer.ReadAndClose(fd, cancellation);
            if (!cancellation.IsCancellationRequested) host.PostToUi(() => _session.Received(generation, bytes));
        });
    }

    internal void ForgetSurface(nint handle) => _session.ForgetSurface(handle);
    internal void Leave() => _session.Leave();
    internal void Motion(Point position) => _session.Motion(position);
    internal void Drop() => _session.Drop();
}
