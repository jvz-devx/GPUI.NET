// Displays through RandR. Upstream gpui_linux lists one display per X screen (x11/display.rs) and uses RandR only for
// the scale factor (GPUI_X11_SCALE_FACTOR=randr, or after Xft.dpi): primary monitor first, from its pixel size and physical size
// in mm, quantized to 1/12 steps (client.rs get_randr_scale_factor / get_dpi_factor). Gpx lists RandR 1.5 MONITORS per X screen
// (so a multi-monitor single screen shows each monitor), keeps upstream's scale rule, and reads the refresh rate from the monitor's
// CRTC mode when the server reports one. Not upstream's code. Falls back to one display per X screen without RandR >= 1.5.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

/// <summary>A display with the X11/RandR facts behind it (PlatformDisplay + screen index, monitor name, physical size).</summary>
internal sealed record X11DisplayInfo(PlatformDisplay Display, int Screen, string Name, int WidthMm, int HeightMm, IntBounds DeviceBounds, float RandRScale, string Source);

/// <summary>RandR display enumeration and the upstream DPI → scale rule.</summary>
[SupportedOSPlatform("linux")]
internal static unsafe class X11Displays
{
    /// <summary>Upstream's rule: pixels per mm → factor of 96 dpi, rounded to 1/12 steps, at least 1; implausible values (&gt; 20) give 1.
    /// Returns null when the physical size is unknown (0 mm).</summary>
    public static float? DpiFactor(int widthPx, int heightPx, int widthMm, int heightMm)
    {
        if (widthMm <= 0 || heightMm <= 0 || widthPx <= 0 || heightPx <= 0) return null;
        double ppmm = Math.Sqrt((double)widthPx * heightPx / ((double)widthMm * heightMm));
        double f = Math.Max(1.0, Math.Round(ppmm * (12.0 * 25.4 / 96.0)) / 12.0);
        return f <= 20 ? (float)f : 1f;
    }

    /// <summary>Selects RandR screen, CRTC and output change notifications on the root window of every X screen. Returns the RandR event
    /// base, or 0 when the server has no RandR (then no change is ever reported, as before).</summary>
    internal static int SelectChangeNotify(nint display)
    {
        try
        {
            int ev, err;
            if (XRandR.XRRQueryExtension(display, &ev, &err) == 0 || ev <= 0) return 0;
            for (int s = 0; s < X.XScreenCount(display); s++) XRandR.XRRSelectInput(display, X.XRootWindow(display, s), X11RandREvents.ChangeNotifyMask);
            X.XFlush(display);
            return ev;
        }
        catch (DllNotFoundException) { return 0; }
        catch (EntryPointNotFoundException) { return 0; }
    }

    /// <summary>RandR version of the server, or null without the extension.</summary>
    public static (int Major, int Minor)? RandRVersion(nint display)
    {
        try
        {
            int ev, err, major = 1, minor = 6;
            if (XRandR.XRRQueryExtension(display, &ev, &err) == 0) return null;
            if (XRandR.XRRQueryVersion(display, &major, &minor) == 0) return null;
            return (major, minor);
        }
        catch (DllNotFoundException) { return null; }
    }

    /// <summary>All monitors of all X screens; the default screen first, its primary monitor first. Bounds are logical px at
    /// platformScale (the single scale every window of the platform uses, as on upstream X11).</summary>
    public static List<X11DisplayInfo> Query(nint display, int defaultScreen, float platformScale)
    {
        var result = new List<X11DisplayInfo>();
        var ver = RandRVersion(display);
        bool monitors = ver is { } v && (v.Major > 1 || v.Minor >= 5);
        int screens = X.XScreenCount(display);
        var order = Enumerable.Range(0, screens).OrderBy(s => s == defaultScreen ? 0 : 1).ToArray();
        foreach (int s in order)
        {
            nint root = X.XRootWindow(display, s);
            var perScreen = new List<X11DisplayInfo>();
            if (monitors)
            {
                int n;
                byte* mons = XRandR.XRRGetMonitors(display, root, 1, &n);
                byte* res = XRandR.XRRGetScreenResourcesCurrent(display, root);
                for (int i = 0; i < n && mons != null; i++)
                {
                    byte* m = mons + i * XOff.XRRMonitorInfo_size;
                    int x = *(int*)(m + XOff.RRMon_x), y = *(int*)(m + XOff.RRMon_y), w = *(int*)(m + XOff.RRMon_width), h = *(int*)(m + XOff.RRMon_height);
                    int mw = *(int*)(m + XOff.RRMon_mwidth), mh = *(int*)(m + XOff.RRMon_mheight);
                    bool primary = *(int*)(m + XOff.RRMon_primary) != 0;
                    string name = Utf8Z.Read(X.XGetAtomName(display, *(nint*)(m + XOff.RRMon_name))) ?? "";
                    int nout = *(int*)(m + XOff.RRMon_noutput);
                    nint output = nout > 0 ? **(nint**)(m + XOff.RRMon_outputs) : 0;
                    float hz = res != null && output != 0 ? RefreshOf(display, res, output) : 0;
                    float scale = DpiFactor(w, h, mw, mh) ?? 1f;
                    perScreen.Add(Make(s, i, primary, name, x, y, w, h, mw, mh, scale, hz, platformScale, $"randr {ver!.Value.Major}.{ver.Value.Minor} monitor"));
                }
                if (res != null) XRandR.XRRFreeScreenResources(res);
                if (mons != null) XRandR.XRRFreeMonitors(mons);
            }
            if (perScreen.Count == 0)
            {
                int w = X.XDisplayWidth(display, s), h = X.XDisplayHeight(display, s), mw = X.XDisplayWidthMM(display, s), mh = X.XDisplayHeightMM(display, s);
                perScreen.Add(Make(s, 0, false, $"screen {s}", 0, 0, w, h, mw, mh, DpiFactor(w, h, mw, mh) ?? 1f, 0, platformScale, "core screen"));
            }
            // Primary: the monitor RandR marks primary, else the first one (default screen only).
            int pi = perScreen.FindIndex(d => d.Display.IsPrimary);
            perScreen = perScreen.Select((d, i) => d with { Display = d.Display with { IsPrimary = s == defaultScreen && i == Math.Max(0, pi) } }).ToList();
            if (pi > 0) { var p = perScreen[pi]; perScreen.RemoveAt(pi); perScreen.Insert(0, p); }
            result.AddRange(perScreen);
        }
        return result;
    }

    static X11DisplayInfo Make(int screen, int index, bool primary, string name, int x, int y, int w, int h, int mw, int mh, float scale, float hz, float platformScale, string source)
    {
        var b = new Bounds(x / platformScale, y / platformScale, w / platformScale, h / platformScale);
        // Id: unique per (screen, monitor); stable while the configuration does not change.
        var pd = new PlatformDisplay((uint)(screen * 256 + index + 1), primary, b, b, scale, hz);
        return new X11DisplayInfo(pd, screen, name, mw, mh, new IntBounds(x, y, w, h), scale, source);
    }

    /// <summary>The frame interval upstream's X11 client uses (client.rs update_refresh_loop): the mode of the first CRTC in the
    /// screen resources whose mode is listed, through <see cref="ModeFrameIntervalMs"/>. Null when RandR is missing or no CRTC has
    /// a listed mode (the caller then uses 60 Hz, as upstream does).</summary>
    public static double? FirstCrtcFrameIntervalMs(nint display, nint window)
    {
        byte* res;
        try { res = XRandR.XRRGetScreenResourcesCurrent(display, window); }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
        if (res == null) return null;
        try
        {
            int ncrtc = *(int*)(res + XOff.RRRes_ncrtc), nmode = *(int*)(res + XOff.RRRes_nmode);
            nint* crtcs = *(nint**)(res + XOff.RRRes_crtcs);
            byte* modes = *(byte**)(res + XOff.RRRes_modes);
            for (int c = 0; c < ncrtc; c++)
            {
                byte* ci = XRandR.XRRGetCrtcInfo(display, res, crtcs[c]);
                if (ci == null) continue;
                nint mode = *(nint*)(ci + XOff.RRCrtc_mode);
                XRandR.XRRFreeCrtcInfo(ci);
                for (int i = 0; i < nmode; i++)
                {
                    byte* mi = modes + i * XOff.XRRModeInfo_size;
                    if (*(nint*)(mi + XOff.RRMode_id) != mode) continue;
                    return ModeFrameIntervalMs(*(nuint*)(mi + XOff.RRMode_dotClock), *(uint*)(mi + XOff.RRMode_hTotal), *(uint*)(mi + XOff.RRMode_vTotal));
                }
            }
            return null;
        }
        finally { XRandR.XRRFreeScreenResources(res); }
    }

    /// <summary>Upstream's mode_refresh_rate (client.rs, adapted there from winit): 16 ms when the mode has no timing, else the
    /// period of dotClock / (hTotal × vTotal) in whole microseconds via whole millihertz.</summary>
    public static double ModeFrameIntervalMs(ulong dotClock, uint hTotal, uint vTotal)
    {
        if (dotClock == 0 || hTotal == 0 || vTotal == 0) return 16;
        ulong millihertz = dotClock * 1000 / ((ulong)hTotal * vTotal);
        if (millihertz == 0) return 16;
        return (1_000_000_000 / millihertz) / 1000.0;
    }

    /// <summary>Refresh rate of the output's current CRTC mode (dotClock / (hTotal × vTotal)); 0 when the server reports none (Xvfb).</summary>
    static float RefreshOf(nint display, byte* res, nint output)
    {
        byte* oi = XRandR.XRRGetOutputInfo(display, res, output);
        if (oi == null) return 0;
        nint crtc = *(nint*)(oi + XOff.RROut_crtc);
        XRandR.XRRFreeOutputInfo(oi);
        if (crtc == 0) return 0;
        byte* ci = XRandR.XRRGetCrtcInfo(display, res, crtc);
        if (ci == null) return 0;
        nint mode = *(nint*)(ci + XOff.RRCrtc_mode);
        XRandR.XRRFreeCrtcInfo(ci);
        int nmode = *(int*)(res + XOff.RRRes_nmode);
        byte* modes = *(byte**)(res + XOff.RRRes_modes);
        for (int i = 0; i < nmode; i++)
        {
            byte* mi = modes + i * XOff.XRRModeInfo_size;
            if (*(nint*)(mi + XOff.RRMode_id) != mode) continue;
            double dot = *(nuint*)(mi + XOff.RRMode_dotClock);
            double total = (double)*(uint*)(mi + XOff.RRMode_hTotal) * *(uint*)(mi + XOff.RRMode_vTotal);
            return total > 0 && dot > 0 ? (float)(dot / total) : 0;
        }
        return 0;
    }
}

/// <summary>RandR change-notification constants and event classification. Portable (no native calls), so tests run on every OS.
/// Upstream gpui_linux's X11 client selects none of these events (it reports display changes only when the display connection is replaced,
/// and on Wayland from wl_output events); Gpx selects them so IPlatformBackend.OnDisplaysChange also fires when a monitor is plugged in, removed
/// or reconfigured.</summary>
internal static class X11RandREvents
{
    // Event numbers relative to the extension's event base, and the RRSelectInput mask bits (randr.h).
    internal const int RRScreenChangeNotify = 0, RRNotify = 1;
    internal const int RRScreenChangeNotifyMask = 1, RRCrtcChangeNotifyMask = 2, RROutputChangeNotifyMask = 4;
    internal const int ChangeNotifyMask = RRScreenChangeNotifyMask | RRCrtcChangeNotifyMask | RROutputChangeNotifyMask;
    // XRRScreenChangeNotifyEvent / XRRNotifyEvent field offsets (LP64; same head as XAnyEvent).
    internal const int ScreenChange_root = 40, ScreenChange_width = 72, ScreenChange_height = 76, ScreenChange_mwidth = 80, ScreenChange_mheight = 84,
        Notify_subtype = 40;

    /// <summary>Whether an X event type is a RandR screen-change or notify event, given the extension's event base (0 = no RandR).</summary>
    internal static bool IsChangeEvent(int type, int eventBase) =>
        eventBase > 0 && (type == eventBase + RRScreenChangeNotify || type == eventBase + RRNotify);
}
