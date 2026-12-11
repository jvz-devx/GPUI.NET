using System.Collections.Concurrent;
using System.Text;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.DBus;
using Gpx.Platform.Linux.Input.Ime;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Lane L3 (IME5): Linux input methods. Portable tests drive the IME controller with a fake input handler, the XIM client against
/// a fake XIM peer (exact message bytes), and the IBus engine against a fake IBus bus over a socketpair. Linux-only tests talk to a real
/// IBus daemon / XIM server when one runs (skip with the reason otherwise).</summary>
static class ImeTests
{
    public static void Register(TestRegistry t) => t.Group("ime", t =>
    {
        t.Test("mode/GPX_LINUX_IME: xim, ibus, off, auto; unknown values fall back to auto with a warning", () =>
        {
            Assert.Equal(LinuxImeMode.Auto, LinuxImeModes.Parse(null, out var w0)); Assert.Null(w0);
            Assert.Equal(LinuxImeMode.Xim, LinuxImeModes.Parse("XIM", out _));
            Assert.Equal(LinuxImeMode.IBus, LinuxImeModes.Parse(" ibus ", out _));
            Assert.Equal(LinuxImeMode.Off, LinuxImeModes.Parse("off", out _));
            Assert.Equal(LinuxImeMode.Off, LinuxImeModes.Parse("0", out _));
            Assert.Equal(LinuxImeMode.Auto, LinuxImeModes.Parse("auto", out _));
            Assert.Equal(LinuxImeMode.Auto, LinuxImeModes.Parse("fcitx", out var w)); Assert.True(w?.Contains("GPX_LINUX_IME=fcitx") == true, w);
            Assert.Equal("ibus", LinuxImeModes.XimNameFromModifiers("@im=ibus"));
            Assert.Equal("fcitx", LinuxImeModes.XimNameFromModifiers("@foo=bar@im=fcitx"));
            Assert.Null(LinuxImeModes.XimNameFromModifiers(null));
        });

        // ---- controller --------------------------------------------------------------------------------------------------------
        t.Test("controller/preedit becomes marked text with the caret (code points → UTF-16), commit replaces it once", () =>
        {
            var (ctl, target, h, ctx) = Controller();
            ctl.Preedit("にほ", 2);
            Assert.Equal("にほ", h.Text); Assert.Equal(new Utf16Range(0, 2), h.Marked); Assert.Equal(new Utf16Range(2, 2), h.Selection);
            ctl.Preedit("日本", 1);
            Assert.Equal("日本", h.Text); Assert.Equal(new Utf16Range(1, 1), h.Selection);
            ctl.Commit("日本");
            Assert.Equal("日本", h.Text); Assert.Null(h.Marked); Assert.Equal(new Utf16Range(2, 2), h.Selection);
            Assert.False(ctl.IsComposing);
            ctl.Preedit("a😀b", 2);
            Assert.Equal("日本a😀b", h.Text); Assert.Equal(new Utf16Range(2 + 3, 2 + 3), h.Selection, "caret after the surrogate pair");
            Assert.SequenceEqual(["mark:にほ@2", "mark:日本@1", "replace:日本", "mark:a😀b@3"], h.Log);
            Assert.True(target.Frames >= 4, "frames requested");
        });

        t.Test("controller/cancel: an empty preedit removes the marked text and ends the composition", () =>
        {
            var (ctl, _, h, _) = Controller();
            h.Text = "x"; h.Selection = new(1, 1);
            ctl.Preedit("ka", 2);
            Assert.Equal("xka", h.Text);
            ctl.Preedit("", 0);
            Assert.Equal("x", h.Text); Assert.Null(h.Marked); Assert.False(ctl.IsComposing);
            ctl.Preedit("", 0); // already ended: no handler calls
            Assert.SequenceEqual(["mark:ka@2", "mark:@-", "unmark"], h.Log);
        });

        t.Test("controller/focus loss mid-composition resets the IM, removes the marked text, then focus-out; commit mode commits", () =>
        {
            var (ctl, _, h, ctx) = Controller();
            ctl.FocusChanged(true);
            ctl.Preedit("nihon", 5);
            ctx.Calls.Clear();
            ctl.FocusChanged(false);
            Assert.Equal("", h.Text); Assert.Null(h.Marked); Assert.False(ctl.IsComposing);
            Assert.SequenceEqual(["Reset", "FocusOut"], ctx.Calls);
            ctl.FocusChanged(true);
            ctl.Preedit("ni", 2, commitOnFocusLoss: true);
            ctx.Calls.Clear();
            ctl.FocusChanged(false);
            Assert.Equal("ni", h.Text); Assert.Null(h.Marked, "committed, not deleted");
            Assert.SequenceEqual(["Reset", "FocusOut"], ctx.Calls);
        });

        t.Test("controller/mouse press mid-composition resets the IM and keeps the text unmarked", () =>
        {
            var (ctl, _, h, ctx) = Controller();
            ctl.FocusChanged(true);
            ctl.Preedit("abc", 3);
            ctx.Calls.Clear();
            ctl.MouseDown();
            Assert.Equal("abc", h.Text); Assert.Null(h.Marked); Assert.False(ctl.IsComposing);
            Assert.SequenceEqual(["Reset"], ctx.Calls);
            ctl.MouseDown(); // nothing composing: nothing sent
            Assert.SequenceEqual(["Reset"], ctx.Calls);
        });

        t.Test("controller/caret rectangle: device px + root offset, start of the marked text, sent only when it changed", () =>
        {
            var (ctl, target, h, ctx) = Controller();
            ctl.FocusChanged(true);
            // empty text, caret 0: BoundsForRange(0..0) = (10,20,0x16) logical → x 20, y 40, h 32 device; root offset (100, 200)
            Assert.SequenceEqual(["FocusIn", "Cursor 20,40,0,32 root 120,240"], ctx.Calls);
            ctl.InputHandlerChanged(); // same caret: not resent
            Assert.Equal(2, ctx.Calls.Count);
            ctl.Preedit("n", 1); // marked (0,1): left edge = same x → not resent
            Assert.Equal(2, ctx.Calls.Count);
            ctl.Commit("你"); // caret 1 → right edge 18 → x 36
            Assert.Equal("Cursor 36,40,0,32 root 136,240", ctx.Calls[^1]);
            h.Selection = new(0, 0); ctl.InputHandlerChanged();
            Assert.Equal("Cursor 20,40,0,32 root 120,240", ctx.Calls[^1], "caret moved by the app");
            Assert.Equal(new ImeRect(20, 40, 0, 32), ctl.LastCursorLocation);
        });

        t.Test("controller/keys: handled locally while the context is not ready; offered when ready; passthrough reaches the window", () =>
        {
            var (ctl, target, _, ctx) = Controller(ready: false);
            var key = new ImeKey(true, 38, 0, 'a', 1, 0x1234);
            ctl.FocusChanged(true);
            Assert.False(ctl.OfferKey(key), "not ready → local");
            ctx.Ready = true; ctx.RaiseReady();
            Assert.SequenceEqual(["FocusIn", "Cursor 20,40,0,32 root 120,240"], ctx.Calls, "focus and caret sent when the context becomes ready");
            ctl.FocusChanged(false);
            Assert.False(ctl.OfferKey(key), "unfocused → local");
            ctl.FocusChanged(true);
            Assert.True(ctl.OfferKey(key));
            Assert.Equal("Key 38 down", ctx.Calls[^1]);
            ctx.Consume = false;
            Assert.False(ctl.OfferKey(key with { Keycode = 50 }), "context declined (forward mask) → local");
            ctl.Passthrough(key);
            Assert.Equal(1, target.Keys.Count); Assert.Equal(38u, target.Keys[0].Keycode);
        });

        // ---- compound text ---------------------------------------------------------------------------------------------------
        t.Test("compound-text/Latin-1, UTF-8 segments, GB 2312, JIS X 0208, KS C 5601, JIS X 0201 kana and extended segments", () =>
        {
            Assert.Equal("abc", CompoundText.Decode("abc"u8));
            Assert.Equal("aé", CompoundText.Decode([0x61, 0xE9]), "GR defaults to ISO 8859-1");
            Assert.Equal("日本語", CompoundText.Decode(CompoundText.Encode("日本語")));
            Assert.Equal("x😀y", CompoundText.Decode(CompoundText.Encode("x😀y")));
            Assert.Equal("中文", CompoundText.Decode([0x1B, 0x24, 0x28, 0x41, 0x56, 0x50, 0x4E, 0x44]), "ESC $ ( A GB 2312");
            Assert.Equal("中文", CompoundText.Decode([0x1B, 0x24, 0x29, 0x41, 0xD6, 0xD0, 0xCE, 0xC4]), "ESC $ ) A GB 2312 in GR");
            Assert.Equal("日本", CompoundText.Decode([0x1B, 0x24, 0x28, 0x42, 0x46, 0x7C, 0x4B, 0x5C, 0x1B, 0x28, 0x42, 0x21]).TrimEnd('!'), "ESC $ ( B JIS X 0208");
            Assert.Equal("한국", CompoundText.Decode([0x1B, 0x24, 0x28, 0x43, 0x47, 0x51, 0x31, 0x39]), "ESC $ ( C KS C 5601");
            Assert.Equal("ｱ", CompoundText.Decode([0x1B, 0x29, 0x49, 0xB1]), "ESC ) I JIS X 0201 katakana");
            Assert.Equal("aΩ", CompoundText.Decode([0x61, 0x1B, 0x2D, 0x46, 0xD9]), "ESC - F ISO 8859-7");
            var ext = new List<byte> { 0x1B, 0x25, 0x2F, 0x32, 0x80, 0x8F };
            ext.AddRange("iso10646-1"u8.ToArray()); ext.Add(0x02); ext.AddRange(new byte[] { 0x65, 0xE5, 0x67, 0x2C }); // 日本 in UCS-2BE
            Assert.Equal("日本", CompoundText.Decode(ext.ToArray()), "extended segment iso10646-1");
        });

        // ---- XIM -------------------------------------------------------------------------------------------------------------
        t.Test("xim/handshake on the wire: CONNECT, OPEN, ENCODING_NEGOTIATION, GET_IM_VALUES, CREATE_IC, SET_IC_FOCUS, spot location", () =>
        {
            var peer = new FakeXimPeer();
            var client = peer.Client;
            client.Start();
            Assert.Equal("01 00 02 00 6c 00 01 00 00 00 00 00", peer.Last(), "CONNECT: little-endian, protocol 1.0, no auth");
            peer.Reply(XimOp.ConnectReply, w => w.U16(1).U16(0));
            Assert.Equal("1e 00 01 00 01 43 00 00", peer.Last(), "OPEN(\"C\") as upstream");
            peer.OpenReply();
            Assert.Equal("26 00 06 00 01 00 0e 00 0d 43 4f 4d 50 4f 55 4e 44 5f 54 45 58 54 00 00 00 00 00 00", peer.Last(), "ENCODING_NEGOTIATION(COMPOUND_TEXT)");
            peer.Reply(XimOp.EncodingNegotiationReply, w => w.U16(1).U16(0).U16(0).U16(0));
            Assert.Equal("2c 00 02 00 01 00 02 00 05 00 00 00", peer.Last(), "GET_IM_VALUES(queryInputStyle)");
            peer.StylesReply(0x404, 0x402, 0x408);
            Assert.Equal(XimClient.Phase.Ready, client.State);
            Assert.Equal(0x402u, client.InputStyle, "PreeditCallbacks|StatusNothing (on-the-spot, as upstream)");

            var (ctl, target, h) = peer.Window(0x1234);
            ctl.FocusChanged(true);
            Assert.Equal("32 00 07 00 01 00 18 00 0a 00 04 00 02 04 00 00 0b 00 04 00 34 12 00 00 0c 00 04 00 34 12 00 00", peer.Last(),
                "CREATE_IC(inputStyle, clientWindow, focusWindow)");
            peer.Reply(XimOp.CreateIcReply, w => w.U16(1).U16(7));
            Assert.Equal("3a 00 01 00 01 00 07 00", peer.Messages[^2], "SET_IC_FOCUS");
            Assert.Equal("36 00 05 00 01 00 07 00 0c 00 00 00 0d 00 08 00 0e 00 04 00 14 00 48 00", peer.Last(),
                "SET_IC_VALUES(preeditAttributes{spotLocation(20, 72)}) = caret right/bottom in device px");
            Assert.SequenceEqual(["> CONNECT", "< CONNECT_REPLY", "> OPEN", "< OPEN_REPLY", "> ENCODING_NEGOTIATION", "< ENCODING_NEGOTIATION_REPLY",
                "> GET_IM_VALUES", "< GET_IM_VALUES_REPLY", "> CREATE_IC", "< CREATE_IC_REPLY", "> SET_IC_FOCUS", "> SET_IC_VALUES"], client.Trace);
        });

        t.Test("xim/compose: FORWARD_EVENT → PREEDIT_START/DRAW (incremental) → COMMIT(sync) gives marked text, then the committed text once", () =>
        {
            var (peer, ctl, target, h) = FakeXimPeer.Ready();
            peer.Reply(XimOp.SetEventMask, w => w.U16(1).U16(7).U32(Xim.KeyPressMask | Xim.KeyReleaseMask).U32(Xim.KeyPressMask));
            Assert.True(ctl.OfferKey(new ImeKey(true, 57, 1, 'N', 0x1000, 0x1234, Root: 0x99, Serial: 0x00030005)));
            Assert.Equal("3c 00 0a 00 01 00 07 00 01 00 03 00 02 39 05 00 00 10 00 00 99 00 00 00 34 12 00 00 00 00 00 00 00 00 00 00 00 00 00 00 01 00 01 00",
                peer.Last(), "FORWARD_EVENT(synchronous, serial high word) + core KeyPress wire event");
            peer.Reply(XimOp.PreeditStart, w => w.U16(1).U16(7));
            Assert.Equal("4a 00 02 00 01 00 07 00 ff ff ff ff", peer.Last(), "PREEDIT_START_REPLY(-1)");
            peer.PreeditDraw(caret: 1, first: 0, length: 0, "に");
            Assert.Equal("に", h.Text); Assert.Equal(new Utf16Range(0, 1), h.Marked);
            peer.PreeditDraw(caret: 2, first: 1, length: 0, "ほ");
            Assert.Equal("にほ", h.Text);
            peer.PreeditDraw(caret: 2, first: 0, length: 2, "日本");
            Assert.Equal("日本", h.Text); Assert.Equal(new Utf16Range(0, 2), h.Marked); Assert.True(ctl.IsComposing);
            int before = peer.Messages.Count;
            peer.Reply(XimOp.Commit, w => { w.U16(1).U16(7).U16(Xim.FlagSynchronous | Xim.CommitChars); var b = new byte[] { 0x1B, 0x24, 0x28, 0x42, 0x46, 0x7C, 0x4B, 0x5C }; w.U16(b.Length).Bytes(b).Pad4(); });
            Assert.Equal("3e 00 01 00 01 00 07 00", peer.Last(), "SYNC_REPLY for a synchronous COMMIT");
            Assert.Equal("日本", h.Text); Assert.Null(h.Marked); Assert.False(ctl.IsComposing);
            peer.PreeditDraw(caret: 0, first: 0, length: 2, null);
            peer.Reply(XimOp.PreeditDone, w => w.U16(1).U16(7));
            Assert.Equal("日本", h.Text, "late PREEDIT_DRAW/DONE after the commit change nothing");
            Assert.SequenceEqual(["mark:に@1", "mark:にほ@2", "mark:日本@2", "replace:日本"], h.Log);
        });

        t.Test("xim/passthrough: a key the server forwards back reaches the window unchanged; SYNC is answered", () =>
        {
            var (peer, ctl, target, h) = FakeXimPeer.Ready();
            var key = new ImeKey(true, 24, 4, 'q', 0x2000, 0x1234, Root: 0x99, X: 5, Y: 6, RootX: 105, RootY: 206, Serial: 0x10002);
            Assert.True(ctl.OfferKey(key));
            peer.Reply(XimOp.ForwardEvent, w => { w.U16(1).U16(7).U16(Xim.FlagSynchronous).U16(1); XimMessages.WriteKeyEvent(w, key); });
            Assert.Equal("3e 00 01 00 01 00 07 00", peer.Last(), "SYNC_REPLY");
            Assert.Equal(1, target.Keys.Count);
            Assert.Equal(key with { Keysym = 0 }, target.Keys[0], "same keycode/state/time/coordinates/serial (keysym is recomputed by the window)");
            peer.Reply(XimOp.Sync, w => w.U16(1).U16(7));
            Assert.Equal("3e 00 01 00 01 00 07 00", peer.Last());
            Assert.Equal(0, h.Log.Count, "no text inserted by the IME path itself");
        });

        t.Test("xim/cancel and focus loss mid-composition: RESET_IC then UNSET_IC_FOCUS, marked text removed; PREEDIT_CARET answered", () =>
        {
            var (peer, ctl, target, h) = FakeXimPeer.Ready();
            peer.Reply(XimOp.PreeditStart, w => w.U16(1).U16(7));
            peer.PreeditDraw(caret: 3, first: 0, length: 0, "abc");
            peer.Reply(XimOp.PreeditCaret, w => w.U16(1).U16(7).I32(1).U32(10).U32(0));
            Assert.Equal("4d 00 02 00 01 00 07 00 01 00 00 00", peer.Last(), "PREEDIT_CARET_REPLY(1)");
            Assert.Equal(new Utf16Range(1, 1), h.Selection);
            peer.PreeditDraw(caret: 0, first: 0, length: 3, null);  // cancel: everything deleted, no string
            Assert.Equal("", h.Text); Assert.False(ctl.IsComposing);
            peer.PreeditDraw(caret: 2, first: 0, length: 0, "xy");
            int n = peer.Messages.Count;
            ctl.FocusChanged(false);
            Assert.Equal("", h.Text); Assert.Null(h.Marked);
            Assert.SequenceEqual(["40 00 01 00 01 00 07 00", "3b 00 01 00 01 00 07 00"], peer.Messages.Skip(n), "RESET_IC, UNSET_IC_FOCUS");
        });

        t.Test("xim/errors: XIM_ERROR during the handshake fails the engine; a lost server makes contexts not ready (keys go local)", () =>
        {
            var peer = new FakeXimPeer();
            peer.Client.Start();
            peer.Reply(XimOp.ConnectReply, w => w.U16(1).U16(0));
            peer.Reply(XimOp.Error, w => { w.U16(0).U16(0).U16(0).U16(16).U16(3).U16(0).Bytes("bad"u8).Pad4(); });
            Assert.Equal(XimClient.Phase.Failed, peer.Client.State);
            Assert.True(peer.Client.Status.Contains("XIM_ERROR 16: bad"), peer.Client.Status);
            var (p2, ctl, target, h) = FakeXimPeer.Ready();
            Assert.True(ctl.Context!.IsReady);
            ctl.Preedit("zz", 2);
            p2.Client.Fail("server window destroyed");
            Assert.False(ctl.Context.IsReady);
            Assert.False(ctl.IsComposing, "composition dropped"); Assert.Null(h.Marked); Assert.Equal("zz", h.Text, "typed text kept");
            Assert.False(ctl.OfferKey(new ImeKey(true, 38, 0, 'a', 1, 0x1234)), "keys handled locally after the server died");
        });

        t.Test("xim/framing: up to 20 bytes in one ClientMessage, longer messages via a property; MOREDATA chunks reassemble", () =>
        {
            Assert.False(XimFraming.NeedsProperty(20)); Assert.True(XimFraming.NeedsProperty(21)); Assert.True(XimFraming.NeedsProperty(12, dividingSize: 8));
            var f = new XimFraming();
            var draw = XimWriter.Message(XimOp.PreeditDraw, new XimWriter().U16(1).U16(7).I32(1).I32(0).I32(0).U32(0).U16(2).Bytes("ab"u8).Pad4().U16(0).U16(0).ToArray());
            Assert.True(draw.Length > 20);
            f.MoreData(draw.AsSpan(0, 20));
            var padded = new byte[20]; draw.AsSpan(20).CopyTo(padded);
            var msgs = f.Complete(padded);
            Assert.Equal(1, msgs.Count); Assert.Equal(Hex(draw), Hex(msgs[0]));
            var two = XimMessages.ImIc(XimOp.SyncReply, 1, 7).Concat(XimMessages.ImIc(XimOp.SetIcFocus, 1, 7)).Concat(new byte[4]).ToArray();
            Assert.Equal(2, XimMessages.Split(two).Count, "two messages in one property, zero padding ignored");
        });

        // ---- IBus ------------------------------------------------------------------------------------------------------------
        t.Test("ibus/context setup on the wire: CreateInputContext, AddMatch for its signals, SetCapabilities(PREEDIT|FOCUS), FocusIn, SetCursorLocation", () =>
        {
            using var s = IBusSetup.Start();
            Assert.SequenceEqual(["CreateInputContext(gpx)", "SetCapabilities(9)", "FocusIn()", "SetCursorLocation(120,240,0,32)"], s.Bus.WaitCalls(4));
            Assert.True(s.Bus.Matches.Contains("type='signal',interface='org.freedesktop.IBus.InputContext',path='/org/freedesktop/IBus/InputContext_1'"),
                string.Join(" | ", s.Bus.Matches));
            Assert.Equal("org.freedesktop.IBus", s.Bus.LastDestination);
        });

        t.Test("ibus/compose: ProcessKeyEvent(keyval, keycode-8, state|RELEASE); UpdatePreeditText → marked; CommitText → committed", () =>
        {
            using var s = IBusSetup.Start();
            s.Bus.WaitCalls(4);
            s.Bus.OnKey = (keyval, code, state) => (state & IBusEngine.ReleaseMask) != 0 ? ([], false) : keyval switch
            {
                'n' => ([IBusSetup.Preedit("n", 1)], true),
                'i' => ([IBusSetup.Preedit("ni", 2)], true),
                ' ' => ([IBusSetup.Commit("你"), IBusSetup.Preedit("", 0, visible: false)], true),
                _ => ([], false),
            };
            Assert.True(s.Ctl.OfferKey(new ImeKey(true, 57, 0, 'n', 1, 0x1234)));
            s.Ui.PumpUntil(() => s.H.Marked is not null);
            Assert.Equal("n", s.H.Text);
            s.Ctl.OfferKey(new ImeKey(false, 57, 0, 'n', 2, 0x1234));
            s.Ctl.OfferKey(new ImeKey(true, 31, 0, 'i', 3, 0x1234));
            s.Ui.PumpUntil(() => s.H.Text == "ni");
            s.Ctl.OfferKey(new ImeKey(true, 65, 0, ' ', 4, 0x1234));
            s.Ui.PumpUntil(() => s.H.Text == "你" && s.H.Marked is null);
            s.Ui.PumpUntil(() => s.Target.Keys.Count == 1);
            Assert.Equal(57u, s.Target.Keys[0].Keycode); Assert.False(s.Target.Keys[0].Press, "the unhandled release passed through");
            string[] keys;
            lock (s.Bus.Calls) keys = s.Bus.Calls.Where(c => c.StartsWith("ProcessKeyEvent")).ToArray();
            Assert.SequenceEqual(["ProcessKeyEvent(110,49,0)", $"ProcessKeyEvent(110,49,{1u << 30})", "ProcessKeyEvent(105,23,0)", "ProcessKeyEvent(32,57,0)"], keys);
            Assert.SequenceEqual(["mark:n@1", "mark:ni@2", "replace:你"], s.H.Log);
        });

        t.Test("ibus/ordering: a CommitText sent before a 'not handled' reply is applied before the passed-through key", () =>
        {
            using var s = IBusSetup.Start();
            s.Bus.WaitCalls(4);
            s.Bus.OnKey = (keyval, code, state) => keyval == 'g' ? ([IBusSetup.Preedit("ㅎ", 1)], true) : ([IBusSetup.Commit("한")], false);
            s.Ctl.OfferKey(new ImeKey(true, 42, 0, 'g', 1, 0x1234));
            s.Ctl.OfferKey(new ImeKey(true, 65, 0, ' ', 2, 0x1234));
            s.Ui.PumpUntil(() => s.Target.Keys.Count == 1);
            Assert.SequenceEqual(["mark:ㅎ@1", "replace:한", "key:65"], s.Events);
        });

        t.Test("ibus/cancel, focus loss (Reset + FocusOut, marked removed; preedit mode COMMIT commits), caret rectangle in root coordinates", () =>
        {
            using var s = IBusSetup.Start();
            s.Bus.WaitCalls(4);
            s.Bus.Emit(IBusSetup.Preedit("ka", 2));
            s.Ui.PumpUntil(() => s.H.Text == "ka");
            s.Bus.Emit(IBusSetup.Signal("HidePreeditText", ""));
            s.Ui.PumpUntil(() => s.H.Text == "" && !s.Ctl.IsComposing);
            s.Bus.Emit(IBusSetup.Preedit("nihon", 5));
            s.Ui.PumpUntil(() => s.H.Text == "nihon");
            s.Ctl.FocusChanged(false);
            Assert.Equal("", s.H.Text);
            Assert.SequenceEqual(["Reset()", "FocusOut()"], s.Bus.WaitCalls(6).Skip(4));
            s.Ctl.FocusChanged(true);
            s.Bus.Emit(IBusSetup.Signal("UpdatePreeditTextWithMode", "vubu", IBusSetup.Text("ni"), 2u, true, 1u));
            s.Ui.PumpUntil(() => s.H.Text == "ni");
            s.Ctl.FocusChanged(false);
            Assert.Equal("ni", s.H.Text); Assert.Null(s.H.Marked);
            s.Ctl.FocusChanged(true);
            s.Ctl.Commit("x"); // caret moves to 3 → right edge 34 → device 68 → root 168
            // Wait for the call itself, not a count: whether an intermediate SetCursorLocation (152) is sent depends on timing.
            s.Bus.WaitFor(c => c.Contains("SetCursorLocation(168,240,0,32)"));
        });

        t.Test("ibus/ForwardKeyEvent and a ProcessKeyEvent without reply (timeout) both pass the key on", () =>
        {
            using var s = IBusSetup.Start();
            s.Bus.WaitCalls(4);
            s.Engine.KeyTimeout = TimeSpan.FromMilliseconds(300);
            s.Bus.Emit(IBusSetup.Signal("ForwardKeyEvent", "uuu", 0xff0du, 28u, 0u));
            s.Ui.PumpUntil(() => s.Target.Keys.Count == 1);
            Assert.Equal(new ImeKey(true, 36, 0, 0xff0d, 0, 0x1234), s.Target.Keys[0]);
            s.Bus.OnKey = (_, _, _) => ([], null); // never answers
            var sw = System.Diagnostics.Stopwatch.StartNew();
            s.Ctl.OfferKey(new ImeKey(true, 24, 0, 'q', 1, 0x1234));
            s.Ui.PumpUntil(() => s.Target.Keys.Count == 2, 5000);
            Assert.True(sw.ElapsedMilliseconds >= 250, "waited for the timeout: " + sw.ElapsedMilliseconds);
            Assert.Equal(1, ((IBusContext)s.Ctl.Context!).KeyTimeouts);
        });

        t.Test("ibus/address discovery: IBUS_ADDRESS, the address file from machine-id + DISPLAY, stale daemon pid, missing file", () =>
        {
            var env = new Dictionary<string, string?> { ["DISPLAY"] = ":1.0", ["HOME"] = "/home/u" };
            var files = new Dictionary<string, string> { ["/etc/machine-id"] = "abc123\n" };
            string? Env(string k) => env.GetValueOrDefault(k);
            string? Read(string p) => files.GetValueOrDefault(p);
            Assert.Equal("/home/u/.config/ibus/bus/abc123-unix-1", IBusDiscovery.AddressFilePath(Env, Read));
            env["XDG_CONFIG_HOME"] = "/cfg"; env["DISPLAY"] = "localhost:10.0";
            Assert.Equal("/cfg/ibus/bus/abc123-localhost-10", IBusDiscovery.AddressFilePath(Env, Read));
            Assert.Null(IBusDiscovery.PrivateAddress(Env, Read, _ => true, out var why)); Assert.True(why.Contains("no IBus address file"), why);
            files["/cfg/ibus/bus/abc123-localhost-10"] = "# This file is created by ibus-daemon\nIBUS_ADDRESS=unix:abstract=/tmp/dbus-X,guid=1\nIBUS_DAEMON_PID=4242\n";
            Assert.Equal("unix:abstract=/tmp/dbus-X,guid=1", IBusDiscovery.PrivateAddress(Env, Read, pid => pid == 4242, out why));
            Assert.Null(IBusDiscovery.PrivateAddress(Env, Read, _ => false, out why)); Assert.True(why.Contains("stale"), why);
            env["IBUS_ADDRESS"] = "unix:path=/run/ibus";
            Assert.Equal("unix:path=/run/ibus", IBusDiscovery.PrivateAddress(Env, Read, _ => false, out why)); Assert.Equal("IBUS_ADDRESS", why);
        });
        t.Test("regress/ibus-address: an X11 client of a Wayland session reads the address file ibus-daemon wrote for WAYLAND_DISPLAY", () =>
        {
            // GNOME on Wayland: ibus-daemon writes <machine-id>-unix-wayland-0 only; XWayland clients have DISPLAY=:0 and
            // WAYLAND_DISPLAY=wayland-0 and, like ibus_get_socket_path, must use the Wayland name (found on Mutter 50.5).
            var env = new Dictionary<string, string?> { ["DISPLAY"] = ":0", ["WAYLAND_DISPLAY"] = "wayland-0", ["HOME"] = "/home/u" };
            var files = new Dictionary<string, string>
            {
                ["/etc/machine-id"] = "abc123\n",
                ["/home/u/.config/ibus/bus/abc123-unix-wayland-0"] = "IBUS_ADDRESS=unix:path=/run/user/1000/ibus,guid=2\nIBUS_DAEMON_PID=77\n",
            };
            string? Env(string k) => env.GetValueOrDefault(k);
            string? Read(string p) => files.GetValueOrDefault(p);
            Assert.Equal("/home/u/.config/ibus/bus/abc123-unix-wayland-0", IBusDiscovery.AddressFilePath(Env, Read));
            Assert.Equal("unix:path=/run/user/1000/ibus,guid=2", IBusDiscovery.PrivateAddress(Env, Read, pid => pid == 77, out var why), why);
            env["WAYLAND_DISPLAY"] = null;
            Assert.Equal("/home/u/.config/ibus/bus/abc123-unix-0", IBusDiscovery.AddressFilePath(Env, Read));
            env["DISPLAY"] = null;
            Assert.Null(IBusDiscovery.AddressFilePath(Env, Read));
        });

        // ---- Linux only: real servers when present ---------------------------------------------------------------------------
        t.LinuxTest("live/ibus: a real IBus daemon creates an input context and answers ProcessKeyEvent", () =>
        {
            if (!OperatingSystem.IsLinux()) return;
            var addr = IBusDiscovery.PrivateAddress(Environment.GetEnvironmentVariable, p => File.Exists(p) ? File.ReadAllText(p) : null, pid => Directory.Exists("/proc/" + pid), out var src);
            Report.Add("ime.ibus.address_source", src);
            if (addr is null)
            {
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IBUS_ADDRESS_FILE")) &&
                    src.StartsWith("IBus address file without IBUS_ADDRESS:", StringComparison.Ordinal))
                    Assert.Fail(src);
                throw new TestSkippedException("no IBus daemon: " + src);
            }
            var ui = new UiQueue();
            using var bus = BusPrerequisites.Connect(addr, "IBus", ui.Post);
            using var engine = IBusEngine.Private(bus, src, ownsBus: false);
            var target = new FakeTarget(); var ctl = new ImeController(target);
            ctl.Attach(engine.CreateContext(0x1234, ctl));
            ctl.FocusChanged(true);
            ui.PumpUntil(() => ctl.Context!.IsReady, 5000);
            Assert.True(ctl.OfferKey(new ImeKey(true, 38, 0, 'a', 1, 0x1234)));
            ui.PumpUntil(() => ((IBusContext)ctl.Context!).KeysInFlight == 0, 5000);
            Report.Add("ime.ibus.live", $"context {((IBusContext)ctl.Context!).Path}; 'a' → {(target.Keys.Count > 0 ? "passed through" : target.Handler.Log.Count > 0 ? "text " + string.Join(",", target.Handler.Log) : "consumed")}");
            ctl.FocusChanged(false);
            ctl.Dispose();
        });

        t.DisplayTest("live/platform: InputMethod reports the path in use; with an XIM server the handshake completes and a key comes back", () =>
        {
            if (OperatingSystem.IsLinux()) LivePlatform();
        });
    });

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    static void LivePlatform()
    {
        using var p = new LinuxPlatform();
        Report.Add("ime.platform", p.InputMethod);
        Report.Add("ime.xmodifiers", Environment.GetEnvironmentVariable("XMODIFIERS") ?? "-");
        Assert.True(p.InputMethod.Length > 0);
        var ime = p.X11!.Ime!;
        if (ime.Xim is not { } xim) { Console.WriteLine("no XIM server: " + p.InputMethod); return; }
        var w = p.OpenX11Window(new WindowOptions { Show = false, Title = "gpx-ime-live" });
        ime.FocusChanged(w, true);
        Assert.True(p.RunUntil(() => xim.Client.State == XimClient.Phase.Ready && ime.ControllerOf(w)?.Context?.IsReady == true, TimeSpan.FromSeconds(5)),
            "XIM handshake + CREATE_IC: " + string.Join(" ", xim.Client.Trace));
        Report.Add("ime.xim.trace", string.Join(" ", xim.Client.Trace));
        Report.Add("ime.xim.transport", xim.TransportVersion);
        var c = ime.ControllerOf(w)!;
        Assert.True(c.OfferKey(new ImeKey(true, 38, 0, 'a', 0, w.XWindow, Root: p.Root)));
        c.OfferKey(new ImeKey(false, 38, 0, 'a', 0, w.XWindow, Root: p.Root));
        p.RunUntil(() => w.EventCounts.ContainsKey("ime-passthrough") || w.EventCounts.ContainsKey("ime-commit"), TimeSpan.FromSeconds(3));
        Report.Add("ime.xim.key_a", w.EventCounts.ContainsKey("ime-commit") ? "commit" : w.EventCounts.ContainsKey("ime-passthrough") ? "passthrough" : "no answer");
        Assert.True(w.EventCounts.ContainsKey("ime-passthrough") || w.EventCounts.ContainsKey("ime-commit"), "the XIM server answered the key: " + string.Join(" ", xim.Client.Trace));
        w.Dispose();
    }

    static string Hex(byte[] b) => string.Join(" ", b.Select(x => x.ToString("x2")));

    static (ImeController, FakeTarget, FakeHandler, FakeContext) Controller(bool ready = true)
    {
        var target = new FakeTarget();
        var ctl = new ImeController(target);
        var ctx = new FakeContext { Ready = ready };
        ctl.Attach(ctx);
        return (ctl, target, target.Handler, ctx);
    }

    // ---- fakes -----------------------------------------------------------------------------------------------------------------
    internal sealed class FakeHandler : IPlatformInputHandler
    {
        public string Text = "";
        public Utf16Range Selection;
        public Utf16Range? Marked;
        public readonly List<string> Log = [];
        public List<string>? Events;
        public Utf16Selection? SelectedTextRange(bool ignoreDisabledInput) => new Utf16Selection(Selection, false);
        public Utf16Range? MarkedTextRange() => Marked;
        public string? TextForRange(Utf16Range range, out Utf16Range adjustedRange) { adjustedRange = range; return Text[range.Start..range.End]; }
        void Note(string s) { Log.Add(s); Events?.Add(s); }
        public void ReplaceTextInRange(Utf16Range? replacementRange, string text)
        {
            var r = replacementRange ?? Marked ?? Selection;
            Text = Text[..r.Start] + text + Text[r.End..];
            Selection = new(r.Start + text.Length, r.Start + text.Length);
            Marked = null;
            Note("replace:" + text);
        }
        public void ReplaceAndMarkTextInRange(Utf16Range? range, string newText, Utf16Range? newSelectedRange)
        {
            var r = range ?? Marked ?? Selection;
            Text = Text[..r.Start] + newText + Text[r.End..];
            Marked = newText.Length > 0 ? new(r.Start, r.Start + newText.Length) : null;
            Selection = newSelectedRange is { } ns ? new(r.Start + ns.Start, r.Start + ns.End) : new(r.Start + newText.Length, r.Start + newText.Length);
            Note($"mark:{newText}@{(newSelectedRange is { } s ? s.Start.ToString() : "-")}");
        }
        public void UnmarkText() { Marked = null; Note("unmark"); }
        public Bounds? BoundsForRange(Utf16Range range) => new Bounds(new Point(10 + 8 * range.Start, 20), new Size(8 * (range.End - range.Start), 16));
        public int? CharacterIndexForPoint(Point point) => null;
        public bool AcceptsTextInput => true;
    }

    internal sealed class FakeTarget : IImeTarget
    {
        public readonly FakeHandler Handler = new();
        public readonly List<ImeKey> Keys = [];
        public readonly Dictionary<string, int> Counts = new();
        public List<string>? Events;
        public int Frames;
        public IPlatformInputHandler? InputHandler => Handler;
        public float ScaleFactor => 2;
        public (int X, int Y) RootOrigin() => (100, 200);
        public void DispatchKey(in ImeKey key) { Keys.Add(key); Events?.Add("key:" + key.Keycode); }
        public void RequestFrame() => Frames++;
        public void Count(string what) => Counts[what] = Counts.GetValueOrDefault(what) + 1;
    }

    sealed class FakeContext : IImeContext
    {
        public bool Ready, Consume = true;
        public readonly List<string> Calls = [];
        public bool IsReady => Ready;
        public event Action? ReadyChanged;
        public void RaiseReady() => ReadyChanged?.Invoke();
        public void FocusIn() => Calls.Add("FocusIn");
        public void FocusOut() => Calls.Add("FocusOut");
        public bool ProcessKey(in ImeKey key) { if (!Consume) return false; Calls.Add($"Key {key.Keycode} {(key.Press ? "down" : "up")}"); return true; }
        public void SetCursorLocation(ImeRect window, ImeRect root) => Calls.Add($"Cursor {window.X},{window.Y},{window.Width},{window.Height} root {root.X},{root.Y}");
        public void Reset() => Calls.Add("Reset");
        public void Dispose() { }
    }

    /// <summary>The server side of XIM for one client: records what the client sends (hex), answers through Receive.</summary>
    sealed class FakeXimPeer
    {
        public readonly List<string> Messages = [];
        public readonly XimClient Client;
        public FakeXimPeer() { Client = new XimClient(m => Messages.Add(Hex(m)), "@server=fake"); }
        public string Last() => Messages[^1];
        public void Reply(byte op, Action<XimWriter> body) { var w = new XimWriter(); body(w); Client.Receive(XimWriter.Message(op, w.ToArray())); }
        public void OpenReply() => Reply(XimOp.OpenReply, w =>
        {
            var im = new XimWriter();
            Attr(im, 5, Xim.TypeStyles, Xim.QueryInputStyle);
            var ic = new XimWriter();
            Attr(ic, 10, Xim.TypeCard32, Xim.InputStyle); Attr(ic, 11, Xim.TypeWindow, Xim.ClientWindow); Attr(ic, 12, Xim.TypeWindow, Xim.FocusWindow);
            Attr(ic, 13, Xim.TypeNested, Xim.PreeditAttributes); Attr(ic, 14, Xim.TypePoint, Xim.SpotLocation);
            w.U16(1).U16(im.Length).Bytes(im.ToArray()).U16(ic.Length).U16(0).Bytes(ic.ToArray());
        });
        static void Attr(XimWriter w, ushort id, ushort type, string name) { w.U16(id).U16(type).U16(name.Length).Bytes(Encoding.ASCII.GetBytes(name)).Pad4(); }
        public void StylesReply(params uint[] styles) => Reply(XimOp.GetImValuesReply, w =>
        {
            var v = new XimWriter().U16(styles.Length).U16(0);
            foreach (var s in styles) v.U32(s);
            var value = v.ToArray();
            w.U16(1).U16(4 + value.Length).U16(5).U16(value.Length).Bytes(value);
        });
        public void PreeditDraw(int caret, int first, int length, string? text) => Reply(XimOp.PreeditDraw, w =>
        {
            var b = text is null ? [] : CompoundText.Encode(text);
            w.U16(1).U16(7).I32(caret).I32(first).I32(length).U32(text is null ? 1u : 0u).U16(b.Length).Bytes(b).Pad4().U16(0).U16(0);
        });
        public (ImeController, FakeTarget, FakeHandler) Window(nint window)
        {
            var target = new FakeTarget();
            var ctl = new ImeController(target);
            ctl.Attach(Client.CreateContext(window, ctl));
            return (ctl, target, target.Handler);
        }
        public static (FakeXimPeer, ImeController, FakeTarget, FakeHandler) Ready()
        {
            var p = new FakeXimPeer();
            p.Client.Start();
            p.Reply(XimOp.ConnectReply, w => w.U16(1).U16(0));
            p.OpenReply();
            p.Reply(XimOp.EncodingNegotiationReply, w => w.U16(1).U16(0).U16(0).U16(0));
            p.StylesReply(0x402);
            var (ctl, target, h) = p.Window(0x1234);
            ctl.FocusChanged(true);
            p.Reply(XimOp.CreateIcReply, w => w.U16(1).U16(7));
            Assert.True(ctl.Context!.IsReady);
            return (p, ctl, target, h);
        }
    }

    /// <summary>The UI thread stand-in: actions posted by the D-Bus reader run when the test pumps.</summary>
    internal sealed class UiQueue
    {
        readonly BlockingCollection<Action> _q = new();
        public void Post(Action a) => _q.Add(a);
        public void PumpUntil(Func<bool> done, int timeoutMs = 3000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!done())
            {
                int left = timeoutMs - (int)sw.ElapsedMilliseconds;
                if (left <= 0) throw new AssertionException("timed out waiting on the UI queue");
                if (_q.TryTake(out var a, Math.Min(left, 50))) a();
            }
        }
    }

    /// <summary>A fake IBus daemon bus over a socketpair: EXTERNAL + Hello, AddMatch, CreateInputContext and scripted ProcessKeyEvent answers;
    /// records every other call as "Member(args)".</summary>
    sealed class FakeIBusBus : IDisposable
    {
        public const string IcPath = "/org/freedesktop/IBus/InputContext_1";
        readonly Stream _s;
        readonly object _write = new();
        uint _serial = 100;
        public readonly List<string> Calls = [], Matches = [];
        public string? LastDestination;
        public Func<uint, uint, uint, (DBusMessage[] Before, bool? Handled)>? OnKey;

        FakeIBusBus(Stream s) => _s = s;

        public static FakeIBusBus Start(UiQueue ui, out DBusConnection client)
        {
            var (a, b) = SocketPair.Create();
            var bus = new FakeIBusBus(b);
            var auth = Task.Run(() =>
            {
                if (b.ReadByte() != 0) throw new IOException("no NUL byte");
                ReadLine(b); Send(b, "OK ibusguid");
                if (ReadLine(b) != "BEGIN") throw new IOException("no BEGIN");
                new Thread(bus.Loop) { IsBackground = true, Name = "fake-ibus" }.Start();
            });
            client = DBusConnection.Open(a, "1000", post: ui.Post, isBus: true, timeout: TimeSpan.FromSeconds(5));
            auth.Wait();
            return bus;
        }

        static string ReadLine(Stream s) { var sb = new StringBuilder(); int c; while ((c = s.ReadByte()) >= 0 && c != '\n') sb.Append((char)c); return sb.ToString().TrimEnd('\r'); }
        static void Send(Stream s, string line) { s.Write(Encoding.ASCII.GetBytes(line + "\r\n")); s.Flush(); }

        void Write(DBusMessage m)
        {
            lock (_write)
            {
                m.Sender ??= ":1.7";
                try { _s.Write(m.Encode(++_serial)); _s.Flush(); } catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
            }
        }

        public void Emit(DBusMessage signal) => Write(signal);

        public string[] WaitCalls(int n) => WaitFor(c => c.Count >= n);

        public string[] WaitFor(Func<List<string>, bool> done)
        {
            bool ok = SpinWait.SpinUntil(() => { lock (Calls) return done(Calls); }, 3000);
            lock (Calls) { Assert.True(ok, "calls: " + string.Join(" | ", Calls)); return [.. Calls]; }
        }

        void Loop()
        {
            try
            {
                while (DBusConnection.ReadMessage(_s) is { } m)
                {
                    if (m.Type != DBusMessageType.MethodCall) continue;
                    bool reply = (m.Flags & DBusMessageFlags.NoReplyExpected) == 0;
                    if (m.Destination == DBusNames.Bus)
                    {
                        if (m.Member == "Hello") Write(m.CreateReply("s", ":1.42"));
                        else if (m.Member == "AddMatch") { lock (Matches) Matches.Add((string)m.ReadBody()[0]); Write(m.CreateReply()); }
                        else if (reply) Write(m.CreateReply());
                        continue;
                    }
                    LastDestination = m.Destination;
                    var args = m.ReadBody();
                    lock (Calls) Calls.Add($"{m.Member}({string.Join(",", args)})");
                    switch (m.Member)
                    {
                        case "CreateInputContext": Write(m.CreateReply("o", new ObjectPath(IcPath))); break;
                        case "ProcessKeyEvent":
                        {
                            var (before, handled) = OnKey?.Invoke((uint)args[0], (uint)args[1], (uint)args[2]) ?? ([], false);
                            foreach (var sig in before) Write(sig);
                            if (handled is { } h) Write(m.CreateReply("b", h));
                            break;
                        }
                        default: if (reply) Write(m.CreateReply()); break;
                    }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or DBusProtocolException or InvalidOperationException) { }
        }

        public void Dispose() { try { _s.Dispose(); } catch (Exception) { } }
    }

    sealed class IBusSetup : IDisposable
    {
        public UiQueue Ui = new();
        public FakeIBusBus Bus = null!;
        public DBusConnection Conn = null!;
        public IBusEngine Engine = null!;
        public FakeTarget Target = new();
        public FakeHandler H => Target.Handler;
        public ImeController Ctl = null!;
        public readonly List<string> Events = [];

        public static IBusSetup Start()
        {
            var s = new IBusSetup();
            s.Bus = FakeIBusBus.Start(s.Ui, out s.Conn);
            s.Engine = IBusEngine.Private(s.Conn, "(fake)");
            s.Target.Events = s.Events; s.H.Events = s.Events;
            s.Ctl = new ImeController(s.Target);
            s.Ctl.Attach(s.Engine.CreateContext(0x1234, s.Ctl));
            s.Ctl.FocusChanged(true);
            s.Ui.PumpUntil(() => s.Ctl.Context!.IsReady);
            return s;
        }

        public static DBusVariant Text(string text) =>
            new("(sa{sv}sv)", new object[] { "IBusText", new Dictionary<object, object>(), text, new DBusVariant("(sa{sv}av)", new object[] { "IBusAttrList", new Dictionary<object, object>(), Array.Empty<object>() }) });
        public static DBusMessage Signal(string member, string sig, params object[] args) => DBusMessage.Signal(FakeIBusBus.IcPath, IBusEngine.InputContextInterface, member, sig, args);
        public static DBusMessage Preedit(string text, uint cursor, bool visible = true) => Signal("UpdatePreeditText", "vub", Text(text), cursor, visible);
        public static DBusMessage Commit(string text) => Signal("CommitText", "v", Text(text));

        public void Dispose() { Ctl.Dispose(); Engine.Dispose(); Bus.Dispose(); }
    }
}
