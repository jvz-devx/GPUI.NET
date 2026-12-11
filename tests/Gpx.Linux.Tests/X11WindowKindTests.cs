using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Interop;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static unsafe partial class X11WindowKindTests
{
    public static void Register(TestRegistry t)
    {
        t.Test("activation/x11/application request carries the last press and active toplevel", () =>
        {
            Check(0, 0);
            Check(0xf1234567, 0x200001);
            static void Check(uint time, nint active)
            {
                var message = X11Activation.Request(0x200002, 345, time, active);
                Assert.Equal(33, message.Type);
                Assert.Equal((nint)0x200002, message.Window);
                Assert.Equal((nint)345, message.Ptr(XOff.Client_message_type));
                Assert.Equal(32, message.I32(XOff.Client_format));
                Assert.SequenceEqual<nint>([1, (nint)time, active, 0, 0],
                    Enumerable.Range(0, 5).Select(i => message.Ptr(XOff.Client_data + i * 8)).ToArray());
            }
        });
        // e728e6b
        t.Test("regress/x11-activation: only press events the server sent supply the EWMH user time", () =>
            Prop.ForAll(g => (Type: g.Int(0, 40), Send: g.Pick(0, 0, 1, g.Int(int.MinValue, int.MaxValue)), Time: (uint)g.NextULong()), e =>
            {
                XEvent core = default;
                core.SetPtr(XOff.Key_time, (nint)e.Time);
                core.SetI32(XOff.Any_type, e.Type);
                core.SetI32(XOff.Any_send_event, e.Send);
                Assert.Equal(e.Send == 0 && e.Type is 2 or 4 ? e.Time : 0u, X11Activation.CorePressTime(ref core));
                byte* device = stackalloc byte[XOff.XIDeviceEvent_size];
                new Span<byte>(device, XOff.XIDeviceEvent_size).Clear();
                *(nuint*)(device + XOff.XIDev_time) = e.Time;
                *(int*)(device + XOff.Any_send_event) = e.Send;
                Assert.Equal(e.Send == 0 && e.Type == 4 ? e.Time : 0u, X11Activation.DevicePressTime(e.Type, device));
            }));
        // Arming each tick from the wake-up time held Workbench animate on XWayland to 57.0-57.6 fps (interval p50 17.2-17.4 ms,
        // about 55 refreshes without a new frame per 1,200 frames); on this grid it runs at 58.6-59.5 fps.
        t.Test("regress/x11-frame-clock: consecutive frames stay on one grid, skip overrun ticks, and an idle request starts at once", () =>
            Prop.ForAll(g => (Interval: (double)g.Float(2, 50), Start: (double)g.Float(0, 1e6f),
                Frames: Enumerable.Range(0, g.Int(1, 40)).Select(_ => (Wake: (double)g.Float(0, 1), Work: g.Chance(0.15) ? (double)g.Float(1, 4) : g.Float(0, 0.99f),
                    IdleGap: g.Chance(0.2) ? (double)g.Float(0.01f, 50) : -1)).ToArray()), e =>
            {
                if (!OperatingSystem.IsLinux()) return;
                double iv = e.Interval, tick = X11Backend.TickFor(0, e.Start), anchor = tick;
                Assert.Equal(e.Start, tick, "first request runs at once");
                foreach (var f in e.Frames)
                {
                    // The loop wakes up to a millisecond late (poll's whole-millisecond timeout); the frame then takes Work intervals.
                    double end = tick + f.Wake + f.Work * iv;
                    double next = X11Backend.AfterTick(tick, end, iv);
                    double k = (next - anchor) / iv;
                    Assert.True(Math.Abs(k - Math.Round(k)) < 1e-6, $"next tick {next} is off the grid from {anchor} every {iv}");
                    Assert.True(next >= tick + iv - 1e-6 && next >= end - 1e-6, $"next tick {next}: after tick {tick} and frame end {end}");
                    Assert.True(next - iv < Math.Max(end, tick + iv) - 1e-6 || Math.Abs(next - tick - iv) < 1e-6, $"next tick {next} skips a grid point after {end}");
                    if (f.IdleGap < 0)
                    {
                        // Requested during the frame: waits for the grid tick.
                        tick = X11Backend.TickFor(next, end - f.Work * iv / 2);
                        Assert.Equal(next, tick, "a pending request waits for the due tick");
                    }
                    else
                    {
                        // Idle through the due tick, then a request: runs at once and the grid restarts there.
                        double request = next + f.IdleGap * iv;
                        tick = X11Backend.TickFor(next, request);
                        Assert.Equal(request, tick, "a request after an idle due tick runs at once");
                        anchor = tick;
                    }
                }
            }));
        t.Test("x11/frame-interval: RandR mode timings convert as upstream's mode_refresh_rate", () =>
        {
            if (!OperatingSystem.IsLinux()) return;
            Assert.Equal(16.677, X11Displays.ModeFrameIntervalMs(173_000_000, 2576, 1120), "XWayland's 1920x1080 CVT mode (59.96 Hz)");
            Assert.Equal(16.666, X11Displays.ModeFrameIntervalMs(148_500_000, 2200, 1125), "CEA 1080p60: whole microseconds");
            Assert.Equal(8.333, X11Displays.ModeFrameIntervalMs(297_000_000, 2200, 1125), "120 Hz");
            Assert.Equal(16.0, X11Displays.ModeFrameIntervalMs(0, 2200, 1125), "no dot clock (Xvfb): upstream's 16 ms");
            Assert.Equal(16.0, X11Displays.ModeFrameIntervalMs(148_500_000, 0, 1125));
            Assert.Equal(16.0, X11Displays.ModeFrameIntervalMs(148_500_000, 2200, 0));
            Assert.Equal(16.0, X11Displays.ModeFrameIntervalMs(1, 65535, 65535), "under one millihertz");
        });
        t.Test("window-options/x11/WM_CLASS and _MOTIF_WM_HINTS packing", () =>
        {
            Assert.SequenceEqual("dev.gpx.é\0dev.gpx.é\0"u8.ToArray(), X11WindowHints.WmClass("dev.gpx.é")!);
            Assert.Null(X11WindowHints.WmClass(null));
            Assert.Null(X11WindowHints.WmClass(""));
            Assert.SequenceEqual<nuint>([2, 0, 0, 0, 0], X11WindowHints.Motif(WindowDecorations.Client));
            Assert.SequenceEqual<nuint>([2, 0, 1, 0, 0], X11WindowHints.Motif(WindowDecorations.Server));
        });
        t.DisplayTest("window-options/x11/hidden window exposes WM_CLASS and _MOTIF_WM_HINTS to a second X11 client", () =>
        {
            if (OperatingSystem.IsLinux()) WithHiddenWindows(ReadWindowHints);
        });
        t.Test("window-options/x11/icon packs straight RGBA into native CARDINAL slots", () =>
        {
            var image = new RgbaImage(3, 1, [0x12, 0x34, 0x56, 0xff, 0xef, 0xcd, 0xab, 0x81, 0x01, 0x20, 0x03, 0x00]);
            Assert.SequenceEqual<nuint>([3, 1, 0xff123456, 0x81efcdab, 0x00012003], X11WindowIcon.Encode(image)!);
            Assert.Null(X11WindowIcon.Encode(null));
            Assert.Null(X11WindowIcon.Encode(new(0, 1, [])));
            // The RgbaImage constructor refuses these shapes; a with expression skips that check, so Encode's own guards stay tested.
            var pixel = new RgbaImage(1, 1, new byte[4]);
            Assert.Null(X11WindowIcon.Encode(pixel with { Height = -1 }));
            Assert.Null(X11WindowIcon.Encode(pixel with { Pixels = null! }));
            Assert.Null(X11WindowIcon.Encode(pixel with { Width = 2 }));
            Assert.Null(X11WindowIcon.Encode(new(1, 1, new byte[5])));
            Assert.Null(X11WindowIcon.Encode(new RgbaImage(0, 0, []) with { Width = int.MaxValue, Height = int.MaxValue }));
        });
        t.DisplayTest("window-options/x11/second client reads icon CARDINALs and absence on hidden windows", () =>
        {
            if (OperatingSystem.IsLinux()) WithHiddenWindows(ReadIcon);
        });
        t.Test("window-kinds/x11/property choices for all five kinds", () =>
        {
            Assert.Equal(default, X11WindowKindPlan.For(WindowKind.Normal));
            Assert.Equal(new X11WindowKindPlan(true, "_NET_WM_WINDOW_TYPE_NOTIFICATION", false, false), X11WindowKindPlan.For(WindowKind.PopUp));
            Assert.Equal(new X11WindowKindPlan(false, null, true, false), X11WindowKindPlan.For(WindowKind.Floating));
            Assert.Equal(new X11WindowKindPlan(false, "_NET_WM_WINDOW_TYPE_DIALOG", true, true), X11WindowKindPlan.For(WindowKind.Dialog));
            Assert.Throws<PopupNotSupportedException>(() => X11WindowKindPlan.For(WindowKind.AnchoredPopup));
        });
        t.DisplayTest("window-kinds/x11/second client reads hidden window attributes and properties", () =>
        {
            if (OperatingSystem.IsLinux()) WithHiddenWindows(ReadKinds);
        });
        t.DisplayTest("ime/compose/x11/local key events compose text in a hidden window", () =>
        {
            if (OperatingSystem.IsLinux()) WithHiddenWindows(ComposeInWindow);
        });
    }

    [SupportedOSPlatform("linux")]
    static void WithHiddenWindows(Action<LinuxPlatform> run)
    {
        string? saved = Environment.GetEnvironmentVariable("GPX_LINUX_IME");
        try
        {
            Environment.SetEnvironmentVariable("GPX_LINUX_IME", "off");
            using var platform = new LinuxPlatform();
            run(platform);
        }
        finally { Environment.SetEnvironmentVariable("GPX_LINUX_IME", saved); }
    }

    [SupportedOSPlatform("linux")]
    static X11Window Hidden(LinuxPlatform p, WindowKind kind) => (X11Window)p.OpenWindow(new WindowOptions
    {
        Show = false, Focus = false, Kind = kind, Renderer = RendererPreference.CoreGraphics,
        Bounds = new Bounds(0, 0, 40, 30)
    });

    [SupportedOSPlatform("linux")]
    static void FocusEvent(X11Window w, bool focus)
    {
        // Dispatch only to the hidden test window. The desktop's keyboard focus never moves.
        XEvent ev = default;
        ev.SetI32(XOff.Any_type, focus ? X.FocusIn : X.FocusOut);
        w.Handle(ref ev);
    }

    [SupportedOSPlatform("linux")]
    static void ReadWindowHints(LinuxPlatform p)
    {
        using var client = (X11Window)p.OpenWindow(new WindowOptions
        {
            Show = false, Focus = false, AppId = "dev.gpx.test", Decorations = WindowDecorations.Client,
            Bounds = new Bounds(0, 0, 40, 30), Renderer = RendererPreference.CoreGraphics
        });
        using var server = Hidden(p, WindowKind.Normal);
        IPlatformWindow window = client;
        nint observer = X.XOpenDisplay(null);
        Assert.NotEqual((nint)0, observer);
        try
        {
            X.XSync(p.Display, 0);
            nint wmClass = X.Atom(observer, "WM_CLASS"), motif = X.Atom(observer, "_MOTIF_WM_HINTS");
            Assert.Equal(Decorations.Server, ((IPlatformWindow)server).Decorations);
            Assert.Equal(Decorations.Client(), window.Decorations);
            Check(client, wmClass, X.XA_STRING, 8, "dev.gpx.test\0dev.gpx.test\0"u8);
            Check(client, motif, motif, 32, [2, 0, 0, 0, 0]);
            Check(server, wmClass, 0, 0, []);
            Check(server, motif, 0, 0, []);

            window.RequestDecorations(WindowDecorations.Server);
            X.XSync(p.Display, 0);
            Assert.Equal(Decorations.Server, window.Decorations);
            Check(client, motif, motif, 32, [2, 0, 1, 0, 0]);
            window.RequestDecorations(WindowDecorations.Client);
            X.XSync(p.Display, 0);
            Assert.Equal(Decorations.Client(), window.Decorations);
            Check(client, motif, motif, 32, [2, 0, 0, 0, 0]);

            void Check(X11Window w, nint property, nint expectedType, int expectedFormat, ReadOnlySpan<byte> values)
            {
                nint type; int format; nuint count, rest; byte* data = null;
                int result = X.XGetWindowProperty(observer, w.XWindow, property, 0, 64, 0, X.AnyPropertyType,
                    &type, &format, &count, &rest, &data);
                try
                {
                    Assert.Equal(0, result);
                    Assert.Equal(expectedType, type);
                    Assert.Equal(expectedFormat, format);
                    Assert.Equal((nuint)values.Length, count);
                    Assert.Equal((nuint)0, rest);
                    if (values.IsEmpty) return;
                    Assert.True(data != null);
                    for (int i = 0; i < values.Length; i++)
                    {
                        uint value = format == 32 ? (uint)((nuint*)data)[i] : data[i];
                        Assert.Equal((uint)values[i], value);
                    }
                }
                finally { if (data != null) X.XFree(data); }
            }
        }
        finally { X.XCloseDisplay(observer); }
    }

    [SupportedOSPlatform("linux")]
    static void ReadIcon(LinuxPlatform p)
    {
        // More than 65,535 CARDINALs exercises the writer across an X11 request boundary.
        const int width = 257, height = 256;
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            pixels[i * 4] = (byte)(i % width);
            pixels[i * 4 + 1] = (byte)(i / width);
            pixels[i * 4 + 2] = 0xa5;
            pixels[i * 4 + 3] = 0x87;
        }

        using var withIcon = (X11Window)p.OpenWindow(new WindowOptions
        {
            Icon = new(width, height, pixels), Show = false, Focus = false,
            Bounds = new Bounds(0, 0, 40, 30), Renderer = RendererPreference.CoreGraphics
        });
        using var withoutIcon = Hidden(p, WindowKind.Normal);
        X.XSync(p.Display, 0);
        nint observer = X.XOpenDisplay(null);
        Assert.NotEqual((nint)0, observer);
        try
        {
            nint atom = X.Atom(observer, "_NET_WM_ICON");
            Check(withIcon.XWindow, true);
            Check(withoutIcon.XWindow, false);

            void Check(nint window, bool present)
            {
                byte* attrs = stackalloc byte[XOff.XWindowAttributes_size];
                Assert.NotEqual(0, X.XGetWindowAttributes(observer, window, attrs));
                Assert.Equal(0, *(int*)(attrs + XOff.WA_map_state), "window remains unmapped");
                nint type; int format; nuint count, rest; byte* data = null;
                int result = X.XGetWindowProperty(observer, window, atom, 0, width * height + 2, 0, X.AnyPropertyType,
                    &type, &format, &count, &rest, &data);
                try
                {
                    Assert.Equal(0, result);
                    Assert.Equal(present ? X.XA_CARDINAL : 0, type);
                    Assert.Equal(present ? 32 : 0, format);
                    Assert.Equal(present ? (nuint)(width * height + 2) : 0, count);
                    Assert.Equal((nuint)0, rest);
                    if (!present) return;
                    Assert.True(data != null);
                    // XGetWindowProperty returns format-32 values in native longs. Only their low 32 bits are defined.
                    nuint* words = (nuint*)data;
                    Assert.Equal((uint)width, (uint)words[0]);
                    Assert.Equal((uint)height, (uint)words[1]);
                    for (int i = 0; i < width * height; i++)
                    {
                        uint expected = 0x870000a5u | (uint)(byte)(i % width) << 16 | (uint)(i / width) << 8;
                        Assert.Equal(expected, (uint)words[i + 2]);
                    }
                }
                finally { if (data != null) X.XFree(data); }
            }
        }
        finally { X.XCloseDisplay(observer); }
    }

    [SupportedOSPlatform("linux")]
    static void ReadKinds(LinuxPlatform p)
    {
        nint observer = X.XOpenDisplay(null);
        Assert.NotEqual((nint)0, observer);
        try
        {
            using var parent = Hidden(p, WindowKind.Normal);
            Check(parent, false, null, 0, false);
            using (var orphan = Hidden(p, WindowKind.Dialog)) Check(orphan, false, "_NET_WM_WINDOW_TYPE_DIALOG", 0, true);
            FocusEvent(parent, true);
            using var floating = Hidden(p, WindowKind.Floating);
            Check(floating, false, null, parent.XWindow, false);
            Assert.False(parent.IsBlocked);
            using var popup = Hidden(p, WindowKind.PopUp);
            Check(popup, true, "_NET_WM_WINDOW_TYPE_NOTIFICATION", 0, false);
            using var dialog = Hidden(p, WindowKind.Dialog);
            using var second = Hidden(p, WindowKind.Dialog);
            Check(dialog, false, "_NET_WM_WINDOW_TYPE_DIALOG", parent.XWindow, true);
            int delivered = 0;
            parent.OnInput = _ => { delivered++; return DispatchEventResult.Unhandled; };
            Key(parent, 'a', true);
            Assert.Equal(0, delivered);
            dialog.Close();
            Assert.True(parent.IsBlocked);
            second.Dispose();
            Key(parent, 'a', true);
            Assert.Equal(1, delivered);
            using var last = Hidden(p, WindowKind.Dialog);
            var closed = new List<string>();
            last.OnClose = () => { closed.Add("dialog"); parent.Close(); };
            parent.OnClose = () => closed.Add("parent");
            parent.Close();
            Assert.SequenceEqual(["dialog", "parent"], closed);
            Assert.True(p.OpenX11Windows.Contains(floating));

            void Check(X11Window w, bool redirect, string? type, nint transient, bool modal)
            {
                X.XSync(p.Display, 0); // owner's property writes must reach the server before the observer reads
                byte* attrs = stackalloc byte[XOff.XWindowAttributes_size];
                Assert.NotEqual(0, X.XGetWindowAttributes(observer, w.XWindow, attrs));
                Assert.Equal(0, *(int*)(attrs + XOff.WA_map_state));
                Assert.Equal(redirect ? 1 : 0, *(int*)(attrs + XOff.WA_override_redirect));
                CheckProperty(observer, w.XWindow, "_NET_WM_WINDOW_TYPE", X.XA_ATOM, type == null ? 0 : X.Atom(observer, type));
                CheckProperty(observer, w.XWindow, "WM_TRANSIENT_FOR", 33 /* WINDOW */, transient);
                CheckProperty(observer, w.XWindow, "_NET_WM_STATE", X.XA_ATOM, modal ? X.Atom(observer, "_NET_WM_STATE_MODAL") : 0);
            }
        }
        finally { X.XCloseDisplay(observer); }
    }

    [SupportedOSPlatform("linux")]
    static void CheckProperty(nint display, nint window, string name, nint expectedType, nint expectedValue)
    {
        nint type; int format; nuint count, rest; byte* data = null;
        int result = X.XGetWindowProperty(display, window, X.Atom(display, name), 0, 2, 0, X.AnyPropertyType,
            &type, &format, &count, &rest, &data);
        try
        {
            Assert.Equal(0, result, name);
            Assert.Equal(expectedValue == 0 ? 0 : expectedType, type, name);
            Assert.Equal(expectedValue == 0 ? 0 : 32, format, name);
            Assert.Equal(expectedValue == 0 ? (nuint)0 : 1, count, name);
            Assert.Equal((nuint)0, rest);
            if (expectedValue != 0) Assert.Equal(expectedValue, *(nint*)data, name);
        }
        finally { if (data != null) X.XFree(data); }
    }

    [SupportedOSPlatform("linux")]
    static void ComposeInWindow(LinuxPlatform p)
    {
        using var w = Hidden(p, WindowKind.Normal);
        FocusEvent(w, true);
        p.X11!.Keyboard.Compose.UseEngine(XkbComposeEngine.FromText("<a> <e> : \"æ\" ae\n"), "test table");
        var handler = new ImeTests.FakeHandler();
        w.SetInputHandler(handler);
        var events = new List<PlatformInput>();
        w.OnInput = input => { events.Add(input); return DispatchEventResult.Unhandled; };
        Key(w, 'a', true);
        Key(w, 'a', false);
        Key(w, 'e', true);
        Assert.Equal("æ", handler.Text);
        Assert.Equal(3, events.Count);
        Assert.Null(((KeyDownEvent)events[0]).Keystroke.KeyChar);
        Assert.True(events[1] is KeyUpEvent);
        Assert.Equal("ae", ((KeyDownEvent)events[2]).Keystroke.Key);
        Assert.Equal("æ", ((KeyDownEvent)events[2]).Keystroke.KeyChar);
    }

    [SupportedOSPlatform("linux")]
    static void Key(X11Window w, char c, bool press)
    {
        byte code = XKeysymToKeycode(w.Platform.Display, c);
        Assert.NotEqual((byte)0, code, $"test key {c} is available in the server keymap");
        XEvent ev = default;
        ev.SetI32(XOff.Any_type, press ? X.KeyPress : X.KeyRelease);
        ev.SetPtr(XOff.Any_display, w.Platform.Display);
        ev.SetPtr(XOff.Any_window, w.XWindow);
        ev.SetI32(XOff.Key_keycode, code);
        w.Handle(ref ev);
    }

    [LibraryImport("libX11.so.6")]
    private static partial byte XKeysymToKeycode(nint display, nuint keysym);
}
