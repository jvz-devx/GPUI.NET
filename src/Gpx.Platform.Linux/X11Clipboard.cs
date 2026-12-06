// CLIPBOARD selection for X11 (agent L). Behavior mirrors gpui_linux/src/linux/x11/clipboard.rs at the level of observable
// semantics (own the CLIPBOARD selection with a hidden window, answer TARGETS / UTF8_STRING / STRING / TEXT requests, read other
// owners via ConvertSelection into a property on our window) — implementation is original and plain-text only. The same owner
// window serves the PRIMARY selection (lane L1; upstream read_from_primary / write_to_primary). Not supported yet: INCR transfers
// (large clipboards), images, and clipboard-manager handover at exit.
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11Clipboard : IDisposable
{
    readonly LinuxPlatform _p;
    readonly Dictionary<nint, string> _owned = new(); // selection atom → text we own
    public nint Window { get; private set; }
    /// <summary>Requests answered for other clients (diagnostics/tests).</summary>
    public int RequestsServed { get; private set; }
    public string? LastReadNote { get; private set; }

    public X11Clipboard(LinuxPlatform p)
    {
        _p = p;
        byte* attrs = stackalloc byte[XOff.XSetWindowAttributes_size];
        new Span<byte>(attrs, XOff.XSetWindowAttributes_size).Clear();
        *(nint*)(attrs + XOff.SWA_event_mask) = (nint)X.PropertyChangeMask;
        Window = X.XCreateWindow(p.Display, p.Root, -10, -10, 1, 1, 0, 0, X.InputOutput, 0, (nuint)X.CWEventMask, attrs);
    }

    /// <summary>Owns the CLIPBOARD selection with text.</summary>
    public void Write(string text) => Write(_p.Atoms.CLIPBOARD, text);

    /// <summary>Owns selection (CLIPBOARD or PRIMARY) with text.</summary>
    public void Write(nint selection, string text)
    {
        _owned[selection] = text;
        X.XSetSelectionOwner(_p.Display, selection, Window, X.CurrentTime);
        X.XFlush(_p.Display);
        if (X.XGetSelectionOwner(_p.Display, selection) != Window) _owned.Remove(selection);
    }

    /// <summary>Text we currently own for selection (null when another client owns it).</summary>
    public string? Owned(nint selection) => _owned.GetValueOrDefault(selection);

    /// <summary>Reads the CLIPBOARD as text. pump runs while waiting for the owner's answer (tests that own the selection from a
    /// second connection in the same thread pass that connection's PumpEvents).</summary>
    public string? Read(Action? pump, int timeoutMs = 1000) => Read(_p.Atoms.CLIPBOARD, pump, timeoutMs);

    /// <summary>Reads selection (CLIPBOARD or PRIMARY) as UTF-8 text; see <see cref="Read(Action?, int)"/>.</summary>
    public string? Read(nint selection, Action? pump, int timeoutMs = 1000)
    {
        var d = _p.Display; var a = _p.Atoms;
        nint owner = X.XGetSelectionOwner(d, selection);
        if (owner == 0) { LastReadNote = "no owner"; return null; }
        if (owner == Window) { LastReadNote = "own selection"; return _owned.GetValueOrDefault(selection); }
        X.XDeleteProperty(d, Window, a.GPX_SELECTION);
        X.XConvertSelection(d, selection, a.UTF8_STRING, a.GPX_SELECTION, Window, X.CurrentTime);
        X.XFlush(d);
        var sw = Stopwatch.StartNew();
        XEvent ev;
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (X.XCheckTypedWindowEvent(d, Window, X.SelectionNotify, &ev) != 0)
            {
                if (ev.Ptr(XOff.Sel_property) == 0) { LastReadNote = "owner refused UTF8_STRING"; return null; }
                return ReadProperty();
            }
            if (pump is not null) pump(); else Thread.Sleep(2);
        }
        LastReadNote = $"timeout after {timeoutMs} ms";
        return null;
    }

    string? ReadProperty()
    {
        var d = _p.Display;
        nint type; int format; nuint n, after; byte* data = null;
        if (X.XGetWindowProperty(d, Window, _p.Atoms.GPX_SELECTION, 0, 1 << 24, 1, X.AnyPropertyType, &type, &format, &n, &after, &data) != 0 || data == null)
        { LastReadNote = "XGetWindowProperty failed"; return null; }
        try
        {
            if (type == _p.Atoms.INCR) { LastReadNote = "INCR transfer (large clipboard) is not supported"; return null; }
            if (format != 8) { LastReadNote = "unexpected format " + format; return null; }
            LastReadNote = "converted";
            return type == X.XA_STRING ? Encoding.Latin1.GetString(data, (int)n) : Encoding.UTF8.GetString(data, (int)n);
        }
        finally { X.XFree(data); }
    }

    public void Handle(ref XEvent ev)
    {
        var a = _p.Atoms;
        if (ev.Type == X.SelectionClear) { _owned.Remove(ev.Ptr(XOff.Sel_selection)); return; }
        if (ev.Type != X.SelectionRequest) return;
        var d = _p.Display;
        nint requestor = ev.Ptr(XOff.SelReq_requestor), selection = ev.Ptr(XOff.SelReq_selection), target = ev.Ptr(XOff.SelReq_target);
        nint property = ev.Ptr(XOff.SelReq_property), time = ev.Ptr(XOff.SelReq_time);
        if (property == 0) property = target; // obsolete clients (ICCCM 2.2)
        bool ok = false;
        if (_owned.TryGetValue(selection, out var text))
        {
            if (target == a.TARGETS)
            {
                nint* atoms = stackalloc nint[4] { a.TARGETS, a.UTF8_STRING, X.XA_STRING, a.TEXT }; // format 32 = C longs
                X.XChangeProperty(d, requestor, property, X.XA_ATOM, 32, X.PropModeReplace, (byte*)atoms, 4);
                ok = true;
            }
            else if (target == a.UTF8_STRING || target == a.TEXT || target == X.XA_STRING)
            {
                var bytes = target == X.XA_STRING ? Encoding.Latin1.GetBytes(text) : Encoding.UTF8.GetBytes(text);
                fixed (byte* b = bytes)
                    X.XChangeProperty(d, requestor, property, target == X.XA_STRING ? X.XA_STRING : a.UTF8_STRING, 8, X.PropModeReplace, b, bytes.Length);
                ok = true;
            }
        }
        XEvent reply = default;
        reply.SetI32(XOff.Any_type, X.SelectionNotify);
        reply.SetPtr(XOff.Any_display, d);
        reply.SetPtr(XOff.Sel_requestor, requestor);
        reply.SetPtr(XOff.Sel_selection, selection);
        reply.SetPtr(XOff.Sel_target, target);
        reply.SetPtr(XOff.Sel_property, ok ? property : 0);
        reply.SetPtr(XOff.Sel_time, time);
        X.XSendEvent(d, requestor, 0, 0, &reply);
        X.XFlush(d);
        RequestsServed++;
    }

    public void Dispose()
    {
        if (Window != 0) { X.XDestroyWindow(_p.Display, Window); Window = 0; }
    }
}
