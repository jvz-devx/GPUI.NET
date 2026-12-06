using System.Runtime.Versioning;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Input;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandSeat : IDisposable
{
    readonly WaylandConnection _connection;
    readonly IWaylandInputHost _host;
    readonly WaylandKeyboard _keys = new();
    readonly WaylandRepeatTimer _timer = new();
    readonly WaylandPinchState _pinch;
    WaylandProxy? _gestureManager, _pinchDevice;
    uint _gestureName;
    readonly WaylandPointerAccumulator _scroll = new();
    readonly WaylandClicks _clicks = new();
    readonly Dictionary<uint, int> _pressed = [];
    WaylandRepeatSchedule _schedule = WaylandRepeatSchedule.Default;
    WaylandProxy? _seat, _pointer, _keyboard;
    WaylandTextInputDevice? _ime;
    WaylandCursor? _cursor;
    uint _seatName;
    nint _pointerFocus, _keyFocus;
    uint? _enterSerial;
    CursorStyle? _style = CursorStyle.Arrow;
    Point _position;
    bool _disposed;

    internal WaylandSeat(WaylandConnection connection, IWaylandInputHost host)
    {
        _connection = connection;
        _host = host;
        _pinch = new(host);
        connection.Globals.OnGlobalAdded += Added;
        connection.Globals.OnGlobalRemoved += Removed;
        try { BindSeat(); }
        catch { Dispose(); throw; }
    }

    internal WaylandProxy? SeatProxy => _seat;
    internal int RepeatTimerFd => _timer.Fd;
    internal string? KeyboardLayout => _keys.Layout;
    internal bool CapsLock => _keys.CapsLock;
    internal Modifiers Modifiers => _keys.Modifiers;
    internal Point PointerPosition => _position;
    internal nint PointerFocus => _pointerFocus;
    internal WaylandClipboard? Clipboard { get; private set; }
    internal WaylandClipboard? Primary { get; private set; }
    internal WaylandTextInput? TextInput => _ime?.State;
    IWaylandInputTarget? KeyboardTarget => _keyFocus == 0 ? null : _host.TryFindTarget(_keyFocus);
    IWaylandInputTarget? PointerTarget => _pointerFocus == 0 ? null : _host.TryFindTarget(_pointerFocus);

    void BindSeat()
    {
        if (_seat != null) return;
        var global = _connection.Globals.Globals.Values.FirstOrDefault(g => g.Interface == "wl_seat" && g.AdvertisedVersion >= 5);
        if (global.Interface == null) return;
        // Connect() has dispatched the original seat's capabilities. A fresh binding gets its own initial event.
        _seat = _connection.Globals.Bind(global.Name, WaylandInterfaces.WlSeat, global.AdvertisedVersion,
            WaylandGlobals.MaxSeatVersion, (_, op, a) => { if (op == WlSeatEvt.Capabilities) Capabilities((WlSeatCapability)a.UInt(0)); });
        _seatName = global.Name;
        Clipboard = new(_connection, _seat, false, _host);
        Primary = new(_connection, _seat, true, _host);
        if (_connection.Globals.TextInputManager is {} manager) _ime = new(manager, _seat, _connection.Serials, _host, _keys.ResetCompose);
    }

    void Added(WaylandGlobalAnnouncement g)
    {
        if (g.Interface == "wl_seat") { BindSeat(); return; }
        if (_seat == null) return;
        if (g.Interface == "zwp_pointer_gestures_v1") BindPinch();
        switch (g.Interface)
        {
            case "zwp_text_input_manager_v3" when _ime == null && _connection.Globals.TextInputManager is {} m:
                _ime = new(m, _seat, _connection.Serials, _host, _keys.ResetCompose); break;
            case "wl_data_device_manager":
                Clipboard?.Dispose(); Clipboard = new(_connection, _seat, false, _host); break;
            case "zwp_primary_selection_device_manager_v1":
                Primary?.Dispose(); Primary = new(_connection, _seat, true, _host); break;
        }
    }

    void Removed(WaylandGlobalAnnouncement g)
    {
        if (g.Name == _gestureName) ReleaseGestures();
        if (g.Name == _seatName) { ReleaseSeat(); BindSeat(); }
    }

    void Capabilities(WlSeatCapability caps)
    {
        if (_seat == null) return;
        if ((caps & WlSeatCapability.Pointer) == 0) ReleasePointer();
        else if (_pointer == null)
        {
            _pointer = _seat.MarshalNewObject(WlSeatOp.GetPointer, WaylandInterfaces.WlPointer, listener: PointerEvent);
            _cursor = new(_connection.Globals, _pointer);
            BindPinch();
        }
        if ((caps & WlSeatCapability.Keyboard) == 0) ReleaseKeyboard();
        else _keyboard ??= _seat.MarshalNewObject(WlSeatOp.GetKeyboard, WaylandInterfaces.WlKeyboard, listener: KeyboardEvent);
    }

    void BindPinch()
    {
        if (_pointer == null || _pinchDevice != null) return;
        if (_gestureManager == null)
        {
            var g = _connection.Globals.Globals.Values.FirstOrDefault(g => g.Interface == "zwp_pointer_gestures_v1");
            if (g.Interface == null) return;
            _gestureManager = _connection.Globals.Bind(g.Name, WaylandGesturesProtocol.Manager, g.AdvertisedVersion, 2);
            _gestureName = g.Name;
        }
        _pinchDevice = _gestureManager.MarshalNewObject(1, WaylandGesturesProtocol.Pinch,
            [WlArgument.FromNewId(), WlArgument.FromObject(_pointer.Handle)], listener: (_, op, a) =>
            {
                switch (op)
                {
                    case 0: _pinch.Begin(a.Object(2), _position, Modifiers); break;
                    case 1: _pinch.Update(a.FixedSingle(3), _position, Modifiers); break;
                    case 2: _pinch.End(_position, Modifiers); break;
                }
            });
    }

    void ReleaseGestures()
    {
        _pinch.End(_position, Modifiers);
        _pinchDevice?.MarshalDestroy(0); _pinchDevice = null;
        _gestureManager?.MarshalDestroyIfSupported(2, 2); _gestureManager = null;
        _gestureName = 0;
    }

    internal void SetCursorStyle(CursorStyle? style) { _style = style; ApplyCursor(); }
    internal bool ApplyCursor()
    {
        if (_enterSerial is uint serial && PointerTarget is {} target)
            return _cursor?.Apply(serial, target.IsBlockedByModal ? CursorStyle.Arrow : _style, target.ScaleFactor) == true;
        return false;
    }

    internal void OnRepeatTimerReady()
    {
        if (_timer.Read() && _timer.Code is uint code && KeyboardTarget is { IsBlockedByModal: false } target)
            _keys.Dispatch(target, code, true, true, TextInput?.IsComposing == true);
    }

    void KeyboardEvent(WaylandProxy _, uint op, WlEventArgs a)
    {
        switch (op)
        {
            case WlKeyboardEvt.Keymap:
                _timer.Stop();
                _keys.FocusOut(KeyboardTarget?.InputHandler);
                var oldLayout = _keys.Layout;
                _keys.Keymap(a.UInt(0), a.Fd(1), a.UInt(2));
                if (oldLayout != _keys.Layout) _host.OnKeyboardLayoutChanged();
                break;
            case WlKeyboardEvt.RepeatInfo:
                _schedule = new(a.Int(0), a.Int(1));
                if (_timer.Code is uint active) _timer.Arm(active, _schedule);
                break;
            case WlKeyboardEvt.Enter:
                if (_keyFocus != a.Object(1)) LoseKeyboardFocus();
                _keyFocus = a.Object(1);
                _clicks.FocusEntered(_keyFocus);
                if (KeyboardTarget is { IsBlockedByModal: false } focus) focus.SetKeyboardFocused(true);
                break;
            case WlKeyboardEvt.Leave:
                if (_keyFocus == a.Object(1)) LoseKeyboardFocus();
                break;
            case WlKeyboardEvt.Modifiers:
                var mods = Modifiers;
                var layout = _keys.Layout;
                _keys.Update(a.UInt(1), a.UInt(2), a.UInt(3), a.UInt(4));
                if (layout != _keys.Layout) _host.OnKeyboardLayoutChanged();
                if (Modifiers != mods && KeyboardTarget is { IsBlockedByModal: false } target)
                    target.DispatchInput(new ModifiersChangedEvent(Modifiers));
                break;
            case WlKeyboardEvt.Key:
                bool down = a.UInt(3) == 1;
                uint code = a.UInt(2) + 8;
                if (!down && _timer.Code == code) _timer.Stop();
                if (KeyboardTarget is not { IsBlockedByModal: false } keyTarget) return;
                if (down)
                {
                    _connection.Serials.Update(WaylandSerialKind.KeyPress, a.UInt(0), _keyFocus);
                    if (_keys.Repeats(code)) _timer.Arm(code, _schedule);
                }
                _keys.Dispatch(keyTarget, code, down, false, TextInput?.IsComposing == true);
                break;
        }
    }

    MouseButton? Pressed => _pressed.Count > 0 ? WaylandButtonMap.Map(_pressed.Keys.Last()) : null;

    void PointerEvent(WaylandProxy _, uint op, WlEventArgs a)
    {
        switch (op)
        {
            case WlPointerEvt.Enter:
                _pointerFocus = a.Object(1);
                _enterSerial = a.UInt(0);
                _connection.Serials.Update(WaylandSerialKind.MouseEnter, a.UInt(0), _pointerFocus);
                _position = new(a.FixedSingle(2), a.FixedSingle(3));
                _clicks.Enter(_pointerFocus);
                ApplyCursor();
                Move();
                break;
            case WlPointerEvt.Leave: if (_pointerFocus == a.Object(1)) LosePointerFocus(); break;
            case WlPointerEvt.Motion:
                _position = new(a.FixedSingle(1), a.FixedSingle(2));
                if (_keyFocus == _pointerFocus) _clicks.ClearFirst();
                Move();
                break;
            case WlPointerEvt.Button: Button(a.UInt(0), a.UInt(1), a.UInt(2), a.UInt(3) == 1); break;
            case WlPointerEvt.AxisSource: _scroll.Source = a.UInt(0); break;
            case WlPointerEvt.Axis: _scroll.AxisValue(a.UInt(1), a.FixedSingle(2)); break;
            case WlPointerEvt.AxisDiscrete: _scroll.Discrete(a.UInt(0), a.Int(1)); break;
            case WlPointerEvt.AxisValue120: _scroll.Value120(a.UInt(0), a.Int(1)); break;
            case WlPointerEvt.AxisStop: _scroll.Stopped = true; break;
            case WlPointerEvt.Frame:
                if (_scroll.Flush(_position, Modifiers) is {} scroll && PointerTarget is { IsBlockedByModal: false } target)
                    target.DispatchInput(scroll);
                break;
        }
    }

    void Move()
    {
        if (PointerTarget is { IsBlockedByModal: false } t) t.DispatchInput(new MouseMoveEvent(_position, Pressed, Modifiers));
    }

    void Button(uint serial, uint time, uint code, bool down)
    {
        if (WaylandButtonMap.Map(code) is not {} button || PointerTarget is not { IsBlockedByModal: false } target) return;
        if (down)
        {
            _connection.Serials.Update(WaylandSerialKind.MousePress, serial, _pointerFocus);
            var (count, first) = _clicks.Press(code, _position, time);
            _pressed[code] = count;
            TextInput?.ResetOnPointerPress();
            _keys.PointerPress(KeyboardTarget?.InputHandler);
            target.DispatchInput(new MouseDownEvent(button, _position, Modifiers, count, first));
        }
        else
        {
            _pressed.Remove(code, out var count);
            target.DispatchInput(new MouseUpEvent(button, _position, Modifiers, Math.Max(count, 1)));
        }
    }

    void LosePointerFocus()
    {
        var target = PointerTarget;
        var pressed = Pressed;
        _pointerFocus = 0;
        _enterSerial = null;
        _pressed.Clear();
        _scroll.Reset();
        if (target is { IsBlockedByModal: false }) target.DispatchInput(new MouseExitEvent(_position, pressed, Modifiers));
    }

    void LoseKeyboardFocus()
    {
        var target = KeyboardTarget;
        _keyFocus = 0;
        _clicks.ClearFirst();
        _timer.Stop();
        _keys.FocusOut(target?.InputHandler);
        target?.SetKeyboardFocused(false);
    }

    internal void ForgetSurface(nint handle)
    {
        if (_keyFocus == handle) LoseKeyboardFocus();
        if (_pointerFocus == handle) LosePointerFocus();
        TextInput?.Leave(handle);
        Clipboard?.ForgetSurface(handle);
    }

    void ReleasePointer()
    {
        _pinch.End(_position, Modifiers);
        _pinchDevice?.MarshalDestroy(0); _pinchDevice = null;
        LosePointerFocus();
        _cursor?.Dispose(); _cursor = null;
        _pointer?.MarshalDestroyIfSupported(WlPointerOp.Release, 3); _pointer = null;
    }

    void ReleaseKeyboard()
    {
        LoseKeyboardFocus();
        _keyboard?.MarshalDestroyIfSupported(WlKeyboardOp.Release, 3); _keyboard = null;
        _keys.Dispose();
        _schedule = WaylandRepeatSchedule.Default;
    }

    void ReleaseSeat()
    {
        ReleasePointer();
        ReleaseGestures();
        ReleaseKeyboard();
        _ime?.Dispose(); _ime = null;
        Primary?.Dispose(); Primary = null;
        Clipboard?.Dispose(); Clipboard = null;
        _seat?.MarshalDestroyIfSupported(WlSeatOp.Release, 5); _seat = null;
        _connection.Serials.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _connection.Globals.OnGlobalAdded -= Added;
        _connection.Globals.OnGlobalRemoved -= Removed;
        ReleaseSeat();
        _timer.Dispose();
    }
}
