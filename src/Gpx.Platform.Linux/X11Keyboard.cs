// Keyboard translation for X11 (agent L): xkbcommon + xkbcommon-x11 read the server's keymap (behavior mirrors gpui_linux, which
// also uses xkbcommon on X11 and Wayland); falls back to Xlib's XLookupString/XkbKeycodeToKeysym when xkbcommon-x11 is missing.
// Typed text comes from the keymap; input methods (XIM/IBus) are lane L3's Input/Ime. Dead keys and compose sequences without an input
// method go through Compose (lane L6, Input/X11Compose.cs: xkbcommon compose, as upstream).
using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11Keyboard : IDisposable
{
    readonly nint _display;
    nint _ctx, _keymap, _state;
    /// <summary>"xkbcommon-x11 &lt;layout source&gt;" or "xlib (XLookupString)" — reported in diagnostics.</summary>
    public string Backend { get; private set; } = "xlib (XLookupString)";
    public string? XkbError { get; private set; }

    public X11Keyboard(nint display)
    {
        _display = display;
        Compose = new X11Compose(XkbComposeEngine.FromLocale(out var composeWhy), composeWhy); // lane L6 (IME5): dead keys / compose
        try
        {
            nint conn = X11Xcb.XGetXCBConnection(display);
            ushort maj, min; byte ev, err;
            if (conn == 0) { XkbError = "XGetXCBConnection returned null"; return; }
            if (Xkb.xkb_x11_setup_xkb_extension(conn, 1, 0, 0, &maj, &min, &ev, &err) == 0) { XkbError = "XKB extension not available"; return; }
            int device = Xkb.xkb_x11_get_core_keyboard_device_id(conn);
            _ctx = Xkb.xkb_context_new(0);
            _keymap = Xkb.xkb_x11_keymap_new_from_device(_ctx, conn, device, 0);
            if (_keymap == 0) { XkbError = "xkb_x11_keymap_new_from_device failed"; return; }
            _state = Xkb.xkb_state_new(_keymap);
            Backend = $"xkbcommon-x11 (XKB {maj}.{min}, core keyboard device {device})";
        }
        catch (DllNotFoundException e) { XkbError = e.Message; }
        catch (EntryPointNotFoundException e) { XkbError = e.Message; }
    }

    public bool UsesXkb => _state != 0;
    /// <summary>Dead keys and compose sequences (lane L6); disabled when no Compose table or libxkbcommon is available.</summary>
    public X11Compose Compose { get; }

    /// <summary>Translates a key event: (keysym, key name, typed text). state is the X event state (modifiers + layout group).</summary>
    public (uint Keysym, string? Key, string? Typed) Translate(ref XEvent ev)
    {
        uint keycode = ev.U32(XOff.Key_keycode), state = ev.U32(XOff.Key_state);
        if (_state != 0)
        {
            uint mods = state & 0xff, group = (state >> 13) & 3;
            Xkb.xkb_state_update_mask(_state, mods, 0, 0, 0, 0, group);
            uint sym = Xkb.xkb_state_key_get_one_sym(_state, keycode);
            byte* buf = stackalloc byte[64];
            int n = Xkb.xkb_state_key_get_utf8(_state, keycode, buf, 64);
            string? typed = n > 0 ? Encoding.UTF8.GetString(buf, Math.Min(n, 63)) : null;
            uint* syms; uint level0 = 0;
            if (Xkb.xkb_keymap_key_get_syms_by_level(_keymap, keycode, group, 0, &syms) > 0) level0 = syms[0];
            uint level0Char = level0 != 0 ? Xkb.xkb_keysym_to_utf32(level0) : 0;
            return (sym, X11InputMapping.KeyName(sym, level0, level0Char), typed);
        }
        else
        {
            byte* buf = stackalloc byte[64];
            nuint sym;
            int n = X.XLookupString(Unsafe.AsPointer(ref ev), buf, 63, &sym, null);
            string? typed = n > 0 ? Encoding.Latin1.GetString(buf, n) : null;
            uint level0 = (uint)X.XkbKeycodeToKeysym(_display, (byte)keycode, (int)((state >> 13) & 3), 0);
            return ((uint)sym, X11InputMapping.KeyName((uint)sym, level0, level0 is >= 0x20 and <= 0xff ? level0 : 0), typed);
        }
    }

    public void Dispose()
    {
        Compose.Dispose();
        if (_state != 0) { Xkb.xkb_state_unref(_state); _state = 0; }
        if (_keymap != 0) { Xkb.xkb_keymap_unref(_keymap); _keymap = 0; }
        if (_ctx != 0) { Xkb.xkb_context_unref(_ctx); _ctx = 0; }
    }
}

file static class Unsafe
{
    public static unsafe void* AsPointer(ref XEvent ev) => System.Runtime.CompilerServices.Unsafe.AsPointer(ref ev);
}
