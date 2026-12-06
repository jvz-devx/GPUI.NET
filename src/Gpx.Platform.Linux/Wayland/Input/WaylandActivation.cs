using System.Runtime.Versioning;
using System.Runtime.InteropServices;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Input;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandActivation(WaylandConnection connection, WaylandSeat input, IWaylandInputHost host, string appId) : IDisposable
{
    readonly Dictionary<WaylandProxy, Action<string?>> _requests = [];
    string? _startup = TakeEnvironmentToken();
    bool _disposed;

    static readonly Lock StartupLock = new();
    [LibraryImport("libc.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int unsetenv(string name);

    static string? TakeEnvironmentToken()
    {
        lock (StartupLock)
        {
            const string name = "XDG_ACTIVATION_TOKEN";
            var token = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
            unsetenv(name);
            return token;
        }
    }

    internal string? ConsumeStartupToken() => Interlocked.Exchange(ref _startup, null);

    internal void Activate(string token, nint surface)
    {
        if (_disposed || token.Length == 0 || !host.IsSurfaceAlive(surface) || connection.Globals.XdgActivation is not {} manager) return;
        fixed (byte* p = new Utf8Z(token).Bytes) manager.MarshalVoid(XdgActivationV1Op.Activate, [FromString(p), FromObject(surface)]);
    }

    internal void RequestActivation(nint targetSurface)
    {
        if (host.TryFindTarget(targetSurface) is not {} target) return;
        RequestTokenForExternalLaunch(token =>
        {
            if (token != null && ReferenceEquals(host.TryFindTarget(targetSurface), target)) Activate(token, targetSurface);
        });
    }

    internal void RequestTokenForExternalLaunch(Action<string?> onToken)
    {
        if (_disposed || connection.Globals.XdgActivation is not {} manager) { onToken(null); return; }
        var token = manager.MarshalNewObject(XdgActivationV1Op.GetActivationToken, WaylandInterfaces.XdgActivationTokenV1,
            listener: (proxy, op, args) =>
            {
                if (op != XdgActivationTokenV1Evt.Done || !_requests.Remove(proxy, out var callback)) return;
                var text = args.String(0);
                proxy.MarshalDestroy(XdgActivationTokenV1Op.Destroy);
                callback(text);
            });
        _requests.Add(token, onToken);
        if (connection.Serials.GetActivationContext(host.IsSurfaceAlive) is {} context && input.SeatProxy is {} seat)
        {
            token.MarshalVoid(XdgActivationTokenV1Op.SetSerial, [FromUInt(context.Serial), FromObject(seat.Handle)]);
            token.MarshalVoid(XdgActivationTokenV1Op.SetSurface, [FromObject(context.RequestingSurface)]);
        }
        if (appId.Length > 0) token.MarshalString(XdgActivationTokenV1Op.SetAppId, appId);
        token.MarshalVoid(XdgActivationTokenV1Op.Commit);
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var request in _requests.Keys) request.MarshalDestroy(XdgActivationTokenV1Op.Destroy);
        var callbacks = _requests.Values.ToArray();
        _requests.Clear();
        foreach (var callback in callbacks) callback(null);
    }
}
