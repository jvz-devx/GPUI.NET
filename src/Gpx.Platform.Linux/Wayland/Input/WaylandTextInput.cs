using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Interop;
using static Gpx.Platform.Linux.Wayland.Interop.WlArgument;

namespace Gpx.Platform.Linux.Wayland.Input;

internal interface ITextInputWire
{
    void Enable();
    void Disable();
    void ContentType(uint hints, uint purpose);
    void Rectangle(int x, int y, int width, int height);
    void SurroundingText(string text, int cursor, int anchor);
    void Commit();
}

internal sealed class WaylandTextInput(IWaylandInputHost host, WaylandSerialTracker serials, ITextInputWire wire, Action? resetCompose = null)
{
    nint _surface;
    bool _enabled, _secure;
    uint _serial;
    string? _preedit, _commit;
    int _begin, _end;
    uint _before, _after;
    (int X, int Y, int Width, int Height)? _rectangle;
    (string Text, int Cursor, int Anchor)? _surrounding;
    internal bool IsComposing { get; private set; }

    IWaylandInputTarget? Target => _surface != 0 ? host.TryFindTarget(_surface) : null;

    internal void Enter(nint surface)
    {
        if (_surface != 0) Leave(_surface);
        _surface = surface;
        Refresh();
    }

    internal void Refresh()
    {
        var target = Target;
        if (target is not { IsBlockedByModal: false, InputHandler: { AcceptsTextInput: true } handler })
        {
            if (_enabled) Disable();
            return;
        }
        bool secure = target.IsFocusedInputSecure || handler.IsSecure;
        bool enable = !_enabled || _secure != secure;
        if (enable)
        {
            if (_enabled) Disable();
            wire.Enable();
            // text-input-v3: hidden_text = 0x40, sensitive_data = 0x80, password = 8.
            wire.ContentType(secure ? 0xc0u : 0, secure ? 8u : 0);
            _secure = secure;
            _enabled = true;
        }
        var selection = handler.SelectedTextRange(false);
        bool changed = false;
        if (selection is {} sel)
        {
            if (handler.BoundsForRange(sel.Range) is {} rect) changed |= SetRectangle(rect);
            if (!secure && !IsComposing) changed |= SetSurrounding(handler, sel);
        }
        if (enable || changed) CommitState();
    }

    void CommitState()
    {
        wire.Commit();
        _serial = unchecked(_serial + 1);
    }

    bool SetSurrounding(IPlatformInputHandler handler, Utf16Selection selection)
    {
        var range = selection.Range;
        // Limit the UTF-16 window before encoding. The protocol allows at most 4000 UTF-8 bytes.
        if (range.Start < 0 || range.Length is < 0 or > 4000) return false;
        int pad = (4000 - range.Length) / 2;
        var request = new Utf16Range(Math.Max(0, range.Start - pad), (int)Math.Min(int.MaxValue, (long)range.End + pad));
        string? text = handler.TextForRange(request, out var actual);
        if (text == null || text.Contains('\0') || actual.Start > range.Start || (long)range.End - actual.Start > text.Length) return false;
        int start = range.Start - actual.Start, end = range.End - actual.Start;
        int selectedBytes = Encoding.UTF8.GetByteCount(text.AsSpan(start, end - start));
        if (selectedBytes > 4000) return false;
        int sideBudget = (4000 - selectedBytes) / 2;
        int left = start - UnitsWithinBytes(text.AsSpan(0, start), (uint)sideBudget, true);
        int right = end + UnitsWithinBytes(text.AsSpan(end), (uint)sideBudget, false);
        var slice = text[left..right];
        int a = Encoding.UTF8.GetByteCount(text.AsSpan(left, start - left));
        int b = a + selectedBytes;
        var next = (Text: slice, Cursor: selection.Reversed ? a : b, Anchor: selection.Reversed ? b : a);
        if (_surrounding == next) return false;
        wire.SurroundingText(next.Text, next.Cursor, next.Anchor);
        _surrounding = next;
        return true;
    }

    internal void Leave(nint surface)
    {
        if (_surface != surface) return;
        if (_enabled) Disable();
        else ResetPending();
        _surface = 0;
    }

    internal void Close() => Leave(_surface);

    void Disable()
    {
        wire.Disable();
        CommitState();
        Clear();
    }

    void Clear()
    {
        _enabled = false;
        _rectangle = null;
        _surrounding = null;
        IsComposing = false;
        ResetPending();
        Target?.InputHandler?.UnmarkText();
    }

    internal void ResetOnPointerPress()
    {
        if (!IsComposing) return;
        Disable();
        Refresh();
    }

    internal void UpdateCursorRectangle(Bounds bounds)
    {
        if (_enabled && SetRectangle(bounds)) CommitState();
    }

    bool SetRectangle(Bounds bounds)
    {
        var next = ((int)Math.Floor(bounds.Left), (int)Math.Floor(bounds.Top),
            (int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height));
        if (_rectangle == next) return false;
        _rectangle = next;
        wire.Rectangle(next.Item1, next.Item2, next.Item3, next.Item4);
        return true;
    }

    internal void Preedit(string? text, int begin, int end) { if (!_enabled) return; _preedit = text; _begin = begin; _end = end; }
    internal void CommitString(string? text) { if (_enabled) _commit = text; }
    internal void DeleteSurrounding(uint before, uint after) { if (!_enabled) return; _before = before; _after = after; }

    internal void Done(uint serial)
    {
        serials.Update(WaylandSerialKind.InputMethod, serial, _surface);
        var target = Target;
        var commit = _commit;
        var preedit = _preedit;
        var (begin, end, before, after) = (_begin, _end, _before, _after);
        ResetPending();
        if (!_enabled || target is not { IsBlockedByModal: false, InputHandler: { AcceptsTextInput: true } h }) return;

        if (!string.IsNullOrEmpty(preedit) || commit != null) resetCompose?.Invoke();
        if (IsComposing && h.MarkedTextRange() is {} oldMark) h.ReplaceTextInRange(oldMark, "");
        IsComposing = false;
        Utf16Range? remainingSelection = null;
        if ((before != 0 || after != 0) && h.SelectedTextRange(false) is {} selection)
            remainingSelection = Delete(h, selection.Range, before, after);
        if (commit is not null)
        {
            bool insert = true;
            if (commit.Length == 1 && char.IsAscii(commit[0]) && !char.IsControl(commit[0]))
            {
                string key = commit == " " ? "space" : commit.ToLowerInvariant();
                var result = target.DispatchInput(new KeyDownEvent(new Keystroke(default, key, commit)));
                insert = result.Propagate && !result.DefaultPrevented;
            }
            if (insert && Target?.InputHandler == h) h.ReplaceTextInRange(remainingSelection, commit);
            remainingSelection = null;
        }
        if (Target?.InputHandler != h) return;
        // Surrounding text excludes the preedit. A stale done still applies editor edits but cannot update compositor state.
        if (serial == _serial && !_secure && !target.IsFocusedInputSecure && !h.IsSecure && h.SelectedTextRange(false) is {} current
            && SetSurrounding(h, current)) CommitState();
        if (!string.IsNullOrEmpty(preedit))
        {
            Utf16Range? range = null;
            if (begin >= 0 && end >= 0)
                range = new(UnitsWithinBytes(preedit, (uint)Math.Min(begin, end), false),
                    UnitsWithinBytes(preedit, (uint)Math.Max(begin, end), false));
            h.ReplaceAndMarkTextInRange(remainingSelection, preedit, range);
            IsComposing = true;
        }
    }

    void ResetPending() { _preedit = _commit = null; _before = _after = 0; }

    static Utf16Range? Delete(IPlatformInputHandler h, Utf16Range selected, uint before, uint after)
    {
        // The compositor only has the bounded UTF-8 window published by set_surrounding_text.
        before = Math.Min(before, 4000);
        after = Math.Min(after, 4000);
        // Delete outside the selection, right first so left-hand indices remain valid.
        var left = new Utf16Range((int)Math.Max(0, (long)selected.Start - before), selected.Start);
        var right = new Utf16Range(selected.End, (int)Math.Min(int.MaxValue, (long)selected.End + after));
        int l = h.TextForRange(left, out var a) is {} prefix && a.End == selected.Start
            ? UnitsWithinBytes(prefix, before, true) : 0;
        int r = h.TextForRange(right, out var b) is {} suffix && b.Start == selected.End
            ? UnitsWithinBytes(suffix, after, false) : 0;
        if (selected.IsEmpty && (l != 0 || r != 0))
            h.ReplaceTextInRange(new(selected.Start - l, selected.End + r), "");
        else
        {
            if (r != 0) h.ReplaceTextInRange(new(selected.End, selected.End + r), "");
            if (l != 0) h.ReplaceTextInRange(new(selected.Start - l, selected.Start), "");
            if (l != 0 || r != 0) return new(selected.Start - l, selected.End - l);
        }
        return null;
    }

    internal static int UnitsWithinBytes(ReadOnlySpan<char> text, uint bytes, bool reverse)
    {
        int count = 0;
        while (!text.IsEmpty && bytes > 0)
        {
            Rune rune;
            int units;
            if (reverse) Rune.DecodeLastFromUtf16(text, out rune, out units);
            else Rune.DecodeFromUtf16(text, out rune, out units);
            if (rune.Utf8SequenceLength > bytes) break;
            bytes -= (uint)rune.Utf8SequenceLength;
            count += units;
            text = reverse ? text[..^units] : text[units..];
        }
        return count;
    }
}

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandTextInputDevice : ITextInputWire, IDisposable
{
    readonly WaylandProxy _proxy;
    internal WaylandTextInput State { get; }

    internal WaylandTextInputDevice(WaylandProxy manager, WaylandProxy seat, WaylandSerialTracker serials, IWaylandInputHost host, Action resetCompose)
    {
        State = new(host, serials, this, resetCompose);
        _proxy = manager.MarshalNewObject(ZwpTextInputManagerV3Op.GetTextInput, WaylandInterfaces.ZwpTextInputV3,
            [FromNewId(0), FromObject(seat.Handle)], listener: Event);
    }

    void Event(WaylandProxy _, uint op, WlEventArgs a)
    {
        switch (op)
        {
            case ZwpTextInputV3Evt.Enter: State.Enter(a.Object(0)); break;
            case ZwpTextInputV3Evt.Leave: State.Leave(a.Object(0)); break;
            case ZwpTextInputV3Evt.PreeditString: State.Preedit(a.String(0), a.Int(1), a.Int(2)); break;
            case ZwpTextInputV3Evt.CommitString: State.CommitString(a.String(0)); break;
            case ZwpTextInputV3Evt.DeleteSurroundingText: State.DeleteSurrounding(a.UInt(0), a.UInt(1)); break;
            case ZwpTextInputV3Evt.Done: State.Done(a.UInt(0)); break;
        }
    }

    public void Enable() => _proxy.MarshalVoid(ZwpTextInputV3Op.Enable);
    public void Disable() => _proxy.MarshalVoid(ZwpTextInputV3Op.Disable);
    public void Commit() => _proxy.MarshalVoid(ZwpTextInputV3Op.Commit);
    public void ContentType(uint hints, uint purpose) => _proxy.MarshalVoid(ZwpTextInputV3Op.SetContentType, [FromUInt(hints), FromUInt(purpose)]);
    public void Rectangle(int x, int y, int w, int h) => _proxy.MarshalVoid(ZwpTextInputV3Op.SetCursorRectangle, [FromInt(x), FromInt(y), FromInt(w), FromInt(h)]);
    public void SurroundingText(string text, int cursor, int anchor)
    {
        fixed (byte* p = new Utf8Z(text).Bytes)
            _proxy.MarshalVoid(ZwpTextInputV3Op.SetSurroundingText, [FromString(p), FromInt(cursor), FromInt(anchor)]);
    }
    public void Dispose() { State.Close(); _proxy.MarshalDestroy(ZwpTextInputV3Op.Destroy); }
}
