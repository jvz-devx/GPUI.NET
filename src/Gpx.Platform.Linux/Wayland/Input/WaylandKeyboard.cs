using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux.Wayland.Input;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandKeyboard : IDisposable
{
    const string Lib = "libxkbcommon.so.0";
    nint _context, _map, _state;
    readonly X11Compose _compose = new(null, "no keymap");
    internal string? Layout { get; private set; }
    internal Modifiers Modifiers { get; private set; }
    internal bool CapsLock { get; private set; }

    internal void Keymap(uint format, int fd, uint length)
    {
        using var file = new SafeFileHandle(fd, ownsHandle: true);
        Clear();
        if (format != 1 || length is 0 or > 16 * 1024 * 1024) return;
        byte[] bytes = new byte[length + 1];
        for (int offset = 0; offset < length;)
        {
            int read = RandomAccess.Read(file, bytes.AsSpan(offset, (int)length - offset), offset);
            if (read == 0) return;
            offset += read;
        }
        _context = Xkb.xkb_context_new(1);
        if (_context == 0) return;
        fixed (byte* p = bytes) _map = xkb_keymap_new_from_string(_context, p, 1, 0);
        if (_map == 0) return;
        _state = Xkb.xkb_state_new(_map);
        if (_state == 0) return;
        _compose.UseEngine(XkbComposeEngine.FromLocale(out var description), description);
        Update(0, 0, 0, 0);
    }

    internal void Update(uint depressed, uint latched, uint locked, uint group)
    {
        if (_state == 0) return;
        Xkb.xkb_state_update_mask(_state, depressed, latched, locked, 0, 0, group);
        Modifiers = new(Active("Control"), Active("Mod1"), Active("Shift"), Active("Mod4"));
        CapsLock = Active("Lock");
        Layout = Utf8Z.Read(xkb_keymap_layout_get_name(_map, xkb_state_serialize_layout(_state, 1u << 7)));
    }

    bool Active(string name) => xkb_state_mod_name_is_active(_state, name, 1u << 3) > 0;
    internal bool Repeats(uint code) => _map != 0 && xkb_keymap_key_repeats(_map, code) != 0;

    internal void Dispatch(IWaylandInputTarget target, uint code, bool down, bool held, bool imeComposing)
    {
        if (_state == 0 || target.IsBlockedByModal) return;
        uint sym = Xkb.xkb_state_key_get_one_sym(_state, code);
        if (X11InputMapping.ModifierOf(sym) != null) return;
        uint* syms;
        uint layout = xkb_state_key_get_layout(_state, code);
        uint baseSym = Xkb.xkb_keymap_key_get_syms_by_level(_map, code, layout, 0, &syms) > 0 ? syms[0] : 0;
        var name = X11InputMapping.KeyName(sym, baseSym, Xkb.xkb_keysym_to_utf32(baseSym));
        uint scalar = Xkb.xkb_state_key_get_utf32(_state, code);
        string? typed = scalar != 0 && Rune.TryCreate((int)scalar, out var rune) ? rune.ToString() : null;
        if (down && !imeComposing)
        {
            var composed = _compose.Press(sym, target.InputHandler);
            if (composed.ReplacesKeyChar) typed = composed.KeyChar;
            name = composed.KeyName ?? name;
        }
        typed = X11InputMapping.KeyChar(typed, Modifiers);
        name ??= _compose.KeysymName(sym) ?? typed?.ToLowerInvariant();
        if (name == null) return;
        var key = new Keystroke(Modifiers, name, down ? typed : null);
        var handler = target.InputHandler;
        var result = target.DispatchInput(down ? new KeyDownEvent(key, held) : new KeyUpEvent(key));
        if (down && result.Propagate && !result.DefaultPrevented && !imeComposing && typed != null
            && handler is { AcceptsTextInput: true } && handler == target.InputHandler && !target.IsBlockedByModal)
            handler.ReplaceTextInRange(null, typed);
    }

    internal void ResetCompose() => _compose.Reset();
    internal void PointerPress(IPlatformInputHandler? handler) => _compose.MouseDown(handler);
    internal void FocusOut(IPlatformInputHandler? handler) { _compose.FocusOut(handler); Modifiers = default; }

    void Clear()
    {
        _compose.UseEngine(null, "no keymap");
        if (_state != 0) Xkb.xkb_state_unref(_state);
        if (_map != 0) Xkb.xkb_keymap_unref(_map);
        if (_context != 0) Xkb.xkb_context_unref(_context);
        _context = _map = _state = 0;
        Layout = null;
        Modifiers = default;
        CapsLock = false;
    }

    public void Dispose() => Clear();

    [LibraryImport(Lib)] private static partial nint xkb_keymap_new_from_string(nint context, byte* text, int format, int flags);
    [LibraryImport(Lib)] private static partial int xkb_keymap_key_repeats(nint map, uint key);
    [LibraryImport(Lib)] private static partial uint xkb_state_key_get_layout(nint state, uint code);
    [LibraryImport(Lib)] private static partial uint xkb_state_serialize_layout(nint state, uint component);
    [LibraryImport(Lib)] private static partial byte* xkb_keymap_layout_get_name(nint map, uint layout);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial int xkb_state_mod_name_is_active(nint state, string name, uint components);
}

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandRepeatTimer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct TimerSpec { public long IntervalSeconds, IntervalNs, DelaySeconds, DelayNs; }

    internal int Fd { get; private set; } = timerfd_create(1, LibC.EFD_CLOEXEC | LibC.EFD_NONBLOCK);
    internal uint? Code { get; private set; }

    internal void Arm(uint code, WaylandRepeatSchedule schedule)
    {
        if (schedule.Rate <= 0) { Stop(); return; }
        TimerSpec spec = new()
        {
            IntervalSeconds = schedule.IntervalNs / 1_000_000_000, IntervalNs = schedule.IntervalNs % 1_000_000_000,
            DelaySeconds = schedule.InitialNs / 1_000_000_000, DelayNs = schedule.InitialNs % 1_000_000_000
        };
        Code = Fd >= 0 && timerfd_settime(Fd, 0, &spec, null) == 0 ? code : null;
    }

    internal void Stop()
    {
        Code = null;
        TimerSpec off = default;
        if (Fd >= 0) timerfd_settime(Fd, 0, &off, null);
    }

    internal bool Read()
    {
        ulong count;
        return Fd >= 0 && LibC.read(Fd, &count, sizeof(ulong)) == sizeof(ulong) && count > 0;
    }

    public void Dispose() { if (Fd >= 0) LibC.close(Fd); Fd = -1; Code = null; }
    [LibraryImport("libc.so.6")] private static partial int timerfd_create(int clock, int flags);
    [LibraryImport("libc.so.6")] private static partial int timerfd_settime(int fd, int flags, TimerSpec* value, TimerSpec* old);
}
