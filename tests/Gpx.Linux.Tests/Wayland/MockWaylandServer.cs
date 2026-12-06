// Portable Wayland binary wire encoder/decoder + Linux AF_UNIX socketpair mock Wayland server.
// Speaks authentic Wayland wire framing ([object_id: u32, (size<<16)|opcode: u32, payload...]) plus SCM_RIGHTS fd passing
// so Linux tests can connect REAL libwayland-client.so.0 via wl_display_connect_to_fd against MockWaylandServer.
// Reusable by WL1, WL2, and WL3 tests.
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Linux.Tests.Wayland;

/// <summary>Encodes Wayland wire messages (header + aligned payload) on any OS.</summary>
internal sealed class WaylandWireWriter
{
    readonly List<byte> _payload = new(64);

    public void Reset() => _payload.Clear();

    public void WriteInt(int value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, value);
        _payload.AddRange(buf);
    }

    public void WriteUInt(uint value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, value);
        _payload.AddRange(buf);
    }

    public void WriteFixed(int wlFixed) => WriteInt(wlFixed);

    public void WriteFixed(double value) => WriteInt(WlFixed.FromDouble(value));

    public void WriteObject(uint objectId) => WriteUInt(objectId);

    public void WriteNewId(uint objectId) => WriteUInt(objectId);

    /// <summary>Writes a Wayland string: length 0 for null, else (utf8Bytes + 1) + bytes + NUL + 4-byte zero padding.</summary>
    public void WriteString(string? value)
    {
        if (value is null)
        {
            WriteUInt(0);
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        uint lenWithNul = (uint)(utf8.Length + 1);
        WriteUInt(lenWithNul);
        _payload.AddRange(utf8);
        _payload.Add(0);
        int pad = (4 - ((int)lenWithNul & 3)) & 3;
        for (int i = 0; i < pad; i++) _payload.Add(0);
    }

    /// <summary>Writes a Wayland array: byte length + raw bytes + 4-byte zero padding.</summary>
    public void WriteArray(ReadOnlySpan<byte> data)
    {
        WriteUInt((uint)data.Length);
        foreach (byte b in data) _payload.Add(b);
        int pad = (4 - (data.Length & 3)) & 3;
        for (int i = 0; i < pad; i++) _payload.Add(0);
    }

    /// <summary>Builds the complete framed message (<c>[object_id: u32][(size &lt;&lt; 16) | opcode: u32][payload]</c>).</summary>
    public byte[] BuildFrame(uint objectId, ushort opcode)
    {
        int totalSize = 8 + _payload.Count;
        if ((totalSize & 3) != 0 || totalSize > ushort.MaxValue)
            throw new InvalidOperationException($"Invalid Wayland message size {totalSize}.");

        byte[] frame = new byte[totalSize];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), objectId);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), ((uint)totalSize << 16) | opcode);
        _payload.CopyTo(frame, 8);
        return frame;
    }

    public static byte[] Frame(uint objectId, ushort opcode, Action<WaylandWireWriter>? writeArgs = null)
    {
        var w = new WaylandWireWriter();
        writeArgs?.Invoke(w);
        return w.BuildFrame(objectId, opcode);
    }
}

/// <summary>Decoded Wayland wire frame header + payload slice.</summary>
internal readonly struct WaylandWireMessage
{
    public uint ObjectId { get; }
    public ushort Opcode { get; }
    public ushort Size { get; }
    public byte[] Payload { get; }

    public WaylandWireMessage(uint objectId, ushort opcode, ushort size, byte[] payload)
    {
        ObjectId = objectId;
        Opcode = opcode;
        Size = size;
        Payload = payload;
    }

    public WaylandWireReader CreateReader() => new(Payload);

    /// <summary>Attempts to decode one complete Wayland wire frame from <paramref name="buffer"/>.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> buffer, out WaylandWireMessage message, out int bytesConsumed)
    {
        message = default;
        bytesConsumed = 0;
        if (buffer.Length < 8) return false;

        uint objectId = BinaryPrimitives.ReadUInt32LittleEndian(buffer[..4]);
        uint word1 = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(4, 4));
        ushort opcode = (ushort)(word1 & 0xFFFF);
        ushort size = (ushort)(word1 >> 16);
        if (size < 8 || (size & 3) != 0)
            throw new InvalidDataException($"Malformed Wayland frame header: size={size}, opcode={opcode}, objectId={objectId}.");
        if (buffer.Length < size) return false;

        byte[] payload = size > 8 ? buffer.Slice(8, size - 8).ToArray() : [];
        message = new WaylandWireMessage(objectId, opcode, size, payload);
        bytesConsumed = size;
        return true;
    }
}

/// <summary>Sequential reader over a Wayland wire message payload.</summary>
internal ref struct WaylandWireReader
{
    readonly ReadOnlySpan<byte> _data;
    int _offset;

    public WaylandWireReader(ReadOnlySpan<byte> payload)
    {
        _data = payload;
        _offset = 0;
    }

    public readonly int Remaining => _data.Length - _offset;

    public int ReadInt()
    {
        int v = BinaryPrimitives.ReadInt32LittleEndian(_data.Slice(_offset, 4));
        _offset += 4;
        return v;
    }

    public uint ReadUInt()
    {
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(_data.Slice(_offset, 4));
        _offset += 4;
        return v;
    }

    public int ReadFixedRaw() => ReadInt();

    public double ReadFixed() => WlFixed.ToDouble(ReadInt());

    public uint ReadObject() => ReadUInt();

    public uint ReadNewId() => ReadUInt();

    public string? ReadString()
    {
        uint len = ReadUInt();
        if (len == 0) return null;
        int padded = (int)((len + 3) & ~3u);
        var slice = _data.Slice(_offset, (int)len - 1);
        _offset += padded;
        return Encoding.UTF8.GetString(slice);
    }

    public byte[] ReadArray()
    {
        uint len = ReadUInt();
        int padded = (int)((len + 3) & ~3u);
        byte[] result = len == 0 ? [] : _data.Slice(_offset, (int)len).ToArray();
        _offset += padded;
        return result;
    }
}

/// <summary>Output metadata served by <see cref="MockWaylandServer"/> when a client binds <c>wl_output</c> / <c>zxdg_output_v1</c>.</summary>
internal sealed record MockOutputConfig(
    int X = 0,
    int Y = 0,
    int PhysicalWidthMm = 527,
    int PhysicalHeightMm = 296,
    int ModeWidth = 1920,
    int ModeHeight = 1080,
    int RefreshMillihertz = 60_000,
    int Scale = 1,
    string Name = "HDMI-A-1",
    string Description = "Mock Output 1",
    string Make = "Mock",
    string Model = "Display",
    int Transform = 0,
    int? LogicalX = null,
    int? LogicalY = null,
    int? LogicalWidth = null,
    int? LogicalHeight = null);

/// <summary>Record of a request received by <see cref="MockWaylandServer"/> from the client.</summary>
internal sealed record MockClientRequest(uint ObjectId, string Interface, ushort Opcode, byte[] Payload, int[] Fds);

/// <summary>
/// In-process Linux Unix <c>socketpair</c> mock Wayland compositor server for live <c>libwayland-client.so.0</c> integration tests.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class MockWaylandServer : IDisposable
{
    sealed record MockGlobal(uint Name, string Interface, uint Version, MockOutputConfig? Output);
    sealed record MockObject(uint Id, string Interface, uint Version, uint GlobalName, uint LinkedOutputObjectId = 0);

    readonly Lock _stateLock = new();
    readonly List<MockGlobal> _globals = [];
    readonly Dictionary<uint, MockObject> _objects = new();
    readonly ConcurrentQueue<MockClientRequest> _requests = new();
    readonly ConcurrentQueue<uint> _pongs = new();
    readonly ManualResetEventSlim _pongEvent = new(false);

    int _serverFd = -1;
    int _clientFd = -1;
    int _stopEventFd = -1;
    uint _nextGlobalName = 1;
    uint _registryId;
    uint _xdgWmBaseId;
    Thread? _thread;
    volatile bool _stopping;
    bool _disposed;

    public MockWaylandServer()
    {
        int* sv = stackalloc int[2];
        if (UnixSocket.socketpair(UnixSocket.AF_UNIX, UnixSocket.SOCK_STREAM | UnixSocket.SOCK_CLOEXEC, 0, sv) != 0)
            throw new InvalidOperationException($"socketpair failed (errno {Marshal.GetLastPInvokeError()}).");

        _serverFd = sv[0];
        _clientFd = sv[1];
        _stopEventFd = LibC.eventfd(0, LibC.EFD_NONBLOCK | LibC.EFD_CLOEXEC);
        if (_stopEventFd < 0)
        {
            LibC.close(_serverFd);
            LibC.close(_clientFd);
            _serverFd = _clientFd = -1;
            throw new InvalidOperationException($"eventfd failed (errno {Marshal.GetLastPInvokeError()}).");
        }

        _objects[1] = new MockObject(1, "wl_display", 1, 0);
    }

    /// <summary>Optional hook invoked on the mock server thread for every received client request.</summary>
    public Action<MockClientRequest>? OnRequest { get; set; }

    /// <summary>All client requests received so far.</summary>
    public MockClientRequest[] ReceivedRequests => _requests.ToArray();

    /// <summary>All <c>xdg_wm_base.pong</c> serials received from the client.</summary>
    public uint[] ReceivedPongs => _pongs.ToArray();

    /// <summary>Current client-bound <c>xdg_wm_base</c> object ID, or 0 if not yet bound.</summary>
    public uint XdgWmBaseObjectId
    {
        get { lock (_stateLock) return _xdgWmBaseId; }
    }

    /// <summary>Starts the background server loop thread.</summary>
    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(ServerLoop) { IsBackground = true, Name = "MockWaylandServer" };
        _thread.Start();
    }

    /// <summary>
    /// Transfers ownership of the client-end socket fd to the caller (for <c>WaylandConnection.ConnectToFd</c>).
    /// Can only be called once.
    /// </summary>
    public int TakeClientFd()
    {
        int fd = Interlocked.Exchange(ref _clientFd, -1);
        if (fd < 0) throw new InvalidOperationException("MockWaylandServer client fd was already taken or closed.");
        return fd;
    }

    /// <summary>Adds a global advertisement (and broadcasts <c>wl_registry.global</c> immediately if client already requested a registry).</summary>
    public uint AddGlobal(string interfaceName, uint version) => AddGlobalCore(interfaceName, version, output: null);

    /// <summary>Adds a <c>wl_output</c> global with full geometry/mode/scale/xdg_output metadata.</summary>
    public uint AddOutput(MockOutputConfig config, uint version = 4) => AddGlobalCore("wl_output", version, config);

    uint AddGlobalCore(string interfaceName, uint version, MockOutputConfig? output)
    {
        uint name;
        uint regId;
        lock (_stateLock)
        {
            name = _nextGlobalName++;
            _globals.Add(new MockGlobal(name, interfaceName, version, output));
            regId = _registryId;
        }

        if (regId != 0)
            SendGlobal(regId, name, interfaceName, version);
        return name;
    }

    /// <summary>Removes a global and emits <c>wl_registry.global_remove</c> to the connected client.</summary>
    public void RemoveGlobal(uint globalName)
    {
        uint regId;
        lock (_stateLock)
        {
            _globals.RemoveAll(g => g.Name == globalName);
            regId = _registryId;
        }

        if (regId != 0)
            SendEvent(regId, (ushort)WlRegistryEvt.GlobalRemove, w => w.WriteUInt(globalName));
    }

    /// <summary>Sends an <c>xdg_wm_base.ping</c> event with <paramref name="serial"/> to the connected client.</summary>
    public void SendXdgWmBasePing(uint serial)
    {
        uint wmBaseId;
        lock (_stateLock) wmBaseId = _xdgWmBaseId;
        if (wmBaseId == 0) throw new InvalidOperationException("Client has not bound xdg_wm_base yet.");
        _pongEvent.Reset();
        SendEvent(wmBaseId, (ushort)XdgWmBaseEvt.Ping, w => w.WriteUInt(serial));
    }

    /// <summary>Waits up to <paramref name="timeoutMs"/> for the client to reply with <c>xdg_wm_base.pong(expectedSerial)</c>.</summary>
    public bool WaitForPong(uint expectedSerial, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (_pongs.Contains(expectedSerial)) return true;
            _pongEvent.Wait(20);
            _pongEvent.Reset();
        }
        return _pongs.Contains(expectedSerial);
    }

    /// <summary>Sends an arbitrary Wayland event frame (with optional <c>SCM_RIGHTS</c> fds) to the client.</summary>
    public void SendEvent(uint objectId, ushort opcode, Action<WaylandWireWriter>? writeArgs = null, ReadOnlySpan<int> fds = default)
    {
        byte[] frame = WaylandWireWriter.Frame(objectId, opcode, writeArgs);
        SendRaw(frame, fds);
    }

    void SendGlobal(uint registryId, uint name, string interfaceName, uint version) =>
        SendEvent(registryId, (ushort)WlRegistryEvt.Global, w =>
        {
            w.WriteUInt(name);
            w.WriteString(interfaceName);
            w.WriteUInt(version);
        });

    void SendRaw(ReadOnlySpan<byte> frame, ReadOnlySpan<int> fds)
    {
        lock (_stateLock)
        {
            if (_serverFd < 0 || _stopping) return;
            byte* ctrlBuf = stackalloc byte[256];
            fixed (byte* pData = frame)
            {
                int sent = 0;
                while (sent < frame.Length)
                {
                    var iov = new UnixSocket.IoVec
                    {
                        Base = pData + sent,
                        Len = (nuint)(frame.Length - sent),
                    };
                    var msg = new UnixSocket.MsgHdr
                    {
                        Iov = &iov,
                        IovLen = 1,
                    };

                    // Attach SCM_RIGHTS on the first sendmsg call only.
                    if (sent == 0 && !fds.IsEmpty)
                    {
                        int fdBytes = fds.Length * sizeof(int);
                        nuint cmsgLen = UnixSocket.CmsgLen((nuint)fdBytes);
                        nuint cmsgSpace = UnixSocket.CmsgSpace((nuint)fdBytes);
                        if (cmsgSpace > 256) throw new ArgumentException("Too many file descriptors for single sendmsg.", nameof(fds));
                        new Span<byte>(ctrlBuf, (int)cmsgSpace).Clear();
                        var cmsg = (UnixSocket.CMsgHdr*)ctrlBuf;
                        cmsg->Len = cmsgLen;
                        cmsg->Level = UnixSocket.SOL_SOCKET;
                        cmsg->Type = UnixSocket.SCM_RIGHTS;
                        fds.CopyTo(new Span<int>(ctrlBuf + UnixSocket.CmsgHeaderAlignedSize, fds.Length));
                        msg.Control = ctrlBuf;
                        msg.ControlLen = cmsgSpace;
                    }

                    nint n = UnixSocket.sendmsg(_serverFd, &msg, UnixSocket.MSG_NOSIGNAL);
                    if (n < 0)
                    {
                        int err = Marshal.GetLastPInvokeError();
                        if (err == WaylandLibC.EINTR) continue;
                        return;
                    }
                    if (n == 0) return;
                    sent += (int)n;
                }
            }
        }
    }

    void ServerLoop()
    {
        var pending = new List<byte>(4096);
        var pendingFds = new Queue<int>();
        byte[] recvBuf = new byte[4096];

        LibC.PollFd* fds = stackalloc LibC.PollFd[2];
        byte* ctrlBuf = stackalloc byte[256];

        while (!_stopping)
        {
            int sfd = Volatile.Read(ref _serverFd);
            int efd = Volatile.Read(ref _stopEventFd);
            if (sfd < 0 || efd < 0) break;

            fds[0] = new LibC.PollFd { fd = sfd, events = WaylandLibC.POLLIN };
            fds[1] = new LibC.PollFd { fd = efd, events = WaylandLibC.POLLIN };

            int rc = LibC.poll(fds, 2, 100);
            if (rc <= 0) continue;
            if ((fds[1].revents & WaylandLibC.POLLIN) != 0) break;
            if ((fds[0].revents & (WaylandLibC.POLLIN | WaylandLibC.POLLHUP | WaylandLibC.POLLERR)) == 0) continue;

            nint n;
            fixed (byte* pBuf = recvBuf)
            {
                var iov = new UnixSocket.IoVec { Base = pBuf, Len = (nuint)recvBuf.Length };
                var msg = new UnixSocket.MsgHdr
                {
                    Iov = &iov,
                    IovLen = 1,
                    Control = ctrlBuf,
                    ControlLen = 256,
                };
                n = UnixSocket.recvmsg(sfd, &msg, UnixSocket.MSG_CMSG_CLOEXEC);
                if (n <= 0) break;

                // Harvest any received SCM_RIGHTS fds.
                if (msg.ControlLen >= (nuint)UnixSocket.CmsgHeaderAlignedSize)
                {
                    nuint offset = 0;
                    while (offset + (nuint)UnixSocket.CmsgHeaderAlignedSize <= msg.ControlLen)
                    {
                        var cmsg = (UnixSocket.CMsgHdr*)(ctrlBuf + offset);
                        if (cmsg->Len < (nuint)UnixSocket.CmsgHeaderAlignedSize) break;
                        if (cmsg->Level == UnixSocket.SOL_SOCKET && cmsg->Type == UnixSocket.SCM_RIGHTS)
                        {
                            int dataLen = (int)(cmsg->Len - (nuint)UnixSocket.CmsgHeaderAlignedSize);
                            int fdCount = dataLen / sizeof(int);
                            int* fdPtr = (int*)(ctrlBuf + offset + UnixSocket.CmsgHeaderAlignedSize);
                            for (int i = 0; i < fdCount; i++) pendingFds.Enqueue(fdPtr[i]);
                        }
                        offset += UnixSocket.Align8(cmsg->Len);
                    }
                }
            }

            for (int i = 0; i < (int)n; i++) pending.Add(recvBuf[i]);

            while (pending.Count >= 8)
            {
                var span = CollectionsMarshal.AsSpan(pending);
                if (!WaylandWireMessage.TryDecode(span, out var wireMsg, out int consumed)) break;
                pending.RemoveRange(0, consumed);

                int[] msgFds = pendingFds.Count > 0 ? DrainFds(pendingFds) : [];
                HandleClientMessage(wireMsg, msgFds);
            }
        }

        while (pendingFds.TryDequeue(out int orphanFd)) LibC.close(orphanFd);
    }

    static int[] DrainFds(Queue<int> queue)
    {
        int[] result = new int[queue.Count];
        for (int i = 0; i < result.Length; i++) result[i] = queue.Dequeue();
        return result;
    }

    void HandleClientMessage(WaylandWireMessage msg, int[] fds)
    {
        MockObject? target;
        lock (_stateLock) _objects.TryGetValue(msg.ObjectId, out target);
        string iface = target?.Interface ?? "unknown";

        var req = new MockClientRequest(msg.ObjectId, iface, msg.Opcode, msg.Payload, fds);
        _requests.Enqueue(req);

        var reader = msg.CreateReader();
        switch (iface)
        {
            case "wl_display":
                if (msg.Opcode == WlDisplayOp.Sync)
                {
                    uint callbackId = reader.ReadNewId();
                    SendEvent(callbackId, (ushort)WlCallbackEvt.Done, w => w.WriteUInt(0));
                    SendEvent(1, (ushort)WlDisplayEvt.DeleteId, w => w.WriteUInt(callbackId));
                }
                else if (msg.Opcode == WlDisplayOp.GetRegistry)
                {
                    uint regId = reader.ReadNewId();
                    MockGlobal[] snapshot;
                    lock (_stateLock)
                    {
                        _registryId = regId;
                        _objects[regId] = new MockObject(regId, "wl_registry", 1, 0);
                        snapshot = _globals.ToArray();
                    }
                    foreach (var g in snapshot) SendGlobal(regId, g.Name, g.Interface, g.Version);
                }
                break;

            case "wl_registry":
                if (msg.Opcode == WlRegistryOp.Bind)
                {
                    uint globalName = reader.ReadUInt();
                    string boundIface = reader.ReadString() ?? "";
                    uint boundVersion = reader.ReadUInt();
                    uint newId = reader.ReadNewId();

                    MockGlobal? matchedGlobal;
                    lock (_stateLock)
                    {
                        _objects[newId] = new MockObject(newId, boundIface, boundVersion, globalName);
                        if (boundIface == "xdg_wm_base") _xdgWmBaseId = newId;
                        matchedGlobal = _globals.FirstOrDefault(g => g.Name == globalName);
                    }

                    if (boundIface == "wl_output" && matchedGlobal?.Output is { } outCfg)
                        EmitOutputEvents(newId, boundVersion, outCfg);
                }
                break;

            case "xdg_wm_base":
                if (msg.Opcode == XdgWmBaseOp.Pong)
                {
                    uint serial = reader.ReadUInt();
                    _pongs.Enqueue(serial);
                    _pongEvent.Set();
                }
                else if (msg.Opcode == XdgWmBaseOp.Destroy)
                {
                    lock (_stateLock)
                    {
                        _objects.Remove(msg.ObjectId);
                        if (_xdgWmBaseId == msg.ObjectId) _xdgWmBaseId = 0;
                    }
                    SendEvent(1, (ushort)WlDisplayEvt.DeleteId, w => w.WriteUInt(msg.ObjectId));
                }
                break;

            case "zxdg_output_manager_v1":
                if (msg.Opcode == ZxdgOutputManagerV1Op.GetXdgOutput)
                {
                    uint xdgOutId = reader.ReadNewId();
                    uint wlOutId = reader.ReadObject();
                    uint xdgVersion = target?.Version ?? 1;
                    MockGlobal? outGlobal = null;
                    uint wlOutVer = 1;
                    lock (_stateLock)
                    {
                        _objects[xdgOutId] = new MockObject(xdgOutId, "zxdg_output_v1", xdgVersion, 0, wlOutId);
                        if (_objects.TryGetValue(wlOutId, out var wlOutObj))
                        {
                            wlOutVer = wlOutObj.Version;
                            outGlobal = _globals.FirstOrDefault(g => g.Name == wlOutObj.GlobalName);
                        }
                    }

                    if (outGlobal?.Output is { } outCfg)
                        EmitXdgOutputEvents(xdgOutId, xdgVersion, wlOutId, wlOutVer, outCfg);
                }
                else if (msg.Opcode == ZxdgOutputManagerV1Op.Destroy)
                {
                    DeleteClientObject(msg.ObjectId);
                }
                break;

            case "wl_output":
                if (msg.Opcode == WlOutputOp.Release) DeleteClientObject(msg.ObjectId);
                break;

            case "zxdg_output_v1":
                if (msg.Opcode == ZxdgOutputV1Op.Destroy) DeleteClientObject(msg.ObjectId);
                break;

            case "wl_shm":
                if (msg.Opcode == WlShmOp.Release) DeleteClientObject(msg.ObjectId);
                break;

            case "wl_seat":
                if (msg.Opcode == WlSeatOp.Release) DeleteClientObject(msg.ObjectId);
                break;

            default:
                if (msg.Opcode == 0 && iface is "wp_fractional_scale_manager_v1" or "wp_viewporter" or "wp_cursor_shape_manager_v1"
                    or "zxdg_decoration_manager_v1" or "xdg_wm_dialog_v1" or "xdg_activation_v1" or "zwp_text_input_manager_v3")
                {
                    DeleteClientObject(msg.ObjectId);
                }
                else if (iface == "zwp_primary_selection_device_manager_v1" && msg.Opcode == ZwpPrimarySelectionDeviceManagerV1Op.Destroy)
                {
                    DeleteClientObject(msg.ObjectId);
                }
                break;
        }

        OnRequest?.Invoke(req);
    }

    void DeleteClientObject(uint objectId)
    {
        lock (_stateLock) _objects.Remove(objectId);
        SendEvent(1, (ushort)WlDisplayEvt.DeleteId, w => w.WriteUInt(objectId));
    }

    void EmitOutputEvents(uint outputId, uint version, MockOutputConfig cfg)
    {
        SendEvent(outputId, (ushort)WlOutputEvt.Geometry, w =>
        {
            w.WriteInt(cfg.X);
            w.WriteInt(cfg.Y);
            w.WriteInt(cfg.PhysicalWidthMm);
            w.WriteInt(cfg.PhysicalHeightMm);
            w.WriteInt(0); // subpixel unknown
            w.WriteString(cfg.Make);
            w.WriteString(cfg.Model);
            w.WriteInt(cfg.Transform);
        });
        SendEvent(outputId, (ushort)WlOutputEvt.Mode, w =>
        {
            w.WriteUInt((uint)(WlOutputModeFlags.Current | WlOutputModeFlags.Preferred));
            w.WriteInt(cfg.ModeWidth);
            w.WriteInt(cfg.ModeHeight);
            w.WriteInt(cfg.RefreshMillihertz);
        });
        if (version >= 2)
            SendEvent(outputId, (ushort)WlOutputEvt.Scale, w => w.WriteInt(cfg.Scale));
        if (version >= 4)
        {
            SendEvent(outputId, (ushort)WlOutputEvt.Name, w => w.WriteString(cfg.Name));
            SendEvent(outputId, (ushort)WlOutputEvt.Description, w => w.WriteString(cfg.Description));
        }
        if (version >= 2)
            SendEvent(outputId, (ushort)WlOutputEvt.Done);
    }

    void EmitXdgOutputEvents(uint xdgOutId, uint xdgVersion, uint wlOutId, uint wlOutVersion, MockOutputConfig cfg)
    {
        int lx = cfg.LogicalX ?? cfg.X;
        int ly = cfg.LogicalY ?? cfg.Y;
        int lw = cfg.LogicalWidth ?? (cfg.ModeWidth / Math.Max(1, cfg.Scale));
        int lh = cfg.LogicalHeight ?? (cfg.ModeHeight / Math.Max(1, cfg.Scale));

        SendEvent(xdgOutId, (ushort)ZxdgOutputV1Evt.LogicalPosition, w =>
        {
            w.WriteInt(lx);
            w.WriteInt(ly);
        });
        SendEvent(xdgOutId, (ushort)ZxdgOutputV1Evt.LogicalSize, w =>
        {
            w.WriteInt(lw);
            w.WriteInt(lh);
        });
        if (xdgVersion >= 2)
        {
            SendEvent(xdgOutId, (ushort)ZxdgOutputV1Evt.Name, w => w.WriteString(cfg.Name));
            SendEvent(xdgOutId, (ushort)ZxdgOutputV1Evt.Description, w => w.WriteString(cfg.Description));
        }
        if (xdgVersion < 3)
            SendEvent(xdgOutId, (ushort)ZxdgOutputV1Evt.Done);
        else if (wlOutVersion >= 2)
            SendEvent(wlOutId, (ushort)WlOutputEvt.Done);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stopping = true;

        int efd = Volatile.Read(ref _stopEventFd);
        if (efd >= 0)
        {
            ulong one = 1;
            LibC.write(efd, &one, 8);
        }

        _thread?.Join(2000);
        _thread = null;

        int cfd = Interlocked.Exchange(ref _clientFd, -1);
        if (cfd >= 0) LibC.close(cfd);

        int sfd = Interlocked.Exchange(ref _serverFd, -1);
        if (sfd >= 0) LibC.close(sfd);

        efd = Interlocked.Exchange(ref _stopEventFd, -1);
        if (efd >= 0) LibC.close(efd);

        _pongEvent.Dispose();
    }

    static partial class UnixSocket
    {
        const string Lib = "libc.so.6";
        public const int AF_UNIX = 1;
        public const int SOCK_STREAM = 1;
        public const int SOCK_CLOEXEC = 0x80000;
        public const int SOL_SOCKET = 1;
        public const int SCM_RIGHTS = 1;
        public const int MSG_NOSIGNAL = 0x4000;
        public const int MSG_CMSG_CLOEXEC = 0x40000000;

        public const int CmsgHeaderAlignedSize = 16; // LP64: sizeof(size_t)+2*sizeof(int) = 16

        public static nuint Align8(nuint len) => (len + 7) & ~(nuint)7;
        public static nuint CmsgLen(nuint dataLen) => (nuint)CmsgHeaderAlignedSize + dataLen;
        public static nuint CmsgSpace(nuint dataLen) => (nuint)CmsgHeaderAlignedSize + Align8(dataLen);

        [StructLayout(LayoutKind.Sequential)]
        public struct IoVec
        {
            public void* Base;
            public nuint Len;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MsgHdr
        {
            public void* Name;
            public uint NameLen;
            public IoVec* Iov;
            public nuint IovLen;
            public void* Control;
            public nuint ControlLen;
            public int Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct CMsgHdr
        {
            public nuint Len;
            public int Level;
            public int Type;
        }

        [LibraryImport(Lib, SetLastError = true)]
        public static partial int socketpair(int domain, int type, int protocol, int* sv);

        [LibraryImport(Lib, SetLastError = true)]
        public static partial nint sendmsg(int sockfd, MsgHdr* msg, int flags);

        [LibraryImport(Lib, SetLastError = true)]
        public static partial nint recvmsg(int sockfd, MsgHdr* msg, int flags);
    }
}
