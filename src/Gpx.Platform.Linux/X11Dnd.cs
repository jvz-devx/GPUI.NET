// XDND drag and drop (agent L2), protocol version 5 (freedesktop XDND spec). Target side mirrors gpui_linux x11/client.rs + window.rs:
// every window is XdndAware; XdndEnter picks text/uri-list, XdndPosition converts XdndSelection into a window property once and
// answers XdndStatus, the data arrives as file paths (FileDropEvent Entered), further positions are Pending, XdndDrop gives Submit +
// XdndFinished, XdndLeave gives Exited — not its code. Upstream has no X11 drag SOURCE; X11DragSource here is a Gpx addition so two
// windows (or two X clients) can drag files to each other and so the target can be tested without a desktop. The events are the core's
// FileDropEvent/ExternalPaths (src/Gpx/Platform/Input.cs, agent C 00:58): Entered carries the paths, the core turns the drag into an
// in-app drag of ExternalPaths (OnDrop/DragOver).
using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class XdndAtoms
{
    public readonly nint XdndAware, XdndEnter, XdndPosition, XdndStatus, XdndLeave, XdndDrop, XdndFinished, XdndSelection, XdndTypeList,
        XdndActionCopy, TextUriList, XDND_DATA;
    public XdndAtoms(nint d)
    {
        XdndAware = X.Atom(d, "XdndAware"); XdndEnter = X.Atom(d, "XdndEnter"); XdndPosition = X.Atom(d, "XdndPosition"); XdndStatus = X.Atom(d, "XdndStatus");
        XdndLeave = X.Atom(d, "XdndLeave"); XdndDrop = X.Atom(d, "XdndDrop"); XdndFinished = X.Atom(d, "XdndFinished"); XdndSelection = X.Atom(d, "XdndSelection");
        XdndTypeList = X.Atom(d, "XdndTypeList"); XdndActionCopy = X.Atom(d, "XdndActionCopy"); TextUriList = X.Atom(d, "text/uri-list"); XDND_DATA = X.Atom(d, "XDND_DATA");
    }
    public bool IsXdnd(nint type) => type == XdndEnter || type == XdndPosition || type == XdndStatus || type == XdndLeave || type == XdndDrop || type == XdndFinished;
}

/// <summary>text/uri-list helpers (RFC 2483): CRLF-separated URIs, '#' comment lines; only file: URIs become paths.</summary>
public static class UriList
{
    /// <summary>Local paths of the file: URIs in a text/uri-list (percent-decoded; other schemes are skipped).</summary>
    public static List<string> ParsePaths(string uriList)
    {
        var paths = new List<string>();
        foreach (var raw in uriList.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (!line.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) continue;
            var rest = line[5..];
            if (rest.StartsWith("//")) { int slash = rest.IndexOf('/', 2); rest = slash < 0 ? "/" : rest[slash..]; } // drop the host part
            paths.Add(Uri.UnescapeDataString(rest));
        }
        return paths;
    }
    /// <summary>file:// URIs (percent-encoded, CRLF-terminated) for absolute paths.</summary>
    public static string Build(IEnumerable<string> paths)
    {
        var sb = new StringBuilder();
        foreach (var p in paths)
        {
            sb.Append("file://");
            foreach (var b in Encoding.UTF8.GetBytes(p))
            {
                char c = (char)b;
                if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.' or '~')) sb.Append(c);
                else sb.Append('%').Append(b.ToString("X2"));
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }
}

/// <summary>Receiving side of XDND for one window.</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11DropTarget(X11Window window)
{
    nint _source, _type;
    bool _requested, _retrieved, _entered, _dropPending;
    Point _pos;
    IReadOnlyList<string> _paths = [];
    public int Version { get; private set; }
    public string? LastError { get; private set; }

    LinuxPlatform P => window.Platform;
    XdndAtoms A => window.Platform.Dnd;

    void Reset() { _source = 0; _type = 0; _requested = _retrieved = _entered = _dropPending = false; _paths = []; }

    public void HandleClientMessage(ref XEvent ev, nint type)
    {
        nint d0 = ev.Ptr(XOff.Client_data), d1 = ev.Ptr(XOff.Client_data + 8), d2 = ev.Ptr(XOff.Client_data + 16), d3 = ev.Ptr(XOff.Client_data + 24);
        if (type == A.XdndEnter)
        {
            Reset();
            _source = d0;
            Version = (int)((long)d1 >> 24);
            if (((long)d1 & 1) == 0) { foreach (var t in new[] { d2, d3, ev.Ptr(XOff.Client_data + 32) }) if (t == A.TextUriList) _type = t; }
            else foreach (var t in ReadAtoms(_source, A.XdndTypeList)) if (t == A.TextUriList) _type = t;
            window.CountEvent("xdnd-enter");
        }
        else if (type == A.XdndPosition)
        {
            if (d0 != _source) return;
            long xy = d2;
            int rx = (int)((xy >> 16) & 0xFFFF), ry = (int)(xy & 0xFFFF);
            int wx, wy; nint child;
            X.XTranslateCoordinates(P.Display, P.Root, window.XWindow, rx, ry, &wx, &wy, &child);
            _pos = new Point(wx / window.ScaleFactor, wy / window.ScaleFactor);
            bool accept = _type != 0;
            if (accept && !_requested)
            {
                _requested = true;
                X.XConvertSelection(P.Display, A.XdndSelection, _type, A.XDND_DATA, window.XWindow, d3 /* timestamp from the source */);
            }
            Send(_source, A.XdndStatus, window.XWindow, accept ? 1 : 0, 0, 0, accept ? A.XdndActionCopy : 0);
            window.CountEvent("xdnd-position");
            if (_entered) window.SendInput(new FileDropEvent(FileDropPhase.Pending, _pos));
        }
        else if (type == A.XdndLeave)
        {
            if (d0 != _source) return;
            window.CountEvent("xdnd-leave");
            if (_entered) window.SendInput(new FileDropEvent(FileDropPhase.Exited, _pos));
            Reset();
        }
        else if (type == A.XdndDrop)
        {
            if (d0 != _source) return;
            window.CountEvent("xdnd-drop");
            if (_retrieved) Finish();
            else if (_requested) _dropPending = true; // the data is still on its way; finish when SelectionNotify arrives
            else { Send(_source, A.XdndFinished, window.XWindow, 0, 0, 0, 0); Reset(); }
        }
    }

    void Finish()
    {
        bool ok = _entered && _paths.Count > 0;
        if (ok) window.SendInput(new FileDropEvent(FileDropPhase.Submit, _pos));
        Send(_source, A.XdndFinished, window.XWindow, ok ? 1 : 0, ok ? A.XdndActionCopy : 0, 0, 0);
        Reset();
    }

    public void HandleSelectionNotify(ref XEvent ev)
    {
        if (ev.Ptr(XOff.Sel_selection) != A.XdndSelection) return;
        _retrieved = true;
        nint prop = ev.Ptr(XOff.Sel_property);
        if (prop == 0) { LastError = "source refused the conversion"; if (_dropPending) Finish(); return; }
        nint actual; int fmt; nuint n, after; byte* data = null;
        X.XGetWindowProperty(P.Display, window.XWindow, prop, 0, 1 << 20, 1, X.AnyPropertyType, &actual, &fmt, &n, &after, &data);
        string text = data != null && fmt == 8 ? Encoding.UTF8.GetString(data, (int)n) : "";
        if (data != null) X.XFree(data);
        _paths = UriList.ParsePaths(text);
        _entered = true;
        window.CountEvent("xdnd-data");
        window.SendInput(new FileDropEvent(FileDropPhase.Entered, _pos, new ExternalPaths(_paths)));
        if (_dropPending) Finish();
    }

    List<nint> ReadAtoms(nint win, nint prop)
    {
        var list = new List<nint>();
        nint actual; int fmt; nuint n, after; byte* data = null;
        if (X.XGetWindowProperty(P.Display, win, prop, 0, 64, 0, X.XA_ATOM, &actual, &fmt, &n, &after, &data) == 0 && data != null)
        {
            for (nuint i = 0; i < n; i++) list.Add(((nint*)data)[i]); // format-32 data is an array of longs
        }
        if (data != null) X.XFree(data);
        return list;
    }

    void Send(nint to, nint type, nint d0, nint d1, nint d2, nint d3, nint d4) => X11DragSource.SendClientMessage(P.Display, to, type, d0, d1, d2, d3, d4);
}

/// <summary>Sending side of XDND (Gpx addition, see the file header): offers file paths as text/uri-list from an owner window,
/// tracks the XdndAware window under a root position and drives Enter/Position/Leave/Drop. Positions come from the caller
/// (<see cref="MoveToRoot"/>) or from the real pointer (<see cref="FollowPointer"/>). Pump the owner's platform to receive replies.</summary>
[SupportedOSPlatform("linux")]
public sealed unsafe class X11DragSource : IDisposable
{
    readonly X11Window _owner;
    readonly byte[] _uriList;
    bool _disposed;

    /// <summary>Starts offering paths: the owner window becomes the XdndSelection owner.</summary>
    public X11DragSource(X11Window owner, IReadOnlyList<string> paths)
    {
        _owner = owner;
        Paths = paths;
        _uriList = Encoding.UTF8.GetBytes(UriList.Build(paths));
        var p = owner.Platform;
        X.XSetSelectionOwner(p.Display, p.Dnd.XdndSelection, owner.XWindow, X.CurrentTime);
        p.DragSources[owner.XWindow] = this;
        X.XFlush(p.Display);
    }

    /// <summary>The file paths offered (sent to the target as a text/uri-list of file:// URIs).</summary>
    public IReadOnlyList<string> Paths { get; }
    /// <summary>The XdndAware window currently under the drag (0 = none).</summary>
    public nint Target { get; private set; }
    /// <summary>XDND version the target announced in XdndAware.</summary>
    public int TargetVersion { get; private set; }
    /// <summary>The target's last XdndStatus accepted the drop.</summary>
    public bool Accepted { get; private set; }
    /// <summary>XdndStatus messages received from targets so far.</summary>
    public int StatusCount { get; private set; }
    /// <summary>Times a target asked for the XdndSelection data (SelectionRequest), i.e. read the dropped paths.</summary>
    public int SelectionRequests { get; private set; }
    /// <summary>XdndFinished arrived (and whether the target reported success).</summary>
    public bool Finished { get; private set; }
    /// <summary>The target's XdndFinished reported that it accepted the drop (bit 0 of data.l[1]).</summary>
    public bool FinishedAccepted { get; private set; }

    LinuxPlatform P => _owner.Platform;

    /// <summary>Moves the drag to a root-window position (device px): Leave/Enter on target change, then Position.</summary>
    public void MoveToRoot(int rootX, int rootY)
    {
        var (t, ver) = FindTarget(rootX, rootY);
        var a = P.Dnd;
        if (t != Target)
        {
            if (Target != 0) SendClientMessage(P.Display, Target, a.XdndLeave, _owner.XWindow, 0, 0, 0, 0);
            Target = t; TargetVersion = ver; Accepted = false;
            if (t != 0) SendClientMessage(P.Display, t, a.XdndEnter, _owner.XWindow, (nint)((long)Math.Min(5, ver) << 24), a.TextUriList, 0, 0);
        }
        if (t != 0) SendClientMessage(P.Display, t, a.XdndPosition, _owner.XWindow, 0, (nint)(((long)rootX << 16) | (uint)(rootY & 0xFFFF)), X.CurrentTime, a.XdndActionCopy);
        X.XFlush(P.Display);
    }

    /// <summary>Reads the real pointer position (XQueryPointer) and moves the drag there.</summary>
    public void FollowPointer()
    {
        nint root, child; int rx, ry, wx, wy; uint mask;
        X.XQueryPointer(P.Display, P.Root, &root, &child, &rx, &ry, &wx, &wy, &mask);
        MoveToRoot(rx, ry);
    }

    /// <summary>Drops on the current target if it accepted; otherwise leaves it. Returns whether XdndDrop was sent.</summary>
    public bool Drop()
    {
        if (Target == 0) return false;
        if (!Accepted) { Cancel(); return false; }
        SendClientMessage(P.Display, Target, P.Dnd.XdndDrop, _owner.XWindow, 0, X.CurrentTime, 0, 0);
        X.XFlush(P.Display);
        return true;
    }

    /// <summary>Sends XdndLeave to the current target.</summary>
    public void Cancel()
    {
        if (Target != 0) SendClientMessage(P.Display, Target, P.Dnd.XdndLeave, _owner.XWindow, 0, 0, 0, 0);
        Target = 0; Accepted = false;
        X.XFlush(P.Display);
    }

    /// <summary>Topmost XdndAware window at the root position, descending through children (no window manager frames on Xvfb).</summary>
    (nint Window, int Version) FindTarget(int rx, int ry)
    {
        nint parent = P.Root;
        for (int depth = 0; depth < 8; depth++)
        {
            int dx, dy; nint child;
            if (X.XTranslateCoordinates(P.Display, P.Root, parent, rx, ry, &dx, &dy, &child) == 0 || child == 0) break;
            nint actual; int fmt; nuint n, after; byte* data = null;
            X.XGetWindowProperty(P.Display, child, P.Dnd.XdndAware, 0, 1, 0, X.XA_ATOM, &actual, &fmt, &n, &after, &data);
            int ver = data != null && n > 0 ? (int)*(nint*)data : -1;
            if (data != null) X.XFree(data);
            if (ver >= 3) return (child, ver);
            parent = child;
        }
        return (0, 0);
    }

    internal void HandleClientMessage(ref XEvent ev, nint type)
    {
        if (type == P.Dnd.XdndStatus && ev.Ptr(XOff.Client_data) == Target)
        {
            StatusCount++;
            Accepted = ((long)ev.Ptr(XOff.Client_data + 8) & 1) != 0;
        }
        else if (type == P.Dnd.XdndFinished)
        {
            Finished = true;
            FinishedAccepted = ((long)ev.Ptr(XOff.Client_data + 8) & 1) != 0;
            Target = 0;
        }
    }

    /// <summary>Answers a conversion of XdndSelection: text/uri-list (or TARGETS) into the requestor's property.</summary>
    internal void HandleSelectionRequest(ref XEvent ev)
    {
        SelectionRequests++;
        nint requestor = ev.Ptr(XOff.SelReq_requestor), target = ev.Ptr(XOff.SelReq_target), prop = ev.Ptr(XOff.SelReq_property);
        if (prop == 0) prop = target;
        if (target == P.Dnd.TextUriList)
            fixed (byte* b = _uriList) X.XChangeProperty(P.Display, requestor, prop, P.Dnd.TextUriList, 8, X.PropModeReplace, b, _uriList.Length);
        else if (target == P.Atoms.TARGETS)
        {
            var list = stackalloc nint[2] { P.Atoms.TARGETS, P.Dnd.TextUriList };
            X.XChangeProperty(P.Display, requestor, prop, X.XA_ATOM, 32, X.PropModeReplace, (byte*)list, 2);
        }
        else prop = 0;
        XEvent n = default;
        n.SetI32(XOff.Any_type, X.SelectionNotify);
        n.SetPtr(XOff.Sel_requestor, requestor); n.SetPtr(XOff.Sel_selection, ev.Ptr(XOff.SelReq_selection));
        n.SetPtr(XOff.Sel_target, target); n.SetPtr(XOff.Sel_property, prop); n.SetPtr(XOff.Sel_time, ev.Ptr(XOff.SelReq_time));
        X.XSendEvent(P.Display, requestor, 0, 0, &n);
        X.XFlush(P.Display);
    }

    internal static void SendClientMessage(nint display, nint to, nint type, nint d0, nint d1, nint d2, nint d3, nint d4)
    {
        XEvent ev = default;
        ev.SetI32(XOff.Any_type, X.ClientMessage);
        ev.SetPtr(XOff.Any_window, to);
        ev.SetPtr(XOff.Client_message_type, type);
        ev.SetI32(XOff.Client_format, 32);
        ev.SetPtr(XOff.Client_data, d0); ev.SetPtr(XOff.Client_data + 8, d1); ev.SetPtr(XOff.Client_data + 16, d2);
        ev.SetPtr(XOff.Client_data + 24, d3); ev.SetPtr(XOff.Client_data + 32, d4);
        X.XSendEvent(display, to, 0, 0, &ev);
    }

    /// <summary>Ends the drag: sends XdndLeave when a target is under the drag and the drop has not finished, and unregisters the source.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Target != 0 && !Finished) Cancel();
        P.DragSources.Remove(_owner.XWindow);
    }
}
