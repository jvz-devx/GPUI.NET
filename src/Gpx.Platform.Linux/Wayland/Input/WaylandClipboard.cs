using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Input;

internal static class WaylandMime
{
    internal static readonly string Self = $"pid/{Environment.ProcessId}";
    static readonly string[] TextTypes = ["text/plain;charset=utf-8", "UTF8_STRING", "text/plain"];
    static readonly ImageFormat[] Images = [ImageFormat.Png, ImageFormat.Jpeg, ImageFormat.Webp, ImageFormat.Gif];
    internal static string? Preferred(IReadOnlySet<string> types) => TextTypes.FirstOrDefault(types.Contains)
        ?? Images.Select(f => f.MimeType()).FirstOrDefault(types.Contains);
    internal static bool IsSelf(IReadOnlySet<string> types) => types.Contains(Self);
    internal static IEnumerable<string> Types(ClipboardItem item)
    {
        if (item.Text != null || item.CombinedString() != null)
            foreach (var t in TextTypes) yield return t;
        foreach (var image in item.Entries.OfType<ClipboardImage>().Select(i => i.Format).Distinct())
            if (Images.Contains(image)) yield return image.MimeType();
        yield return Self;
    }

    internal static ClipboardItem Decode(string mime, byte[] bytes) => ImageFormats.FromMimeType(mime) is {} format
        ? ClipboardItem.FromImage(new(format, bytes))
        : ClipboardItem.FromString(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal));
    internal static byte[]? Encode(ClipboardItem item, string? mime) => TextTypes.Contains(mime)
        ? Encoding.UTF8.GetBytes(item.Text ?? "")
        : item.Entries.OfType<ClipboardImage>().FirstOrDefault(i => i.Format.MimeType() == mime)?.Bytes;
}

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandClipboard : IDisposable
{
    readonly WaylandConnection _connection;
    readonly bool _primary;
    readonly WaylandProxy? _manager, _device;
    readonly Dictionary<nint, WaylandOffer> _announced = [];
    readonly HashSet<WaylandProxy> _sources = [];
    WaylandOffer? _selection;
    WaylandProxy? _owner;
    ClipboardItem? _local;
    bool _preferLocal;
    readonly WaylandDnd? _dnd;

    internal WaylandClipboard(WaylandConnection connection, WaylandProxy seat, bool primary, IWaylandInputHost host)
    {
        _connection = connection;
        _primary = primary;
        _manager = primary ? connection.Globals.PrimarySelectionManager : connection.Globals.DataDeviceManager;
        if (_manager == null) return;
        if (!primary) _dnd = new(connection, host);
        _device = _manager.MarshalNewObject(primary ? ZwpPrimarySelectionDeviceManagerV1Op.GetDevice : WlDataDeviceManagerOp.GetDataDevice,
            primary ? WaylandInterfaces.ZwpPrimarySelectionDeviceV1 : WaylandInterfaces.WlDataDevice,
            [FromNewId(0), FromObject(seat.Handle)], listener: Event);
    }

    internal void Write(ClipboardItem item)
    {
        _local = item.Entries.Count == 0 ? null : item;
        _preferLocal = true;
        if (_manager is not { IsAlive: true } || _device == null || _connection.Serials.LatestInputSerial is not uint serial) return;
        WaylandProxy? source = null;
        if (_local != null)
        {
            source = _manager.MarshalNewObject(_primary ? ZwpPrimarySelectionDeviceManagerV1Op.CreateSource : WlDataDeviceManagerOp.CreateDataSource,
                _primary ? WaylandInterfaces.ZwpPrimarySelectionSourceV1 : WaylandInterfaces.WlDataSource,
                listener: (proxy, op, args) => SourceEvent(proxy, op, args, item));
            _sources.Add(source);
            foreach (var mime in WaylandMime.Types(item)) source.MarshalString(0, mime);
        }
        _device.MarshalVoid(_primary ? ZwpPrimarySelectionDeviceV1Op.SetSelection : WlDataDeviceOp.SetSelection,
            [FromObject(source?.Handle ?? 0), FromUInt(serial)]);
        _owner = source;
    }

    void SourceEvent(WaylandProxy source, uint op, WlEventArgs a, ClipboardItem item)
    {
        if (op == (_primary ? ZwpPrimarySelectionSourceV1Evt.Send : WlDataSourceEvt.Send))
        {
            var mime = a.String(0);
            var fd = a.Fd(1);
            // The input item belongs to this particular source even after a later Write.
            _ = Task.Run(() =>
            {
                byte[]? data = null;
                try { data = WaylandMime.Encode(item, mime); }
                finally { WaylandTransfer.WriteAndClose(fd, data); }
            });
        }
        else if (op == (_primary ? ZwpPrimarySelectionSourceV1Evt.Cancelled : WlDataSourceEvt.Cancelled))
        {
            _sources.Remove(source);
            if (_owner == source) { _owner = null; _preferLocal = false; }
            source.MarshalDestroy(_primary ? ZwpPrimarySelectionSourceV1Op.Destroy : WlDataSourceOp.Destroy);
        }
    }

    WaylandOffer? Take(nint handle) => _announced.Remove(handle, out var offer) ? offer : null;

    void Event(WaylandProxy device, uint op, WlEventArgs a)
    {
        if (op == 0)
        {
            var handle = a.Object(0);
            _announced.Add(handle, new(handle, device.Version, _primary));
        }
        else if (op == (_primary ? ZwpPrimarySelectionDeviceV1Evt.Selection : WlDataDeviceEvt.Selection))
        {
            _selection?.Dispose();
            _selection = Take(a.Object(0));
            _preferLocal = false;
        }
        else if (!_primary && _dnd != null)
        {
            switch (op)
            {
                case WlDataDeviceEvt.Enter:
                    _connection.Serials.Update(WaylandSerialKind.DataOffer, a.UInt(0), a.Object(1));
                    _dnd.Enter(a.UInt(0), a.Object(1), new(a.FixedSingle(2), a.FixedSingle(3)), Take(a.Object(4)));
                    break;
                case WlDataDeviceEvt.Motion: _dnd.Motion(new(a.FixedSingle(1), a.FixedSingle(2))); break;
                case WlDataDeviceEvt.Leave: _dnd.Leave(); break;
                case WlDataDeviceEvt.Drop: _dnd.Drop(); break;
            }
        }
    }

    internal Task<ClipboardItem?> ReadAsync()
    {
        if (_preferLocal || (_selection != null && WaylandMime.IsSelf(_selection.Types))) return Task.FromResult(_local);
        if (_selection == null || WaylandMime.Preferred(_selection.Types) is not {} mime) return Task.FromResult<ClipboardItem?>(null);
        int fd = WaylandTransfer.Receive(_connection, _selection.Proxy, _primary, mime);
        return Task.Run(() => WaylandTransfer.ReadAndClose(fd) is {} bytes ? WaylandMime.Decode(mime, bytes) : null);
    }

    internal void ForgetSurface(nint handle) => _dnd?.ForgetSurface(handle);
    internal ClipboardItem? Read() => ReadAsync().GetAwaiter().GetResult();

    public void Dispose()
    {
        _dnd?.Leave();
        foreach (var offer in _announced.Values) offer.Dispose();
        _announced.Clear();
        _selection?.Dispose();
        _selection = null;
        foreach (var source in _sources) source.MarshalDestroy(_primary ? ZwpPrimarySelectionSourceV1Op.Destroy : WlDataSourceOp.Destroy);
        _sources.Clear();
        if (_primary) _device?.MarshalDestroy(ZwpPrimarySelectionDeviceV1Op.Destroy);
        else _device?.MarshalDestroyIfSupported(WlDataDeviceOp.Release, 2);
    }
}
