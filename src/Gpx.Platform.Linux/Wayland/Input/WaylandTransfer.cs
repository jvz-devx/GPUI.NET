using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Input;

[SupportedOSPlatform("linux")]
internal static unsafe partial class WaylandTransfer
{
    const int Nonblock = 0x800, Cloexec = 0x80000;
    [LibraryImport("libc.so.6", SetLastError = true)] internal static partial int pipe2(int* ends, int flags);

    internal static int Receive(WaylandConnection connection, WaylandProxy offer, bool primary, string mime)
    {
        int* pipe = stackalloc int[2];
        if (pipe2(pipe, Cloexec | Nonblock) < 0) return -1;
        try
        {
            fixed (byte* p = new Utf8Z(mime).Bytes)
                offer.MarshalVoid(primary ? ZwpPrimarySelectionOfferV1Op.Receive : WlDataOfferOp.Receive,
                    [FromString(p), FromFd(pipe[1])]);
        }
        catch { LibC.close(pipe[0]); throw; }
        finally { LibC.close(pipe[1]); }
        // A synchronous Read cannot rely on another event-loop turn to flush receive.
        while (connection.Flush() < 0)
        {
            if (WaylandLibC.GetErrno() == WaylandLibC.EAGAIN && Ready(connection.DisplayFd, WaylandLibC.POLLOUT)) continue;
            LibC.close(pipe[0]);
            return -1;
        }
        return pipe[0];
    }

    static bool Ready(int fd, short events, CancellationToken cancellation = default)
    {
        LibC.PollFd poll = new() { fd = fd, events = events };
        long end = Environment.TickCount64 + 4000;
        int ms;
        while (!cancellation.IsCancellationRequested && (ms = (int)(end - Environment.TickCount64)) > 0)
        {
            int rc = LibC.poll(&poll, 1, cancellation.CanBeCanceled ? Math.Min(ms, 100) : ms);
            if (rc == 0) continue;
            if (rc >= 0) return rc > 0 && (poll.revents & (events | WaylandLibC.POLLHUP)) != 0;
            if (Marshal.GetLastPInvokeError() != WaylandLibC.EINTR) break;
        }
        return false;
    }

    internal static byte[]? ReadAndClose(int fd, CancellationToken cancellation = default)
    {
        if (fd < 0) return null;
        try
        {
            using var stream = new MemoryStream();
            byte[] buffer = new byte[16384];
            fixed (byte* p = buffer)
                while (Ready(fd, WaylandLibC.POLLIN, cancellation))
                {
                    int n = (int)LibC.read(fd, p, (nuint)buffer.Length);
                    if (n == 0) return stream.ToArray();
                    if (n < 0)
                    {
                        if (Marshal.GetLastPInvokeError() is WaylandLibC.EINTR or WaylandLibC.EAGAIN) continue;
                        break;
                    }
                    if (stream.Length + n > 256L * 1024 * 1024) break;
                    stream.Write(buffer, 0, n);
                }
            return null;
        }
        finally { LibC.close(fd); }
    }

    internal static void WriteAndClose(int fd, byte[]? bytes)
    {
        try
        {
            if (bytes == null || bytes.Length == 0) return;
            int flags = WaylandLibC.fcntl(fd, 3, 0); // F_GETFL / F_SETFL
            if (flags < 0 || WaylandLibC.fcntl(fd, 4, flags | Nonblock) < 0) return;
            fixed (byte* p = bytes)
                for (int offset = 0; offset < bytes.Length && Ready(fd, WaylandLibC.POLLOUT);)
                {
                    int n = (int)LibC.write(fd, p + offset, (nuint)Math.Min(bytes.Length - offset, 16384));
                    if (n > 0) offset += n;
                    else if (n == 0 || Marshal.GetLastPInvokeError() is not (WaylandLibC.EINTR or WaylandLibC.EAGAIN)) break;
                }
        }
        finally { LibC.close(fd); }
    }
}

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandOffer : IDisposable
{
    internal WaylandProxy Proxy { get; }
    internal HashSet<string> Types { get; } = new(StringComparer.Ordinal);
    internal uint Action { get; private set; }
    readonly bool _primary;
    internal WaylandOffer(nint handle, uint version, bool primary)
    {
        _primary = primary;
        Proxy = WaylandProxy.Adopt(handle, primary ? WaylandInterfaces.ZwpPrimarySelectionOfferV1 : WaylandInterfaces.WlDataOffer,
            version, (_, op, a) =>
            {
                if (op == 0 && a.String(0) is {} mime) Types.Add(mime);
                else if (!primary && op == WlDataOfferEvt.Action) Action = a.UInt(0);
            });
    }
    public void Dispose() => Proxy.MarshalDestroy(_primary ? ZwpPrimarySelectionOfferV1Op.Destroy : WlDataOfferOp.Destroy);
}
