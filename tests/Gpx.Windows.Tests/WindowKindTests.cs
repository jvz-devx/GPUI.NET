using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>
/// Lane W5 (ACCEPTANCE WC3, Windows part): WindowKind → Win32 style, extended style and owner, as upstream
/// crates/gpui_windows/src/window.rs (WindowsWindow::new) and events.rs (handle_destroy_msg) at zed 7c643f45. The portable group checks
/// the mapping on every OS; the window-kind group reads the bits and the owner back from real HWNDs (hidden windows, never activated)
/// and skips elsewhere.
/// </summary>
#pragma warning disable CA1416 // Windows-only bodies are guarded by W()
static unsafe class WindowKindTests
{
    const uint Thick = WindowKindStyle.WS_THICKFRAME, Max = WindowKindStyle.WS_MAXIMIZEBOX, Min = WindowKindStyle.WS_MINIMIZEBOX,
        Popup = WindowKindStyle.WS_POPUP, Caption = WindowKindStyle.WS_CAPTION, SysMenu = WindowKindStyle.WS_SYSMENU,
        Overlapped = WindowKindStyle.WS_OVERLAPPEDWINDOW, ModalFrame = WindowKindStyle.WS_EX_DLGMODALFRAME,
        AppWindow = WindowKindStyle.WS_EX_APPWINDOW, Topmost = WindowKindStyle.WS_EX_TOPMOST, ToolWindow = WindowKindStyle.WS_EX_TOOLWINDOW;

    static string Hex(uint v) => "0x" + v.ToString("X8");
    static void Has(uint value, uint bits, string what) => Assert.True((value & bits) == bits, $"{what}: {Hex(value)} lacks {Hex(bits & ~value)}");
    static void Lacks(uint value, uint bits, string what) => Assert.True((value & bits) == 0, $"{what}: {Hex(value)} has {Hex(value & bits)}");

    static WindowsPlatform P => Shared.Platform;

    sealed class FailingFactory(Action checkWindow) : IRendererFactory
    {
        public string Name => "wgpu";
        public bool Supports(SurfaceKind kind)
        {
            checkWindow();
            throw new InvalidOperationException("injected renderer lookup failure");
        }
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (reads style, extended style and owner back from a Win32 HWND)");
    }

    static uint Style(nint hwnd) => (uint)User32.GetWindowLongPtrW(hwnd, User32.GWL_STYLE);
    static uint ExStyle(nint hwnd) => (uint)User32.GetWindowLongPtrW(hwnd, User32.GWL_EXSTYLE);
    static nint Owner(nint hwnd) => User32.GetWindow(hwnd, User32.GW_OWNER);
    static bool Enabled(nint hwnd) => User32.IsWindowEnabled(hwnd) != 0;

    static WindowsWindow Open(WindowKind kind, string title, Bounds? bounds = null, bool resizable = true, bool minimizable = true) =>
        (WindowsWindow)P.OpenWindow(new WindowOptions
        {
            Title = title, Kind = kind, Show = false, Focus = false, Resizable = resizable, Minimizable = minimizable,
            Bounds = bounds ?? new Bounds(new Point(60, 60), new Size(320, 200)),
        });

    /// <summary>Opens a Dialog whose owner lookup returns <paramref name="owner"/> instead of GetActiveWindow.</summary>
    static WindowsWindow OpenDialog(nint owner, string title, Bounds? bounds = null)
    {
        WindowsWindow.DialogOwnerSourceForTests = () => owner;
        try { return Open(WindowKind.Dialog, title, bounds); }
        finally { WindowsWindow.DialogOwnerSourceForTests = null; }
    }

    static void PumpUntil(Func<bool> cond, int timeoutMs = 2000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.ElapsedMilliseconds < timeoutMs) { P.PumpMessages(); Thread.Sleep(2); }
        P.PumpMessages();
    }

    public static void Register(TestRegistry t)
    {
        t.Group("portable", t =>
        {
            t.Test("window-kind/style: Dialog = WS_POPUP|WS_CAPTION|WS_SYSMENU|WS_THICKFRAME|WS_MAXIMIZEBOX|WS_MINIMIZEBOX + WS_EX_DLGMODALFRAME, no WS_EX_APPWINDOW (upstream window.rs)", () =>
            {
                var (s, ex) = WindowKindStyle.For(WindowKind.Dialog, resizable: true, minimizable: true);
                Assert.Equal(Hex(Popup | Caption | SysMenu | Thick | Max | Min), Hex(s));
                Assert.Equal(Hex(ModalFrame), Hex(ex));
                Assert.True(WindowKindStyle.IsModalOwned(WindowKind.Dialog), "Dialog is owned + modal");
            });
            t.Test("window-kind/style: Dialog not resizable drops WS_THICKFRAME|WS_MAXIMIZEBOX, not minimizable drops WS_MINIMIZEBOX", () =>
            {
                var (s1, _) = WindowKindStyle.For(WindowKind.Dialog, resizable: false, minimizable: true);
                Assert.Equal(Hex(Popup | Caption | SysMenu | Min), Hex(s1));
                var (s2, _) = WindowKindStyle.For(WindowKind.Dialog, resizable: true, minimizable: false);
                Assert.Equal(Hex(Popup | Caption | SysMenu | Thick | Max), Hex(s2));
                var (s3, _) = WindowKindStyle.For(WindowKind.Dialog, resizable: false, minimizable: false);
                Assert.Equal(Hex(Popup | Caption | SysMenu), Hex(s3));
            });
            t.Test("window-kind/style: Floating = Normal (WS_OVERLAPPEDWINDOW + WS_EX_APPWINDOW, no owner, no WS_EX_TOPMOST), as upstream at the pin", () =>
            {
                foreach (var (r, m) in new[] { (true, true), (false, true), (true, false), (false, false) })
                    Assert.Equal(WindowKindStyle.For(WindowKind.Normal, r, m), WindowKindStyle.For(WindowKind.Floating, r, m));
                var (s, ex) = WindowKindStyle.For(WindowKind.Floating, true, true);
                Assert.Equal(Hex(Overlapped), Hex(s));
                Assert.Equal(Hex(AppWindow), Hex(ex));
                Assert.False(WindowKindStyle.IsModalOwned(WindowKind.Floating), "Floating is not owned");
                Assert.False(WindowKindStyle.IsModalOwned(WindowKind.Normal), "Normal is not owned");
            });
            t.Test("window-kind/style: PopUp keeps its taskbar window style (WS_POPUP + WS_EX_APPWINDOW, not owned)", () =>
            {
                var (s, ex) = WindowKindStyle.For(WindowKind.PopUp, true, true);
                Assert.Equal(Hex(Popup), Hex(s));
                Assert.Equal(Hex(AppWindow), Hex(ex));
                Assert.False(WindowKindStyle.IsModalOwned(WindowKind.PopUp), "PopUp is not owned");
            });
        });

        t.Group("window-kind", t =>
        {
            W(t, "movable/StartWindowMove posts a caption drag only for a movable HWND", () =>
            {
                foreach (bool movable in new[] { false, true })
                {
                    using var window = (WindowsWindow)P.OpenWindow(new WindowOptions
                    {
                        Movable = movable, Show = false, Focus = false, Bounds = new Bounds(60, 60, 80, 60)
                    });
                    MSG msg = default;
                    Assert.Equal(0, User32.PeekMessageW(&msg, window.Hwnd, WM.NCLBUTTONDOWN, WM.NCLBUTTONDOWN, User32.PM_REMOVE));
                    window.StartWindowMove();
                    // Remove the message before assertions or dispatch. DefWindowProc must never enter its modal drag loop.
                    bool posted = User32.PeekMessageW(&msg, window.Hwnd, WM.NCLBUTTONDOWN, WM.NCLBUTTONDOWN, User32.PM_REMOVE) != 0;
                    Assert.Equal(movable, posted);
                    if (posted)
                    {
                        Assert.Equal(window.Hwnd, msg.hwnd);
                        Assert.Equal(WM.NCLBUTTONDOWN, msg.message);
                        Assert.Equal((nuint)User32.HTCAPTION, msg.wParam);
                    }
                }
            });

            W(t, "dialog/hwnd style and extended style read back (GWL_STYLE, GWL_EXSTYLE) match upstream", () =>
            {
                using var dlg = OpenDialog(0, "w5-dialog-style");
                uint s = Style(dlg.Hwnd), ex = ExStyle(dlg.Hwnd);
                Has(s, Popup | Caption | SysMenu | Thick | Max | Min, "dialog style");
                Has(ex, ModalFrame, "dialog ex-style");
                Lacks(ex, AppWindow | Topmost | ToolWindow, "dialog ex-style");
                Assert.Equal(Hex(Popup | Caption | SysMenu | Thick | Max | Min), Hex(dlg.CreationStyle.Style));
            });

            W(t, "dialog/not resizable, not minimizable: no WS_THICKFRAME, WS_MAXIMIZEBOX or WS_MINIMIZEBOX on the HWND", () =>
            {
                WindowsWindow.DialogOwnerSourceForTests = () => 0;
                try
                {
                    using var dlg = Open(WindowKind.Dialog, "w5-dialog-fixed", resizable: false, minimizable: false);
                    uint s = Style(dlg.Hwnd);
                    Has(s, Popup | Caption | SysMenu, "fixed dialog style");
                    Lacks(s, Thick | Max | Min, "fixed dialog style");
                }
                finally { WindowsWindow.DialogOwnerSourceForTests = null; }
            });

            W(t, "dialog/owner: the active window owns the dialog (GW_OWNER) and is disabled while it is open, enabled again after WM_CLOSE", () =>
            {
                using var owner = Open(WindowKind.Normal, "w5-owner");
                Assert.True(Enabled(owner.Hwnd), "owner enabled before");
                var dlg = OpenDialog(owner.Hwnd, "w5-dialog-owned");
                try
                {
                    Assert.Equal(owner.Hwnd, Owner(dlg.Hwnd), "GW_OWNER");
                    Assert.Equal(owner.Hwnd, dlg.DialogOwner, "DialogOwner");
                    Assert.False(Enabled(owner.Hwnd), "owner disabled while the dialog is open (modal, as upstream)");
                    nint hwnd = dlg.Hwnd;
                    User32.PostMessageW(hwnd, WM.CLOSE, 0, 0); // synthetic, same message as the close button
                    PumpUntil(() => User32.IsWindow(hwnd) == 0);
                    Assert.True(User32.IsWindow(hwnd) == 0, "dialog destroyed");
                    Assert.True(Enabled(owner.Hwnd), "owner enabled again after the dialog was destroyed");
                    Assert.Equal((nint)0, dlg.DialogOwner, "owner released");
                }
                finally { dlg.Dispose(); }
            });

            W(t, "dialog/owner: Dispose (DestroyWindow without WM_CLOSE) also enables the owner", () =>
            {
                using var owner = Open(WindowKind.Normal, "w5-owner-dispose");
                var dlg = OpenDialog(owner.Hwnd, "w5-dialog-dispose");
                Assert.False(Enabled(owner.Hwnd), "disabled while open");
                dlg.Dispose();
                Assert.True(Enabled(owner.Hwnd), "enabled after Dispose");
            });

            W(t, "dialog/owner: no active window: unowned dialog, nothing disabled", () =>
            {
                using var other = Open(WindowKind.Normal, "w5-bystander");
                using var dlg = OpenDialog(0, "w5-dialog-unowned");
                Assert.Equal((nint)0, Owner(dlg.Hwnd), "GW_OWNER");
                Assert.Equal((nint)0, dlg.DialogOwner, "DialogOwner");
                Assert.True(Enabled(other.Hwnd), "other windows stay enabled");
            });

            W(t, "dialog/owner: without the test hook the owner is GetActiveWindow() at open (0 → unowned)", () =>
            {
                nint active = User32.GetActiveWindow();
                Console.WriteLine($"   GetActiveWindow() before open: 0x{active:X}");
                var dlg = Open(WindowKind.Dialog, "w5-dialog-real-owner");
                try
                {
                    Assert.Equal(active, Owner(dlg.Hwnd), "GW_OWNER");
                    if (active != 0) Assert.False(Enabled(active), "active window disabled while open");
                }
                finally { dlg.Dispose(); }
                if (active != 0) Assert.True(Enabled(active), "active window enabled again");
            });

            W(t, "dialog/initialization failure destroys the HWND and enables its owner", () =>
            {
                using var owner = Open(WindowKind.Normal, "w5-owner-rollback");
                using var rendererOverride = Shared.WithoutRendererOverride();
                var previous = Renderers.Find("wgpu") ?? throw new InvalidOperationException("missing test renderer");
                var before = P.Windows.Keys.ToHashSet();
                nint hwnd = 0;
                Renderers.Register(new FailingFactory(() =>
                {
                    hwnd = P.Windows.Keys.Single(h => !before.Contains(h));
                    Assert.Equal(owner.Hwnd, Owner(hwnd));
                    Assert.False(Enabled(owner.Hwnd), "owner disabled during setup");
                }));
                try
                {
                    var error = Assert.Throws<InvalidOperationException>(() => OpenDialog(owner.Hwnd, "w5-failed-dialog"));
                    Assert.Equal("injected renderer lookup failure", error.Message);
                    Assert.True(hwnd != 0 && User32.IsWindow(hwnd) == 0, "partially initialized HWND destroyed");
                    Assert.True(before.SetEquals(P.Windows.Keys), "platform registry restored");
                    Assert.True(Enabled(owner.Hwnd), "owner enabled after failure");
                }
                finally { Renderers.Register(previous); }
            });

            W(t, "dialog/owner closed first: Win32 destroys the owned dialog with it and OnClose runs", () =>
            {
                var owner = Open(WindowKind.Normal, "w5-owner-first");
                var dlg = OpenDialog(owner.Hwnd, "w5-dialog-orphan");
                bool closed = false;
                dlg.OnClose = () => closed = true;
                nint dh = dlg.Hwnd;
                try
                {
                    owner.Close();
                    PumpUntil(() => closed);
                    Assert.True(closed, "dialog OnClose ran");
                    Assert.True(User32.IsWindow(dh) == 0, "dialog HWND destroyed");
                    Assert.Equal((nint)0, dlg.DialogOwner, "owner released");
                }
                finally { dlg.Dispose(); owner.Dispose(); }
            });

            W(t, "dialog/client size: Bounds are the client area with the dialog frame; Resize keeps the client size", () =>
            {
                using var dlg = OpenDialog(0, "w5-dialog-size", new Bounds(new Point(80, 80), new Size(300, 180)));
                Assert.Near(300, dlg.ContentSize.Width, 1.0f); Assert.Near(180, dlg.ContentSize.Height, 1.0f);
                dlg.Resize(new Size(260, 150));
                Assert.Near(260, dlg.ContentSize.Width, 1.0f); Assert.Near(150, dlg.ContentSize.Height, 1.0f);
            });

            W(t, "dialog/without Bounds: centred in the primary monitor's work area, not at 0,0", () =>
            {
                WindowsWindow.DialogOwnerSourceForTests = () => 0;
                WindowsWindow dlg;
                try { dlg = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "w5-dialog-centred", Kind = WindowKind.Dialog, Show = false, Focus = false }); }
                finally { WindowsWindow.DialogOwnerSourceForTests = null; }
                using (dlg)
                {
                    nint monitor = User32.MonitorFromWindow(0, User32.MONITOR_DEFAULTTOPRIMARY);
                    var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
                    Assert.True(User32.GetMonitorInfoW(monitor, &info) != 0, "GetMonitorInfoW");
                    RECT wr; User32.GetWindowRect(dlg.Hwnd, &wr);
                    var work = info.rcWork;
                    int w = wr.right - wr.left, h = wr.bottom - wr.top;
                    int ex = work.left + Math.Max(0, (work.right - work.left - w) / 2), ey = work.top + Math.Max(0, (work.bottom - work.top - h) / 2);
                    Console.WriteLine($"   work=({work.left},{work.top},{work.right},{work.bottom}) window=({wr.left},{wr.top},{wr.right},{wr.bottom})");
                    Assert.Equal(ex, wr.left, "left"); Assert.Equal(ey, wr.top, "top");
                }
            });

            W(t, "floating/hwnd style and extended style equal Normal's, unowned, not WS_EX_TOPMOST (as upstream at the pin)", () =>
            {
                using var normal = Open(WindowKind.Normal, "w5-normal");
                using var floating = Open(WindowKind.Floating, "w5-floating");
                Assert.Equal(Hex(Style(normal.Hwnd)), Hex(Style(floating.Hwnd)), "style");
                Assert.Equal(Hex(ExStyle(normal.Hwnd)), Hex(ExStyle(floating.Hwnd)), "ex-style");
                Has(ExStyle(floating.Hwnd), AppWindow, "floating ex-style");
                Lacks(ExStyle(floating.Hwnd), Topmost | ModalFrame, "floating ex-style");
                Assert.Equal((nint)0, Owner(floating.Hwnd), "GW_OWNER");
                Assert.True(Enabled(normal.Hwnd), "nothing disabled");
            });

            W(t, "popup/hwnd style unchanged (WS_POPUP + WS_EX_APPWINDOW), unowned, nothing disabled", () =>
            {
                using var owner = Open(WindowKind.Normal, "w5-popup-bystander");
                using var popup = Open(WindowKind.PopUp, "w5-popup");
                Has(Style(popup.Hwnd), Popup, "popup style");
                Lacks(Style(popup.Hwnd), Caption | Thick, "popup style");
                Has(ExStyle(popup.Hwnd), AppWindow, "popup ex-style");
                Assert.Equal((nint)0, Owner(popup.Hwnd), "GW_OWNER");
                Assert.True(Enabled(owner.Hwnd), "nothing disabled");
            });
        });
    }
}
