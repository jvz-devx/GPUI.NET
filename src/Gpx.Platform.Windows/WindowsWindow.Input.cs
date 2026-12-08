// Win32 input → Gpx PlatformInput (behavior mirrors gpui_windows/src/events.rs and keyboard.rs; key/IME ordering follows the
// contract in coord/issues/C-ime-keydown-contract-for-A.md, adapted to Win32: keystroke first, WM_CHAR text only if the keystroke
// propagated; while an IME composition is active the IME gets the keys first; IMM32 composition strings drive marked text).
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Input;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsWindow
{
    readonly ClickCounter _clicks = new();
    Modifiers _lastModifiers;
    bool _suppressChar, _tracking;
    char _highSurrogate;
    MouseButton? _pressed;

    /// <summary>Counters for diagnostics/tests (synthetic or real input).</summary>
    public int KeyDownCount { get; private set; }
    /// <summary>Number of WM_CHAR texts delivered to the input handler.</summary>
    public int TextInsertCount { get; private set; }
    /// <summary>Number of IME composition updates and commits delivered to the input handler.</summary>
    public int ImeUpdateCount { get; private set; }

    /// <summary>Test/diagnostic override for the modifier state (null = read the real keyboard with GetKeyState). Lets synthetic
    /// WM_KEYDOWN messages carry ctrl/alt/shift without touching the system keyboard state.</summary>
    internal Modifiers? SimulatedModifiers { get; set; }

    Modifiers CurrentModifiers() => SimulatedModifiers ?? new(
        Control: User32.GetKeyState(User32.VK_CONTROL) < 0,
        Alt: User32.GetKeyState(User32.VK_MENU) < 0,
        Shift: User32.GetKeyState(User32.VK_SHIFT) < 0,
        Platform: User32.GetKeyState(User32.VK_LWIN) < 0 || User32.GetKeyState(User32.VK_RWIN) < 0);

    Point Logical(int x, int y) => new(x / ScaleFactor, y / ScaleFactor);

    DispatchEventResult Dispatch(PlatformInput e)
    {
        var f = OnInput;
        return f is null ? DispatchEventResult.Unhandled : f(e);
    }

    void CheckModifiers()
    {
        var m = CurrentModifiers();
        if (m != _lastModifiers) { _lastModifiers = m; Dispatch(new ModifiersChangedEvent(m)); }
    }

    static MouseButton? PressedFromWParam(nuint w) =>
        (w & 0x1) != 0 ? MouseButton.Left : (w & 0x2) != 0 ? MouseButton.Right : (w & 0x10) != 0 ? MouseButton.Middle : null;

    bool HandleInputMessage(uint msg, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (msg)
        {
            case WM.MOUSEMOVE:
            {
                var (x, y) = Win32InputMapping.PointFromLParam(lParam);
                _mouse = Logical(x, y);
                if (!_tracking)
                {
                    var tme = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = User32.TME_LEAVE, hwndTrack = _hwnd };
                    _tracking = User32.TrackMouseEvent(&tme) != 0;
                }
                Dispatch(new MouseMoveEvent(_mouse, PressedFromWParam(wParam), CurrentModifiers()));
                return true;
            }
            case WM.MOUSELEAVE:
                _tracking = false;
                Dispatch(new MouseExitEvent(_mouse, _pressed, CurrentModifiers()));
                return true;
            case WM.LBUTTONDOWN: case WM.RBUTTONDOWN: case WM.MBUTTONDOWN: case WM.XBUTTONDOWN:
            {
                var button = ButtonOf(msg, wParam);
                var (x, y) = Win32InputMapping.PointFromLParam(lParam);
                _mouse = Logical(x, y);
                int count = _clicks.Register(button, x, y, Environment.TickCount64, User32.GetDoubleClickTime(),
                    User32.GetSystemMetrics(User32.SM_CXDOUBLECLK), User32.GetSystemMetrics(User32.SM_CYDOUBLECLK));
                _pressed = button;
                User32.SetCapture(_hwnd);
                Dispatch(new MouseDownEvent(button, _mouse, CurrentModifiers(), count, FirstMouse: !_active));
                result = msg == WM.XBUTTONDOWN ? 1 : 0;
                return true;
            }
            case WM.LBUTTONUP: case WM.RBUTTONUP: case WM.MBUTTONUP: case WM.XBUTTONUP:
            {
                var button = ButtonOf(msg, wParam);
                var (x, y) = Win32InputMapping.PointFromLParam(lParam);
                _mouse = Logical(x, y);
                _pressed = null;
                User32.ReleaseCapture();
                Dispatch(new MouseUpEvent(button, _mouse, CurrentModifiers(), 1));
                result = msg == WM.XBUTTONUP ? 1 : 0;
                return true;
            }
            case WM.MOUSEWHEEL: case WM.MOUSEHWHEEL:
            {
                var (sx, sy) = Win32InputMapping.PointFromLParam(lParam);
                var pt = new POINT { x = sx, y = sy };
                User32.ScreenToClient(_hwnd, &pt); // wheel messages carry screen coordinates
                _mouse = Logical(pt.x, pt.y);
                uint lines = 3, chars = 3;
                User32.SystemParametersInfoW(User32.SPI_GETWHEELSCROLLLINES, 0, &lines, 0);
                User32.SystemParametersInfoW(0x006C /* SPI_GETWHEELSCROLLCHARS */, 0, &chars, 0);
                var m = CurrentModifiers();
                var lineDelta = Win32InputMapping.WheelLines((short)(wParam >> 16), msg == WM.MOUSEHWHEEL, m.Shift, (int)lines, (int)chars);
                Dispatch(new ScrollWheelEvent(_mouse, new ScrollDelta(lineDelta, false), m));
                return true;
            }
            case WM.KEYDOWN: case WM.SYSKEYDOWN:
                return OnKeyDown(msg, (int)wParam, lParam, out result);
            case WM.KEYUP: case WM.SYSKEYUP:
            {
                int vk = (int)wParam;
                _suppressChar = false;
                if (Win32InputMapping.IsModifierKey(vk)) { CheckModifiers(); return msg == WM.KEYUP; }
                var name = Win32InputMapping.KeyName(vk, UnshiftedChar(vk));
                if (name is null) return false;
                var r = Dispatch(new KeyUpEvent(new Keystroke(CurrentModifiers(), name)));
                return msg == WM.KEYUP || !r.Propagate;
            }
            case WM.CHAR: case WM.SYSCHAR:
                return OnChar(msg, (char)wParam);
            case WM.IME_STARTCOMPOSITION:
                PositionImeWindows();
                return true; // we draw the composition inline (marked text), so suppress the default composition window
            case WM.IME_COMPOSITION:
                return OnImeComposition(lParam);
            case WM.IME_ENDCOMPOSITION:
                if (_inputHandler?.MarkedTextRange() is not null) { _inputHandler.UnmarkText(); ImeUpdateCount++; RequestFrame(); }
                return false;
            case WM.KILLFOCUS:
                _lastModifiers = default;
                return false;
        }
        return false;
    }

    static MouseButton ButtonOf(uint msg, nuint wParam) => msg switch
    {
        WM.LBUTTONDOWN or WM.LBUTTONUP => MouseButton.Left,
        WM.RBUTTONDOWN or WM.RBUTTONUP => MouseButton.Right,
        WM.MBUTTONDOWN or WM.MBUTTONUP => MouseButton.Middle,
        _ => MouseButton.Navigate, // XBUTTON1/2 (back/forward)
    };

    static char UnshiftedChar(int vk) => (char)(User32.MapVirtualKeyW((uint)vk, 2 /* MAPVK_VK_TO_CHAR */) & 0xFFFF);

    bool OnKeyDown(uint msg, int vk, nint lParam, out nint result)
    {
        result = 0;
        _suppressChar = false;
        if (vk == Win32InputMapping.VK_PROCESSKEY) return false;              // the IME owns this key
        if (_inputHandler?.MarkedTextRange() is not null) return false;     // composing: IME first (C's contract, rule 1)
        if (Win32InputMapping.IsModifierKey(vk)) { CheckModifiers(); return msg == WM.KEYDOWN; }
        CheckModifiers();
        var name = Win32InputMapping.KeyName(vk, UnshiftedChar(vk));
        if (name is null) return false;
        var mods = CurrentModifiers();
        string? typed = null;
        byte* state = stackalloc byte[256];
        if (User32.GetKeyboardState(state) != 0)
        {
            char* buf = stackalloc char[8];
            uint scan = (uint)((lParam >> 16) & 0xFF);
            // flags 0x4: do not change the keyboard state (dead keys stay pending for TranslateMessage) — Windows 10 1607+
            int n = User32.ToUnicode((uint)vk, scan, state, buf, 8, 0x4);
            if (n > 0) typed = new string(buf, 0, n);
        }
        bool held = (lParam & (1 << 30)) != 0;
        KeyDownCount++;
        var r = Dispatch(new KeyDownEvent(new Keystroke(mods, name, Win32InputMapping.KeyChar(typed, mods)), held));
        if (!r.Propagate) { _suppressChar = true; return true; }   // handled: drop the WM_CHAR TranslateMessage will post
        return msg == WM.KEYDOWN;                                   // unhandled SYSKEYDOWN goes to DefWindowProc (alt-f4, menu keys)
    }

    bool OnChar(uint msg, char c)
    {
        if (_suppressChar) return true;
        if (msg == WM.SYSCHAR) return false;
        if (char.IsHighSurrogate(c)) { _highSurrogate = c; return true; }
        string text;
        if (char.IsLowSurrogate(c) && _highSurrogate != '\0') { text = new string([_highSurrogate, c]); _highSurrogate = '\0'; }
        else text = c.ToString();
        if (text.Length == 1 && char.IsControl(text[0])) return true;       // enter/tab/backspace/escape arrive as keystrokes
        var m = CurrentModifiers();
        if (m.Control && !m.Alt) return true;
        var h = _inputHandler;
        if (h is null || !h.AcceptsTextInput) return true;
        h.ReplaceTextInRange(null, text);
        TextInsertCount++;
        RequestFrame();
        return true;
    }

    bool OnImeComposition(nint lParam)
    {
        var h = _inputHandler;
        if (h is null || !h.AcceptsTextInput) return false;
        nint imc = Imm32.ImmGetContext(_hwnd);
        if (imc == 0) return false;
        try
        {
            if ((lParam & Imm32.GCS_RESULTSTR) != 0)
            {
                var committed = CompositionString(imc, Imm32.GCS_RESULTSTR);
                h.ReplaceTextInRange(null, committed ?? "");
                ImeUpdateCount++;
            }
            if ((lParam & Imm32.GCS_COMPSTR) != 0)
            {
                var comp = CompositionString(imc, Imm32.GCS_COMPSTR) ?? "";
                int cursor = comp.Length;
                if ((lParam & Imm32.GCS_CURSORPOS) != 0) cursor = Math.Clamp(Imm32.ImmGetCompositionStringW(imc, Imm32.GCS_CURSORPOS, null, 0), 0, comp.Length);
                if (comp.Length == 0) { if (h.MarkedTextRange() is not null) { h.ReplaceAndMarkTextInRange(null, "", null); h.UnmarkText(); } }
                else h.ReplaceAndMarkTextInRange(null, comp, new Utf16Range(cursor, cursor));
                ImeUpdateCount++;
            }
            PositionImeWindows();
            RequestFrame();
            return true; // handled: DefWindowProc would turn the result into WM_IME_CHAR/WM_CHAR and insert it twice
        }
        finally { Imm32.ImmReleaseContext(_hwnd, imc); }
    }

    static string? CompositionString(nint imc, uint kind)
    {
        int bytes = Imm32.ImmGetCompositionStringW(imc, kind, null, 0);
        if (bytes <= 0) return bytes == 0 ? "" : null;
        var buf = new char[bytes / 2];
        fixed (char* b = buf) Imm32.ImmGetCompositionStringW(imc, kind, b, (uint)bytes);
        return new string(buf);
    }

    /// <summary>Places the IME candidate list under the caret/marked text (BoundsForRange is window logical px).</summary>
    void PositionImeWindows()
    {
        var h = _inputHandler;
        if (h is null) return;
        var range = h.MarkedTextRange() ?? h.SelectedTextRange(false)?.Range;
        if (range is not { } rg || h.BoundsForRange(rg) is not { } b) return;
        nint imc = Imm32.ImmGetContext(_hwnd);
        if (imc == 0) return;
        try
        {
            var p = new POINT { x = (int)MathF.Round(b.Left * ScaleFactor), y = (int)MathF.Round(b.Bottom * ScaleFactor) };
            var cand = new CANDIDATEFORM { dwIndex = 0, dwStyle = Imm32.CFS_CANDIDATEPOS, ptCurrentPos = p };
            Imm32.ImmSetCandidateWindow(imc, &cand);
            var comp = new COMPOSITIONFORM { dwStyle = Imm32.CFS_POINT, ptCurrentPos = new POINT { x = p.x, y = (int)MathF.Round(b.Top * ScaleFactor) } };
            Imm32.ImmSetCompositionWindow(imc, &comp);
        }
        finally { Imm32.ImmReleaseContext(_hwnd, imc); }
    }

    // ---- synthetic input (tests/diagnostics; same path as real messages, no OS permissions needed) -----------------------------
    /// <summary>Sends a Win32 message to this window synchronously (WndProc → translation → OnInput).</summary>
    public nint SendMessage(uint msg, nuint wParam, nint lParam) => User32.SendMessageW(_hwnd, msg, wParam, lParam);

    /// <summary>Packs client coordinates (device pixels) into a mouse message LPARAM, as Windows does (low word x, high word y).</summary>
    public static nint MakeLParam(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

    /// <summary>Synthetic click at a logical position (WM_LBUTTONDOWN + WM_LBUTTONUP).</summary>
    internal void SimulateClick(Point logical)
    {
        var lp = MakeLParam((int)MathF.Round(logical.X * ScaleFactor), (int)MathF.Round(logical.Y * ScaleFactor));
        SendMessage(WM.MOUSEMOVE, 0, lp);
        SendMessage(WM.LBUTTONDOWN, 0x1, lp);
        SendMessage(WM.LBUTTONUP, 0, lp);
    }

    /// <summary>Synthetic key press of a virtual key (WM_KEYDOWN, then the WM_CHAR TranslateMessage would produce, then WM_KEYUP).
    /// Modifier state comes from the real keyboard (GetKeyState) unless <see cref="SimulatedModifiers"/> is set.</summary>
    internal void SimulateVirtualKey(int vk, char? typedChar = null)
    {
        SendMessage(WM.KEYDOWN, (nuint)vk, 1);
        if (typedChar is { } c) SendMessage(WM.CHAR, c, 1);
        SendMessage(WM.KEYUP, (nuint)vk, unchecked((nint)0xC0000001));
    }

    /// <summary>Synthetic text input as WM_CHAR messages (UTF-16 units, surrogate pairs as two messages like the OS sends).</summary>
    internal void SimulateText(string text) { foreach (var c in text) SendMessage(WM.CHAR, c, 1); }

    /// <summary>Synthetic IME session driven through the same input-handler calls WM_IME_COMPOSITION makes (IMM32 itself
    /// cannot be driven without a real IME; this exercises our marked-text bridge, not the OS IME).</summary>
    internal void SimulateImeComposition(string composing, int cursor)
    {
        var h = _inputHandler;
        if (h is null || !h.AcceptsTextInput) return;
        h.ReplaceAndMarkTextInRange(null, composing, new Utf16Range(cursor, cursor));
        ImeUpdateCount++;
    }

    /// <summary>Commits <paramref name="text"/> as an IME result would (GCS_RESULTSTR): replaces the marked text, or inserts at the selection.
    /// For tests without a real IME.</summary>
    internal void SimulateImeCommit(string text)
    {
        var h = _inputHandler;
        if (h is null || !h.AcceptsTextInput) return;
        h.ReplaceTextInRange(null, text);
        ImeUpdateCount++;
    }
}
