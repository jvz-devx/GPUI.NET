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
    const int MaxSurroundingBytes = 4000;

    nint _surface;
    bool _secure;
    uint _serial, _enableSerial;
    IPlatformInputHandler? _handler;
    string? _preedit, _commit;
    int _begin, _end;
    uint _before, _after;
    (int X, int Y, int Width, int Height)? _rectangle;
    (string Text, int Cursor, int Anchor)? _surrounding;
    internal bool IsComposing { get; private set; }

    IWaylandInputTarget? Target => _surface != 0 ? host.TryFindTarget(_surface) : null;

    static IPlatformInputHandler? FindHandler(IWaylandInputTarget? target) =>
        target is { IsBlockedByModal: false, InputHandler: { AcceptsTextInput: true } handler }
        && handler is not PlatformInputHandler { IsCurrentFocus: false } ? handler : null;

    static bool SameField(IPlatformInputHandler? first, IPlatformInputHandler? second) =>
        ReferenceEquals(first, second) || (first is PlatformInputHandler left && second is PlatformInputHandler right
            && left.FocusIdentity == right.FocusIdentity);

    IPlatformInputHandler? CurrentHandler(uint enableSerial)
    {
        if (_handler is null || _enableSerial != enableSerial) return null;
        var target = Target;
        var handler = FindHandler(target);
        return handler is not null && SameField(_handler, handler)
            && _secure == (target!.IsFocusedInputSecure || handler.IsSecure) ? handler : null;
    }

    internal void Enter(nint surface)
    {
        if (_surface != 0) Leave(_surface);
        _surface = surface;
        Refresh();
    }

    internal void Refresh()
    {
        var target = Target;
        var handler = FindHandler(target);
        bool secure = handler is not null && (target!.IsFocusedInputSecure || handler.IsSecure);
        if (_handler is not null && (!SameField(_handler, handler) || _secure != secure))
        {
            Disable();
            if (_handler is not null) return;
            target = Target;
            handler = FindHandler(target);
            secure = handler is not null && (target!.IsFocusedInputSecure || handler.IsSecure);
        }
        if (handler is null) return;
        bool enable = _handler is null;
        _handler = handler;
        if (enable)
        {
            _enableSerial = unchecked(_serial + 1);
            wire.Enable();
            // text-input-v3: hidden_text = 0x40, sensitive_data = 0x80, password = 8.
            wire.ContentType(secure ? 0xc0u : 0, secure ? 8u : 0);
            _secure = secure;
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
        if (range.Start < 0 || range.Length is < 0 or > MaxSurroundingBytes) return false;
        int pad = (MaxSurroundingBytes - range.Length) / 2;
        var request = new Utf16Range(Math.Max(0, range.Start - pad), (int)Math.Min(int.MaxValue, (long)range.End + pad));
        string? text = handler.TextForRange(request, out var actual);
        if (text == null || actual.Start > range.Start || (long)range.End - actual.Start > text.Length) return false;
        int start = range.Start - actual.Start, end = range.End - actual.Start;
        if (text.Contains('\0')) return false;
        int selectedBytes = Encoding.UTF8.GetByteCount(text.AsSpan(start, end - start));
        if (selectedBytes > MaxSurroundingBytes) return false;
        int sideBudget = (MaxSurroundingBytes - selectedBytes) / 2;
        int left = start - UnitsWithinBytes(text.AsSpan(0, start), (uint)sideBudget, true);
        int right = end + UnitsWithinBytes(text.AsSpan(end), (uint)sideBudget, false);
        var slice = text[left..right];
        int a = Encoding.UTF8.GetByteCount(text.AsSpan(left, start - left));
        int b = a + selectedBytes;
        return SendSurrounding(slice, selection.Reversed ? a : b, selection.Reversed ? b : a);
    }

    bool SetSurroundingWithoutRange(IPlatformInputHandler handler, Utf16Range omitted)
    {
        if (omitted.Start < 0 || omitted.End < omitted.Start) return false;
        const int SideBudget = MaxSurroundingBytes / 2;
        var leftRequest = new Utf16Range(Math.Max(0, omitted.Start - SideBudget), omitted.Start);
        var rightRequest = new Utf16Range(omitted.End, (int)Math.Min(int.MaxValue, (long)omitted.End + SideBudget));
        var leftRange = leftRequest;
        string? prefix = leftRequest.Length == 0 ? "" : handler.TextForRange(leftRequest, out leftRange);
        string? suffix = handler.TextForRange(rightRequest, out var rightRange);
        if (suffix is null && rightRange == new Utf16Range(omitted.End, omitted.End)) suffix = "";
        if (prefix is null || suffix is null || leftRange.Start < 0 || rightRange.Start < 0) return false;
        int leftEnd = omitted.Start - leftRange.Start, rightStart = omitted.End - rightRange.Start;
        if ((uint)leftEnd > (uint)prefix.Length || (uint)rightStart > (uint)suffix.Length) return false;

        var left = prefix.AsSpan(0, leftEnd);
        var right = suffix.AsSpan(rightStart);
        left = left[^UnitsWithinBytes(left, SideBudget, true)..];
        right = right[..UnitsWithinBytes(right, SideBudget, false)];
        if (left.Contains('\0') || right.Contains('\0')) return false;
        int offset = Encoding.UTF8.GetByteCount(left);
        return SendSurrounding(string.Concat(left, right), offset, offset);
    }

    bool SendSurrounding(string text, int cursor, int anchor)
    {
        var next = (Text: text, Cursor: cursor, Anchor: anchor);
        if (_surrounding == next) return false;
        wire.SurroundingText(next.Text, next.Cursor, next.Anchor);
        _surrounding = next;
        return true;
    }

    internal void Leave(nint surface)
    {
        if (_surface != surface) return;
        _surface = 0;
        if (_handler is not null) Disable();
    }

    internal void Close() => Leave(_surface);

    void Disable(bool keepPreedit = false)
    {
        var handler = _handler!;
        bool hadPreedit = IsComposing;
        _handler = null;
        _rectangle = null;
        _surrounding = null;
        IsComposing = false;
        ResetPending();
        wire.Disable();
        CommitState();
        if (hadPreedit && handler.MarkedTextRange() is { } mark)
        {
            if (keepPreedit) handler.UnmarkText();
            else handler.ReplaceTextInRange(mark, "");
        }
    }

    internal void ResetOnPointerPress()
    {
        if (!IsComposing) return;
        Disable(keepPreedit: true);
        Refresh();
    }

    internal void UpdateCursorRectangle(Bounds bounds)
    {
        if (_handler is not null && SetRectangle(bounds)) CommitState();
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

    internal void Preedit(string? text, int begin, int end) { if (_handler is null) return; _preedit = text; _begin = begin; _end = end; }
    internal void CommitString(string? text) { if (_handler is not null) _commit = text; }
    internal void DeleteSurrounding(uint before, uint after) { if (_handler is null) return; _before = before; _after = after; }

    internal void Done(uint serial)
    {
        serials.Update(WaylandSerialKind.InputMethod, serial, _surface);
        var commit = _commit;
        var preedit = _preedit;
        var (begin, end, before, after) = (_begin, _end, _before, _after);
        ResetPending();
        uint enableSerial = _enableSerial;
        if (_handler is null || unchecked((int)(serial - enableSerial)) < 0) return;
        if (CurrentHandler(enableSerial) is not { } handler) { Refresh(); return; }

        bool hasPreedit = !string.IsNullOrEmpty(preedit);
        if (hasPreedit || commit != null) resetCompose?.Invoke();
        var mark = IsComposing ? handler.MarkedTextRange() : null;
        if (mark is null) IsComposing = false;
        var replacement = mark;
        if (before != 0 || after != 0)
        {
            if (mark is { } marked) replacement = IncludeSurrounding(handler, marked, before, after);
            else if (handler.SelectedTextRange(false) is { } selection)
                replacement = Delete(handler, selection.Range, before, after, enableSerial);
        }
        if (CurrentHandler(enableSerial) is not { } currentHandler) return;
        handler = currentHandler;
        if (commit is not null)
        {
            IsComposing = false;
            if (commit.Length == 1 && char.IsAscii(commit[0]) && !char.IsControl(commit[0]))
                CommitAscii(handler, commit, replacement, mark.HasValue, enableSerial);
            else handler.ReplaceTextInRange(replacement, commit);
            replacement = null;
        }
        else if (!hasPreedit)
        {
            IsComposing = false;
            if (mark is not null) handler.ReplaceTextInRange(replacement, "");
        }
        if (CurrentHandler(enableSerial) is not { } afterEdit) return;
        // Surrounding text excludes the preedit. A stale done still applies editor edits but cannot update compositor state.
        if (serial == _serial && !_secure)
        {
            bool changed = IsComposing && replacement is { } omit
                ? SetSurroundingWithoutRange(afterEdit, omit)
                : afterEdit.SelectedTextRange(false) is { } current && SetSurrounding(afterEdit, current);
            if (changed) CommitState();
        }
        if (preedit is { Length: > 0 } && CurrentHandler(enableSerial) is { } afterSurrounding)
        {
            Utf16Range? range = null;
            if (begin >= 0 && end >= 0)
                range = new(UnitsWithinBytes(preedit, (uint)Math.Min(begin, end), false),
                    UnitsWithinBytes(preedit, (uint)Math.Max(begin, end), false));
            IsComposing = true;
            afterSurrounding.ReplaceAndMarkTextInRange(replacement, preedit, range);
        }
    }

    void CommitAscii(IPlatformInputHandler handler, string text, Utf16Range? replacement, bool hadMark, uint enableSerial)
    {
        CompositionCommit? composition = hadMark ? new() : null;
        if (composition is not null)
        {
            composition.Replace(handler, replacement, "", removing: true);
            replacement = null;
        }
        var selection = replacement.HasValue ? handler.SelectedTextRange(false) : null;
        if (Target is not { } target || CurrentHandler(enableSerial) is null) return;
        string key = text == " " ? "space" : text.ToLowerInvariant();
        var result = target.DispatchInput(new KeyDownEvent(new Keystroke(default, key, text)));
        if (!result.Propagate || result.DefaultPrevented || CurrentHandler(enableSerial) is not { } current) return;
        if (composition is not null) composition.Replace(current, null, text, removing: false);
        else current.ReplaceTextInRange(replacement.HasValue && selection == current.SelectedTextRange(false) ? replacement : null, text);
    }

    void ResetPending() { _preedit = _commit = null; _before = _after = 0; }

    static Utf16Range IncludeSurrounding(IPlatformInputHandler handler, Utf16Range selected, uint before, uint after)
    {
        // The compositor only has the bounded UTF-8 window published by set_surrounding_text.
        before = Math.Min(before, MaxSurroundingBytes);
        after = Math.Min(after, MaxSurroundingBytes);
        var left = new Utf16Range((int)Math.Max(0, (long)selected.Start - before), selected.Start);
        var right = new Utf16Range(selected.End, (int)Math.Min(int.MaxValue, (long)selected.End + after));
        int leftUnits = handler.TextForRange(left, out var leftRange) is {} prefix && leftRange.End == selected.Start
            ? UnitsWithinBytes(prefix, before, true) : 0;
        int rightUnits = handler.TextForRange(right, out var rightRange) is {} suffix && rightRange.Start == selected.End
            ? UnitsWithinBytes(suffix, after, false) : 0;
        return new(selected.Start - leftUnits, selected.End + rightUnits);
    }

    Utf16Range? Delete(IPlatformInputHandler handler, Utf16Range selected, uint before, uint after, uint enableSerial)
    {
        var expanded = IncludeSurrounding(handler, selected, before, after);
        if (expanded == selected || CurrentHandler(enableSerial) is not { } current) return null;
        if (selected.IsEmpty)
            current.ReplaceTextInRange(expanded, "");
        else
        {
            if (expanded.End != selected.End) current.ReplaceTextInRange(new(selected.End, expanded.End), "");
            if (expanded.Start != selected.Start && CurrentHandler(enableSerial) is { } afterRight)
                afterRight.ReplaceTextInRange(new(expanded.Start, selected.Start), "");
            return new(expanded.Start, selected.End - (selected.Start - expanded.Start));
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
