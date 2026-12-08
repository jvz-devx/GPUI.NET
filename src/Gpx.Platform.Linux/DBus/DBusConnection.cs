// D-Bus client connection (lane L1): address parsing, SASL EXTERNAL authentication, Hello, method calls with timeouts, signals with
// match rules, and exported objects (method-call handlers, for later AT-SPI/IBus use). Written from the D-Bus specification
// ("Server Addresses", "Authentication Protocol", "Message Bus Specification"). Dependency-free: a Stream over a Unix socket
// (System.Net.Sockets, AOT-safe), one background reader thread, no reflection.
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Gpx.Platform.Linux.DBus;

/// <summary>One entry of a D-Bus server address ("unix:path=/run/user/1000/bus").</summary>
internal sealed record DBusAddressEntry(string Transport, IReadOnlyDictionary<string, string> Keys)
{
    /// <summary>Parses a server address: entries separated by ';', "transport:key=value,key=value", values %-escaped.</summary>
    public static IReadOnlyList<DBusAddressEntry> Parse(string address)
    {
        var list = new List<DBusAddressEntry>();
        foreach (var part in address.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) throw new FormatException($"D-Bus address entry \"{part}\" has no transport");
            var keys = new Dictionary<string, string>();
            foreach (var kv in part[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = kv.IndexOf('=');
                if (eq <= 0) throw new FormatException($"D-Bus address key \"{kv}\" has no value");
                keys[kv[..eq]] = Unescape(kv[(eq + 1)..]);
            }
            list.Add(new DBusAddressEntry(part[..colon], keys));
        }
        return list;
    }

    static string Unescape(string s)
    {
        if (!s.Contains('%')) return s;
        var bytes = new List<byte>();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '%' && i + 2 < s.Length && byte.TryParse(s.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)) { bytes.Add(b); i += 2; }
            else if (s[i] == '%') throw new FormatException($"bad %-escape in D-Bus address value \"{s}\"");
            else bytes.AddRange(Encoding.UTF8.GetBytes(s[i].ToString()));
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    /// <summary>The Unix socket this entry connects to: a path, or an abstract name (returned with a leading NUL); null for
    /// transports a client cannot connect to here (tcp, launchd, unix:tmpdir/dir which are listen-only).</summary>
    public string? UnixSocket => Transport != "unix" ? null
        : Keys.TryGetValue("path", out var p) ? p
        : Keys.TryGetValue("abstract", out var a) ? "\0" + a
        : null;
}

/// <summary>A match rule (Message Bus Specification "Match Rules"), used both for AddMatch on the bus and for local dispatch.</summary>
internal sealed record DBusMatchRule
{
    /// <summary>Message type ("signal" by default).</summary>
    public string? Type { get; init; } = "signal";
    /// <summary>Sender (well-known or unique name). Locally only unique names (":1.5") are compared; the bus applies well-known names.</summary>
    public string? Sender { get; init; }
    /// <summary>Interface.</summary>
    public string? Interface { get; init; }
    /// <summary>Member.</summary>
    public string? Member { get; init; }
    /// <summary>Exact object path.</summary>
    public string? Path { get; init; }
    /// <summary>Path namespace (the path itself or anything below it).</summary>
    public string? PathNamespace { get; init; }
    /// <summary>String arguments that must match exactly (argN='value').</summary>
    public IReadOnlyDictionary<int, string>? Args { get; init; }

    /// <summary>The rule as the bus expects it: key='value' pairs, apostrophes written as '\''.</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        void Add(string key, string? v) { if (v is not null) parts.Add(key + "=" + Quote(v)); }
        Add("type", Type); Add("sender", Sender); Add("interface", Interface); Add("member", Member); Add("path", Path); Add("path_namespace", PathNamespace);
        if (Args is not null) foreach (var (i, v) in Args.OrderBy(a => a.Key)) Add("arg" + i.ToString(CultureInfo.InvariantCulture), v);
        return string.Join(',', parts);
    }

    /// <summary>Quotes a match-rule value: '...' with each apostrophe as '\'' (the spec's escaping).</summary>
    public static string Quote(string v) => "'" + v.Replace("'", "'\\''") + "'";

    /// <summary>Whether the message matches (sender compared only when the rule names a unique name).</summary>
    public bool Matches(DBusMessage m)
    {
        if (Type is not null && Type != m.Type switch
            { DBusMessageType.Signal => "signal", DBusMessageType.MethodCall => "method_call", DBusMessageType.MethodReturn => "method_return", DBusMessageType.Error => "error", _ => "" })
            return false;
        if (Sender is not null && Sender.StartsWith(':') && Sender != m.Sender) return false;
        if (Interface is not null && Interface != m.Interface) return false;
        if (Member is not null && Member != m.Member) return false;
        string? path = m.Path?.Value;
        if (Path is not null && Path != path) return false;
        if (PathNamespace is not null && (path is null || !(path == PathNamespace || path.StartsWith(PathNamespace.TrimEnd('/') + "/", StringComparison.Ordinal)))) return false;
        if (Args is { Count: > 0 })
        {
            object[] body;
            try { body = m.ReadBody(); } catch (DBusProtocolException) { return false; }
            foreach (var (i, v) in Args) if (i >= body.Length || body[i] is not string s || s != v) return false;
        }
        return true;
    }
}

/// <summary>Authentication failed (the server rejected EXTERNAL, or the conversation broke off).</summary>
internal sealed class DBusAuthException(string message) : Exception(message);

/// <summary>A connection to a message bus (or a peer). Thread-safe. Replies complete on the reader thread; signal handlers, exported
/// object handlers and the Closed event run through the post function given at creation (e.g. the UI dispatcher), inline on the
/// reader thread when none was given.</summary>
internal sealed class DBusConnection : IDisposable
{
    /// <summary>Default method call timeout (the reference implementation's default, 25 s).</summary>
    public static readonly TimeSpan DefaultCallTimeout = TimeSpan.FromSeconds(25);

    readonly Stream _stream;
    readonly Action<Action> _post;
    readonly object _writeLock = new();
    readonly ConcurrentDictionary<uint, TaskCompletionSource<DBusMessage>> _pending = new();
    readonly ConcurrentDictionary<uint, Action<DBusMessage>> _callbacks = new(); // lane L3 IME hook (CallWithCallback)
    readonly List<Subscription> _subscriptions = [];
    readonly ConcurrentDictionary<string, Func<DBusMessage, DBusMessage?>> _objects = new();
    readonly ConcurrentDictionary<string, Func<DBusMessage, DBusMessage?>> _objectTrees = new(); // L2 (AT-SPI): RegisterObjectTree
    readonly Thread _reader;
    int _serial;
    volatile bool _closed;

    DBusConnection(Stream stream, Action<Action>? post, bool isBus)
    {
        _stream = stream;
        _post = post ?? (a => a());
        IsBus = isBus;
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "gpx-dbus-reader" };
    }

    /// <summary>Whether the peer is a message bus (Hello was sent; Subscribe adds match rules on the bus).</summary>
    public bool IsBus { get; }
    /// <summary>Our unique name on the bus (":1.42"), null for peer connections.</summary>
    public string? UniqueName { get; private set; }
    /// <summary>Server GUID from the authentication OK line.</summary>
    public string? ServerGuid { get; private set; }
    /// <summary>Address this connection was opened with (diagnostics); null for streams.</summary>
    public string? Address { get; private set; }
    /// <summary>False after the stream closed or failed.</summary>
    public bool IsConnected => !_closed;
    /// <summary>Why the connection closed (null while connected or after Dispose).</summary>
    public Exception? CloseReason { get; private set; }
    /// <summary>Raised once when the connection closes (through the post function).</summary>
    public event Action<Exception?>? Closed;
    /// <summary>Messages received (diagnostics).</summary>
    public int MessagesReceived => _received;
    int _received;

    /// <summary>The session bus address: DBUS_SESSION_BUS_ADDRESS, else $XDG_RUNTIME_DIR/bus when that socket exists (what systemd
    /// user sessions provide). Null with the reason when neither is available.</summary>
    public static string? SessionBusAddress(out string reason, Func<string, string?>? env = null, Func<string, bool>? exists = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        exists ??= File.Exists;
        var a = env("DBUS_SESSION_BUS_ADDRESS");
        if (!string.IsNullOrWhiteSpace(a)) { reason = "DBUS_SESSION_BUS_ADDRESS"; return a; }
        var rt = env("XDG_RUNTIME_DIR");
        if (!string.IsNullOrEmpty(rt) && exists(Path.Combine(rt, "bus"))) { reason = "XDG_RUNTIME_DIR/bus"; return "unix:path=" + Path.Combine(rt, "bus"); }
        reason = "no session bus: DBUS_SESSION_BUS_ADDRESS is not set and $XDG_RUNTIME_DIR/bus does not exist";
        return null;
    }

    /// <summary>Connects to the session bus (see <see cref="SessionBusAddress"/>), authenticates and says Hello.</summary>
    public static DBusConnection ConnectSessionBus(Action<Action>? post = null, TimeSpan? timeout = null)
    {
        var address = SessionBusAddress(out var why) ?? throw new DBusErrorException(DBusNames.ErrorDisconnected, why);
        return Connect(address, post, timeout);
    }

    /// <summary>Connects to the first usable entry of a server address, authenticates (EXTERNAL with our uid) and says Hello.</summary>
    public static DBusConnection Connect(string address, Action<Action>? post = null, TimeSpan? timeout = null)
    {
        var errors = new List<string>();
        foreach (var entry in DBusAddressEntry.Parse(address))
        {
            if (entry.UnixSocket is not { } path) { errors.Add($"{entry.Transport}: unsupported transport"); continue; }
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Connect(new UnixDomainSocketEndPoint(path));
                var c = Open(new NetworkStream(socket, ownsSocket: true), CurrentUid(), post, isBus: true, timeout);
                c.Address = address;
                return c;
            }
            catch (Exception e) when (e is SocketException or IOException or DBusAuthException)
            {
                socket.Dispose();
                errors.Add($"{path.Replace("\0", "@")}: {e.Message}");
            }
        }
        throw new DBusErrorException(DBusNames.ErrorDisconnected, $"cannot connect to D-Bus address \"{address}\": " + string.Join("; ", errors));
    }

    /// <summary>The uid EXTERNAL authenticates as: Uid line of /proc/self/status on Linux; null elsewhere (callers pass their own).</summary>
    public static string? CurrentUid()
    {
        try
        {
            foreach (var l in File.ReadLines("/proc/self/status"))
                if (l.StartsWith("Uid:", StringComparison.Ordinal)) return l[4..].Trim().Split('\t', ' ')[0];
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Opens a connection over an already connected stream: authenticates with EXTERNAL (uid given as decimal text; null sends an
    /// empty authorization identity, meaning "the credentials of the socket"), then sends Hello when isBus.</summary>
    public static DBusConnection Open(Stream stream, string? uid, Action<Action>? post = null, bool isBus = true, TimeSpan? timeout = null)
    {
        var t = timeout ?? TimeSpan.FromSeconds(5);
        var c = new DBusConnection(stream, post, isBus);
        int oldTimeout = stream.CanTimeout ? stream.ReadTimeout : -1;
        try
        {
            if (stream.CanTimeout) stream.ReadTimeout = (int)t.TotalMilliseconds;
            c.ServerGuid = Authenticate(stream, uid);
        }
        catch (IOException e) { throw new DBusAuthException("D-Bus authentication failed: " + e.Message); }
        finally { if (stream.CanTimeout) stream.ReadTimeout = oldTimeout; }
        c._reader.Start();
        if (isBus)
        {
            try { c.UniqueName = (string)c.Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "Hello"), t)[0]; }
            catch { c.Dispose(); throw; }
        }
        return c;
    }

    /// <summary>Client side of SASL EXTERNAL: NUL byte, AUTH EXTERNAL &lt;hex(uid)&gt;, expect OK &lt;guid&gt;, BEGIN. Returns the GUID.</summary>
    public static string Authenticate(Stream s, string? uid)
    {
        s.WriteByte(0);
        string hex = uid is null ? "" : Convert.ToHexString(Encoding.ASCII.GetBytes(uid)).ToLowerInvariant();
        WriteLine(s, hex.Length > 0 ? "AUTH EXTERNAL " + hex : "AUTH EXTERNAL");
        for (int round = 0; round < 4; round++)
        {
            var line = ReadLine(s);
            if (line.StartsWith("OK ", StringComparison.Ordinal) || line == "OK")
            {
                WriteLine(s, "BEGIN");
                return line.Length > 3 ? line[3..].Trim() : "";
            }
            if (line.StartsWith("DATA", StringComparison.Ordinal)) { WriteLine(s, "DATA"); continue; } // server asks for the (empty) response
            if (line.StartsWith("REJECTED", StringComparison.Ordinal)) throw new DBusAuthException("server rejected AUTH EXTERNAL (it offers: " + line[8..].Trim() + ")");
            if (line.StartsWith("ERROR", StringComparison.Ordinal)) throw new DBusAuthException("server answered " + line);
            throw new DBusAuthException("unexpected authentication line: " + line);
        }
        throw new DBusAuthException("authentication did not finish");
    }

    internal static void WriteLine(Stream s, string line) { var b = Encoding.ASCII.GetBytes(line + "\r\n"); s.Write(b); s.Flush(); }

    /// <summary>Reads one CRLF-terminated ASCII line (before BEGIN nothing else is on the stream, so byte-wise reading is safe).</summary>
    internal static string ReadLine(Stream s)
    {
        var sb = new StringBuilder();
        while (true)
        {
            int b = s.ReadByte();
            if (b < 0) throw new IOException("connection closed during authentication");
            if (b == '\n') { if (sb.Length > 0 && sb[^1] == '\r') sb.Length--; return sb.ToString(); }
            if (sb.Length > 16384) throw new IOException("authentication line too long");
            sb.Append((char)b);
        }
    }

    // ---- sending ---------------------------------------------------------------------------------------------------------------
    /// <summary>Sends a message and returns its serial.</summary>
    public uint Send(DBusMessage m)
    {
        if (_closed) throw new DBusErrorException(DBusNames.ErrorDisconnected, "the D-Bus connection is closed" + (CloseReason is { } r ? ": " + r.Message : ""));
        lock (_writeLock)
        {
            uint serial = (uint)Interlocked.Increment(ref _serial);
            var bytes = m.Encode(serial);
            try { _stream.Write(bytes); _stream.Flush(); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
            { Close(e); throw new DBusErrorException(DBusNames.ErrorDisconnected, "write failed: " + e.Message); }
            return serial;
        }
    }

    /// <summary>Calls a method; the task gives the reply's body values, or fails with <see cref="DBusErrorException"/> for an error reply,
    /// a timeout (<see cref="DBusNames.ErrorTimeout"/>) or a closed connection.</summary>
    public async Task<object[]> CallAsync(DBusMessage call, TimeSpan? timeout = null)
    {
        var reply = await CallRawAsync(call, timeout).ConfigureAwait(false);
        return reply.ReadBody();
    }

    /// <summary>Like <see cref="CallAsync"/> but returns the reply message.</summary>
    public Task<DBusMessage> CallRawAsync(DBusMessage call, TimeSpan? timeout = null)
    {
        if (call.Type != DBusMessageType.MethodCall) throw new ArgumentException("not a method call", nameof(call));
        var tcs = new TaskCompletionSource<DBusMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        uint serial;
        lock (_writeLock)
        {
            // Register before writing so a fast reply cannot arrive before the waiter exists.
            serial = (uint)(_serial + 1);
            _pending[serial] = tcs;
            try { uint s = Send(call); if (s != serial) throw new InvalidOperationException("serial mismatch"); }
            catch { _pending.TryRemove(serial, out _); throw; }
        }
        var limit = timeout ?? DefaultCallTimeout;
        if (limit != Timeout.InfiniteTimeSpan)
        {
            var cts = new CancellationTokenSource(limit);
            cts.Token.Register(() =>
            {
                if (_pending.TryRemove(serial, out var p))
                    p.TrySetException(new DBusErrorException(DBusNames.ErrorTimeout, $"no reply to {call.Interface}.{call.Member} within {limit.TotalMilliseconds:0} ms"));
            });
            tcs.Task.ContinueWith(_ => cts.Dispose(), TaskScheduler.Default);
        }
        return tcs.Task.ContinueWith(t =>
        {
            var m = t.GetAwaiter().GetResult();
            if (m.Type == DBusMessageType.Error) throw m.ToException();
            return m;
        }, TaskScheduler.Default);
    }

    /// <summary>Synchronous call (blocks the caller, never the reader thread). Safe on the UI thread: replies do not need it.</summary>
    public object[] Call(DBusMessage call, TimeSpan? timeout = null)
    {
        try { return CallAsync(call, timeout).GetAwaiter().GetResult(); }
        catch (AggregateException e) when (e.InnerException is not null) { throw e.InnerException; }
    }

    /// <summary>Lane L3 IME hook. Calls a method and hands the reply (or error) to onReply through the post function, in wire order with
    /// signals: a signal the peer sent before the reply is handled before onReply (CallAsync completes on the thread pool instead). On
    /// timeout or a closed connection onReply gets a synthetic error message (ErrorName Timeout / Disconnected).</summary>
    public void CallWithCallback(DBusMessage call, Action<DBusMessage> onReply, TimeSpan? timeout = null)
    {
        if (call.Type != DBusMessageType.MethodCall) throw new ArgumentException("not a method call", nameof(call));
        uint serial;
        lock (_writeLock)
        {
            serial = (uint)(_serial + 1);
            _callbacks[serial] = onReply;
            try { uint s = Send(call); if (s != serial) throw new InvalidOperationException("serial mismatch"); }
            catch { _callbacks.TryRemove(serial, out _); throw; }
        }
        var limit = timeout ?? DefaultCallTimeout;
        if (limit == Timeout.InfiniteTimeSpan) return;
        Timer? timer = null;
        timer = new Timer(_ =>
        {
            timer?.Dispose();
            if (_callbacks.TryRemove(serial, out var cb))
            {
                var err = new DBusMessage { Type = DBusMessageType.Error, ErrorName = DBusNames.ErrorTimeout, ReplySerial = serial };
                _post(() => cb(err));
            }
        }, null, limit, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Emits a signal.</summary>
    public void EmitSignal(string path, string iface, string member, string signature = "", params object[] args) =>
        Send(DBusMessage.Signal(path, iface, member, signature, args));

    // ---- signals -----------------------------------------------------------------------------------------------------------------
    sealed class Subscription(DBusConnection owner, DBusMatchRule rule, Action<DBusMessage> handler) : IDisposable
    {
        public readonly DBusMatchRule Rule = rule;
        public readonly Action<DBusMessage> Handler = handler;
        int _disposed;
        public bool Active => _disposed == 0;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            owner.Unsubscribe(this);
        }
    }

    /// <summary>Routes messages matching the rule to handler (through the post function). On a bus this first registers the rule with
    /// AddMatch and waits for the bus to confirm it, so a signal sent right after this returns is delivered. Dispose to remove.</summary>
    public IDisposable Subscribe(DBusMatchRule rule, Action<DBusMessage> handler, TimeSpan? timeout = null)
    {
        var sub = new Subscription(this, rule, handler);
        lock (_subscriptions) _subscriptions.Add(sub);
        if (IsBus)
        {
            try { Call(DBusMessage.MethodCall(DBusNames.Bus, DBusNames.BusPath, DBusNames.Bus, "AddMatch", "s", rule.ToString()), timeout ?? TimeSpan.FromSeconds(5)); }
            catch { lock (_subscriptions) _subscriptions.Remove(sub); throw; }
        }
        return sub;
    }

    void Unsubscribe(Subscription sub)
    {
        lock (_subscriptions) _subscriptions.Remove(sub);
        if (IsBus && !_closed)
        {
            try { Send(new DBusMessage { Type = DBusMessageType.MethodCall, Destination = DBusNames.Bus, Path = new ObjectPath(DBusNames.BusPath),
                Interface = DBusNames.Bus, Member = "RemoveMatch", Flags = DBusMessageFlags.NoReplyExpected }.WithBody("s", sub.Rule.ToString())); }
            catch (DBusErrorException) { }
        }
    }

    /// <summary>Active subscriptions (diagnostics/tests).</summary>
    public int SubscriptionCount { get { lock (_subscriptions) return _subscriptions.Count; } }

    // ---- exported objects ----------------------------------------------------------------------------------------------------------
    /// <summary>Handles method calls to path. The handler runs through the post function and returns the reply (CreateReply/CreateError),
    /// or null to send nothing. Calls to unknown paths get UnknownObject; org.freedesktop.DBus.Peer.Ping is answered for any path.</summary>
    public IDisposable RegisterObject(string path, Func<DBusMessage, DBusMessage?> handler)
    {
        if (!ObjectPath.IsValid(path)) throw new ArgumentException("invalid object path", nameof(path));
        if (!_objects.TryAdd(path, handler)) throw new InvalidOperationException($"an object is already registered at {path}");
        return new Registration(() => _objects.TryRemove(path, out _));
    }

    // L2 (AT-SPI): one handler for a whole subtree of object paths (AT-SPI exports one object per accessibility node, created and
    // retired every frame, so per-path registration would churn). Additive: exact registrations are looked up first.
    /// <summary>Handles method calls to prefix and to every path below it (prefix + "/..."), unless an exact
    /// <see cref="RegisterObject"/> registration matches first; the longest registered prefix wins. Same threading and reply rules as
    /// <see cref="RegisterObject"/>.</summary>
    public IDisposable RegisterObjectTree(string prefix, Func<DBusMessage, DBusMessage?> handler)
    {
        if (!ObjectPath.IsValid(prefix)) throw new ArgumentException("invalid object path", nameof(prefix));
        if (!_objectTrees.TryAdd(prefix, handler)) throw new InvalidOperationException($"an object tree is already registered at {prefix}");
        return new Registration(() => _objectTrees.TryRemove(prefix, out _));
    }

    bool TryObjectTree(string path, out Func<DBusMessage, DBusMessage?> handler)
    {
        handler = null!;
        int best = -1;
        foreach (var (prefix, h) in _objectTrees)
        {
            bool under = path == prefix || path.StartsWith(prefix == "/" ? "/" : prefix + "/", StringComparison.Ordinal);
            if (under && prefix.Length > best) { best = prefix.Length; handler = h; }
        }
        return best >= 0;
    }

    sealed class Registration(Action remove) : IDisposable { int _d; public void Dispose() { if (Interlocked.Exchange(ref _d, 1) == 0) remove(); } }

    // ---- receiving ---------------------------------------------------------------------------------------------------------------
    /// <summary>Reads one framed message from a stream (blocking). Null at a clean end of stream before a message starts.</summary>
    public static DBusMessage? ReadMessage(Stream s)
    {
        var head = new byte[16];
        int got = 0;
        while (got < 16)
        {
            int n = s.Read(head, got, 16 - got);
            if (n == 0) { if (got == 0) return null; throw new IOException("connection closed inside a message"); }
            got += n;
        }
        int total = DBusMessage.FrameLength(head);
        var buf = new byte[total];
        head.CopyTo(buf, 0);
        s.ReadExactly(buf, 16, total - 16);
        return DBusMessage.Decode(buf);
    }

    void ReadLoop()
    {
        Exception? reason = null;
        try
        {
            while (!_closed)
            {
                var m = ReadMessage(_stream);
                if (m is null) { reason = new IOException("the peer closed the connection"); break; }
                Interlocked.Increment(ref _received);
                Dispatch(m);
            }
        }
        catch (Exception e) { reason = e; }
        Close(reason);
    }

    void Dispatch(DBusMessage m)
    {
        switch (m.Type)
        {
            case DBusMessageType.MethodReturn:
            case DBusMessageType.Error:
                if (m.ReplySerial is { } rs && _pending.TryRemove(rs, out var tcs)) tcs.TrySetResult(m);
                else if (m.ReplySerial is { } rs2 && _callbacks.TryRemove(rs2, out var cb)) _post(() => cb(m)); // lane L3 IME hook
                break;
            case DBusMessageType.Signal:
            {
                Subscription[] subs;
                lock (_subscriptions) subs = [.. _subscriptions];
                foreach (var s in subs)
                    if (s.Rule.Matches(m)) _post(() => { if (s.Active) s.Handler(m); });
                break;
            }
            case DBusMessageType.MethodCall:
                HandleCall(m);
                break;
        }
    }

    void HandleCall(DBusMessage m)
    {
        bool wantsReply = (m.Flags & DBusMessageFlags.NoReplyExpected) == 0;
        if (m.Interface == "org.freedesktop.DBus.Peer" && m.Member == "Ping") { if (wantsReply) TrySend(m.CreateReply()); return; }
        if (!_objects.TryGetValue(m.Path!.Value.Value, out var handler) && !TryObjectTree(m.Path!.Value.Value, out handler)) // L2: subtree fallback
        {
            if (wantsReply) TrySend(m.CreateError(DBusNames.ErrorUnknownObject, $"no object at {m.Path}"));
            return;
        }
        _post(() =>
        {
            DBusMessage? reply;
            try { reply = handler(m); }
            catch (Exception e) { reply = m.CreateError(DBusNames.ErrorFailed, e.Message); }
            if (reply is not null && wantsReply) TrySend(reply);
        });
    }

    void TrySend(DBusMessage m) { try { Send(m); } catch (DBusErrorException) { } }

    void Close(Exception? reason)
    {
        lock (_writeLock)
        {
            if (_closed) return;
            _closed = true;
            CloseReason = reason;
        }
        var err = new DBusErrorException(DBusNames.ErrorDisconnected, "the D-Bus connection closed" + (reason is null ? "" : ": " + reason.Message));
        foreach (var key in _pending.Keys.ToArray())
            if (_pending.TryRemove(key, out var t)) t.TrySetException(err);
        foreach (var key in _callbacks.Keys.ToArray()) // lane L3 IME hook
            if (_callbacks.TryRemove(key, out var cb))
            {
                var e = new DBusMessage { Type = DBusMessageType.Error, ErrorName = DBusNames.ErrorDisconnected, ReplySerial = key };
                _post(() => cb(e));
            }
        try { _stream.Dispose(); } catch (Exception) { }
        if (Closed is { } handler) _post(() => handler(reason));
    }

    /// <summary>Closes the stream; pending calls fail with <see cref="DBusNames.ErrorDisconnected"/>.</summary>
    public void Dispose()
    {
        if (_closed) return;
        Close(null);
    }
}
