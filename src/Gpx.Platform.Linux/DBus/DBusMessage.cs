// D-Bus message framing (lane L1), from the D-Bus specification "Message Format": 12 fixed header bytes, the header field array
// a(yv), padding to 8, the body. Encoding is always little-endian; decoding accepts both byte orders (the bus forwards messages in
// the sender's byte order).
using System.Buffers.Binary;

namespace Gpx.Platform.Linux.DBus;

/// <summary>One D-Bus message. The body is kept as raw bytes plus its signature; <see cref="ReadBody"/> decodes it.</summary>
internal sealed class DBusMessage
{
    /// <summary>Largest message the spec allows (128 MiB).</summary>
    public const int MaxMessageLength = 128 * 1024 * 1024;
    /// <summary>Header field codes.</summary>
    public const byte FieldPath = 1, FieldInterface = 2, FieldMember = 3, FieldErrorName = 4, FieldReplySerial = 5, FieldDestination = 6,
        FieldSender = 7, FieldSignature = 8, FieldUnixFds = 9;

    /// <summary>Message type.</summary>
    public DBusMessageType Type { get; set; }
    /// <summary>Flags.</summary>
    public DBusMessageFlags Flags { get; set; }
    /// <summary>Serial assigned by the sender (set by the connection when sending).</summary>
    public uint Serial { get; set; }
    /// <summary>PATH header field.</summary>
    public ObjectPath? Path { get; set; }
    /// <summary>INTERFACE header field.</summary>
    public string? Interface { get; set; }
    /// <summary>MEMBER header field.</summary>
    public string? Member { get; set; }
    /// <summary>ERROR_NAME header field.</summary>
    public string? ErrorName { get; set; }
    /// <summary>REPLY_SERIAL header field.</summary>
    public uint? ReplySerial { get; set; }
    /// <summary>DESTINATION header field.</summary>
    public string? Destination { get; set; }
    /// <summary>SENDER header field (filled in by the bus).</summary>
    public string? Sender { get; set; }
    /// <summary>SIGNATURE of the body ("" = empty body).</summary>
    public string Signature { get; set; } = "";
    /// <summary>UNIX_FDS header field (fd passing is not supported; kept for completeness).</summary>
    public uint? UnixFds { get; set; }
    /// <summary>Raw body bytes.</summary>
    public byte[] Body { get; set; } = [];
    /// <summary>Byte order of <see cref="Body"/>.</summary>
    public bool BodyBigEndian { get; set; }

    /// <summary>Decodes the body according to <see cref="Signature"/>.</summary>
    public object[] ReadBody()
    {
        var r = new DBusReader(Body, BodyBigEndian);
        var values = r.ReadValues(Signature);
        if (!r.AtEnd) throw new DBusProtocolException("body has bytes beyond its signature");
        return values;
    }

    /// <summary>Encodes the body (little-endian) and sets the signature.</summary>
    public DBusMessage WithBody(string signature, params object[] values)
    {
        var w = new DBusWriter();
        w.WriteValues(signature, values);
        Signature = signature; Body = w.ToArray(); BodyBigEndian = false;
        return this;
    }

    /// <summary>A method call.</summary>
    public static DBusMessage MethodCall(string? destination, string path, string iface, string member, string signature = "", params object[] args) =>
        new DBusMessage { Type = DBusMessageType.MethodCall, Destination = destination, Path = new ObjectPath(path), Interface = iface, Member = member }
            .WithBody(signature, args);

    /// <summary>A signal.</summary>
    public static DBusMessage Signal(string path, string iface, string member, string signature = "", params object[] args) =>
        new DBusMessage { Type = DBusMessageType.Signal, Path = new ObjectPath(path), Interface = iface, Member = member }.WithBody(signature, args);

    /// <summary>A method return for this call.</summary>
    public DBusMessage CreateReply(string signature = "", params object[] args) =>
        new DBusMessage { Type = DBusMessageType.MethodReturn, ReplySerial = Serial, Destination = Sender }
            .WithBody(signature, args);

    /// <summary>An error reply for this call.</summary>
    public DBusMessage CreateError(string errorName, string? message = null)
    {
        var m = new DBusMessage { Type = DBusMessageType.Error, ReplySerial = Serial, Destination = Sender, ErrorName = errorName };
        return message is null ? m : m.WithBody("s", message);
    }

    /// <summary>For an error message: the exception it describes.</summary>
    public DBusErrorException ToException()
    {
        string? text = null;
        if (Signature.Length > 0 && Signature[0] == 's') { try { text = ReadBody()[0] as string; } catch (DBusProtocolException) { } }
        return new DBusErrorException(ErrorName ?? DBusNames.ErrorFailed, text);
    }

    /// <summary>Checks the header fields the spec requires for the message type.</summary>
    public void Validate()
    {
        switch (Type)
        {
            case DBusMessageType.MethodCall:
                if (Path is null || Member is null) throw new DBusProtocolException("method call without PATH or MEMBER"); break;
            case DBusMessageType.MethodReturn:
                if (ReplySerial is null) throw new DBusProtocolException("method return without REPLY_SERIAL"); break;
            case DBusMessageType.Error:
                if (ReplySerial is null || ErrorName is null) throw new DBusProtocolException("error without REPLY_SERIAL or ERROR_NAME"); break;
            case DBusMessageType.Signal:
                if (Path is null || Interface is null || Member is null) throw new DBusProtocolException("signal without PATH, INTERFACE or MEMBER"); break;
            default: throw new DBusProtocolException("invalid message type " + (int)Type);
        }
    }

    /// <summary>Serializes the message with the given serial (little-endian).</summary>
    public byte[] Encode(uint serial)
    {
        if (serial == 0) throw new ArgumentOutOfRangeException(nameof(serial), "serial must be non-zero");
        Serial = serial;
        Validate();
        var w = new DBusWriter();
        w.WriteByte((byte)'l');
        w.WriteByte((byte)Type);
        w.WriteByte((byte)Flags);
        w.WriteByte(1);
        w.WriteUInt32((uint)Body.Length);
        w.WriteUInt32(serial);
        var arr = w.BeginArray(8);
        void Field(byte code, string sig, object value) { w.Pad(8); w.WriteByte(code); w.WriteSignature(sig); w.Write(sig, value); }
        if (Path is { } p) Field(FieldPath, "o", p);
        if (Interface is { } i) Field(FieldInterface, "s", i);
        if (Member is { } m) Field(FieldMember, "s", m);
        if (ErrorName is { } e) Field(FieldErrorName, "s", e);
        if (ReplySerial is { } rs) Field(FieldReplySerial, "u", rs);
        if (Destination is { } d) Field(FieldDestination, "s", d);
        if (Sender is { } s) Field(FieldSender, "s", s);
        if (Signature.Length > 0) Field(FieldSignature, "g", new Signature(Signature));
        if (UnixFds is { } fds) Field(FieldUnixFds, "u", fds);
        w.EndArray(arr);
        w.Pad(8);
        var body = BodyBigEndian ? throw new InvalidOperationException("re-encode a big-endian body with WithBody first") : Body;
        var head = w.Written;
        if (head.Length + body.Length > MaxMessageLength) throw new DBusProtocolException("message longer than 128 MiB");
        var result = new byte[head.Length + body.Length];
        head.CopyTo(result);
        body.CopyTo(result, head.Length);
        return result;
    }

    /// <summary>Total message length from its first 16 bytes (fixed header + header-field array length).</summary>
    public static int FrameLength(ReadOnlySpan<byte> first16)
    {
        if (first16.Length < 16) throw new ArgumentException("need 16 bytes", nameof(first16));
        bool be = first16[0] switch { (byte)'l' => false, (byte)'B' => true, _ => throw new DBusProtocolException($"bad endianness byte 0x{first16[0]:x2}") };
        if (first16[3] != 1) throw new DBusProtocolException("unsupported protocol version " + first16[3]);
        uint body = be ? BinaryPrimitives.ReadUInt32BigEndian(first16[4..]) : BinaryPrimitives.ReadUInt32LittleEndian(first16[4..]);
        uint fields = be ? BinaryPrimitives.ReadUInt32BigEndian(first16[12..]) : BinaryPrimitives.ReadUInt32LittleEndian(first16[12..]);
        long header = 16 + (long)fields;
        header = (header + 7) & ~7L;
        long total = header + body;
        if (fields > DBusWriter.MaxArrayLength || total > MaxMessageLength) throw new DBusProtocolException("message longer than 128 MiB");
        return (int)total;
    }

    /// <summary>Parses one complete message.</summary>
    public static DBusMessage Decode(byte[] data)
    {
        int total = FrameLength(data);
        if (data.Length != total) throw new DBusProtocolException($"message is {data.Length} bytes, header says {total}");
        bool be = data[0] == (byte)'B';
        var r = new DBusReader(data, be, 0, total, 0);
        r.ReadByte();
        var m = new DBusMessage { Type = (DBusMessageType)r.ReadByte(), Flags = (DBusMessageFlags)r.ReadByte() };
        r.ReadByte();
        uint bodyLen = r.ReadUInt32();
        m.Serial = r.ReadUInt32();
        if (m.Serial == 0) throw new DBusProtocolException("serial 0");
        uint fieldsLen = r.ReadUInt32();
        r.Align(8);
        int fieldsEnd = r.Position + (int)fieldsLen;
        while (r.Position < fieldsEnd)
        {
            r.Align(8);
            byte code = r.ReadByte();
            var v = r.ReadVariant();
            string expect = code switch { FieldPath => "o", FieldInterface or FieldMember or FieldErrorName or FieldDestination or FieldSender => "s",
                FieldReplySerial or FieldUnixFds => "u", FieldSignature => "g", _ => v.Signature };
            if (v.Signature != expect) throw new DBusProtocolException($"header field {code} has type {v.Signature}, expected {expect}");
            switch (code)
            {
                case FieldPath: m.Path = (ObjectPath)v.Value; break;
                case FieldInterface: m.Interface = (string)v.Value; break;
                case FieldMember: m.Member = (string)v.Value; break;
                case FieldErrorName: m.ErrorName = (string)v.Value; break;
                case FieldReplySerial: m.ReplySerial = (uint)v.Value; break;
                case FieldDestination: m.Destination = (string)v.Value; break;
                case FieldSender: m.Sender = (string)v.Value; break;
                case FieldSignature: m.Signature = ((Signature)v.Value).Value; break;
                case FieldUnixFds: m.UnixFds = (uint)v.Value; break;
                default: break; // unknown fields must be ignored (spec)
            }
        }
        if (r.Position != fieldsEnd) throw new DBusProtocolException("header field array length mismatch");
        r.Align(8);
        if (total - r.Position != bodyLen) throw new DBusProtocolException("body length mismatch");
        m.Body = data.AsSpan(r.Position, (int)bodyLen).ToArray();
        m.BodyBigEndian = be;
        m.Validate();
        return m;
    }

    /// <summary>Short description for logs.</summary>
    public override string ToString() => Type switch
    {
        DBusMessageType.MethodCall => $"call #{Serial} {Destination} {Path} {Interface}.{Member}({Signature})",
        DBusMessageType.MethodReturn => $"return #{Serial} for #{ReplySerial} ({Signature})",
        DBusMessageType.Error => $"error #{Serial} for #{ReplySerial} {ErrorName}",
        DBusMessageType.Signal => $"signal #{Serial} {Sender} {Path} {Interface}.{Member}({Signature})",
        _ => "invalid message",
    };
}
