// D-Bus wire format: signatures, marshalling and unmarshalling of every basic and container type, written from the
// D-Bus specification ("Type System", "Marshaling (Wire Format)"). Values are plain CLR objects so no reflection is needed
// (AOT/trim-safe): see DBusReader for the CLR type of each D-Bus type.
using System.Buffers.Binary;
using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Gpx.Platform.Linux.DBus;

/// <summary>Signature helpers: alignment, splitting into single complete types, validation.</summary>
internal static class DBusSignature
{
    /// <summary>Maximum signature length (spec: 255 bytes).</summary>
    public const int MaxLength = 255;

    /// <summary>Alignment in bytes of a type code (the first character of a complete type).</summary>
    public static int Alignment(char code) => code switch
    {
        'y' or 'g' or 'v' => 1,
        'n' or 'q' => 2,
        'b' or 'i' or 'u' or 's' or 'o' or 'a' or 'h' => 4,
        'x' or 't' or 'd' or '(' or '{' => 8,
        _ => throw new DBusProtocolException($"unknown type code '{code}'"),
    };

    /// <summary>Length of the single complete type starting at sig[start]. Throws on malformed signatures.</summary>
    public static int CompleteTypeLength(string sig, int start) => CompleteTypeLength(sig, start, 0, 0);

    static int CompleteTypeLength(string sig, int start, int arrayDepth, int structDepth)
    {
        if (start >= sig.Length) throw new DBusProtocolException($"signature \"{sig}\" ends inside a type");
        char c = sig[start];
        switch (c)
        {
            case 'y': case 'b': case 'n': case 'q': case 'i': case 'u': case 'x': case 't': case 'd': case 'h': case 's': case 'o': case 'g': case 'v':
                return 1;
            case 'a':
                if (arrayDepth >= 32) throw new DBusProtocolException("array nesting deeper than 32");
                if (start + 1 < sig.Length && sig[start + 1] == '{')
                {
                    int p = start + 2;
                    if (p >= sig.Length || !IsBasic(sig[p])) throw new DBusProtocolException($"dict key in \"{sig}\" must be a basic type");
                    p += 1;
                    p += CompleteTypeLength(sig, p, arrayDepth + 1, structDepth + 1);
                    if (p >= sig.Length || sig[p] != '}') throw new DBusProtocolException($"dict entry in \"{sig}\" needs exactly two types");
                    return p + 1 - start;
                }
                return 1 + CompleteTypeLength(sig, start + 1, arrayDepth + 1, structDepth);
            case '(':
            {
                if (structDepth >= 32) throw new DBusProtocolException("struct nesting deeper than 32");
                int p = start + 1;
                if (p < sig.Length && sig[p] == ')') throw new DBusProtocolException("empty struct");
                while (p < sig.Length && sig[p] != ')') p += CompleteTypeLength(sig, p, arrayDepth, structDepth + 1);
                if (p >= sig.Length) throw new DBusProtocolException($"unterminated struct in \"{sig}\"");
                return p + 1 - start;
            }
            default:
                throw new DBusProtocolException($"invalid type code '{c}' in \"{sig}\"");
        }
    }

    /// <summary>Whether the code is a basic type (usable as a dict key).</summary>
    public static bool IsBasic(char c) => c is 'y' or 'b' or 'n' or 'q' or 'i' or 'u' or 'x' or 't' or 'd' or 'h' or 's' or 'o' or 'g';

    /// <summary>Splits a signature into its single complete types ("sa{sv}u" → "s", "a{sv}", "u").</summary>
    public static string[] Split(string sig)
    {
        if (sig.Length > MaxLength) throw new DBusProtocolException("signature longer than 255");
        var list = new List<string>();
        for (int i = 0; i < sig.Length;)
        {
            int n = CompleteTypeLength(sig, i);
            list.Add(sig.Substring(i, n));
            i += n;
        }
        return [.. list];
    }

    /// <summary>Whether sig is a valid signature (any number of complete types).</summary>
    public static bool IsValid(string sig) { try { Split(sig); return true; } catch (DBusProtocolException) { return false; } }

    /// <summary>Whether sig is exactly one complete type.</summary>
    public static bool IsSingleCompleteType(string sig) { try { return sig.Length > 0 && CompleteTypeLength(sig, 0) == sig.Length; } catch (DBusProtocolException) { return false; } }
}

/// <summary>Little-endian D-Bus marshaller. Alignment is relative to the start of the buffer, so a body is written into its own writer
/// (a message body always starts on an 8-byte boundary).</summary>
internal sealed class DBusWriter
{
    /// <summary>Largest array payload the spec allows (64 MiB).</summary>
    public const int MaxArrayLength = 64 * 1024 * 1024;
    byte[] _buf = new byte[128];
    int _len;

    /// <summary>Bytes written so far.</summary>
    public int Length => _len;
    /// <summary>The written bytes.</summary>
    public ReadOnlySpan<byte> Written => _buf.AsSpan(0, _len);
    /// <summary>Copy of the written bytes.</summary>
    public byte[] ToArray() => _buf.AsSpan(0, _len).ToArray();

    Span<byte> Grow(int n)
    {
        if (_len + n > _buf.Length) Array.Resize(ref _buf, Math.Max(_buf.Length * 2, _len + n));
        var s = _buf.AsSpan(_len, n);
        _len += n;
        return s;
    }

    /// <summary>Writes zero bytes up to the next multiple of align.</summary>
    public void Pad(int align)
    {
        int pad = (align - _len % align) % align;
        if (pad > 0) Grow(pad).Clear();
    }

    /// <summary>BYTE ('y').</summary>
    public void WriteByte(byte v) => Grow(1)[0] = v;
    /// <summary>BOOLEAN ('b'): a uint32 0 or 1.</summary>
    public void WriteBoolean(bool v) => WriteUInt32(v ? 1u : 0u);
    /// <summary>INT16 ('n').</summary>
    public void WriteInt16(short v) { Pad(2); BinaryPrimitives.WriteInt16LittleEndian(Grow(2), v); }
    /// <summary>UINT16 ('q').</summary>
    public void WriteUInt16(ushort v) { Pad(2); BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v); }
    /// <summary>INT32 ('i').</summary>
    public void WriteInt32(int v) { Pad(4); BinaryPrimitives.WriteInt32LittleEndian(Grow(4), v); }
    /// <summary>UINT32 ('u').</summary>
    public void WriteUInt32(uint v) { Pad(4); BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v); }
    /// <summary>INT64 ('x').</summary>
    public void WriteInt64(long v) { Pad(8); BinaryPrimitives.WriteInt64LittleEndian(Grow(8), v); }
    /// <summary>UINT64 ('t').</summary>
    public void WriteUInt64(ulong v) { Pad(8); BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), v); }
    /// <summary>DOUBLE ('d'), IEEE 754.</summary>
    public void WriteDouble(double v) { Pad(8); BinaryPrimitives.WriteDoubleLittleEndian(Grow(8), v); }

    /// <summary>STRING ('s'): uint32 byte length, UTF-8 bytes, NUL. Embedded NULs are rejected.</summary>
    public void WriteString(string s)
    {
        if (s.Contains('\0')) throw new DBusProtocolException("D-Bus strings cannot contain NUL");
        int n = Encoding.UTF8.GetByteCount(s);
        WriteUInt32((uint)n);
        Encoding.UTF8.GetBytes(s, Grow(n));
        WriteByte(0);
    }

    /// <summary>OBJECT_PATH ('o'): like a string, validated.</summary>
    public void WriteObjectPath(ObjectPath p)
    {
        if (!ObjectPath.IsValid(p.Value)) throw new DBusProtocolException($"invalid object path \"{p.Value}\"");
        WriteString(p.Value);
    }

    /// <summary>SIGNATURE ('g'): byte length, ASCII, NUL.</summary>
    public void WriteSignature(string sig)
    {
        if (sig.Length > DBusSignature.MaxLength) throw new DBusProtocolException("signature longer than 255");
        WriteByte((byte)sig.Length);
        Encoding.ASCII.GetBytes(sig, Grow(sig.Length));
        WriteByte(0);
    }

    /// <summary>Starts an array: writes the length placeholder and pads to the element alignment. Returns the token for EndArray.</summary>
    public (int LengthAt, int Start) BeginArray(int elementAlignment)
    {
        WriteUInt32(0);
        int at = _len - 4;
        Pad(elementAlignment);
        return (at, _len);
    }

    /// <summary>Ends an array: patches the byte length (padding after the length field excluded, as the spec says).</summary>
    public void EndArray((int LengthAt, int Start) token)
    {
        int n = _len - token.Start;
        if (n > MaxArrayLength) throw new DBusProtocolException("array longer than 64 MiB");
        BinaryPrimitives.WriteUInt32LittleEndian(_buf.AsSpan(token.LengthAt, 4), (uint)n);
    }

    /// <summary>VARIANT ('v'): signature then the value.</summary>
    public void WriteVariant(DBusVariant v)
    {
        if (!DBusSignature.IsSingleCompleteType(v.Signature)) throw new DBusProtocolException($"variant signature \"{v.Signature}\" is not one complete type");
        WriteSignature(v.Signature);
        Write(v.Signature, v.Value);
    }

    /// <summary>Writes several values for a signature of several complete types (a message body).</summary>
    public void WriteValues(string signature, IReadOnlyList<object> values)
    {
        var types = DBusSignature.Split(signature);
        if (types.Length != values.Count) throw new DBusProtocolException($"signature \"{signature}\" has {types.Length} types but {values.Count} values were given");
        for (int i = 0; i < types.Length; i++) Write(types[i], values[i]);
    }

    /// <summary>Writes one value of a single complete type. CLR inputs: numbers (any IConvertible), bool, string, ObjectPath or string for
    /// 'o', Signature or string for 'g', DBusVariant for 'v', byte[] or any IEnumerable for arrays, IDictionary or
    /// IEnumerable of KeyValuePair&lt;object, object&gt; for dicts, object[] or a tuple for structs.</summary>
    public void Write(string type, object value)
    {
        var inv = CultureInfo.InvariantCulture;
        switch (type[0])
        {
            case 'y': WriteByte(value is byte b ? b : Convert.ToByte(value, inv)); return;
            case 'b': WriteBoolean(value is bool bo ? bo : Convert.ToBoolean(value, inv)); return;
            case 'n': WriteInt16(Convert.ToInt16(value, inv)); return;
            case 'q': WriteUInt16(Convert.ToUInt16(value, inv)); return;
            case 'i': WriteInt32(Convert.ToInt32(value, inv)); return;
            case 'u': case 'h': WriteUInt32(Convert.ToUInt32(value, inv)); return;
            case 'x': WriteInt64(Convert.ToInt64(value, inv)); return;
            case 't': WriteUInt64(Convert.ToUInt64(value, inv)); return;
            case 'd': WriteDouble(Convert.ToDouble(value, inv)); return;
            case 's': WriteString(value as string ?? throw Mismatch(type, value)); return;
            case 'o': WriteObjectPath(value is ObjectPath op ? op : new ObjectPath(value as string ?? throw Mismatch(type, value))); return;
            case 'g': WriteSignature(value is Signature sg ? sg.Value : value as string ?? throw Mismatch(type, value)); return;
            case 'v': WriteVariant(value as DBusVariant ?? throw Mismatch(type, value)); return;
            case '(':
            {
                Pad(8);
                var fields = DBusSignature.Split(type[1..^1]);
                var items = AsItems(value, type);
                if (items.Count != fields.Length) throw new DBusProtocolException($"struct {type} needs {fields.Length} fields, got {items.Count}");
                for (int i = 0; i < fields.Length; i++) Write(fields[i], items[i]);
                return;
            }
            case 'a':
            {
                string elem = type[1..];
                if (elem[0] == '{')
                {
                    string inner = elem[1..^1];
                    int keyLen = DBusSignature.CompleteTypeLength(inner, 0);
                    string kt = inner[..keyLen], vt = inner[keyLen..];
                    var tok = BeginArray(8);
                    foreach (var (k, v) in Entries(value, type)) { Pad(8); Write(kt, k); Write(vt, v); }
                    EndArray(tok);
                    return;
                }
                var t = BeginArray(DBusSignature.Alignment(elem[0]));
                if (elem == "y" && value is byte[] bytes) bytes.CopyTo(Grow(bytes.Length));
                else if (value is IEnumerable e and not string) foreach (var item in e) Write(elem, item!);
                else throw Mismatch(type, value);
                EndArray(t);
                return;
            }
            default: throw new DBusProtocolException($"cannot write type \"{type}\"");
        }
    }

    static IReadOnlyList<object> AsItems(object value, string type)
    {
        if (value is object[] arr) return arr;
        if (value is ITuple tu) { var a = new object[tu.Length]; for (int i = 0; i < a.Length; i++) a[i] = tu[i]!; return a; }
        throw Mismatch(type, value);
    }

    static IEnumerable<(object Key, object Value)> Entries(object value, string type)
    {
        if (value is IDictionary d) { foreach (DictionaryEntry de in d) yield return (de.Key, de.Value!); yield break; }
        if (value is IEnumerable<KeyValuePair<object, object>> kvs) { foreach (var kv in kvs) yield return (kv.Key, kv.Value); yield break; }
        if (value is IEnumerable<KeyValuePair<string, DBusVariant>> sv) { foreach (var kv in sv) yield return (kv.Key, kv.Value); yield break; }
        throw Mismatch(type, value);
    }

    static DBusProtocolException Mismatch(string type, object? value) =>
        new($"value of type {value?.GetType().Name ?? "null"} does not match D-Bus type \"{type}\"");
}

/// <summary>D-Bus unmarshaller for either byte order. CLR types produced: y byte, b bool, n short, q ushort, i int, u/h uint, x long,
/// t ulong, d double, s string, o ObjectPath, g Signature, v DBusVariant, ay byte[], a{..} Dictionary&lt;object, object&gt; (key order
/// kept), other arrays object[], structs object[].</summary>
internal sealed class DBusReader
{
    readonly byte[] _data;
    readonly int _end;
    int _pos;
    readonly int _origin;
    int _variants; // variants open around the value being read

    /// <summary>Deepest variant-in-variant nesting a reader accepts. Signatures bound array and struct nesting, but a variant carries
    /// its own signature, so nested variants recursed once per 3 bytes of message until the stack overflowed.</summary>
    public const int MaxVariantDepth = 64;

    /// <summary>Reads data[start..end); alignment is computed relative to origin (the start of the message or body).</summary>
    public DBusReader(byte[] data, bool bigEndian, int start = 0, int end = -1, int origin = -1)
    {
        _data = data; _pos = start; _end = end < 0 ? data.Length : end; _origin = origin < 0 ? start : origin; BigEndian = bigEndian;
    }

    /// <summary>Whether multi-byte values are big-endian ('B' messages).</summary>
    public bool BigEndian { get; }
    /// <summary>Current absolute position.</summary>
    public int Position => _pos;
    /// <summary>Whether everything was consumed.</summary>
    public bool AtEnd => _pos >= _end;

    ReadOnlySpan<byte> Take(int n)
    {
        if (n < 0 || _pos + n > _end) throw new DBusProtocolException("message truncated");
        var s = _data.AsSpan(_pos, n);
        _pos += n;
        return s;
    }

    /// <summary>Skips padding to the alignment; the padding must be zero (spec).</summary>
    public void Align(int align)
    {
        int rel = _pos - _origin;
        int pad = (align - rel % align) % align;
        foreach (var b in Take(pad)) if (b != 0) throw new DBusProtocolException("non-zero padding");
    }

    /// <summary>BYTE.</summary>
    public byte ReadByte() => Take(1)[0];
    /// <summary>BOOLEAN (only 0 and 1 are valid).</summary>
    public bool ReadBoolean() { uint v = ReadUInt32(); return v switch { 0 => false, 1 => true, _ => throw new DBusProtocolException("boolean value " + v) }; }
    /// <summary>INT16.</summary>
    public short ReadInt16() { Align(2); var s = Take(2); return BigEndian ? BinaryPrimitives.ReadInt16BigEndian(s) : BinaryPrimitives.ReadInt16LittleEndian(s); }
    /// <summary>UINT16.</summary>
    public ushort ReadUInt16() { Align(2); var s = Take(2); return BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s); }
    /// <summary>INT32.</summary>
    public int ReadInt32() { Align(4); var s = Take(4); return BigEndian ? BinaryPrimitives.ReadInt32BigEndian(s) : BinaryPrimitives.ReadInt32LittleEndian(s); }
    /// <summary>UINT32.</summary>
    public uint ReadUInt32() { Align(4); var s = Take(4); return BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(s) : BinaryPrimitives.ReadUInt32LittleEndian(s); }
    /// <summary>INT64.</summary>
    public long ReadInt64() { Align(8); var s = Take(8); return BigEndian ? BinaryPrimitives.ReadInt64BigEndian(s) : BinaryPrimitives.ReadInt64LittleEndian(s); }
    /// <summary>UINT64.</summary>
    public ulong ReadUInt64() { Align(8); var s = Take(8); return BigEndian ? BinaryPrimitives.ReadUInt64BigEndian(s) : BinaryPrimitives.ReadUInt64LittleEndian(s); }
    /// <summary>DOUBLE.</summary>
    public double ReadDouble() { Align(8); var s = Take(8); return BigEndian ? BinaryPrimitives.ReadDoubleBigEndian(s) : BinaryPrimitives.ReadDoubleLittleEndian(s); }

    /// <summary>STRING (validated UTF-8, NUL terminated).</summary>
    public string ReadString()
    {
        uint n = ReadUInt32();
        if (n > int.MaxValue - 1) throw new DBusProtocolException("string too long");
        var s = Take((int)n + 1);
        if (s[^1] != 0) throw new DBusProtocolException("string not NUL terminated");
        var body = s[..^1];
        if (body.Contains((byte)0)) throw new DBusProtocolException("string contains NUL");
        try { return new UTF8Encoding(false, true).GetString(body); }
        catch (DecoderFallbackException) { throw new DBusProtocolException("string is not valid UTF-8"); }
    }

    /// <summary>OBJECT_PATH.</summary>
    public ObjectPath ReadObjectPath()
    {
        var s = ReadString();
        if (!ObjectPath.IsValid(s)) throw new DBusProtocolException($"invalid object path \"{s}\"");
        return new ObjectPath(s);
    }

    /// <summary>SIGNATURE.</summary>
    public string ReadSignature()
    {
        int n = ReadByte();
        var s = Take(n + 1);
        if (s[^1] != 0) throw new DBusProtocolException("signature not NUL terminated");
        var sig = Encoding.ASCII.GetString(s[..^1]);
        if (!DBusSignature.IsValid(sig)) throw new DBusProtocolException($"invalid signature \"{sig}\"");
        return sig;
    }

    /// <summary>VARIANT.</summary>
    public DBusVariant ReadVariant()
    {
        var sig = ReadSignature();
        if (!DBusSignature.IsSingleCompleteType(sig)) throw new DBusProtocolException($"variant signature \"{sig}\" is not one complete type");
        if (_variants == MaxVariantDepth) throw new DBusProtocolException($"variants nested deeper than {MaxVariantDepth}");
        _variants++;
        try { return new DBusVariant(sig, Read(sig)); }
        finally { _variants--; }
    }

    /// <summary>Reads the values of a signature of several complete types.</summary>
    public object[] ReadValues(string signature)
    {
        var types = DBusSignature.Split(signature);
        var r = new object[types.Length];
        for (int i = 0; i < types.Length; i++) r[i] = Read(types[i]);
        return r;
    }

    /// <summary>Reads one value of a single complete type.</summary>
    public object Read(string type)
    {
        switch (type[0])
        {
            case 'y': return ReadByte();
            case 'b': return ReadBoolean();
            case 'n': return ReadInt16();
            case 'q': return ReadUInt16();
            case 'i': return ReadInt32();
            case 'u': case 'h': return ReadUInt32();
            case 'x': return ReadInt64();
            case 't': return ReadUInt64();
            case 'd': return ReadDouble();
            case 's': return ReadString();
            case 'o': return ReadObjectPath();
            case 'g': return new Signature(ReadSignature());
            case 'v': return ReadVariant();
            case '(':
            {
                Align(8);
                var fields = DBusSignature.Split(type[1..^1]);
                var r = new object[fields.Length];
                for (int i = 0; i < fields.Length; i++) r[i] = Read(fields[i]);
                return r;
            }
            case 'a':
            {
                uint n = ReadUInt32();
                if (n > DBusWriter.MaxArrayLength) throw new DBusProtocolException("array longer than 64 MiB");
                string elem = type[1..];
                Align(DBusSignature.Alignment(elem[0]));
                int end = _pos + (int)n;
                if (end > _end) throw new DBusProtocolException("array runs past the end of the message");
                if (elem == "y") return Take((int)n).ToArray();
                if (elem[0] == '{')
                {
                    string inner = elem[1..^1];
                    int keyLen = DBusSignature.CompleteTypeLength(inner, 0);
                    string kt = inner[..keyLen], vt = inner[keyLen..];
                    var d = new Dictionary<object, object>();
                    while (_pos < end) { Align(8); var k = Read(kt); d[k] = Read(vt); }
                    if (_pos != end) throw new DBusProtocolException("array length does not match its elements");
                    return d;
                }
                var list = new List<object>();
                while (_pos < end) list.Add(Read(elem));
                if (_pos != end) throw new DBusProtocolException("array length does not match its elements");
                return list.ToArray();
            }
            default: throw new DBusProtocolException($"cannot read type \"{type}\"");
        }
    }
}
