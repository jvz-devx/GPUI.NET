// Lane L3 (IME5): per-window IME state machine. Maps input-method callbacks onto the core IPlatformInputHandler contract (the one
// macOS NSTextInputClient and Windows IMM32 drive): preedit → ReplaceAndMarkTextInRange(null, text, caret), commit → ReplaceTextInRange(null,
// text), empty preedit / preedit done → marked text removed. Focus loss mid-composition resets the IM and deletes the marked text
// (upstream gpui_linux FocusOut: reset_ime + handle_ime_delete), unless IBus asked for commit-on-focus-loss; a mouse press mid-composition
// resets the IM and keeps the text (upstream: reset_ime + handle_ime_unmark). The caret rectangle comes from the input handler's
// BoundsForRange (marked range start, else the caret = end of the selection, as upstream's spot location) and is sent only when it changed.
namespace Gpx.Platform.Linux.Input.Ime;

internal sealed class ImeController : IImeContextSink, IDisposable
{
    readonly IImeTarget _target;
    IImeContext? _context;
    bool _focused, _composing, _commitOnFocusLoss;
    string _preedit = "";
    ImeRect? _lastSpot;

    readonly Action? _resetLocalCompose;

    public ImeController(IImeTarget target, Action? resetLocalCompose = null)
    {
        _target = target;
        _resetLocalCompose = resetLocalCompose;
    }

    /// <summary>The engine context of this window (null until attached).</summary>
    public IImeContext? Context => _context;
    /// <summary>True while marked (preedit) text from the IM is in the input handler.</summary>
    public bool IsComposing => _composing;
    /// <summary>Current preedit text (empty when not composing).</summary>
    public string PreeditText => _preedit;
    /// <summary>Last caret rectangle sent to the IM (window-relative device px).</summary>
    public ImeRect? LastCursorLocation => _lastSpot;

    public void Attach(IImeContext context)
    {
        _context = context;
        context.ReadyChanged += ContextReady;
        if (_focused && context.IsReady) { context.FocusIn(); UpdateCursorLocation(force: true); }
    }

    /// <summary>Called by the engine context once the server created it (it may have been focused before).</summary>
    public void ContextReady()
    {
        if (_context is not { IsReady: true } c)
        {
            // server lost: forget a composition the IM can no longer finish (the marked text stays as typed)
            if (_composing) { EndComposition(); _target.InputHandler?.UnmarkText(); _target.RequestFrame(); }
            return;
        }
        _target.Count("ime-context-ready");
        if (_focused) { c.FocusIn(); UpdateCursorLocation(force: true); }
    }

    /// <summary>Offers a key to the IM. False: handle it locally (no IM, not ready, or the IM does not want it).</summary>
    public bool OfferKey(in ImeKey key)
    {
        // Unfocused (no FocusIn seen, e.g. PointerRoot focus without a window manager): handle locally rather than feed an IC
        // the server considers unfocused.
        if (!_focused || _context is not { IsReady: true } c) return false;
        if (key.Press) UpdateCursorLocation(force: false);
        if (!c.ProcessKey(key)) return false;
        _target.Count(key.Press ? "ime-key-offered" : "ime-key-release-offered");
        return true;
    }

    public void FocusChanged(bool active)
    {
        if (active == _focused) return;
        _focused = active;
        if (active)
        {
            if (_context is { IsReady: true } c) { c.FocusIn(); UpdateCursorLocation(force: true); }
            return;
        }
        // Focus left mid-composition: drop the IM's state, then remove (or commit) the marked text ourselves.
        if (_composing)
        {
            var h = _target.InputHandler;
            string text = _preedit;
            bool commit = _commitOnFocusLoss;
            EndComposition();
            _context?.Reset();
            if (h is not null)
            {
                if (commit && text.Length > 0) { h.ReplaceTextInRange(null, text); _target.Count("ime-commit-on-focus-loss"); }
                else if (h.MarkedTextRange() is { } marked) { h.ReplaceTextInRange(marked, ""); _target.Count("ime-preedit-deleted"); }
                _target.RequestFrame();
            }
        }
        _context?.FocusOut();
        _lastSpot = null;
    }

    /// <summary>Mouse press in the window: a running composition is ended in the IM and its text kept (unmarked).</summary>
    public void MouseDown()
    {
        if (!_composing) return;
        EndComposition();
        _context?.Reset();
        _target.InputHandler?.UnmarkText();
        _target.Count("ime-unmark-on-click");
        _target.RequestFrame();
    }

    /// <summary>The window's input handler was (re)set (after every frame): the caret may have moved.</summary>
    public void InputHandlerChanged()
    {
        if (_target.InputHandler is null && _composing) { EndComposition(); _context?.Reset(); }
        if (_focused) UpdateCursorLocation(force: false);
    }

    void EndComposition() { _composing = false; _commitOnFocusLoss = false; _preedit = ""; }

    // ---- IImeContextSink -------------------------------------------------------------------------------------------------------
    public void Preedit(string text, int caretChars, bool commitOnFocusLoss = false)
    {
        var h = _target.InputHandler;
        _target.Count("ime-preedit");
        if (text.Length == 0)
        {
            if (!_composing) return;
            EndComposition();
            if (h is { AcceptsTextInput: true } && h.MarkedTextRange() is not null) { h.ReplaceAndMarkTextInRange(null, "", null); h.UnmarkText(); }
            _target.RequestFrame();
            return;
        }
        if (h is not { AcceptsTextInput: true }) return;
        int caret = Utf16Index(text, caretChars);
        _resetLocalCompose?.Invoke();
        h.ReplaceAndMarkTextInRange(null, text, new Utf16Range(caret, caret));
        _composing = true; _preedit = text; _commitOnFocusLoss = commitOnFocusLoss;
        _target.RequestFrame();
        UpdateCursorLocation(force: false);
    }

    public void Commit(string text)
    {
        var h = _target.InputHandler;
        _target.Count("ime-commit");
        bool was = _composing;
        EndComposition();
        if (h is not { AcceptsTextInput: true }) return;
        if (text.Length == 0 && !was) return;
        _resetLocalCompose?.Invoke();
        h.ReplaceTextInRange(null, text);
        _target.RequestFrame();
        UpdateCursorLocation(force: false);
    }

    public void Passthrough(in ImeKey key)
    {
        _target.Count("ime-passthrough");
        _target.DispatchKey(key);
    }

    // ---- caret rectangle ---------------------------------------------------------------------------------------------------------
    /// <summary>The caret rectangle in window-relative device pixels: start of the marked text while composing, else the caret (right
    /// edge of the selection bounds, as upstream's spot location). Null without a handler or bounds.</summary>
    public ImeRect? CursorRect()
    {
        var h = _target.InputHandler;
        if (h is null) return null;
        Bounds? b; bool marked = false;
        if (h.MarkedTextRange() is { } m) { b = h.BoundsForRange(m); marked = true; }
        else if (h.SelectedTextRange(false) is { } sel) b = h.BoundsForRange(sel.Range);
        else return null;
        if (b is not { } r) return null;
        float s = _target.ScaleFactor;
        float x = marked ? r.Left : r.Right;
        return new ImeRect((int)MathF.Round(x * s), (int)MathF.Round(r.Top * s), 0, Math.Max(1, (int)MathF.Round(r.Size.Height * s)));
    }

    void UpdateCursorLocation(bool force)
    {
        if (_context is not { IsReady: true } c) return;
        if (CursorRect() is not { } rect) return;
        if (!force && _lastSpot == rect) return;
        _lastSpot = rect;
        var (ox, oy) = _target.RootOrigin();
        c.SetCursorLocation(rect, rect with { X = rect.X + ox, Y = rect.Y + oy });
        _target.Count("ime-cursor-location");
    }

    /// <summary>UTF-16 index of the code point at index chars (clamped to the text).</summary>
    public static int Utf16Index(string text, int chars)
    {
        if (chars <= 0) return 0;
        int i = 0, n = 0;
        while (i < text.Length && n < chars) { i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1; n++; }
        return i;
    }

    /// <summary>Number of code points in text.</summary>
    public static int CodePoints(string text)
    {
        int n = 0;
        for (int i = 0; i < text.Length; i++) { if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++; n++; }
        return n;
    }

    public void Dispose() { _context?.Dispose(); _context = null; }
}
