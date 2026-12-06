// Lane L3 (IME5): minimal XIM client state machine (the protocol side of upstream's xim crate usage in gpui_linux x11/xim_handler.rs,
// written from the X11 Input Method Protocol spec). Handshake: CONNECT → OPEN("C") → ENCODING_NEGOTIATION(COMPOUND_TEXT) →
// GET_IM_VALUES(queryInputStyle) → ready. Per window: CREATE_IC(inputStyle, clientWindow, focusWindow, preeditAttributes{spotLocation}),
// SET_IC_FOCUS / UNSET_IC_FOCUS, FORWARD_EVENT for every key the server's forward mask wants (static event flow), SET_IC_VALUES for the
// spot location, RESET_IC. From the server: PREEDIT_START/DRAW/CARET/DONE (on-the-spot), COMMIT, FORWARD_EVENT (key not consumed →
// passthrough), SYNC, SET_EVENT_MASK, ERROR. Transport-agnostic: bytes go out through a delegate and come in through Receive, so the
// whole flow is tested against a fake XIM peer on every OS; X11Ime.cs supplies the ClientMessage/property transport.
using System.Text;

namespace Gpx.Platform.Linux.Input.Ime;

internal sealed class XimClient : IImeEngine
{
    public enum Phase { Connecting, Opening, Negotiating, QueryingStyles, Ready, Failed, Closed }

    readonly Action<byte[]> _send;
    readonly string _locale;
    readonly Dictionary<string, XimAttr> _imAttrs = new(), _icAttrs = new();
    readonly Dictionary<ushort, XimContext> _byIc = new();
    readonly Queue<XimContext> _awaitingIc = new();
    readonly List<XimContext> _contexts = [];
    bool _utf8;

    /// <param name="send">Writes one complete XIM message to the server (the transport frames it).</param>
    /// <param name="serverName">"@server=ibus" etc. (diagnostics).</param>
    /// <param name="locale">Locale sent in XIM_OPEN; upstream sends "C" and decodes COMPOUND_TEXT itself.</param>
    public XimClient(Action<byte[]> send, string serverName, string locale = "C")
    {
        _send = send; _locale = locale;
        Name = "xim " + serverName;
    }

    public string Name { get; }
    public Phase State { get; private set; } = Phase.Connecting;
    public string Status => State switch { Phase.Ready => $"ready (style 0x{InputStyle:x}, {(_utf8 ? "UTF-8" : "COMPOUND_TEXT")})", Phase.Failed => "failed: " + FailReason, _ => State.ToString().ToLowerInvariant() };
    public string? FailReason { get; private set; }
    public bool IsAlive => State is not (Phase.Failed or Phase.Closed);
    public ushort ImId { get; private set; }
    public uint InputStyle { get; private set; } = Xim.PreeditCallbacks | Xim.StatusNothing;
    public uint ForwardMask { get; private set; } = Xim.KeyPressMask | Xim.KeyReleaseMask;
    public uint SyncMask { get; private set; }
    /// <summary>Opcode names sent ("&gt; X") and received ("&lt; X"), oldest first (diagnostics and tests). Capped at 512 entries.</summary>
    public List<string> Trace { get; } = [];
    /// <summary>Raised on the UI thread when the handshake completes (contexts may now be created on the server).</summary>
    public event Action? Ready;

    void Log(string s) { if (Trace.Count >= 512) Trace.RemoveAt(0); Trace.Add(s); }
    internal void Send(byte[] m) { Log("> " + XimOp.Name(m[0])); _send(m); }

    /// <summary>Starts the handshake (call when the transport is connected).</summary>
    public void Start() => Send(XimMessages.Connect());

    /// <summary>The transport failed or the server went away: every context stops being ready.</summary>
    public void Fail(string reason)
    {
        if (State is Phase.Failed or Phase.Closed) return;
        State = Phase.Failed; FailReason = reason; Log("! " + reason);
        foreach (var c in _contexts) c.ServerLost();
    }

    /// <summary>Feeds one or more complete messages received from the server.</summary>
    public void Receive(ReadOnlySpan<byte> data)
    {
        foreach (var m in XimMessages.Split(data))
        {
            try { Handle(m); }
            catch (FormatException e) { Log("! malformed " + XimOp.Name(m[0]) + ": " + e.Message); }
        }
    }

    void Handle(byte[] m)
    {
        byte op = m[0];
        Log("< " + XimOp.Name(op));
        var r = new XimReader(m);
        switch (op)
        {
            case XimOp.ConnectReply:
                if (State != Phase.Connecting) break;
                State = Phase.Opening;
                Send(XimMessages.Open(_locale));
                break;
            case XimOp.OpenReply:
            {
                if (State != Phase.Opening) break;
                ImId = r.U16();
                int n = r.U16();
                foreach (var a in XimMessages.ReadAttrs(ref r, n)) _imAttrs[a.Name] = a;
                int icLen = r.U16(); r.U16();
                foreach (var a in XimMessages.ReadAttrs(ref r, icLen)) _icAttrs[a.Name] = a;
                State = Phase.Negotiating;
                Send(XimMessages.EncodingNegotiation(ImId, ["COMPOUND_TEXT"]));
                break;
            }
            case XimOp.EncodingNegotiationReply:
            {
                if (State != Phase.Negotiating) break;
                r.U16(); r.U16(); short index = r.I16();
                _utf8 = false; _ = index; // only COMPOUND_TEXT is offered (index 0 or -1 = the COMPOUND_TEXT default)
                if (_imAttrs.TryGetValue(Xim.QueryInputStyle, out var q)) { State = Phase.QueryingStyles; Send(XimMessages.GetImValues(ImId, [q.Id])); }
                else BecomeReady();
                break;
            }
            case XimOp.GetImValuesReply:
            {
                if (State != Phase.QueryingStyles) break;
                r.U16(); int n = r.U16(); int end = r.Pos + n;
                var styles = new List<uint>();
                while (r.Pos + 4 <= end)
                {
                    ushort id = r.U16(); int len = r.U16(); int valueEnd = r.Pos + len;
                    if (_imAttrs.TryGetValue(Xim.QueryInputStyle, out var q) && id == q.Id && len >= 4)
                    {
                        int count = r.U16(); r.U16();
                        for (int i = 0; i < count && r.Pos + 4 <= valueEnd; i++) styles.Add(r.U32());
                    }
                    r.Pos = valueEnd; r.Pad4();
                }
                OfferedStyles = styles;
                InputStyle = Xim.ChooseStyle(styles);
                BecomeReady();
                break;
            }
            case XimOp.CreateIcReply:
            {
                r.U16(); ushort ic = r.U16();
                if (_awaitingIc.TryDequeue(out var ctx)) { _byIc[ic] = ctx; ctx.Created(ic); }
                break;
            }
            case XimOp.SetEventMask:
                r.U16(); r.U16(); ForwardMask = r.U32(); SyncMask = r.U32();
                break;
            case XimOp.ForwardEvent:
            {
                ushort im = r.U16(), ic = r.U16(), flag = r.U16(), serial = r.U16();
                var key = XimMessages.ReadKeyEvent(ref r, serial);
                if (key is { } k && _byIc.TryGetValue(ic, out var ctx)) ctx.Sink.Passthrough(k);
                if ((flag & Xim.FlagSynchronous) != 0) Send(XimMessages.ImIc(XimOp.SyncReply, im, ic));
                break;
            }
            case XimOp.Commit:
            {
                ushort im = r.U16(), ic = r.U16(), flag = r.U16();
                string? text = null;
                if ((flag & Xim.CommitKeySym) != 0) { r.U16(); r.U32(); }
                if ((flag & Xim.CommitChars) != 0) { int n = r.U16(); text = Decode(r.Bytes(n)); }
                if (text is not null && _byIc.TryGetValue(ic, out var ctx)) ctx.Commit(text);
                if ((flag & Xim.FlagSynchronous) != 0) Send(XimMessages.ImIc(XimOp.SyncReply, im, ic));
                break;
            }
            case XimOp.Sync:
            {
                ushort im = r.U16(), ic = r.U16();
                Send(XimMessages.ImIc(XimOp.SyncReply, im, ic));
                break;
            }
            case XimOp.PreeditStart:
            {
                ushort im = r.U16(), ic = r.U16();
                Send(XimMessages.PreeditStartReply(im, ic, -1)); // no length limit
                if (_byIc.TryGetValue(ic, out var ctx)) ctx.PreeditStart();
                break;
            }
            case XimOp.PreeditDraw:
            {
                r.U16(); ushort ic = r.U16();
                int caret = r.I32(), first = r.I32(), length = r.I32(); uint status = r.U32();
                int n = r.U16();
                string text = (status & 1) != 0 ? "" : Decode(r.Bytes(n));
                if (_byIc.TryGetValue(ic, out var ctx)) ctx.PreeditDraw(caret, first, length, text);
                break;
            }
            case XimOp.PreeditCaret:
            {
                ushort im = r.U16(), ic = r.U16(); int pos = r.I32(); uint direction = r.U32();
                int result = _byIc.TryGetValue(ic, out var ctx) ? ctx.PreeditCaret(pos, direction) : pos;
                Send(XimMessages.PreeditCaretReply(im, ic, result));
                break;
            }
            case XimOp.PreeditDone:
            {
                r.U16(); ushort ic = r.U16();
                if (_byIc.TryGetValue(ic, out var ctx)) ctx.PreeditDone();
                break;
            }
            case XimOp.Error:
            {
                r.U16(); r.U16(); ushort flag = r.U16(); ushort code = r.U16(); int n = r.U16(); r.U16();
                string detail = n > 0 && r.Remaining >= n ? Encoding.Latin1.GetString(r.Bytes(n)) : "";
                LastError = $"XIM_ERROR {code}" + (detail.Length > 0 ? ": " + detail : "");
                Log("! " + LastError);
                if (State is not (Phase.Ready or Phase.Failed or Phase.Closed)) Fail(LastError);
                // flag bit 2 = "input-context-ID is valid"; an error without an IC while a CREATE_IC is outstanding rejects that request.
                else if ((flag & 2) == 0 && _awaitingIc.Count > 0) _awaitingIc.Dequeue().CreateFailed(LastError);
                break;
            }
            case XimOp.RegisterTriggerKeys:
                DynamicFlowRequested = true; // we stay with static flow: every key the forward mask allows is forwarded
                break;
            case XimOp.DisconnectReply:
                State = Phase.Closed;
                break;
            case >= XimOp.AuthRequired and <= XimOp.AuthNg:
                Fail("the XIM server requires authentication (not supported)");
                break;
            // SET_IC_VALUES_REPLY, RESET_IC_REPLY, DESTROY_IC_REPLY, SYNC_REPLY, STATUS_*, GEOMETRY, QUERY_EXTENSION_REPLY: nothing to do
        }
    }

    void BecomeReady()
    {
        State = Phase.Ready;
        foreach (var c in _contexts) c.RequestCreate();
        Ready?.Invoke();
    }

    string Decode(ReadOnlySpan<byte> b) => _utf8 ? Encoding.UTF8.GetString(b) : CompoundText.Decode(b);

    /// <summary>Styles the server offered (queryInputStyle), empty when it was not asked.</summary>
    public IReadOnlyList<uint> OfferedStyles { get; private set; } = [];
    /// <summary>Last XIM_ERROR received (diagnostics).</summary>
    public string? LastError { get; private set; }
    /// <summary>The server sent REGISTER_TRIGGERKEYS (dynamic event flow); this client still forwards keys statically.</summary>
    public bool DynamicFlowRequested { get; private set; }
    internal bool HasSpotLocation => _icAttrs.ContainsKey(Xim.PreeditAttributes) && _icAttrs.ContainsKey(Xim.SpotLocation);
    internal bool TryIcAttr(string name, out XimAttr a) => _icAttrs.TryGetValue(name, out a);
    internal void QueueCreate(XimContext c) => _awaitingIc.Enqueue(c);
    internal void Forget(XimContext c) { _contexts.Remove(c); if (c.IcId != 0) _byIc.Remove(c.IcId); }

    public IImeContext CreateContext(nint window, IImeContextSink sink)
    {
        var c = new XimContext(this, window, sink);
        _contexts.Add(c);
        if (State == Phase.Ready) c.RequestCreate();
        return c;
    }

    /// <summary>Contexts created so far (tests).</summary>
    internal IReadOnlyList<XimContext> Contexts => _contexts;

    public void Dispose()
    {
        if (State == Phase.Ready)
        {
            foreach (var c in _contexts.ToArray()) c.Dispose();
            try { Send(XimMessages.Disconnect()); } catch (Exception) { }
        }
        State = Phase.Closed;
    }
}

/// <summary>One XIM input context (IC) for a window; keeps the preedit buffer the server edits with PREEDIT_DRAW.</summary>
internal sealed class XimContext : IImeContext
{
    readonly XimClient _c;
    readonly nint _window;
    bool _requested, _disposed;
    string _preedit = "";
    int _caret;
    ImeRect? _pendingSpot;

    internal XimContext(XimClient client, nint window, IImeContextSink sink) { _c = client; _window = window; Sink = sink; }
    internal IImeContextSink Sink { get; }
    public ushort IcId { get; private set; }
    public string? CreateError { get; private set; }
    public bool IsReady => !_disposed && IcId != 0 && _c.State == XimClient.Phase.Ready;
    /// <summary>Raised when the IC became ready (server created it) or stopped being ready (server lost).</summary>
    public event Action? ReadyChanged;

    internal void RequestCreate()
    {
        if (_requested || _disposed) return;
        _requested = true;
        var attrs = new XimWriter();
        if (_c.TryIcAttr(Xim.InputStyle, out var style)) XimMessages.Attribute(attrs, style.Id, XimMessages.Card32(_c.InputStyle));
        if (_c.TryIcAttr(Xim.ClientWindow, out var cw)) XimMessages.Attribute(attrs, cw.Id, XimMessages.Card32((uint)_window));
        if (_c.TryIcAttr(Xim.FocusWindow, out var fw)) XimMessages.Attribute(attrs, fw.Id, XimMessages.Card32((uint)_window));
        if (_pendingSpot is { } spot && SpotAttributes(spot) is { } pa) attrs.Bytes(pa);
        _c.QueueCreate(this);
        _c.Send(XimMessages.CreateIc(_c.ImId, attrs.ToArray()));
    }

    byte[]? SpotAttributes(ImeRect r)
    {
        if (!_c.TryIcAttr(Xim.PreeditAttributes, out var pa) || !_c.TryIcAttr(Xim.SpotLocation, out var sl)) return null;
        var nested = new XimWriter();
        XimMessages.Attribute(nested, sl.Id, XimMessages.Point((short)Math.Clamp(r.X, short.MinValue, short.MaxValue), (short)Math.Clamp(r.Bottom, short.MinValue, short.MaxValue)));
        var outer = new XimWriter();
        XimMessages.Attribute(outer, pa.Id, nested.ToArray());
        return outer.ToArray();
    }

    internal void Created(ushort ic)
    {
        IcId = ic;
        if (_disposed) { _c.Send(XimMessages.ImIc(XimOp.DestroyIc, _c.ImId, ic)); return; }
        ReadyChanged?.Invoke();
    }

    internal void CreateFailed(string why) { CreateError = why; }
    internal void ServerLost() { IcId = 0; _requested = false; _preedit = ""; ReadyChanged?.Invoke(); }

    public void FocusIn()
    {
        if (IsReady) _c.Send(XimMessages.ImIc(XimOp.SetIcFocus, _c.ImId, IcId));
    }

    public void FocusOut()
    {
        if (IsReady) _c.Send(XimMessages.ImIc(XimOp.UnsetIcFocus, _c.ImId, IcId));
    }

    public bool ProcessKey(in ImeKey key)
    {
        if (!IsReady) return false;
        uint bit = key.Press ? Xim.KeyPressMask : Xim.KeyReleaseMask;
        if ((_c.ForwardMask & bit) == 0) return false;
        ushort flag = (_c.SyncMask & bit) != 0 ? Xim.FlagSynchronous : (ushort)0;
        _c.Send(XimMessages.ForwardEvent(_c.ImId, IcId, flag, key with { Window = _window }));
        return true;
    }

    public void SetCursorLocation(ImeRect window, ImeRect root)
    {
        _pendingSpot = window;
        if (!IsReady || SpotAttributes(window) is not { } pa) return;
        _c.Send(XimMessages.SetIcValues(_c.ImId, IcId, pa));
    }

    public void Reset()
    {
        _preedit = ""; _caret = 0;
        if (IsReady) _c.Send(XimMessages.ImIc(XimOp.ResetIc, _c.ImId, IcId));
    }

    internal void PreeditStart() { _preedit = ""; _caret = 0; }

    internal void PreeditDraw(int caret, int first, int length, string text)
    {
        // Replace chg_length characters at chg_first with text (character = code point), then move the caret.
        int total = ImeController.CodePoints(_preedit);
        first = Math.Clamp(first, 0, total);
        length = Math.Clamp(length, 0, total - first);
        int a = ImeController.Utf16Index(_preedit, first), b = ImeController.Utf16Index(_preedit, first + length);
        _preedit = string.Concat(_preedit.AsSpan(0, a), text, _preedit.AsSpan(b));
        _caret = Math.Clamp(caret, 0, ImeController.CodePoints(_preedit));
        Sink.Preedit(_preedit, _caret);
    }

    internal int PreeditCaret(int position, uint direction)
    {
        int total = ImeController.CodePoints(_preedit);
        _caret = direction switch
        {
            0 => _caret + 1, 1 => _caret - 1,                  // XIMForwardChar, XIMBackwardChar
            8 => 0, 9 => total, 10 => position,                 // XIMLineStart, XIMLineEnd, XIMAbsolutePosition
            _ => _caret,
        };
        _caret = Math.Clamp(_caret, 0, total);
        if (_preedit.Length > 0) Sink.Preedit(_preedit, _caret);
        return _caret;
    }

    internal void PreeditDone()
    {
        bool had = _preedit.Length > 0;
        _preedit = ""; _caret = 0;
        if (had) Sink.Preedit("", 0);
    }

    internal void Commit(string text) { _preedit = ""; _caret = 0; Sink.Commit(text); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (IcId != 0 && _c.State == XimClient.Phase.Ready) _c.Send(XimMessages.ImIc(XimOp.DestroyIc, _c.ImId, IcId));
        _c.Forget(this);
    }
}
