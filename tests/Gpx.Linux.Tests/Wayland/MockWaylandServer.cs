// Wayland wire encoder/decoder (portable) and a socketpair mock compositor (Linux) that speaks real Wayland framing
// ([object_id: u32, (size << 16) | opcode: u32, payload]) with SCM_RIGHTS fd passing, so tests can drive the real
// libwayland-client.so.0 through wl_display_connect_to_fd.
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Linux.Tests.Wayland;

/// <summary>Encodes Wayland wire messages (header + aligned payload) on any OS.</summary>
internal sealed class WaylandWireWriter
{
    readonly List<byte> _payload = new(64);

    public void Reset() => _payload.Clear();
    public void WriteInt(int value) => WriteUInt((uint)value);
    public void WriteUInt(uint value) { Span<byte> buf = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(buf, value); _payload.AddRange(buf); }
    public void WriteFixed(int wlFixed) => WriteInt(wlFixed);
    public void WriteFixed(double value) => WriteInt(WlFixed.FromDouble(value));
    public void WriteObject(uint objectId) => WriteUInt(objectId);
    public void WriteNewId(uint objectId) => WriteUInt(objectId);

    /// <summary>Length 0 for null, else length with the NUL, the bytes, the NUL and zero padding to 4 bytes.</summary>
    public void WriteString(string? value)
    {
        if (value is null) { WriteUInt(0); return; }
        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        WriteUInt((uint)utf8.Length + 1);
        Pad([.. utf8, 0]);
    }

    public void WriteArray(ReadOnlySpan<byte> data) { WriteUInt((uint)data.Length); Pad(data); }

    void Pad(ReadOnlySpan<byte> data)
    {
        _payload.AddRange(data);
        for (int i = data.Length; (i & 3) != 0; i++) _payload.Add(0);
    }

    public byte[] BuildFrame(uint objectId, ushort opcode)
    {
        int totalSize = 8 + _payload.Count;
        if ((totalSize & 3) != 0 || totalSize > ushort.MaxValue) throw new InvalidOperationException($"Invalid Wayland message size {totalSize}.");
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

// Object ids, new ids and signed/unsigned words share the same 32-bit representation.
// Fractional arguments are wl_fixed; arrays here carry uint state or capability codes.
internal readonly record struct EventArg(uint Word, string? Text = null, uint[]? Codes = null)
{
    public static implicit operator EventArg(uint word) => new(word);
    public static implicit operator EventArg(int word) => new((uint)word);
    public static implicit operator EventArg(double value) => WlFixed.FromDouble(value);
    public static implicit operator EventArg(string text) => new(0, Text: text);
    public static implicit operator EventArg(uint[] codes) => new(0, Codes: codes);

    internal void Write(WaylandWireWriter writer)
    {
        if (Text is not null) writer.WriteString(Text);
        else if (Codes is not null) writer.WriteArray(MemoryMarshal.AsBytes(Codes.AsSpan()));
        else writer.WriteUInt(Word);
    }
}

/// <summary>Decoded Wayland wire frame header + payload slice.</summary>
internal readonly record struct WaylandWireMessage(uint ObjectId, ushort Opcode, ushort Size, byte[] Payload)
{
    public WaylandWireReader CreateReader() => new(Payload);

    /// <summary>Decodes one complete frame from the start of <paramref name="buffer"/>, if it holds one.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> buffer, out WaylandWireMessage message, out int bytesConsumed)
    {
        (message, bytesConsumed) = (default, 0);
        if (buffer.Length < 8) return false;
        uint objectId = BinaryPrimitives.ReadUInt32LittleEndian(buffer), word1 = BinaryPrimitives.ReadUInt32LittleEndian(buffer[4..]);
        ushort opcode = (ushort)word1, size = (ushort)(word1 >> 16);
        if (size < 8 || (size & 3) != 0)
            throw new InvalidDataException($"Malformed Wayland frame header: size={size}, opcode={opcode}, objectId={objectId}.");
        if (buffer.Length < size) return false;
        message = new(objectId, opcode, size, buffer[8..size].ToArray());
        bytesConsumed = size;
        return true;
    }
}

/// <summary>Sequential reader over a Wayland wire message payload.</summary>
internal ref struct WaylandWireReader(ReadOnlySpan<byte> payload)
{
    readonly ReadOnlySpan<byte> _data = payload;
    int _offset;

    public readonly int Remaining => _data.Length - _offset;
    public int ReadInt() => (int)ReadUInt();
    public uint ReadUInt() { uint v = BinaryPrimitives.ReadUInt32LittleEndian(_data.Slice(_offset, 4)); _offset += 4; return v; }
    public double ReadFixed() => WlFixed.ToDouble(ReadInt());
    public uint ReadObject() => ReadUInt();
    public uint ReadNewId() => ReadUInt();

    public string? ReadString()
    {
        uint len = ReadUInt();
        return len == 0 ? null : Encoding.UTF8.GetString(Take((int)len)[..^1]);
    }

    public byte[] ReadArray() => Take((int)ReadUInt()).ToArray();

    ReadOnlySpan<byte> Take(int length)
    {
        var slice = _data.Slice(_offset, length);
        _offset += (length + 3) & ~3;
        return slice;
    }
}

/// <summary>Output metadata served by <see cref="MockWaylandServer"/> when a client binds <c>wl_output</c> / <c>zxdg_output_v1</c>.</summary>
internal sealed record MockOutputConfig(int X = 0, int Y = 0, int PhysicalWidthMm = 527, int PhysicalHeightMm = 296,
    int ModeWidth = 1920, int ModeHeight = 1080, int RefreshMillihertz = 60_000, int Scale = 1, string Name = "HDMI-A-1",
    string Description = "Mock Output 1", string Make = "Mock", string Model = "Display", int Transform = 0,
    int? LogicalX = null, int? LogicalY = null, int? LogicalWidth = null, int? LogicalHeight = null);

/// <summary>Record of a request received by <see cref="MockWaylandServer"/> from the client.</summary>
internal sealed record MockClientRequest(uint ObjectId, string Interface, ushort Opcode, byte[] Payload, int[] Fds)
{
    internal uint Word(int index = 0) => BinaryPrimitives.ReadUInt32LittleEndian(Payload.AsSpan(index * 4));
    internal WaylandWireReader Reader() => new(Payload);
}

/// <summary>In-process socketpair mock Wayland compositor for live <c>libwayland-client.so.0</c> integration tests.</summary>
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
    int _serverFd = -1, _clientFd = -1, _stopEventFd = -1;
    uint _nextGlobalName = 1, _registryId, _xdgWmBaseId;
    Thread? _thread;
    volatile bool _stopping;
    bool _disposed;

    public MockWaylandServer()
    {
        int* sv = stackalloc int[2];
        if (UnixSocket.socketpair(UnixSocket.AF_UNIX, UnixSocket.SOCK_STREAM | UnixSocket.SOCK_CLOEXEC, 0, sv) != 0)
            throw new InvalidOperationException($"socketpair failed (errno {Marshal.GetLastPInvokeError()}).");
        (_serverFd, _clientFd) = (sv[0], sv[1]);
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

    internal static MockWaylandServer ForWindows(bool advertiseShm = true)
    {
        var server = new MockWaylandServer();
        server.AddGlobal("wl_compositor", 6);
        if (advertiseShm) server.AddGlobal("wl_shm", 1);
        server.AddGlobal("xdg_wm_base", 6);
        return server;
    }

    // Only for window fixtures that retain received descriptors until the server stops.
    internal void Run<T>(string renderer, Func<WaylandConnection, T> create,
        Action<MockWaylandServer, WaylandConnection, T> test) where T : IDisposable
    {
        int baseline = WaylandDispatch.ActiveHandleCount;
        var errors = new List<Exception>();
        var previousSink = WaylandDispatch.OnException;
        string? previous = Environment.GetEnvironmentVariable("GPX_RENDERER");
        Start();
        try
        {
            Environment.SetEnvironmentVariable("GPX_RENDERER", renderer);
            WaylandDispatch.OnException = (_, e) => errors.Add(e);
            using var connection = WaylandConnection.ConnectToFd(TakeClientFd());
            using var owner = create(connection);
            test(this, connection, owner);
            Assert.Equal(0, connection.GetError());
            Assert.Equal(0, errors.Count, string.Join("\n", errors));
        }
        finally
        {
            Dispose();
            foreach (var request in ReceivedRequests)
                foreach (int fd in request.Fds) LibC.close(fd);
            Environment.SetEnvironmentVariable("GPX_RENDERER", previous);
            WaylandDispatch.OnException = previousSink;
        }
        Assert.Equal(baseline, WaylandDispatch.ActiveHandleCount);
    }

    /// <summary>Optional hook invoked on the mock server thread for every received client request.</summary>
    public Action<MockClientRequest>? OnRequest { get; set; }
    public MockClientRequest[] ReceivedRequests => _requests.ToArray();

    internal MockClientRequest[] Requests(uint id, uint opcode) =>
        ReceivedRequests.Where(r => r.ObjectId == id && r.Opcode == opcode).ToArray();
    internal MockClientRequest Last(uint id, uint opcode) =>
        ReceivedRequests.Last(r => r.ObjectId == id && r.Opcode == opcode);
    internal uint Created(string iface, uint opcode) =>
        ReceivedRequests.Last(r => r.Interface == iface && r.Opcode == opcode).Word();

    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(ServerLoop) { IsBackground = true, Name = "MockWaylandServer" };
        _thread.Start();
    }

    /// <summary>Hands the client end of the socket to the caller (for <c>WaylandConnection.ConnectToFd</c>); once only.</summary>
    public int TakeClientFd()
    {
        int fd = Interlocked.Exchange(ref _clientFd, -1);
        return fd >= 0 ? fd : throw new InvalidOperationException("MockWaylandServer client fd was already taken or closed.");
    }

    /// <summary>Adds a global, announcing it at once when the client already has a registry.</summary>
    public uint AddGlobal(string interfaceName, uint version) => AddGlobalCore(interfaceName, version, output: null);

    /// <summary>Adds a <c>wl_output</c> global with full geometry/mode/scale/xdg_output metadata.</summary>
    public uint AddOutput(MockOutputConfig config, uint version = 4) => AddGlobalCore("wl_output", version, config);

    uint AddGlobalCore(string interfaceName, uint version, MockOutputConfig? output)
    {
        uint name, regId;
        lock (_stateLock)
        {
            name = _nextGlobalName++;
            _globals.Add(new MockGlobal(name, interfaceName, version, output));
            regId = _registryId;
        }
        if (regId != 0) SendGlobal(regId, name, interfaceName, version);
        return name;
    }

    public void RemoveGlobal(uint globalName)
    {
        uint regId;
        lock (_stateLock)
        {
            _globals.RemoveAll(g => g.Name == globalName);
            regId = _registryId;
        }
        if (regId != 0) SendEvent(regId, WlRegistryEvt.GlobalRemove, globalName);
    }

    public void SendXdgWmBasePing(uint serial)
    {
        uint wmBaseId;
        lock (_stateLock) wmBaseId = _xdgWmBaseId;
        if (wmBaseId == 0) throw new InvalidOperationException("Client has not bound xdg_wm_base yet.");
        _pongEvent.Reset();
        SendEvent(wmBaseId, XdgWmBaseEvt.Ping, serial);
    }

    public bool WaitForPong(uint expectedSerial, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline && !_pongs.Contains(expectedSerial))
        {
            _pongEvent.Wait(20);
            _pongEvent.Reset();
        }
        return _pongs.Contains(expectedSerial);
    }

    /// <summary>Sends a Wayland event frame, with optional <c>SCM_RIGHTS</c> fds, to the client.</summary>
    public void SendEvent(uint objectId, uint opcode, params ReadOnlySpan<EventArg> args) =>
        SendWithFds(objectId, opcode, [], args);

    public void SendWithFds(uint objectId, uint opcode, ReadOnlySpan<int> fds, params ReadOnlySpan<EventArg> args)
    {
        var writer = new WaylandWireWriter();
        foreach (var arg in args) arg.Write(writer);
        SendRaw(writer.BuildFrame(objectId, checked((ushort)opcode)), fds);
    }

    void SendGlobal(uint registryId, uint name, string interfaceName, uint version) =>
        SendEvent(registryId, WlRegistryEvt.Global, name, interfaceName, version);

    void SendRaw(ReadOnlySpan<byte> frame, ReadOnlySpan<int> fds)
    {
        lock (_stateLock)
        {
            if (_serverFd < 0 || _stopping) return;
            byte* ctrlBuf = stackalloc byte[256];
            fixed (byte* pData = frame)
            {
                for (int sent = 0; sent < frame.Length;)
                {
                    var iov = new UnixSocket.IoVec { Base = pData + sent, Len = (nuint)(frame.Length - sent) };
                    var msg = new UnixSocket.MsgHdr { Iov = &iov, IovLen = 1 };
                    // Attach SCM_RIGHTS on the first sendmsg call only.
                    if (sent == 0 && !fds.IsEmpty)
                    {
                        nuint fdBytes = (nuint)(fds.Length * sizeof(int)), cmsgSpace = UnixSocket.CmsgSpace(fdBytes);
                        if (cmsgSpace > 256) throw new ArgumentException("Too many file descriptors for single sendmsg.", nameof(fds));
                        new Span<byte>(ctrlBuf, (int)cmsgSpace).Clear();
                        *(UnixSocket.CMsgHdr*)ctrlBuf = new() { Len = UnixSocket.CmsgHeaderAlignedSize + fdBytes, Level = UnixSocket.SOL_SOCKET, Type = UnixSocket.SCM_RIGHTS };
                        fds.CopyTo(new Span<int>(ctrlBuf + UnixSocket.CmsgHeaderAlignedSize, fds.Length));
                        msg.Control = ctrlBuf; msg.ControlLen = cmsgSpace;
                    }
                    nint n = UnixSocket.sendmsg(_serverFd, &msg, UnixSocket.MSG_NOSIGNAL);
                    if (n < 0 && Marshal.GetLastPInvokeError() == WaylandLibC.EINTR) continue;
                    if (n <= 0) return;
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
            int sfd = Volatile.Read(ref _serverFd), efd = Volatile.Read(ref _stopEventFd);
            if (sfd < 0 || efd < 0) break;
            fds[0] = new LibC.PollFd { fd = sfd, events = WaylandLibC.POLLIN };
            fds[1] = new LibC.PollFd { fd = efd, events = WaylandLibC.POLLIN };
            if (LibC.poll(fds, 2, 100) <= 0) continue;
            if ((fds[1].revents & WaylandLibC.POLLIN) != 0) break;
            if ((fds[0].revents & (WaylandLibC.POLLIN | WaylandLibC.POLLHUP | WaylandLibC.POLLERR)) == 0) continue;

            nint n;
            fixed (byte* pBuf = recvBuf)
            {
                var iov = new UnixSocket.IoVec { Base = pBuf, Len = (nuint)recvBuf.Length };
                var msg = new UnixSocket.MsgHdr { Iov = &iov, IovLen = 1, Control = ctrlBuf, ControlLen = 256 };
                n = UnixSocket.recvmsg(sfd, &msg, UnixSocket.MSG_CMSG_CLOEXEC);
                if (n <= 0) break;
                // Collect received SCM_RIGHTS fds.
                for (nuint offset = 0; offset + UnixSocket.CmsgHeaderAlignedSize <= msg.ControlLen;)
                {
                    var cmsg = (UnixSocket.CMsgHdr*)(ctrlBuf + offset);
                    if (cmsg->Len < UnixSocket.CmsgHeaderAlignedSize) break;
                    if (cmsg->Level == UnixSocket.SOL_SOCKET && cmsg->Type == UnixSocket.SCM_RIGHTS)
                    {
                        int* fdPtr = (int*)(ctrlBuf + offset + UnixSocket.CmsgHeaderAlignedSize);
                        for (int i = 0; i < (int)(cmsg->Len - UnixSocket.CmsgHeaderAlignedSize) / sizeof(int); i++) pendingFds.Enqueue(fdPtr[i]);
                    }
                    offset += UnixSocket.Align8(cmsg->Len);
                }
            }
            pending.AddRange(recvBuf.AsSpan(0, (int)n));
            while (WaylandWireMessage.TryDecode(CollectionsMarshal.AsSpan(pending), out var wireMsg, out int consumed))
            {
                pending.RemoveRange(0, consumed);
                int[] msgFds = [.. pendingFds];
                pendingFds.Clear();
                HandleClientMessage(wireMsg, msgFds);
            }
        }
        while (pendingFds.TryDequeue(out int orphanFd)) LibC.close(orphanFd);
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
            case "wl_display" when msg.Opcode == WlDisplayOp.Sync:
                uint callbackId = reader.ReadNewId();
                SendEvent(callbackId, WlCallbackEvt.Done, 0);
                SendEvent(1, WlDisplayEvt.DeleteId, callbackId);
                break;
            case "wl_display" when msg.Opcode == WlDisplayOp.GetRegistry:
                uint regId = reader.ReadNewId();
                MockGlobal[] snapshot;
                lock (_stateLock)
                {
                    _registryId = regId;
                    _objects[regId] = new MockObject(regId, "wl_registry", 1, 0);
                    snapshot = _globals.ToArray();
                }
                foreach (var g in snapshot) SendGlobal(regId, g.Name, g.Interface, g.Version);
                break;
            case "wl_registry" when msg.Opcode == WlRegistryOp.Bind:
                uint globalName = reader.ReadUInt();
                string boundIface = reader.ReadString() ?? "";
                uint boundVersion = reader.ReadUInt(), newId = reader.ReadNewId();
                MockGlobal? matchedGlobal;
                lock (_stateLock)
                {
                    _objects[newId] = new MockObject(newId, boundIface, boundVersion, globalName);
                    if (boundIface == "xdg_wm_base") _xdgWmBaseId = newId;
                    matchedGlobal = _globals.FirstOrDefault(g => g.Name == globalName);
                }
                if (boundIface == "wl_output" && matchedGlobal?.Output is { } outCfg) EmitOutputEvents(newId, boundVersion, outCfg);
                break;
            case "xdg_wm_base" when msg.Opcode == XdgWmBaseOp.Pong:
                _pongs.Enqueue(reader.ReadUInt());
                _pongEvent.Set();
                break;
            case "xdg_wm_base" when msg.Opcode == XdgWmBaseOp.Destroy:
                lock (_stateLock) if (_xdgWmBaseId == msg.ObjectId) _xdgWmBaseId = 0;
                DeleteClientObject(msg.ObjectId);
                break;
            case "zxdg_output_manager_v1" when msg.Opcode == ZxdgOutputManagerV1Op.GetXdgOutput:
                uint xdgOutId = reader.ReadNewId(), wlOutId = reader.ReadObject(), xdgVersion = target?.Version ?? 1, wlOutVer = 1;
                MockGlobal? outGlobal = null;
                lock (_stateLock)
                {
                    _objects[xdgOutId] = new MockObject(xdgOutId, "zxdg_output_v1", xdgVersion, 0, wlOutId);
                    if (_objects.TryGetValue(wlOutId, out var wlOutObj))
                        (wlOutVer, outGlobal) = (wlOutObj.Version, _globals.FirstOrDefault(g => g.Name == wlOutObj.GlobalName));
                }
                if (outGlobal?.Output is { } xdgCfg) EmitXdgOutputEvents(xdgOutId, xdgVersion, wlOutId, wlOutVer, xdgCfg);
                break;
            case "zxdg_output_manager_v1" when msg.Opcode == ZxdgOutputManagerV1Op.Destroy:
            case "wl_output" when msg.Opcode == WlOutputOp.Release:
            case "zxdg_output_v1" when msg.Opcode == ZxdgOutputV1Op.Destroy:
            case "wl_shm" when msg.Opcode == WlShmOp.Release:
            case "wl_seat" when msg.Opcode == WlSeatOp.Release:
            case "wp_fractional_scale_manager_v1" or "wp_viewporter" or "wp_cursor_shape_manager_v1" or "zxdg_decoration_manager_v1"
                or "xdg_wm_dialog_v1" or "xdg_activation_v1" or "zwp_text_input_manager_v3" when msg.Opcode == 0:
            case "zwp_primary_selection_device_manager_v1" when msg.Opcode == ZwpPrimarySelectionDeviceManagerV1Op.Destroy:
                DeleteClientObject(msg.ObjectId);
                break;
        }
        OnRequest?.Invoke(req);
    }

    void DeleteClientObject(uint objectId)
    {
        lock (_stateLock) _objects.Remove(objectId);
        SendEvent(1, WlDisplayEvt.DeleteId, objectId);
    }

    void EmitOutputEvents(uint outputId, uint version, MockOutputConfig cfg)
    {
        SendEvent(outputId, WlOutputEvt.Geometry, cfg.X, cfg.Y, cfg.PhysicalWidthMm, cfg.PhysicalHeightMm,
            0 /* subpixel unknown */, cfg.Make, cfg.Model, cfg.Transform);
        SendEvent(outputId, WlOutputEvt.Mode, (uint)(WlOutputModeFlags.Current | WlOutputModeFlags.Preferred),
            cfg.ModeWidth, cfg.ModeHeight, cfg.RefreshMillihertz);
        if (version >= 2) SendEvent(outputId, WlOutputEvt.Scale, cfg.Scale);
        if (version >= 4)
        {
            SendEvent(outputId, WlOutputEvt.Name, cfg.Name);
            SendEvent(outputId, WlOutputEvt.Description, cfg.Description);
        }
        if (version >= 2) SendEvent(outputId, WlOutputEvt.Done);
    }

    void EmitXdgOutputEvents(uint xdgOutId, uint xdgVersion, uint wlOutId, uint wlOutVersion, MockOutputConfig cfg)
    {
        int scale = Math.Max(1, cfg.Scale);
        SendEvent(xdgOutId, ZxdgOutputV1Evt.LogicalPosition, cfg.LogicalX ?? cfg.X, cfg.LogicalY ?? cfg.Y);
        SendEvent(xdgOutId, ZxdgOutputV1Evt.LogicalSize, cfg.LogicalWidth ?? cfg.ModeWidth / scale, cfg.LogicalHeight ?? cfg.ModeHeight / scale);
        if (xdgVersion >= 2)
        {
            SendEvent(xdgOutId, ZxdgOutputV1Evt.Name, cfg.Name);
            SendEvent(xdgOutId, ZxdgOutputV1Evt.Description, cfg.Description);
        }
        if (xdgVersion < 3) SendEvent(xdgOutId, ZxdgOutputV1Evt.Done);
        else if (wlOutVersion >= 2) SendEvent(wlOutId, WlOutputEvt.Done);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = _stopping = true;
        int efd = Volatile.Read(ref _stopEventFd);
        if (efd >= 0) { ulong one = 1; LibC.write(efd, &one, 8); }
        _thread?.Join(2000);
        _thread = null;
        foreach (int fd in new[] { Interlocked.Exchange(ref _clientFd, -1), Interlocked.Exchange(ref _serverFd, -1), Interlocked.Exchange(ref _stopEventFd, -1) })
            if (fd >= 0) LibC.close(fd);
        _pongEvent.Dispose();
    }

    static partial class UnixSocket
    {
        const string Lib = "libc.so.6";
        public const int AF_UNIX = 1, SOCK_STREAM = 1, SOCK_CLOEXEC = 0x80000, SOL_SOCKET = 1, SCM_RIGHTS = 1;
        public const int MSG_NOSIGNAL = 0x4000, MSG_CMSG_CLOEXEC = 0x40000000;
        public const nuint CmsgHeaderAlignedSize = 16; // LP64: sizeof(size_t) + 2 * sizeof(int)

        public static nuint Align8(nuint len) => (len + 7) & ~(nuint)7;
        public static nuint CmsgSpace(nuint dataLen) => CmsgHeaderAlignedSize + Align8(dataLen);

        [StructLayout(LayoutKind.Sequential)] public struct IoVec { public void* Base; public nuint Len; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MsgHdr { public void* Name; public uint NameLen; public IoVec* Iov; public nuint IovLen; public void* Control; public nuint ControlLen; public int Flags; }
        [StructLayout(LayoutKind.Sequential)] public struct CMsgHdr { public nuint Len; public int Level; public int Type; }

        [LibraryImport(Lib, SetLastError = true)] public static partial int socketpair(int domain, int type, int protocol, int* sv);
        [LibraryImport(Lib, SetLastError = true)] public static partial nint sendmsg(int sockfd, MsgHdr* msg, int flags);
        [LibraryImport(Lib, SetLastError = true)] public static partial nint recvmsg(int sockfd, MsgHdr* msg, int flags);
    }
}
