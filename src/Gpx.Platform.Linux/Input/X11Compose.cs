// Lane L6 (IME5, Linux): dead keys and compose sequences without an input method, as upstream gpui_linux does on X11 with an
// xkbcommon compose state (x11/client.rs KeyPress/FocusOut/XinputButtonPress handling, platform.rs get_xkb_compose_state and
// keystroke_underlying_dead_key @7c643f45). Behaviour only, not its code:
// - one compose state per display connection, built from the Compose table of LC_CTYPE, else the "C" locale (xkbcommon also honours
//   XCOMPOSEFILE and ~/.XCompose); no table (or no libxkbcommon) = no compose, keys behave as before;
// - every non-modifier key press is fed to it: Composing shows the dead key (or the partial result) as marked text and the key types
//   nothing; Composed gives the key the composed text (and the composed keysym's name as key); Cancelled commits the marked text,
//   marks the new key if it is a dead key and starts a new sequence with it;
// - focus loss resets the state and deletes the marked text; a mouse press commits it.
// Keys an input method consumed never get here: the IM sees keys first and only passed-through keys reach this path, as upstream
// (whose XIM passthrough also lands in its KeyPress handler).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Gpx.Platform.Linux.Input;

/// <summary>Compose state after a key was fed (xkb_compose_status).</summary>
internal enum ComposeStatus { Nothing = 0, Composing = 1, Composed = 2, Cancelled = 3 }

/// <summary>A compose sequence engine (xkbcommon's compose state on Linux, a table-driven fake in the portable tests).</summary>
internal interface IComposeEngine : IDisposable
{
    void Feed(uint keysym);
    ComposeStatus Status { get; }
    /// <summary>The composed (or partial) text; null when empty.</summary>
    string? Utf8 { get; }
    /// <summary>The composed keysym; 0 when the result has none (several characters).</summary>
    uint Keysym { get; }
    void Reset();
    string? KeysymName(uint keysym);
}

/// <summary>What a key press does after compose: whether its key name/text are replaced (Composed) or suppressed (Composing).</summary>
internal readonly record struct ComposeOutcome(ComposeStatus Status, bool ReplacesKeyChar, string? KeyChar, string? KeyName, bool TextChanged);

/// <summary>Dead keys and compose sequences for one display connection (upstream: X11ClientState.compose_state + pre_edit_text).</summary>
internal sealed class X11Compose : IDisposable
{
    IComposeEngine? _engine;
    string? _preedit;

    public X11Compose(IComposeEngine? engine, string description) { _engine = engine; Description = description; }

    /// <summary>"xkbcommon compose (locale …)" or why there is none.</summary>
    public string Description { get; private set; }
    public string? KeysymName(uint keysym) => _engine?.KeysymName(keysym);

    /// <summary>Replaces the engine (tests feed a table of their own); the old one is disposed.</summary>
    internal void UseEngine(IComposeEngine? engine, string description)
    {
        _engine?.Dispose();
        _engine = engine; _preedit = null; Description = description;
    }

    /// <summary>Feeds a non-modifier key press. handler receives the marked text and commits (may be null: the state still advances).</summary>
    public ComposeOutcome Press(uint keysym, IPlatformInputHandler? handler)
    {
        if (_engine is not { } e) return default;
        e.Feed(keysym);
        var h = handler is { AcceptsTextInput: true } ? handler : null;
        switch (e.Status)
        {
            case ComposeStatus.Composed:
            {
                _preedit = null;
                uint sym = e.Keysym;
                return new ComposeOutcome(ComposeStatus.Composed, true, e.Utf8, sym != 0 ? e.KeysymName(sym) : null, false);
            }
            case ComposeStatus.Composing:
            {
                _preedit = e.Utf8 ?? DeadKeyText(keysym);
                h?.ReplaceAndMarkTextInRange(null, _preedit ?? "", null);
                return new ComposeOutcome(ComposeStatus.Composing, true, null, null, h is not null);
            }
            case ComposeStatus.Cancelled:
            {
                string? pending = _preedit;
                _preedit = null;
                bool changed = false;
                if (pending is not null && h is not null) { h.ReplaceTextInRange(null, pending); changed = true; }
                if (DeadKeyText(keysym) is { } dead)
                {
                    _preedit = dead;
                    if (h is not null) { h.ReplaceAndMarkTextInRange(null, dead, null); changed = true; }
                }
                e.Feed(keysym); // the cancelling key starts the next sequence
                return new ComposeOutcome(ComposeStatus.Cancelled, false, null, null, changed);
            }
            default:
                return default;
        }
    }

    // A real IM may become ready during a local sequence. It replaces the existing mark itself.
    public void Reset()
    {
        _preedit = null;
        _engine?.Reset();
    }

    /// <summary>Focus left the window: reset; marked compose text is deleted. True when the handler changed.</summary>
    public bool FocusOut(IPlatformInputHandler? handler)
    {
        _engine?.Reset();
        if (_preedit is null) return false;
        _preedit = null;
        if (handler is { AcceptsTextInput: true } h && h.MarkedTextRange() is { } marked) { h.ReplaceTextInRange(marked, ""); return true; }
        return false;
    }

    /// <summary>Mouse press: a pending dead key is committed as typed and the sequence ends. True when the handler changed.</summary>
    public bool MouseDown(IPlatformInputHandler? handler)
    {
        if (_preedit is not { } text) return false;
        _preedit = null;
        _engine?.Reset();
        if (handler is { AcceptsTextInput: true } h) { h.ReplaceTextInRange(null, text); return true; }
        return false;
    }

    /// <summary>The character a dead key stands for while it waits (spacing accent or combining mark); null for dead keys without one.
    /// The doubled combining marks match the preedit strings at the pin.</summary>
    public static string? DeadKeyText(uint keysym) => keysym switch
    {
        0xfe50 => "\u0060", // dead_grave
        0xfe51 => "\u00B4", // dead_acute
        0xfe52 => "\u005E", // dead_circumflex
        0xfe53 => "\u007E", // dead_tilde
        0xfe54 => "\u00AF", // dead_macron
        0xfe55 => "\u02D8", // dead_breve
        0xfe56 => "\u02D9", // dead_abovedot
        0xfe57 => "\u00A8", // dead_diaeresis
        0xfe58 => "\u02DA", // dead_abovering
        0xfe59 => "\u02DD", // dead_doubleacute
        0xfe5a => "\u02C7", // dead_caron
        0xfe5b => "\u00B8", // dead_cedilla
        0xfe5c => "\u02DB", // dead_ogonek
        0xfe5d => "\u0345", // dead_iota
        0xfe5e => "\u3099", // dead_voiced_sound
        0xfe5f => "\u309A", // dead_semivoiced_sound
        0xfe60 => "\u0323\u0323", // dead_belowdot
        0xfe61 => "\u0321", // dead_hook
        0xfe62 => "\u031B", // dead_horn
        0xfe63 => "\u0336\u0336", // dead_stroke
        0xfe64 => "\u0313\u0313", // dead_abovecomma (dead_psili)
        0xfe65 => "\u02BD", // dead_abovereversedcomma (dead_dasia)
        0xfe66 => "\u030F", // dead_doublegrave
        0xfe67 => "\u02F3", // dead_belowring
        0xfe68 => "\u0331", // dead_belowmacron
        0xfe69 => "\uA788", // dead_belowcircumflex
        0xfe6a => "\u0330", // dead_belowtilde
        0xfe6b => "\u032E", // dead_belowbreve
        0xfe6c => "\u0324", // dead_belowdiaeresis
        0xfe6d => "\u032F", // dead_invertedbreve
        0xfe6e => "\u0326", // dead_belowcomma
        0xfe8a => "\u0259", // dead_small_schwa
        0xfe8b => "\u018F", // dead_capital_schwa
        _ => null,           // dead_currency, dead_lowline, dead_*verticalline, dead_longsolidusoverlay, dead_a..dead_U, dead_greek, other keys
    };

    public void Dispose() { _engine?.Dispose(); _engine = null; _preedit = null; }
}

/// <summary>xkbcommon's compose state (libxkbcommon.so.0, loaded at runtime like the rest of the keyboard code).</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class XkbComposeEngine : IComposeEngine
{
    const string Lib = "libxkbcommon.so.0";
    nint _state;

    XkbComposeEngine(nint state) => _state = state;

    // A state retains the table and the table retains its context. Drop the caller's references
    // on every path, including a failed allocation or a missing optional entry point.
    static XkbComposeEngine? CreateState(nint table)
    {
        if (table == 0) return null;
        try
        {
            nint state = xkb_compose_state_new(table, 0);
            return state == 0 ? null : new XkbComposeEngine(state);
        }
        finally { xkb_compose_table_unref(table); }
    }

    public static XkbComposeEngine? FromLocale(out string description)
    {
        nint ctx = 0;
        try
        {
            ctx = xkb_context_new(0);
            if (ctx != 0)
            {
                foreach (var locale in new[] { Environment.GetEnvironmentVariable("LC_CTYPE"), "C" })
                {
                    if (string.IsNullOrEmpty(locale)) continue;
                    fixed (byte* name = Encoding.UTF8.GetBytes(locale + "\0"))
                    {
                        if (CreateState(xkb_compose_table_new_from_locale(ctx, name, 0)) is { } engine)
                        {
                            description = $"xkbcommon compose (locale {locale})";
                            return engine;
                        }
                    }
                }
            }
            description = "no usable xkbcommon compose table";
            return null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            description = e.Message;
            return null;
        }
        finally { if (ctx != 0) xkb_context_unref(ctx); }
    }

    /// <summary>A deterministic XCompose table, independent of the host locale or user's configuration.</summary>
    internal static XkbComposeEngine FromText(string composeText)
    {
        nint ctx = xkb_context_new(0);
        if (ctx == 0) throw new InvalidOperationException("xkb_context_new failed");
        try
        {
            var bytes = Encoding.UTF8.GetBytes(composeText);
            fixed (byte* buf = bytes)
            fixed (byte* locale = "C\0"u8)
                return CreateState(xkb_compose_table_new_from_buffer(ctx, buf, (nuint)bytes.Length, locale, 1, 0))
                    ?? throw new InvalidOperationException("xkbcommon rejected the compose table");
        }
        finally { xkb_context_unref(ctx); }
    }

    public void Feed(uint keysym) => xkb_compose_state_feed(_state, keysym);
    public ComposeStatus Status => (ComposeStatus)xkb_compose_state_get_status(_state);
    public string? Utf8
    {
        get
        {
            byte* buf = stackalloc byte[64];
            int n = xkb_compose_state_get_utf8(_state, buf, 64);
            if (n <= 0) return null;
            if (n < 64) return Encoding.UTF8.GetString(buf, n);
            var bytes = new byte[checked(n + 1)];
            fixed (byte* full = bytes) xkb_compose_state_get_utf8(_state, full, (nuint)bytes.Length);
            return Encoding.UTF8.GetString(bytes, 0, n);
        }
    }
    public uint Keysym => xkb_compose_state_get_one_sym(_state);
    public void Reset() => xkb_compose_state_reset(_state);
    public string? KeysymName(uint keysym)
    {
        byte* buf = stackalloc byte[64];
        int n = xkb_keysym_get_name(keysym, buf, 64);
        return n > 0 ? Encoding.UTF8.GetString(buf, Math.Min(n, 63)) : null;
    }

    public void Dispose()
    {
        if (_state != 0) { xkb_compose_state_unref(_state); _state = 0; }
    }

    [LibraryImport(Lib)] private static partial nint xkb_context_new(int flags);
    [LibraryImport(Lib)] private static partial void xkb_context_unref(nint ctx);
    [LibraryImport(Lib)] private static partial nint xkb_compose_table_new_from_locale(nint ctx, byte* locale, int flags);
    [LibraryImport(Lib)] private static partial nint xkb_compose_table_new_from_buffer(nint ctx, byte* buffer, nuint length, byte* locale, int format, int flags);
    [LibraryImport(Lib)] private static partial void xkb_compose_table_unref(nint table);
    [LibraryImport(Lib)] private static partial nint xkb_compose_state_new(nint table, int flags);
    [LibraryImport(Lib)] private static partial void xkb_compose_state_unref(nint state);
    [LibraryImport(Lib)] private static partial int xkb_compose_state_feed(nint state, uint keysym);
    [LibraryImport(Lib)] private static partial void xkb_compose_state_reset(nint state);
    [LibraryImport(Lib)] private static partial int xkb_compose_state_get_status(nint state);
    [LibraryImport(Lib)] private static partial int xkb_compose_state_get_utf8(nint state, byte* buffer, nuint size);
    [LibraryImport(Lib)] private static partial uint xkb_compose_state_get_one_sym(nint state);
    [LibraryImport(Lib)] private static partial int xkb_keysym_get_name(uint keysym, byte* buffer, nuint size);
}
