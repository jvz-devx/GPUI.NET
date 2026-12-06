// Lane L3 (IME5): XIM wire format (X11 "The Input Method Protocol" version 1.0): opcodes, header (major, minor, CARD16 length in
// 4-byte units), little-endian marshalling (the client declares 'l' in XIM_CONNECT, so both directions use it), STR/attribute lists with
// pad(n), and the 32-byte core-protocol KeyPress/KeyRelease carried by XIM_FORWARD_EVENT. Written from the protocol specification only.
using System.Buffers.Binary;
using System.Text;

namespace Gpx.Platform.Linux.Input.Ime;

internal static class XimOp
{
    public const byte Connect = 1, ConnectReply = 2, Disconnect = 3, DisconnectReply = 4,
        AuthRequired = 10, AuthReply = 11, AuthNext = 12, AuthSetup = 13, AuthNg = 14, Error = 20,
        Open = 30, OpenReply = 31, Close = 32, CloseReply = 33, RegisterTriggerKeys = 34, TriggerNotify = 35, TriggerNotifyReply = 36,
        SetEventMask = 37, EncodingNegotiation = 38, EncodingNegotiationReply = 39, QueryExtension = 40, QueryExtensionReply = 41,
        SetImValues = 42, SetImValuesReply = 43, GetImValues = 44, GetImValuesReply = 45,
        CreateIc = 50, CreateIcReply = 51, DestroyIc = 52, DestroyIcReply = 53, SetIcValues = 54, SetIcValuesReply = 55,
        GetIcValues = 56, GetIcValuesReply = 57, SetIcFocus = 58, UnsetIcFocus = 59, ForwardEvent = 60, Sync = 61, SyncReply = 62,
        Commit = 63, ResetIc = 64, ResetIcReply = 65, Geometry = 70, StrConversion = 71, StrConversionReply = 72,
        PreeditStart = 73, PreeditStartReply = 74, PreeditDraw = 75, PreeditCaret = 76, PreeditCaretReply = 77, PreeditDone = 78,
        StatusStart = 79, StatusDraw = 80, StatusDone = 81, PreeditState = 82;

    public static string Name(byte op) => op switch
    {
        Connect => "CONNECT", ConnectReply => "CONNECT_REPLY", Disconnect => "DISCONNECT", DisconnectReply => "DISCONNECT_REPLY", Error => "ERROR",
        Open => "OPEN", OpenReply => "OPEN_REPLY", Close => "CLOSE", CloseReply => "CLOSE_REPLY", RegisterTriggerKeys => "REGISTER_TRIGGERKEYS",
        TriggerNotify => "TRIGGER_NOTIFY", TriggerNotifyReply => "TRIGGER_NOTIFY_REPLY", SetEventMask => "SET_EVENT_MASK",
        EncodingNegotiation => "ENCODING_NEGOTIATION", EncodingNegotiationReply => "ENCODING_NEGOTIATION_REPLY", QueryExtension => "QUERY_EXTENSION",
        QueryExtensionReply => "QUERY_EXTENSION_REPLY", SetImValues => "SET_IM_VALUES", SetImValuesReply => "SET_IM_VALUES_REPLY",
        GetImValues => "GET_IM_VALUES", GetImValuesReply => "GET_IM_VALUES_REPLY", CreateIc => "CREATE_IC", CreateIcReply => "CREATE_IC_REPLY",
        DestroyIc => "DESTROY_IC", DestroyIcReply => "DESTROY_IC_REPLY", SetIcValues => "SET_IC_VALUES", SetIcValuesReply => "SET_IC_VALUES_REPLY",
        GetIcValues => "GET_IC_VALUES", GetIcValuesReply => "GET_IC_VALUES_REPLY", SetIcFocus => "SET_IC_FOCUS", UnsetIcFocus => "UNSET_IC_FOCUS",
        ForwardEvent => "FORWARD_EVENT", Sync => "SYNC", SyncReply => "SYNC_REPLY", Commit => "COMMIT", ResetIc => "RESET_IC", ResetIcReply => "RESET_IC_REPLY",
        Geometry => "GEOMETRY", StrConversion => "STR_CONVERSION", StrConversionReply => "STR_CONVERSION_REPLY", PreeditStart => "PREEDIT_START",
        PreeditStartReply => "PREEDIT_START_REPLY", PreeditDraw => "PREEDIT_DRAW", PreeditCaret => "PREEDIT_CARET", PreeditCaretReply => "PREEDIT_CARET_REPLY",
        PreeditDone => "PREEDIT_DONE", StatusStart => "STATUS_START", StatusDraw => "STATUS_DRAW", StatusDone => "STATUS_DONE", PreeditState => "PREEDITSTATE",
        >= AuthRequired and <= AuthNg => "AUTH_" + op, _ => "OP_" + op,
    };
}

/// <summary>XIM constants: input styles, attribute value types, event-mask bits, flags.</summary>
internal static class Xim
{
    public const uint PreeditArea = 0x0001, PreeditCallbacks = 0x0002, PreeditPosition = 0x0004, PreeditNothing = 0x0008, PreeditNone = 0x0010,
        StatusArea = 0x0100, StatusCallbacks = 0x0200, StatusNothing = 0x0400, StatusNone = 0x0800;
    public const ushort TypeCard32 = 3, TypeWindow = 5, TypeStyles = 10, TypePoint = 12, TypeNested = 0x7FFF;
    public const uint KeyPressMask = 1, KeyReleaseMask = 2;
    public const ushort FlagSynchronous = 1, CommitChars = 2, CommitKeySym = 4;
    public const string QueryInputStyle = "queryInputStyle", InputStyle = "inputStyle", ClientWindow = "clientWindow", FocusWindow = "focusWindow",
        PreeditAttributes = "preeditAttributes", SpotLocation = "spotLocation";
    /// <summary>Preference order: on-the-spot first (what upstream requests), then over-the-spot, then root-window style.</summary>
    public static readonly uint[] StylePreference =
    [
        PreeditCallbacks | StatusNothing, PreeditCallbacks | StatusNone, PreeditCallbacks | StatusCallbacks, PreeditCallbacks | StatusArea,
        PreeditPosition | StatusNothing, PreeditPosition | StatusNone, PreeditNothing | StatusNothing, PreeditNone | StatusNone,
    ];
    public static uint ChooseStyle(IReadOnlyList<uint> offered)
    {
        foreach (var s in StylePreference) if (offered.Contains(s)) return s;
        return offered.Count > 0 ? offered[0] : PreeditCallbacks | StatusNothing;
    }
}

/// <summary>Little-endian XIM message builder.</summary>
internal sealed class XimWriter
{
    readonly List<byte> _b = new(64);
    public int Length => _b.Count;
    public XimWriter U8(int v) { _b.Add((byte)v); return this; }
    public XimWriter U16(int v) { _b.Add((byte)v); _b.Add((byte)(v >> 8)); return this; }
    public XimWriter U32(uint v) { U16((int)(v & 0xFFFF)); return U16((int)(v >> 16)); }
    public XimWriter I32(int v) => U32(unchecked((uint)v));
    public XimWriter Bytes(ReadOnlySpan<byte> s) { foreach (var x in s) _b.Add(x); return this; }
    public XimWriter Str(string s) { var a = Encoding.Latin1.GetBytes(s); U8(a.Length); return Bytes(a); }
    public XimWriter Pad4() { while ((_b.Count & 3) != 0) _b.Add(0); return this; }
    public XimWriter Patch16(int at, int v) { _b[at] = (byte)v; _b[at + 1] = (byte)(v >> 8); return this; }
    public byte[] ToArray() => [.. _b];

    /// <summary>Frames body bytes as a message: major, minor 0, CARD16 length in 4-byte units (the body is padded to 4).</summary>
    public static byte[] Message(byte op, ReadOnlySpan<byte> body)
    {
        int padded = (body.Length + 3) & ~3;
        var m = new byte[4 + padded];
        m[0] = op; m[1] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(m.AsSpan(2), (ushort)(padded / 4));
        body.CopyTo(m.AsSpan(4));
        return m;
    }
}

/// <summary>XIM message reader (little-endian unless told otherwise); positions are absolute in the message.</summary>
internal ref struct XimReader
{
    readonly ReadOnlySpan<byte> _d;
    readonly bool _be;
    public int Pos;
    public XimReader(ReadOnlySpan<byte> d, int pos = 4, bool bigEndian = false) { _d = d; Pos = pos; _be = bigEndian; }
    public readonly int Remaining => _d.Length - Pos;
    void Need(int n) { if (Pos + n > _d.Length) throw new FormatException($"XIM message truncated at {Pos} (+{n} of {_d.Length})"); }
    public byte U8() { Need(1); return _d[Pos++]; }
    public ushort U16() { Need(2); var v = _be ? BinaryPrimitives.ReadUInt16BigEndian(_d[Pos..]) : BinaryPrimitives.ReadUInt16LittleEndian(_d[Pos..]); Pos += 2; return v; }
    public short I16() => unchecked((short)U16());
    public uint U32() { Need(4); var v = _be ? BinaryPrimitives.ReadUInt32BigEndian(_d[Pos..]) : BinaryPrimitives.ReadUInt32LittleEndian(_d[Pos..]); Pos += 4; return v; }
    public int I32() => unchecked((int)U32());
    public ReadOnlySpan<byte> Bytes(int n) { Need(n); var s = _d.Slice(Pos, n); Pos += n; return s; }
    public void Skip(int n) { Need(n); Pos += n; }
    public void Pad4() { Pos = Math.Min(_d.Length, (Pos + 3) & ~3); }
}

/// <summary>One attribute an IM supports (XIMATTR/XICATTR in XIM_OPEN_REPLY).</summary>
internal readonly record struct XimAttr(ushort Id, ushort Type, string Name);

/// <summary>Builders and parsers for the messages this client uses.</summary>
internal static class XimMessages
{
    public const byte LittleEndian = 0x6C, BigEndian = 0x42;

    public static byte[] Connect() => XimWriter.Message(XimOp.Connect, new XimWriter().U8(LittleEndian).U8(0).U16(1).U16(0).U16(0).ToArray());
    public static byte[] Open(string locale) { var w = new XimWriter(); w.Str(locale); w.Pad4(); return XimWriter.Message(XimOp.Open, w.ToArray()); }

    public static byte[] EncodingNegotiation(ushort im, IReadOnlyList<string> encodings)
    {
        // body offset 0 == message offset 4, so 4-byte alignment of the body is the spec's pad(n)
        var w = new XimWriter().U16(im).U16(0);
        int start = w.Length;
        foreach (var e in encodings) w.Str(e);
        w.Patch16(2, w.Length - start);
        w.Pad4();
        w.U16(0).U16(0); // no encodings by detailed data
        return XimWriter.Message(XimOp.EncodingNegotiation, w.ToArray());
    }

    public static byte[] GetImValues(ushort im, IReadOnlyList<ushort> ids)
    {
        var w = new XimWriter().U16(im).U16(ids.Count * 2);
        foreach (var id in ids) w.U16(id);
        w.Pad4();
        return XimWriter.Message(XimOp.GetImValues, w.ToArray());
    }

    /// <summary>LISTofXICATTRIBUTE: CARD16 id, CARD16 value length, value, pad(value length).</summary>
    public static void Attribute(XimWriter w, ushort id, ReadOnlySpan<byte> value) { w.U16(id).U16(value.Length).Bytes(value).Pad4(); }
    public static byte[] Card32(uint v) => new XimWriter().U32(v).ToArray();
    public static byte[] Point(short x, short y) => new XimWriter().U16(x).U16(y).ToArray();

    public static byte[] CreateIc(ushort im, byte[] attributes) =>
        XimWriter.Message(XimOp.CreateIc, new XimWriter().U16(im).U16(attributes.Length).Bytes(attributes).ToArray());
    public static byte[] SetIcValues(ushort im, ushort ic, byte[] attributes) =>
        XimWriter.Message(XimOp.SetIcValues, new XimWriter().U16(im).U16(ic).U16(attributes.Length).U16(0).Bytes(attributes).ToArray());
    public static byte[] ImIc(byte op, ushort im, ushort ic) => XimWriter.Message(op, new XimWriter().U16(im).U16(ic).ToArray());
    public static byte[] PreeditStartReply(ushort im, ushort ic, int ret) => XimWriter.Message(XimOp.PreeditStartReply, new XimWriter().U16(im).U16(ic).I32(ret).ToArray());
    public static byte[] PreeditCaretReply(ushort im, ushort ic, int pos) => XimWriter.Message(XimOp.PreeditCaretReply, new XimWriter().U16(im).U16(ic).I32(pos).ToArray());
    public static byte[] Disconnect() => XimWriter.Message(XimOp.Disconnect, []);

    public static byte[] ForwardEvent(ushort im, ushort ic, ushort flag, in ImeKey key)
    {
        var w = new XimWriter().U16(im).U16(ic).U16(flag).U16((int)((key.Serial >> 16) & 0xFFFF));
        WriteKeyEvent(w, key);
        return XimWriter.Message(XimOp.ForwardEvent, w.ToArray());
    }

    /// <summary>The 32-byte core protocol KeyPress (2) / KeyRelease (3) event.</summary>
    public static void WriteKeyEvent(XimWriter w, in ImeKey k)
    {
        w.U8(k.Press ? 2 : 3).U8((int)k.Keycode).U16((int)(k.Serial & 0xFFFF)).U32(k.Time).U32((uint)k.Root).U32((uint)k.Window).U32((uint)k.Child)
         .U16(k.RootX).U16(k.RootY).U16(k.X).U16(k.Y).U16((int)(k.State & 0xFFFF)).U8(k.SameScreen ? 1 : 0).U8(0);
    }

    /// <summary>Reads a 32-byte KeyPress/KeyRelease; null for other event types. serialHigh is the XIM serial field.</summary>
    public static ImeKey? ReadKeyEvent(ref XimReader r, ushort serialHigh)
    {
        int type = r.U8() & 0x7F; byte detail = r.U8(); ushort seq = r.U16(); uint time = r.U32();
        uint root = r.U32(), ev = r.U32(), child = r.U32();
        short rx = r.I16(), ry = r.I16(), ex = r.I16(), ey = r.I16(); ushort state = r.U16(); byte same = r.U8(); r.U8();
        if (type is not (2 or 3)) return null;
        return new ImeKey(type == 2, detail, state, 0, time, (nint)ev, (nint)root, (nint)child, ex, ey, rx, ry, same != 0, ((ulong)serialHigh << 16) | seq);
    }

    /// <summary>Parses LISTofXIMATTR (or XICATTR) of byteLength bytes.</summary>
    public static List<XimAttr> ReadAttrs(ref XimReader r, int byteLength)
    {
        var list = new List<XimAttr>();
        int end = r.Pos + byteLength;
        while (r.Pos + 6 <= end)
        {
            ushort id = r.U16(), type = r.U16(), n = r.U16();
            var name = Encoding.ASCII.GetString(r.Bytes(n));
            r.Pad4(); // pad(2+n): the entry started 4-aligned, so this is absolute 4-alignment
            list.Add(new XimAttr(id, type, name));
        }
        r.Pos = end;
        return list;
    }

    /// <summary>Splits a byte stream into complete XIM messages (zero padding after the last one is ignored).</summary>
    public static List<byte[]> Split(ReadOnlySpan<byte> data)
    {
        var list = new List<byte[]>();
        int i = 0;
        while (data.Length - i >= 4)
        {
            if (data[i] == 0) break; // padding of a 20-byte ClientMessage
            int len = 4 + BinaryPrimitives.ReadUInt16LittleEndian(data[(i + 2)..]) * 4;
            if (i + len > data.Length) break;
            list.Add(data.Slice(i, len).ToArray());
            i += len;
        }
        return list;
    }
}

/// <summary>X transport framing (transport version 0.2): messages of up to 20 bytes travel in one format-8 _XIM_PROTOCOL ClientMessage,
/// larger ones in a window property announced by a format-32 _XIM_PROTOCOL ClientMessage; incoming data may also arrive as _XIM_MOREDATA
/// chunks followed by a final _XIM_PROTOCOL chunk.</summary>
internal sealed class XimFraming
{
    public const int CmDataSize = 20;
    readonly List<byte> _pending = [];

    /// <summary>True when a message must go through a property (longer than one ClientMessage).</summary>
    public static bool NeedsProperty(int length, int dividingSize = CmDataSize) => length > Math.Min(CmDataSize, dividingSize <= 0 ? CmDataSize : dividingSize);

    /// <summary>A _XIM_MOREDATA chunk: buffered until the final _XIM_PROTOCOL chunk.</summary>
    public void MoreData(ReadOnlySpan<byte> chunk) { foreach (var b in chunk) _pending.Add(b); }

    /// <summary>A final _XIM_PROTOCOL chunk or a property's contents: returns the complete messages it ends.</summary>
    public List<byte[]> Complete(ReadOnlySpan<byte> data)
    {
        byte[] all;
        if (_pending.Count == 0) all = data.ToArray();
        else { foreach (var b in data) _pending.Add(b); all = [.. _pending]; _pending.Clear(); }
        return XimMessages.Split(all);
    }
}
