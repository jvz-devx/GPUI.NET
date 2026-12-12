using System.Net.Sockets;
using System.Text;
using Gpx.Platform.Linux.DBus;

namespace Gpx.Linux.Tests;

/// <summary>One D-Bus client connected over a socketpair. The test drives both ends of the connection.</summary>
class FakeBus(Stream stream, string uniqueName = ":1.42", uint serial = 100) : IDisposable
{
    readonly object _write = new();
    readonly Dictionary<uint, TaskCompletionSource<DBusMessage>> _replies = new();
    public readonly List<string> Matches = [], Removed = [];
    public Func<DBusMessage, DBusMessage?>? OnCall;
    public Action<string>? OnAddMatch;
    public Action<DBusMessage>? OnReplyWritten;
    public DBusMessage? LastCall;
    public string? AuthLine;

    public static FakeBus Start(out DBusConnection client) => Connect(s => new FakeBus(s), out client, "fake-bus");

    protected static T Connect<T>(Func<Stream, T> create, out DBusConnection client, string name,
        Action<Action>? post = null, string guid = "fakeguid") where T : FakeBus
    {
        var (a, b) = SocketPair.Create();
        var bus = create(b);
        var auth = Task.Run(() =>
        {
            if (b.ReadByte() != 0) throw new IOException("no NUL byte");
            bus.AuthLine = ReadLine(b);
            b.Write(Encoding.ASCII.GetBytes($"OK {guid}\r\n"));
            b.Flush();
            if (ReadLine(b) != "BEGIN") throw new IOException("no BEGIN");
            new Thread(bus.Loop) { IsBackground = true, Name = name }.Start();
        });
        client = DBusConnection.Open(a, "1000", post, isBus: true, timeout: TimeSpan.FromSeconds(5));
        auth.Wait();
        return bus;
    }

    static string ReadLine(Stream s)
    {
        var sb = new StringBuilder();
        int c;
        while ((c = s.ReadByte()) >= 0 && c != '\n') sb.Append((char)c);
        return sb.ToString().TrimEnd('\r');
    }

    protected bool Write(DBusMessage m)
    {
        lock (_write)
        {
            m.Sender ??= Sender(m);
            try
            {
                stream.Write(m.Encode(++serial));
                stream.Flush();
                return true;
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { return false; }
        }
    }

    protected virtual string Sender(DBusMessage m) =>
        m.Type == DBusMessageType.Signal && m.Interface == DBusNames.Bus ? DBusNames.Bus : ":1.7";

    public void Emit(DBusMessage signal) => Write(signal);

    public DBusMessage CallClient(DBusMessage call, string sender = ":1.7")
    {
        var tcs = new TaskCompletionSource<DBusMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_write)
        {
            call.Sender = sender;
            lock (_replies) _replies[++serial] = tcs;
            stream.Write(call.Encode(serial));
            stream.Flush();
        }
        if (!tcs.Task.Wait(5000)) throw new AssertionException($"no reply to {call.Interface}.{call.Member} on {call.Path}");
        return tcs.Task.Result;
    }

    /// <summary>A Ping reply confirms earlier signals were dispatched on the reader thread.</summary>
    public void WaitForDispatch() => Assert.Equal(DBusMessageType.MethodReturn,
        CallClient(DBusMessage.MethodCall(uniqueName, "/", "org.freedesktop.DBus.Peer", "Ping")).Type);

    void Loop()
    {
        try
        {
            while (DBusConnection.ReadMessage(stream) is { } m)
            {
                if (m.Type is DBusMessageType.MethodReturn or DBusMessageType.Error)
                {
                    TaskCompletionSource<DBusMessage>? completion;
                    lock (_replies) _replies.Remove(m.ReplySerial!.Value, out completion);
                    completion?.TrySetResult(m);
                    continue;
                }
                if (StampSender) m.Sender = uniqueName;
                if (m.Type == DBusMessageType.Signal) ReceiveSignal(m);
                else if (m.Destination == DBusNames.Bus) BusCall(m);
                else ReceiveCall(m);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or DBusProtocolException or InvalidOperationException) { }
        catch (SocketException) when (IgnoreSocketClose) { }
    }

    protected virtual bool StampSender => true;
    protected virtual bool IgnoreSocketClose => false;
    protected virtual void ReceiveSignal(DBusMessage signal) { }

    protected virtual void BusCall(DBusMessage m)
    {
        switch (m.Member)
        {
            case "Hello":
                Write(m.CreateReply("s", uniqueName));
                break;
            case "AddMatch":
                var rule = (string)m.ReadBody()[0];
                lock (Matches) Matches.Add(rule);
                Write(m.CreateReply());
                OnAddMatch?.Invoke(rule);
                break;
            case "RemoveMatch":
                lock (Removed) Removed.Add((string)m.ReadBody()[0]);
                if ((m.Flags & DBusMessageFlags.NoReplyExpected) == 0) Write(m.CreateReply());
                break;
            default:
                Write(m.CreateError(DBusNames.ErrorUnknownMethod));
                break;
        }
    }

    protected virtual void ReceiveCall(DBusMessage m)
    {
        LastCall = m;
        if (OnCall?.Invoke(m) is { } reply && Write(reply)) OnReplyWritten?.Invoke(reply);
    }

    public void Dispose()
    {
        try { stream.Dispose(); }
        catch (Exception) { }
    }
}
