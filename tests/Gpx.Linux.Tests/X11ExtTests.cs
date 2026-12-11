using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Input;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Agent L2: XInput 2 pointer path + smooth-scroll valuators, XDND drag and drop (same app and a second X client), RandR
/// displays, EWMH/ICCCM window-manager hints — all on the test host's own Xvfb, never a user session.</summary>
static class X11ExtTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("portable", Portable);
        if (!OperatingSystem.IsLinux()) { t.Skip("x11/input/xi2/*", "Linux only"); t.Skip("dnd/*", "Linux only"); t.Skip("displays/*", "Linux only"); t.Skip("wm/*", "Linux only"); return; }
        if (!Env.HasDisplay) { t.Skip("x11/input/xi2/*", "no DISPLAY"); t.Skip("dnd/*", "no DISPLAY"); t.Skip("displays/*", "no DISPLAY"); t.Skip("wm/*", "no DISPLAY"); return; }
        RegisterLinux(t);
    }

    [SupportedOSPlatform("linux")]
    static void RegisterLinux(TestRegistry t)
    {
        t.Group("x11", t => t.Group("input", t => t.Group("xi2", Xi2)));
        t.Group("dnd", Dnd);
        t.Group("displays", Displays);
        t.Group("wm", Wm);
    }

    static void Portable(TestRegistry t)
    {
        t.Test("xi2/scroll valuators → fractional line deltas", () =>
        {
            var s = new X11ScrollValuators();
            s.SetDevices([(7, (IReadOnlyList<ScrollAxis>)[new ScrollAxis(3, 15, false), new ScrollAxis(2, 10, true)])]);
            byte[] vOnly = [0b0000_1000], both = [0b0000_1100], xy = [0b0000_0011];
            Assert.Null(s.Delta(7, vOnly, [100]), "first value only sets the base");
            Assert.Equal(new Point(0, -6), s.Delta(7, vOnly, [130]), "valuator +30 / increment 15 = 2 notches = 6 lines down");
            Assert.Equal(new Point(0, 3), s.Delta(7, both, [0, 115]), "h re-bases, v -15 = 1 notch = 3 lines up");
            Assert.Equal(new Point(1.5f, 0), s.Delta(7, both, [-5, 115]), "h -5 / 10 = half a notch left");
            Assert.Null(s.Delta(7, xy, [1, 2]), "pointer x/y valuators are not scroll axes");
            Assert.Null(s.Delta(8, vOnly, [1]), "unknown device");
            s.ResetAll();
            Assert.Null(s.Delta(7, vOnly, [500]), "after a reset the next value re-bases (no jump)");
            Assert.Equal(1, X11ScrollValuators.PackedIndex([0b1010], 3)); Assert.Equal(0, X11ScrollValuators.PackedIndex([0b1010], 1));
        });
        // R12-ARCH: X11 scrolled 1 line per notch while Wayland and upstream's X11 client scroll SCROLL_LINES (3).
        t.Test("xi2/a wheel notch, a smooth-scroll increment and a Wayland discrete step scroll the same lines on random wheel moves", () =>
            Prop.ForAll(g => (Notches: g.List(1, 6, g => g.Pick(-3, -2, -1, 1, 2, 3)), Increment: g.Int(1, 120), Horizontal: g.Bool()), c =>
            {
                var s = new X11ScrollValuators();
                s.SetDevices([(2, (IReadOnlyList<ScrollAxis>)[new ScrollAxis(c.Horizontal ? 2 : 3, c.Increment, c.Horizontal)])]);
                byte[] mask = [c.Horizontal ? (byte)0b0100 : (byte)0b1000];
                double valuator = 1000;
                Assert.Null(s.Delta(2, mask, [valuator]), "base");
                foreach (int n in c.Notches)
                {
                    // Scrolling down / right moves the valuator up; X buttons 5 / 7 are down / right, 4 / 6 up / left.
                    var smooth = s.Delta(2, mask, [valuator += n * c.Increment]);
                    var core = default(Point);
                    for (int i = 0; i < Math.Abs(n); i++) core += X11InputMapping.WheelLines(c.Horizontal ? (n > 0 ? 7u : 6u) : (n > 0 ? 5u : 4u))!.Value;
                    var wayland = new WaylandPointerAccumulator { Source = 0 };
                    wayland.Discrete(c.Horizontal ? 1u : 0u, n);
                    var expected = wayland.Flush(default, default)!.Delta.Delta;
                    Assert.Equal(c.Horizontal ? new Point(-3 * n, 0) : new Point(0, -3 * n), expected, "Wayland: 3 lines per discrete step");
                    Assert.Equal(expected, core, $"{n} core wheel presses");
                    var d = smooth!.Value;
                    Assert.True(MathF.Abs(d.X - expected.X) < 1e-4f && MathF.Abs(d.Y - expected.Y) < 1e-4f, $"smooth scroll {d} for {n} increments of {c.Increment}, expected {expected}");
                }
            }, cases: 200));
        t.Test("dnd/text-uri-list round trip", () =>
        {
            string[] paths = ["/tmp/a b.txt", "/home/ü/€ (1).png", "/x/%41"];
            var list = UriList.Build(paths);
            Assert.True(list.StartsWith("file:///tmp/a%20b.txt\r\n"), list);
            Assert.SequenceEqual(paths, UriList.ParsePaths(list));
            Assert.SequenceEqual(new[] { "/etc/hosts", "/a" }, UriList.ParsePaths("# comment\r\nfile://localhost/etc/hosts\r\nhttp://example.org/x\r\nfile:/a\r\n"));
        });
        if (OperatingSystem.IsLinux()) PortableLinux(t);
    }

    [SupportedOSPlatform("linux")]
    static void PortableLinux(TestRegistry t)
    {
            t.Test("displays/upstream dpi → scale rule", () =>
            {
                Assert.Equal(1f, LinuxOnly.Dpi(1280, 1024, 339, 271), "Xvfb's 96 dpi monitor");
                Assert.Equal(2f, LinuxOnly.Dpi(3840, 2160, 508, 286), "192 dpi → 2");
                Assert.Equal(29f / 12, LinuxOnly.Dpi(3840, 2160, 423, 238), "≈230 dpi → 29/12 (quantized to 1/12)");
                Assert.Equal(1.25f, LinuxOnly.Dpi(1920, 1080, 406, 228), "≈120 dpi → 1.25");
                Assert.Null(LinuxOnly.Dpi(1920, 1080, 0, 0), "unknown physical size");
                Assert.Equal(1f, LinuxOnly.Dpi(800, 600, 2, 2), "implausible (> 20x) → 1");
            });
    }

    [SupportedOSPlatform("linux")]
    static class LinuxOnly { public static float? Dpi(int w, int h, int mw, int mh) => X11Displays.DpiFactor(w, h, mw, mh); }

    static LinuxPlatform? s_p;
    [SupportedOSPlatform("linux")] static LinuxPlatform P => s_p ??= new LinuxPlatform();

    [SupportedOSPlatform("linux")]
    sealed class Win : IDisposable
    {
        public readonly X11Window W;
        public readonly List<PlatformInput> Inputs = [];
        public bool? Active;
        public Win(string title, float x, float y, float w = 300, float h = 200, LinuxPlatform? on = null, bool show = true, Size? minSize = null, bool resizable = true)
        {
            var p = on ?? P;
            W = p.OpenX11Window(new WindowOptions { Title = title, Bounds = new Bounds(x, y, w, h), BackgroundColor = Rgba.FromRgb(0x202020),
                Renderer = RendererPreference.CoreGraphics, Show = show, MinSize = minSize, Resizable = resizable, Focus = show });
            W.OnInput = e => { Inputs.Add(e); return DispatchEventResult.Handled; };
            W.OnActiveStatusChange = a => Active = a;
            if (show) Assert.True(p.RunUntil(() => W.IsMapped, TimeSpan.FromSeconds(5)), "mapped");
        }
        public void Dispose() { W.Dispose(); P.PumpEvents(); }
    }

    [SupportedOSPlatform("linux")]
    static T WaitFor<T>(Win w, Func<T, bool>? pred = null, int ms = 3000, LinuxPlatform? also = null) where T : PlatformInput
    {
        T? hit = null;
        P.RunUntil(() => { also?.PumpEvents(); return (hit = w.Inputs.OfType<T>().FirstOrDefault(e => pred?.Invoke(e) ?? true)) is not null; }, TimeSpan.FromMilliseconds(ms));
        return hit ?? throw new AssertionException($"no {typeof(T).Name} arrived; got [{string.Join(", ", w.Inputs.Select(i => i is FileDropEvent f ? "FileDrop." + f.Phase : i.GetType().Name))}]");
    }

    [SupportedOSPlatform("linux")]
    static bool Pump(Func<bool> done, int ms = 3000, LinuxPlatform? also = null) =>
        P.RunUntil(() => { also?.PumpEvents(); return done(); }, TimeSpan.FromMilliseconds(ms));

    static bool XiExpected => Environment.GetEnvironmentVariable("GPX_X11_XINPUT2") != "0";

    // ---- XInput 2 --------------------------------------------------------------------------------------------------------------
    [SupportedOSPlatform("linux")]
    static void Xi2(TestRegistry t)
    {
        t.Test("backend and devices", () =>
        {
            Report.Add("xi2.pointer_backend", P.PointerBackend + (P.XInput2UnavailableReason is { } r ? $" ({r})" : ""));
            Report.Add("xi2.devices", string.Join("; ", P.InputDevices.Select(d => $"{d.Id} '{d.Name}' {d.UseName} valuators={d.Valuators} scroll={d.ScrollAxes.Count}")));
            if (!XiExpected) { Assert.Equal("core", P.PointerBackend); Assert.Equal(0, P.InputDevices.Count); return; }
            Assert.True(P.PointerBackend.StartsWith("xinput2 2."), P.PointerBackend);
            Assert.True(P.InputDevices.Any(d => d.Use == 1), "a master pointer");
            Assert.True(P.InputDevices.Any(d => d.Use == 3 && d.Name.Contains("XTEST", StringComparison.OrdinalIgnoreCase)), "the XTEST slave pointer xdotool drives");
            int smooth = P.InputDevices.Count(d => d.ScrollAxes.Count > 0);
            Report.Add("xi2.devices_with_scroll_valuators", smooth);
        });
        t.Test("xdotool click, wheel and motion arrive through the active pointer path", () =>
        {
            if (!Env.HasXdotool) throw new AssertionException("xdotool not on PATH");
            using var w = new Win("gpx-xi2", 60, 60);
            Xdo.Run("mousemove", "--window", w.W.XWindow.ToString(), "70", "40");
            Xdo.Run("click", "1");
            var down = WaitFor<MouseDownEvent>(w);
            Assert.Near(70, down.Position.X, 1.01f); Assert.Near(40, down.Position.Y, 1.01f);
            WaitFor<MouseUpEvent>(w);
            Xdo.Run("click", "5");
            var s = WaitFor<ScrollWheelEvent>(w);
            Assert.Equal(new Point(0, -3), s.Delta.Delta); Assert.False(s.Delta.Precise);
            Xdo.Run("mousemove", "--window", w.W.XWindow.ToString(), "120", "90");
            WaitFor<MouseMoveEvent>(w, e => Math.Abs(e.Position.X - 120) < 1.1f);
            var c = w.W.EventCounts;
            Report.Add("xi2.event_counts", string.Join(" ", c.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")));
            if (XiExpected)
            {
                Assert.True(c.GetValueOrDefault("xi2-button-press") >= 1 && c.GetValueOrDefault("xi2-wheel") >= 1 && c.GetValueOrDefault("xi2-motion") >= 1, "XI2 counters");
                Assert.Equal(0, c.GetValueOrDefault("button-press"), "no core ButtonPress once XI2 is selected");
            }
            else
            {
                Assert.True(c.GetValueOrDefault("button-press") >= 2 && c.GetValueOrDefault("wheel") >= 1 && c.GetValueOrDefault("motion") >= 1, "core counters");
                Assert.Equal(0, c.GetValueOrDefault("xi2-button-press"));
            }
        });
        t.Test("smooth scroll valuators through the window's XI2 handler (synthetic XIDeviceEvent)", () =>
        {
            if (!XiExpected) { Assert.Equal("core", P.PointerBackend); return; }
            // Xvfb's pointer devices have no scroll classes (see xi2.devices), so the server cannot produce smooth-scroll motion.
            // The test registers a scroll device in the platform's valuator table and hands the window XIDeviceEvent memory laid
            // out exactly as Xlib delivers it (offsets checked against XInput2.h by abi/*).
            using var w = new Win("gpx-xi2-smooth", 60, 300);
            var xi = P.X11!.XInput2!;
            xi.Scroll.SetDevice(99, [new ScrollAxis(3, 15, false), new ScrollAxis(2, 10, true)]);
            try
            {
                float s = w.W.ScaleFactor;
                Motion(w.W, 99, 50 * s, 40 * s, [(3, 100)]);
                Assert.Equal(0, w.Inputs.Count, "base value only, and no x/y valuators → no move");
                Motion(w.W, 99, 50 * s, 40 * s, [(3, 130)]);
                var e1 = w.Inputs.OfType<ScrollWheelEvent>().Single();
                Assert.Equal(new Point(0, -6), e1.Delta.Delta); Assert.False(e1.Delta.Precise, "X11 valuators are lines (as upstream)");
                Assert.Near(50, e1.Position.X, 0.01f); Assert.Near(40, e1.Position.Y, 0.01f);
                w.Inputs.Clear();
                Motion(w.W, 99, 50 * s, 40 * s, [(2, 0), (3, 145)]);
                Assert.Equal(new Point(0, -3), w.Inputs.OfType<ScrollWheelEvent>().Single().Delta.Delta);
                w.Inputs.Clear();
                Motion(w.W, 99, 50 * s, 40 * s, [(2, -5), (3, 145)]);
                Assert.Equal(new Point(1.5f, 0), w.Inputs.OfType<ScrollWheelEvent>().Single().Delta.Delta);
                w.Inputs.Clear();
                Button(w.W, XI.XI_ButtonPress, 99, 5, XI.XIPointerEmulated);
                Assert.Equal(0, w.Inputs.Count, "emulated wheel button next to smooth scrolling is skipped");
                Button(w.W, XI.XI_ButtonPress, 99, 5, 0);
                Assert.Equal(new Point(0, -3), w.Inputs.OfType<ScrollWheelEvent>().Single().Delta.Delta, "a real wheel click still scrolls");
                w.Inputs.Clear();
                Enter(w.W, XI.XI_Leave);
                Motion(w.W, 99, 50 * s, 40 * s, [(3, 999)]);
                Assert.Equal(0, w.Inputs.OfType<ScrollWheelEvent>().Count(), "leave resets: no jump from 145 to 999");
                Report.Add("xi2.synthetic_counts", string.Join(" ", w.W.EventCounts.Where(k => k.Key.StartsWith("xi2")).OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")));
            }
            finally { xi.RefreshDevices(); }
        });
    }

    [SupportedOSPlatform("linux")]
    static unsafe void Motion(X11Window w, int source, double x, double y, (int Valuator, double Value)[] vals)
    {
        byte* d = (byte*)NativeMemory.AllocZeroed(XOff.XIDeviceEvent_size);
        byte* mask = (byte*)NativeMemory.AllocZeroed(4);
        double* values = (double*)NativeMemory.AllocZeroed((nuint)(8 * vals.Length));
        try
        {
            int k = 0;
            foreach (var (n, v) in vals.OrderBy(v => v.Valuator)) { mask[n >> 3] |= (byte)(1 << (n & 7)); values[k++] = v; }
            Fill(d, w, XI.XI_Motion, source, 0, 0, x, y);
            *(int*)(d + XOff.XIDev_valuators + XOff.XIValuatorState_mask_len) = 4;
            *(byte**)(d + XOff.XIDev_valuators + XOff.XIValuatorState_mask) = mask;
            *(double**)(d + XOff.XIDev_valuators + XOff.XIValuatorState_values) = values;
            w.HandleXI2(XI.XI_Motion, d);
        }
        finally { NativeMemory.Free(d); NativeMemory.Free(mask); NativeMemory.Free(values); }
    }

    [SupportedOSPlatform("linux")]
    static unsafe void Button(X11Window w, int evtype, int source, int detail, int flags)
    {
        byte* d = (byte*)NativeMemory.AllocZeroed(XOff.XIDeviceEvent_size);
        try { Fill(d, w, evtype, source, detail, flags, 50 * w.ScaleFactor, 40 * w.ScaleFactor); w.HandleXI2(evtype, d); }
        finally { NativeMemory.Free(d); }
    }

    [SupportedOSPlatform("linux")]
    static unsafe void Enter(X11Window w, int evtype)
    {
        byte* d = (byte*)NativeMemory.AllocZeroed(XOff.XIEnterEvent_size);
        try
        {
            *(int*)(d + XOff.Cookie_evtype) = evtype;
            *(nint*)(d + XOff.XIEnter_event) = w.XWindow;
            *(double*)(d + XOff.XIEnter_event_x) = 999; *(double*)(d + XOff.XIEnter_event_y) = 999;
            w.HandleXI2(evtype, d);
        }
        finally { NativeMemory.Free(d); }
    }

    [SupportedOSPlatform("linux")]
    static unsafe void Fill(byte* d, X11Window w, int evtype, int source, int detail, int flags, double x, double y)
    {
        *(int*)(d + XOff.Any_type) = X.GenericEvent;
        *(int*)(d + XOff.Cookie_evtype) = evtype;
        *(int*)(d + XOff.XIDev_deviceid) = 2;
        *(int*)(d + XOff.XIDev_sourceid) = source;
        *(int*)(d + XOff.XIDev_detail) = detail;
        *(nint*)(d + XOff.XIDev_event) = w.XWindow;
        *(double*)(d + XOff.XIDev_event_x) = x; *(double*)(d + XOff.XIDev_event_y) = y;
        *(int*)(d + XOff.XIDev_flags) = flags;
    }

    // ---- XDND ------------------------------------------------------------------------------------------------------------------
    static readonly string[] s_paths = ["/tmp/gpx dnd/a b.txt", "/tmp/gpx-dnd/ü €.png"];

    [SupportedOSPlatform("linux")]
    static void Dnd(TestRegistry t)
    {
        t.Test("two windows of one app: enter, move, drop (XTEST pointer)", () =>
        {
            if (!Env.HasXdotool) throw new AssertionException("xdotool not on PATH");
            using var a = new Win("gpx-dnd-source", 40, 560);
            using var b = new Win("gpx-dnd-target", 420, 560);
            using var src = new X11DragSource(a.W, s_paths);
            Xdo.Run("mousemove", "--window", b.W.XWindow.ToString(), "60", "50");
            Pump(() => false, 100);
            src.FollowPointer();
            var entered = WaitFor<FileDropEvent>(b, e => e.Phase == FileDropPhase.Entered);
            Assert.SequenceEqual(s_paths, entered.Paths!.Paths, "paths through text/uri-list");
            Assert.Near(60, entered.Position.X, 1.01f); Assert.Near(50, entered.Position.Y, 1.01f);
            Assert.True(Pump(() => src.Accepted), "XdndStatus accepted");
            Assert.Equal(b.W.XWindow, src.Target);
            Xdo.Run("mousemove", "--window", b.W.XWindow.ToString(), "150", "120");
            Pump(() => false, 100);
            src.FollowPointer();
            var pending = WaitFor<FileDropEvent>(b, e => e.Phase == FileDropPhase.Pending && Math.Abs(e.Position.X - 150) < 1.1f);
            Assert.Near(120, pending.Position.Y, 1.01f);
            Assert.True(src.Drop(), "drop sent");
            var submit = WaitFor<FileDropEvent>(b, e => e.Phase == FileDropPhase.Submit);
            Assert.Near(150, submit.Position.X, 1.01f);
            Assert.True(Pump(() => src.Finished), "XdndFinished");
            Assert.True(src.FinishedAccepted, "target reported success");
            Assert.Equal(1, src.SelectionRequests, "data converted once per drag");
            Report.Add("dnd.same_app", $"target events: {string.Join(" ", b.W.EventCounts.Where(k => k.Key.StartsWith("xdnd")).OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"))}; " +
                $"phases: {string.Join(",", b.Inputs.OfType<FileDropEvent>().Select(e => e.Phase))}; source status={src.StatusCount} version={src.TargetVersion}");
        });
        t.Test("external X client as source (second connection): enter, leave without drop", () =>
        {
            using var other = new LinuxPlatform();
            using var b = new Win("gpx-dnd-target2", 420, 560);
            using var srcWin = new Win("gpx-dnd-ext-source", 0, 0, 10, 10, on: other, show: false);
            using var src = new X11DragSource(srcWin.W, s_paths);
            var o = b.W.ScreenBounds.Origin;
            float s = b.W.ScaleFactor;
            // Under a window manager (Mutter on XWayland) b's MapNotify can come before the point hit-tests to b, so the first
            // XdndEnter would go nowhere. Retry until b is the XdndAware window there; on Xvfb the first try finds it.
            Assert.True(Pump(() => { src.MoveToRoot((int)((o.X + 30) * s), (int)((o.Y + 20) * s)); return src.Target == b.W.XWindow; }, also: other),
                $"no XdndAware window of ours under {o.X + 30},{o.Y + 20} (target {src.Target})");
            var entered = WaitFor<FileDropEvent>(b, e => e.Phase == FileDropPhase.Entered, also: other);
            Assert.SequenceEqual(s_paths, entered.Paths!.Paths);
            Assert.Near(30, entered.Position.X, 1.01f); Assert.Near(20, entered.Position.Y, 1.01f);
            Assert.True(Pump(() => src.Accepted, also: other), "accepted by the other client's window");
            src.MoveToRoot(1270, 1010); // empty root area: the drag leaves the target
            WaitFor<FileDropEvent>(b, e => e.Phase == FileDropPhase.Exited, also: other);
            Assert.Equal(0, b.Inputs.OfType<FileDropEvent>().Count(e => e.Phase == FileDropPhase.Submit), "no drop");
            Assert.False(src.Finished);
            // A second drag from the same external client drops this time.
            src.MoveToRoot((int)((o.X + 40) * s), (int)((o.Y + 40) * s));
            WaitFor<FileDropEvent>(b, e => e.Phase == FileDropPhase.Entered && Math.Abs(e.Position.X - 40) < 1.1f, also: other);
            Assert.True(Pump(() => src.Accepted, also: other));
            Assert.True(src.Drop());
            WaitFor<FileDropEvent>(b, e => e.Phase == FileDropPhase.Submit, also: other);
            Assert.True(Pump(() => src.Finished && src.FinishedAccepted, also: other), "finished");
            Report.Add("dnd.external_client", $"phases: {string.Join(",", b.Inputs.OfType<FileDropEvent>().Select(e => e.Phase))}");
        });
    }

    // ---- RandR displays --------------------------------------------------------------------------------------------------------
    [SupportedOSPlatform("linux")]
    static void Displays(TestRegistry t)
    {
        int expectScreens = int.TryParse(Environment.GetEnvironmentVariable("GPX_TEST_X_SCREENS"), out var n) ? n : 1;
        // Exact geometry (1280x1024 screen 0, expectScreens screens) only on a known Xvfb (Env.KnownXvfb); on a real desktop the
        // same invariants are asserted against whatever monitors the host has.
        bool xvfb = Env.KnownXvfb;
        t.Test("list matches the Xvfb screen configuration", () =>
        {
            var infos = P.DisplayInfos;
            Report.Add("displays.list", string.Join("; ", infos.Select(d =>
                $"id={d.Display.Id} screen={d.Screen} '{d.Name}' {d.DeviceBounds.Width}x{d.DeviceBounds.Height}+{d.DeviceBounds.X}+{d.DeviceBounds.Y} " +
                $"{d.WidthMm}x{d.HeightMm}mm randr_scale={d.RandRScale} refresh={d.Display.RefreshHz} primary={d.Display.IsPrimary} [{d.Source}]")));
            Report.Add("displays.scale", $"{P.ScaleFactor} ({P.ScaleSource})");
            Report.Add("displays.known_xvfb", xvfb);
            if (xvfb) Assert.Equal(expectScreens, infos.Count, "one RandR monitor per Xvfb screen");
            else Assert.True(infos.Count >= 1, "at least one monitor");
            var first = infos[0];
            Assert.True(first.Display.IsPrimary && first.Screen == P.Screen, "default screen's monitor first and primary");
            Assert.True(first.Source.StartsWith("randr 1."), first.Source);
            if (xvfb) Assert.Equal(new IntBounds(0, 0, 1280, 1024), first.DeviceBounds);
            else Assert.True(first.DeviceBounds.Width > 0 && first.DeviceBounds.Height > 0, "primary monitor has a size: " + first.DeviceBounds);
            Assert.Near(first.DeviceBounds.Width / P.ScaleFactor, first.Display.Bounds.Size.Width, 0.01f);
            Assert.True(first.WidthMm > 0 && first.HeightMm > 0, "physical size reported");
            Assert.Equal(X11Displays.DpiFactor(first.DeviceBounds.Width, first.DeviceBounds.Height, first.WidthMm, first.HeightMm) ?? 1f, first.RandRScale);
            Assert.True(first.Display.RefreshHz >= 0, "refresh (0 = server reports none)");
            Assert.Equal(1, infos.Count(d => d.Display.IsPrimary), "exactly one primary");
            Assert.Equal(infos.Count, infos.Select(d => d.Display.Id).Distinct().Count(), "unique ids");
            Assert.SequenceEqual(infos.Select(d => d.Display), ((IPlatformBackend)P).Displays, "IPlatform.Displays");
            if (xvfb && expectScreens == 2)
            {
                Assert.Equal(1, infos[1].Screen); Assert.Equal(new IntBounds(0, 0, 800, 600), infos[1].DeviceBounds);
                Assert.False(infos[1].Display.IsPrimary);
            }
            if (Environment.GetEnvironmentVariable("GPX_X11_SCALE_FACTOR") == "randr")
            {
                Assert.Equal("randr", P.ScaleSource);
                Assert.Equal(first.RandRScale, P.ScaleFactor, "GPX_X11_SCALE_FACTOR=randr uses the primary monitor's RandR scale");
            }
        });
        // The timer was fixed at 60 Hz; upstream reads the mode (XWayland on the test desktop reports 59.96 Hz, 16.677 ms).
        t.Test("regress/x11-frame-interval: the frame timer uses the first CRTC's RandR mode, as upstream's refresh loop", () =>
        {
            if (P.X11 is not { } x11) { Report.Add("displays.frame_interval", "not an X11 platform"); return; }
            Report.Add("displays.frame_interval", $"{P.FrameIntervalMs:F4} ms ({x11.FrameIntervalSource})");
            if (Environment.GetEnvironmentVariable("GPX_FRAME_HZ") is { Length: > 0 }) return;
            double? randr = X11Displays.FirstCrtcFrameIntervalMs(x11.Display, x11.Root);
            Assert.Equal(randr ?? 1000d / 60, P.FrameIntervalMs);
            Assert.Equal(randr is null ? "default 60 Hz" : "randr", x11.FrameIntervalSource);
            var first = P.DisplayInfos[0];
            if (randr is { } ms && P.DisplayInfos.Count == 1 && first.Display.RefreshHz > 0)
                Assert.Near(1000f / first.Display.RefreshHz, (float)ms, 0.002f, "the single monitor's refresh rate");
        });
        t.Test("window screen bounds, move without a window manager, display id", () =>
        {
            // Without a window manager (Xvfb) the window is exactly where it asks to be. With one (a real desktop) the WM places and
            // may decorate or move it, so only the size and a valid display id are asserted and the positions are reported.
            bool wm = WindowManagerRunning(P);
            Report.Add("displays.window_manager", wm);
            using var w = new Win("gpx-pos", 100, 80, 200, 120);
            if (!wm) Assert.True(Pump(() => w.W.ScreenBounds.Origin == new Point(100, 80)), "created at its bounds: " + w.W.ScreenBounds);
            else { Pump(() => false, 300); Report.Add("displays.created_at", w.W.ScreenBounds); }
            w.W.SetScreenPosition(new Point(300, 220));
            if (!wm) Assert.True(Pump(() => w.W.ScreenBounds.Origin == new Point(300, 220)), "moved: " + w.W.ScreenBounds);
            else { Pump(() => false, 300); Report.Add("displays.moved_to", w.W.ScreenBounds); }
            if (!wm) Assert.Equal(P.Displays[0].Id, w.W.DisplayId);
            else Assert.True(P.Displays.Any(d => d.Id == w.W.DisplayId), $"display id {w.W.DisplayId} is one of the host's displays");
            Assert.True(Pump(() => w.W.ScreenBounds.Size == new Size(200, 120)), "size: " + w.W.ScreenBounds);
        });
    }

    // ---- window-manager hints --------------------------------------------------------------------------------------------------
    [SupportedOSPlatform("linux")]
    static unsafe List<(nint Type, nint Window, long[] Data)> ClientMessages(LinuxPlatform listener)
    {
        var list = new List<(nint, nint, long[])>();
        XEvent ev;
        while (X.XPending(listener.Display) > 0)
        {
            X.XNextEvent(listener.Display, &ev);
            if (ev.Type != X.ClientMessage) continue;
            var data = new long[5];
            for (int i = 0; i < 5; i++) data[i] = ev.Ptr(XOff.Client_data + 8 * i);
            list.Add((ev.Ptr(XOff.Client_message_type), ev.Ptr(XOff.Client_window), data));
        }
        return list;
    }

    [SupportedOSPlatform("linux")]
    static void Wm(TestRegistry t)
    {
        t.Test("WM_NORMAL_HINTS min size and fixed size as another client reads them", () =>
        {
            using var other = new LinuxPlatform();
            float s = P.ScaleFactor;
            using var w = new Win("gpx-hints", 40, 300, 320, 200, minSize: new Size(200, 150));
            using var f = new Win("gpx-fixed", 400, 300, 240, 160, resizable: false);
            var (flags, minW, minH, maxW, maxH) = Hints(other, w.W.XWindow);
            Assert.True((flags & X.PMinSize) != 0, "PMinSize set"); Assert.True((flags & X.PMaxSize) == 0, "resizable: no PMaxSize");
            Assert.Equal((int)(200 * s), minW); Assert.Equal((int)(150 * s), minH);
            var fx = Hints(other, f.W.XWindow);
            Assert.True((fx.Flags & X.PMinSize) != 0 && (fx.Flags & X.PMaxSize) != 0, "fixed size: min = max");
            Assert.Equal((int)(240 * s), fx.MinW); Assert.Equal((int)(240 * s), fx.MaxW); Assert.Equal((int)(160 * s), fx.MaxH);
        });
        t.Test("title as WM_NAME and UTF-8 _NET_WM_NAME", () =>
        {
            using var other = new LinuxPlatform();
            using var w = new Win("Gpx ✓ عربي – title", 40, 40);
            Assert.Equal("Gpx ✓ عربي – title", ReadUtf8(other, w.W.XWindow, "_NET_WM_NAME", "UTF8_STRING"));
            w.W.SetTitle("renamed ü");
            Assert.True(Pump(() => ReadUtf8(other, w.W.XWindow, "_NET_WM_NAME", "UTF8_STRING") == "renamed ü"), "updated title");
        });
        t.Test("fullscreen / maximize / minimize send EWMH + ICCCM requests to the root (observed by a listening client)", () =>
        {
            using var listener = new LinuxPlatform();
            X.XSelectInput(listener.Display, listener.Root, (nint)X.SubstructureNotifyMask);
            X.XSync(listener.Display, 0);
            using var w = new Win("gpx-wmreq", 40, 40);
            ClientMessages(listener);
            w.W.ToggleFullscreen(); w.W.Zoom(); w.W.Minimize();
            X.XSync(P.Display, 0);
            List<(nint Type, nint Window, long[] Data)> msgs = [];
            Pump(() => { msgs.AddRange(ClientMessages(listener)); return msgs.Count >= 3; });
            var a = P.X11!.Atoms;
            Assert.True(msgs.Count >= 3, $"{msgs.Count} client messages");
            var fs = msgs.First(m => m.Data[1] == a.NET_WM_STATE_FULLSCREEN);
            Assert.Equal(a.NET_WM_STATE, fs.Type); Assert.Equal(w.W.XWindow, fs.Window);
            Assert.Equal(1L, fs.Data[0], "_NET_WM_STATE_ADD"); Assert.Equal(1L, fs.Data[3], "source indication: normal application");
            var mx = msgs.First(m => m.Data[1] == a.NET_WM_STATE_MAXIMIZED_VERT);
            Assert.Equal((long)a.NET_WM_STATE_MAXIMIZED_HORZ, mx.Data[2]); Assert.Equal(1L, mx.Data[0]);
            var ic = msgs.First(m => m.Type == a.WM_CHANGE_STATE);
            Assert.Equal(3L, ic.Data[0], "IconicState");
            Pump(() => false, 100);
            if (!WindowManagerRunning(P))   // with a real window manager it may apply the requests; then the state is the WM's
                Assert.False(w.W.IsFullscreen || w.W.IsMaximized || w.W.IsMinimized, "no window manager applied anything, so nothing is claimed");
            Report.Add("wm.requests", string.Join("; ", msgs.Select(m => $"{AtomName(P.Display, m.Type)}[{string.Join(",", m.Data.Take(4))}]")));
        });
        t.Test("state follows _NET_WM_STATE / WM_STATE written by a window manager (simulated by another client)", () =>
        {
            // The test plays the window manager from a second client. Under a real window manager (e.g. mutter on XWayland) that WM owns
            // _NET_WM_STATE and rewrites it when it manages the window, so the simulation races it.
            // Nothing tests state tracking under a real window manager (the Xvfb test host runs none); here only the no-WM case is asserted.
            if (WindowManagerRunning(P)) { Report.Add("wm.state_simulation", "not applicable: a real window manager owns _NET_WM_STATE"); return; }
            using var wm = new LinuxPlatform();
            using var w = new Win("gpx-wmstate", 40, 40);
            var a = P.X11!.Atoms;
            SetAtoms(wm, w.W.XWindow, a.NET_WM_STATE, X.XA_ATOM, [a.NET_WM_STATE_FULLSCREEN]);
            Assert.True(Pump(() => w.W.IsFullscreen), "fullscreen after the WM sets _NET_WM_STATE_FULLSCREEN");
            w.Inputs.Clear();
            SetAtoms(wm, w.W.XWindow, a.NET_WM_STATE, X.XA_ATOM, [a.NET_WM_STATE_MAXIMIZED_VERT, a.NET_WM_STATE_MAXIMIZED_HORZ]);
            Assert.True(Pump(() => w.W.IsMaximized && !w.W.IsFullscreen), "maximized, no longer fullscreen");
            SetAtoms(wm, w.W.XWindow, a.WM_STATE, a.WM_STATE, [3, 0]);
            Assert.True(Pump(() => w.W.IsMinimized), "iconic WM_STATE → minimized");
            SetAtoms(wm, w.W.XWindow, a.NET_WM_STATE, X.XA_ATOM, []);
            SetAtoms(wm, w.W.XWindow, a.WM_STATE, a.WM_STATE, [1, 0]);
            Assert.True(Pump(() => !w.W.IsMaximized && !w.W.IsMinimized && !w.W.IsFullscreen), "normal again");
        });
    }

    /// <summary>A window manager runs when the root window carries _NET_SUPPORTING_WM_CHECK (EWMH); Xvfb alone has none.</summary>
    [SupportedOSPlatform("linux")]
    static unsafe bool WindowManagerRunning(LinuxPlatform p)
    {
        nint actual; int fmt; nuint n, after; byte* data = null;
        X.XGetWindowProperty(p.Display, p.Root, X.Atom(p.Display, "_NET_SUPPORTING_WM_CHECK"), 0, 1, 0, 33 /*XA_WINDOW*/, &actual, &fmt, &n, &after, &data);
        try { return data != null && n > 0; }
        finally { if (data != null) X.XFree(data); }
    }

    [SupportedOSPlatform("linux")]
    static unsafe string AtomName(nint d, nint atom) => Utf8Z.Read(X.XGetAtomName(d, atom)) ?? "?";

    [SupportedOSPlatform("linux")]
    static unsafe (long Flags, int MinW, int MinH, int MaxW, int MaxH) Hints(LinuxPlatform other, nint win)
    {
        byte* h = stackalloc byte[XOff.XSizeHints_size];
        new Span<byte>(h, XOff.XSizeHints_size).Clear();
        nint supplied;
        Assert.True(X.XGetWMNormalHints(other.Display, win, h, &supplied) != 0, "XGetWMNormalHints");
        return (*(nint*)(h + XOff.SizeHints_flags), *(int*)(h + XOff.SizeHints_min_width), *(int*)(h + XOff.SizeHints_min_height),
            *(int*)(h + XOff.SizeHints_max_width), *(int*)(h + XOff.SizeHints_max_height));
    }

    [SupportedOSPlatform("linux")]
    static unsafe string? ReadUtf8(LinuxPlatform other, nint win, string prop, string type)
    {
        nint actual; int fmt; nuint n, after; byte* data = null;
        X.XGetWindowProperty(other.Display, win, X.Atom(other.Display, prop), 0, 1024, 0, X.Atom(other.Display, type), &actual, &fmt, &n, &after, &data);
        try { return data == null ? null : System.Text.Encoding.UTF8.GetString(data, (int)n); }
        finally { if (data != null) X.XFree(data); }
    }

    [SupportedOSPlatform("linux")]
    static unsafe void SetAtoms(LinuxPlatform other, nint win, nint prop, nint type, nint[] values)
    {
        fixed (nint* v = values.Length == 0 ? new nint[1] : values)
            X.XChangeProperty(other.Display, win, prop, type, 32, X.PropModeReplace, (byte*)v, values.Length);
        X.XFlush(other.Display);
    }
}
