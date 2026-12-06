using System.Runtime.InteropServices;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>
/// System integration members of the Win32 platform/window (agent A's PARITY 3.x contract): displays, screen position,
/// fullscreen, appearance, keyboard layout. Hidden windows, read-only system queries; nothing here opens a browser or Explorer
/// (OpenUrl/RevealPath are not run: they would launch other apps on the test machine).
/// </summary>
#pragma warning disable CA1416 // every body runs only on Windows
static unsafe class SystemTests
{
    static WindowsPlatform P => Shared.Platform;

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (Win32 system integration)");
    }

    static WindowsWindow Open() => (WindowsWindow)P.OpenWindow(new WindowOptions
        { Title = "gpx-system-test", Show = false, Focus = false, Bounds = new Bounds(new Point(60, 60), new Size(300, 200)) });

    static void Near(Bounds expected, Bounds actual, string what)
    {
        if (MathF.Abs(expected.Origin.X - actual.Origin.X) > 1 || MathF.Abs(expected.Origin.Y - actual.Origin.Y) > 1 ||
            MathF.Abs(expected.Size.Width - actual.Size.Width) > 1 || MathF.Abs(expected.Size.Height - actual.Size.Height) > 1)
            Assert.Fail($"{what}: expected {expected}, got {actual}");
    }

    static nint WaitDialog(WindowsWindow w)
    {
        for (int i = 0; i < 500; i++) { Shared.Pump(); if (w.ActivePromptDialog is var d and not 0) return d; Thread.Sleep(10); }
        Assert.Fail("no task dialog appeared within 5 s");
        return 0;
    }

    static void WaitTask(Task task, string what)
    {
        for (int i = 0; i < 500 && !task.IsCompleted; i++) { Shared.Pump(); Thread.Sleep(10); }
        Assert.True(task.IsCompleted, what + ": prompt task did not complete within 5 s");
    }

    static void Click(nint dialog, int buttonId) => User32.PostMessageW(dialog, TaskDialogApi.TDM_CLICK_BUTTON, (nuint)(nint)buttonId, 0);

    public static void Register(TestRegistry t)
    {
        W(t, "system/displays: one primary, positive scale, window's display is listed, App sees the same list", () =>
        {
            var ds = P.Displays;
            Console.WriteLine("   displays: " + string.Join("; ", ds.Select(d => $"id={d.Id} primary={d.IsPrimary} bounds={d.Bounds} visible={d.VisibleBounds} scale={d.ScaleFactor} hz={d.RefreshHz}")));
            Assert.True(ds.Count >= 1, "at least one monitor");
            Assert.Equal(1, ds.Count(d => d.IsPrimary));
            foreach (var d in ds)
            {
                Assert.True(d.ScaleFactor >= 1f, $"scale {d.ScaleFactor}");
                Assert.True(d.Bounds.Size.Width > 0 && d.Bounds.Size.Height > 0, "non-empty bounds");
                Assert.True(d.VisibleBounds.Size.Width <= d.Bounds.Size.Width + 0.5f && d.VisibleBounds.Size.Height <= d.Bounds.Size.Height + 0.5f, "work area inside monitor");
            }
            var w = Open();
            try { Assert.True(ds.Any(d => d.Id == w.DisplayId), $"window display {w.DisplayId} listed"); }
            finally { w.Close(); Shared.Pump(); }
            Assert.Equal(ds.Count, Shared.Application.App.Displays.Count);
        });

        W(t, "system/window: SetScreenPosition puts the client origin there; ScreenBounds reports it; min/max/edited states", () =>
        {
            var w = Open();
            try
            {
                int moves = 0;
                w.OnMoved = () => moves++;
                w.SetScreenPosition(new Point(150, 130));
                Assert.Equal(1, moves);
                w.Resize(new Size(320, 210));
                Assert.Equal(1, moves); // a resize is not a move
                var b = w.ScreenBounds;
                Console.WriteLine($"   screen bounds after SetScreenPosition(150,130): {b}");
                Assert.True(MathF.Abs(b.Origin.X - 150) <= 1 && MathF.Abs(b.Origin.Y - 130) <= 1, $"origin {b.Origin}");
                Assert.True(MathF.Abs(b.Size.Width - w.ContentSize.Width) < 0.01f, "size = content size");
                Assert.False(w.IsMinimized, "not minimized");
                Assert.False(w.IsMaximized, "not maximized");
                Assert.False(w.IsEdited, "not edited");
                w.SetEdited(true);
                Assert.True(w.IsEdited, "edited flag round-trips");
            }
            finally { w.Close(); Shared.Pump(); }
        });

        W(t, "system/fullscreen: covers the monitor, borderless; toggling back restores size and style; stays hidden", () =>
        {
            var w = Open();
            try
            {
                var before = w.ContentSize;
                nint style = User32.GetWindowLongPtrW(w.Hwnd, User32.GWL_STYLE);
                var display = P.Displays.First(d => d.Id == w.DisplayId);
                w.ToggleFullscreen();
                Shared.Pump();
                Assert.True(w.IsFullscreen, "fullscreen flag");
                var full = w.ContentSize;
                Console.WriteLine($"   fullscreen content {full} on display {display.Bounds.Size} (scale {display.ScaleFactor})");
                Assert.True(MathF.Abs(full.Width - display.Bounds.Size.Width) <= 1 && MathF.Abs(full.Height - display.Bounds.Size.Height) <= 1, "client = monitor");
                Assert.Equal(0L, (long)(User32.GetWindowLongPtrW(w.Hwnd, User32.GWL_STYLE) & (nint)User32.WS_VISIBLE));
                w.ToggleFullscreen();
                Shared.Pump();
                Assert.False(w.IsFullscreen, "left fullscreen");
                Assert.True(MathF.Abs(w.ContentSize.Width - before.Width) <= 1 && MathF.Abs(w.ContentSize.Height - before.Height) <= 1, $"size restored: {w.ContentSize} vs {before}");
                Assert.Equal((long)style, (long)User32.GetWindowLongPtrW(w.Hwnd, User32.GWL_STYLE));
            }
            finally { w.Close(); Shared.Pump(); }
        });

        W(t, "system/window options (PARITY 2.1.6): Minimizable, DisplayId centering, Fullscreen and Maximized start with restore bounds, AppId as AppUserModelID", () =>
        {
            var noMin = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "gpx-nomin", Show = false, Focus = false, Minimizable = false,
                Bounds = new Bounds(new Point(60, 60), new Size(300, 200)) });
            try
            {
                long style = User32.GetWindowLongPtrW(noMin.Hwnd, User32.GWL_STYLE);
                Assert.True((style & User32.WS_MINIMIZEBOX) == 0, "Minimizable=false drops WS_MINIMIZEBOX");
                Assert.True((style & User32.WS_MAXIMIZEBOX) != 0, "maximize box kept");
            }
            finally { noMin.Close(); Shared.Pump(); }

            var primary = P.Displays.First(d => d.IsPrimary);
            var centered = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "gpx-centered", Show = false, Focus = false, DisplayId = primary.Id });
            try
            {
                Assert.Equal(primary.Id, centered.DisplayId);
                var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
                User32.GetMonitorInfoW(WindowsPlatform.MonitorById(primary.Id), &info);
                RECT wr; User32.GetWindowRect(centered.Hwnd, &wr);
                int dl = wr.left - info.rcWork.left, dr = info.rcWork.right - wr.right, dt = wr.top - info.rcWork.top, db = info.rcWork.bottom - wr.bottom;
                var work = info.rcWork;
                Console.WriteLine($"   work area {work.right - work.left}x{work.bottom - work.top}; default content {centered.ContentSize}; centered frame margins l={dl} r={dr} t={dt} b={db}");
                // Work-area aware (lane W3): the default size (1024x700) shrinks so the whole frame fits a small work area (a Windows test VM: 640x432).
                Assert.True(dl >= 0 && dr >= 0 && dt >= 0 && db >= 0, "the default frame fits inside the work area");
                Assert.True(Math.Abs(dl - dr) <= 1 && Math.Abs(dt - db) <= 1, "frame centered in the work area");
                bool roomy = work.right - work.left >= 1100 * centered.ScaleFactor && work.bottom - work.top >= 800 * centered.ScaleFactor;
                if (roomy) Assert.True(MathF.Abs(centered.ContentSize.Width - 1024) <= 1 && MathF.Abs(centered.ContentSize.Height - 700) <= 1, $"full default size on a large work area, got {centered.ContentSize}");
            }
            finally { centered.Close(); Shared.Pump(); }

            var restore = new Bounds(new Point(80, 90), new Size(320, 220));
            var full = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "gpx-full", Show = false, Focus = false, Bounds = restore, StartState = WindowStartState.Fullscreen });
            try
            {
                Assert.True(full.IsFullscreen, "opened fullscreen");
                var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
                User32.GetMonitorInfoW(User32.MonitorFromWindow(full.Hwnd, User32.MONITOR_DEFAULTTONEAREST), &info);
                RECT wr; User32.GetWindowRect(full.Hwnd, &wr);
                Assert.Equal(info.rcMonitor.right - info.rcMonitor.left, wr.right - wr.left);
                Assert.Equal(info.rcMonitor.bottom - info.rcMonitor.top, wr.bottom - wr.top);
                var fullRestore = full.RestoreBounds;
                full.ToggleFullscreen();
                Assert.True(MathF.Abs(full.ContentSize.Width - 320) <= 1 && MathF.Abs(full.ContentSize.Height - 220) <= 1, $"restored to the Bounds size, got {full.ContentSize}");
                Near(full.ScreenBounds, fullRestore, "RestoreBounds while fullscreen = bounds after leaving it");
            }
            finally { full.Close(); Shared.Pump(); }

            var grouped = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "gpx-appid", Show = false, Focus = false, AppId = "Gpx.Tests.WindowAppId", Bounds = restore });
            try
            {
                Assert.Equal(0, grouped.AppIdResult);
                Assert.Equal("Gpx.Tests.WindowAppId", PropSys.GetAppUserModelId(grouped.Hwnd));
            }
            finally { grouped.Close(); Shared.Pump(); }

            var max = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "gpx-max", Show = false, Focus = false, Bounds = restore, StartState = WindowStartState.Maximized });
            try
            {
                Assert.False(max.IsMaximized, "hidden: maximized when first shown");
                max.Activate();
                Shared.Pump();
                Assert.True(max.IsMaximized, "maximized on first show");
                var maxRestore = max.RestoreBounds;
                Console.WriteLine($"   maximized: screen bounds {max.ScreenBounds}, restore bounds {maxRestore}");
                User32.ShowWindow(max.Hwnd, User32.SW_RESTORE);
                Shared.Pump();
                Near(max.ScreenBounds, maxRestore, "RestoreBounds while maximized = bounds after SW_RESTORE");
                Near(max.ScreenBounds, max.RestoreBounds, "RestoreBounds of a normal window = ScreenBounds");
                max.PlaySystemBell(); // MessageBeep(MB_OK): only checks that it returns
                Assert.True(MathF.Abs(max.ContentSize.Width - 320) <= 1 && MathF.Abs(max.ContentSize.Height - 220) <= 1, $"restores to the Bounds size, got {max.ContentSize}");
            }
            finally { max.Close(); Shared.Pump(); }
        });

        t.Test("system/default size (portable): 1024x700 shrinks so client + frame fit the work area; never below 1 px", () =>
        {
            var frame = new RECT { left = -8, top = -31, right = 8, bottom = 8 }; // AdjustWindowRectEx insets of an overlapped window at 96 dpi
            var big = new RECT { left = 0, top = 0, right = 1920, bottom = 1040 };
            Assert.Equal(new Size(1024, 700), WindowsWindow.FitDefault(new Size(1024, 700), big, frame, 1f));
            var smallWorkArea = new RECT { left = 0, top = 0, right = 640, bottom = 432 };   // 640x480 display, 48 px taskbar
            Assert.Equal(new Size(624, 393), WindowsWindow.FitDefault(new Size(1024, 700), smallWorkArea, frame, 1f));
            var scaled = new RECT { left = 0, top = 0, right = 1280, bottom = 720 };
            Assert.Equal(new Size(628, 331), WindowsWindow.FitDefault(new Size(1024, 700), scaled, new RECT { left = -12, top = -45, right = 12, bottom = 12 }, 2f));
            Assert.Equal(new Size(1, 1), WindowsWindow.FitDefault(new Size(1024, 700), new RECT(), frame, 1f));
        });

        W(t, "system/window larger than the work area: explicit Bounds are not clamped to the work area (as upstream gpui_windows); the client keeps the asked size up to the system maximum tracking size and the frame overhangs", () =>
        {
            var primary = P.Displays.First(d => d.IsPrimary);
            var work = primary.VisibleBounds;
            // Client fits the work area, the frame (title bar + borders) does not: what upstream creates as asked.
            var asked = new Size(MathF.Floor(work.Size.Width - 40), MathF.Floor(work.Size.Height - 10));
            var w = (WindowsWindow)P.OpenWindow(new WindowOptions { Title = "gpx-oversize", Show = false, Focus = false,
                Bounds = new Bounds(work.Origin, asked) });
            try
            {
                // Lane B1: like upstream, the product leaves WM_GETMINMAXINFO's ptMaxTrackSize at the system default
                // (SM_CXMAXTRACK/SM_CYMAXTRACK: the virtual screen plus a few px), so Windows caps the frame there. On a display without a
                // taskbar (the session-0 1024x768 virtual display: work area = monitor) the asked frame is taller than that cap and the
                // client comes out a few px shorter; with a taskbar (console, 640x480) the cap is not reached and the client is as asked.
                RECT wr; User32.GetWindowRect(w.Hwnd, &wr);
                int frameW = wr.right - wr.left, frameH = wr.bottom - wr.top;
                var client = w.DevicePixelSize;
                int ncW = frameW - client.Width, ncH = frameH - client.Height;
                var (maxTrackW, maxTrackH) = MaxTrack.For(w.Dpi);
                float scale = w.ScaleFactor;
                int askedW = (int)MathF.Round(asked.Width * scale), askedH = (int)MathF.Round(asked.Height * scale);
                var expected = new Size(Math.Min(askedW, maxTrackW - ncW) / scale, Math.Min(askedH, maxTrackH - ncH) / scale);
                Console.WriteLine($"   work area {work}; asked content {asked}; got content {w.ContentSize}; frame {frameW}x{frameH}; " +
                    $"max track {maxTrackW}x{maxTrackH} at {w.Dpi} dpi; expected content {expected}{(expected != asked ? " (capped by the max track size)" : "")}");
                Assert.True(frameW <= maxTrackW && frameH <= maxTrackH, $"frame {frameW}x{frameH} within the system max track size {maxTrackW}x{maxTrackH}");
                Assert.True(MathF.Abs(w.ContentSize.Width - expected.Width) <= 1 && MathF.Abs(w.ContentSize.Height - expected.Height) <= 1, $"content size as asked (capped only by the max track size): expected {expected}, got {w.ContentSize}");
                Assert.True(frameH / scale > work.Size.Height, "the frame is taller than the work area (not clamped to it)");
            }
            finally { w.Close(); Shared.Pump(); }
        });

        W(t, "system/fullscreen with a menu bar: the menu bar is detached while fullscreen (client = monitor) and comes back on exit; SetMenus([]) removes it", () =>
        {
            var w = Open();
            try
            {
                P.SetMenus([new PlatformMenu("File", [new PlatformMenuItem("Quit", OsAction: "quit")])]);
                Shared.Pump();
                Assert.True(User32.GetMenu(w.Hwnd) != 0, "menu bar attached");
                var before = w.ContentSize;
                w.ToggleFullscreen();
                Shared.Pump();
                var display = P.Displays.First(d => d.Id == w.DisplayId);
                Assert.Equal((nint)0, User32.GetMenu(w.Hwnd), "no menu bar while fullscreen");
                Assert.True(MathF.Abs(w.ContentSize.Width - display.Bounds.Size.Width) <= 1 && MathF.Abs(w.ContentSize.Height - display.Bounds.Size.Height) <= 1, $"client = monitor, got {w.ContentSize}");
                w.ToggleFullscreen();
                Shared.Pump();
                Assert.True(User32.GetMenu(w.Hwnd) == w.MenuHandle && w.MenuHandle != 0, "menu bar back after fullscreen");
                Assert.True(MathF.Abs(w.ContentSize.Width - before.Width) <= 1 && MathF.Abs(w.ContentSize.Height - before.Height) <= 1, $"size restored: {w.ContentSize} vs {before}");
                P.SetMenus([]);
                Shared.Pump();
                Assert.Equal((nint)0, User32.GetMenu(w.Hwnd), "SetMenus([]) removes the menu bar");
            }
            finally { P.SetMenus([]); w.Close(); Shared.Pump(); }
        });

        t.Test("system/power (portable): GUID_POWER_SAVING_STATUS payload: 4-byte 1/0 → on/off; other GUID, length or value → ignored", () =>
        {
            byte* b = stackalloc byte[24];
            void Make(Guid g, uint length, uint value) { *(Guid*)b = g; *(uint*)(b + 16) = length; *(uint*)(b + 20) = value; }
            Make(PowerSettings.GUID_POWER_SAVING_STATUS, 4, 1); Assert.True(PowerSettings.PowerSavingStatus(b) == true, "1 = on");
            Make(PowerSettings.GUID_POWER_SAVING_STATUS, 4, 0); Assert.True(PowerSettings.PowerSavingStatus(b) == false, "0 = off");
            Make(PowerSettings.GUID_POWER_SAVING_STATUS, 4, 2); Assert.Null(PowerSettings.PowerSavingStatus(b));
            Make(PowerSettings.GUID_POWER_SAVING_STATUS, 1, 1); Assert.Null(PowerSettings.PowerSavingStatus(b));
            Make(Guid.Empty, 4, 1); Assert.Null(PowerSettings.PowerSavingStatus(b));
            Assert.Null(PowerSettings.PowerSavingStatus(null));
            Assert.Equal("e00958c0-c213-4ace-ac77-fecced2eeea5", PowerSettings.GUID_POWER_SAVING_STATUS.ToString());
        });

        W(t, "system/power: Battery Saver → PowerMode LowPower/HighPower like upstream; callbacks run on the UI thread after the notification, only on a change; registration succeeds", () =>
        {
            IPlatform ip = P;
            var initial = ip.PowerMode;
            Console.WriteLine($"   power mode at start: {initial}");
            Assert.True(initial is PowerMode.LowPower or PowerMode.HighPower, "Windows reports LowPower or HighPower (never Unknown), as upstream");
            int fired = 0, onUiThread = 0;
            ip.OnPowerModeChange(() => { fired++; if (P.Dispatcher.IsMainThread) onUiThread++; });
            Shared.Pump();
            Assert.True(P.PowerNotificationRegistered, $"PowerSettingRegisterNotification(GUID_POWER_SAVING_STATUS) failed: {P.PowerRegistrationError}");
            fired = 0; onUiThread = 0; // registration may deliver the current value (no change: nothing fires)
            byte* b = stackalloc byte[24];
            *(Guid*)b = PowerSettings.GUID_POWER_SAVING_STATUS; *(uint*)(b + 16) = 4;
            bool startLow = initial == PowerMode.LowPower;
            try
            {
                *(uint*)(b + 20) = startLow ? 0u : 1u;
                var flip = new Thread(() => P.OnPowerSetting(b)); // the OS calls from a system thread
                flip.Start(); flip.Join();
                Assert.Equal(0, fired, "nothing runs inside the notification");
                Shared.Pump();
                Assert.Equal(1, fired, "one callback for the change");
                Assert.Equal(1, onUiThread, "on the UI thread");
                Assert.Equal(startLow ? PowerMode.HighPower : PowerMode.LowPower, ip.PowerMode);
                P.OnPowerSetting(b); Shared.Pump();
                Assert.Equal(1, fired, "same value again: no callback");
            }
            finally
            {
                *(uint*)(b + 20) = startLow ? 1u : 0u; // restore the real state
                P.OnPowerSetting(b); Shared.Pump();
            }
            Assert.Equal(initial, ip.PowerMode, "restored");
            Assert.Equal(ThermalState.Nominal, ip.ThermalState, "no thermal API on Windows (upstream: Nominal)");
        });

        W(t, "system/prompt (PARITY 3.3.4): owned task dialog, answers by index, Escape only with a Cancel button, a new prompt or closing the window cancels the open one", () =>
        {
            Console.WriteLine("   task dialogs: " + WindowsWindow.PromptSupport);
            var w = Open();
            bool closed = false;
            try
            {
                var save = w.Prompt(PromptLevel.Warning, "Save changes?", "Your edits will be lost.",
                    [PromptButton.Ok("Save"), PromptButton.Other("Discard"), PromptButton.Cancel("Cancel")]);
                if (save is null) Assert.Fail("Prompt returned null: " + WindowsWindow.PromptSupport);
                nint dlg = WaitDialog(w);
                char* buf = stackalloc char[128];
                int n = User32.GetWindowTextW(dlg, buf, 128);
                Assert.Equal("gpx-system-test", new string(buf, 0, n));
                Assert.Equal(0, User32.IsWindowEnabled(w.Hwnd)); // modal: the owner is disabled while the dialog is open
                Click(dlg, -2); // "Discard": the second answer, an Other button → id -(1)-1
                WaitTask(save!, "Discard");
                Assert.Equal(1, save!.Result);
                Shared.Pump();
                Assert.True(User32.IsWindowEnabled(w.Hwnd) != 0, "owner enabled again");

                var pick = Assert.NotNull(w.Prompt(PromptLevel.Info, "Pick one", null, [PromptButton.Ok("A"), PromptButton.Other("B")]));
                dlg = WaitDialog(w);
                Click(dlg, TaskDialogApi.IDCANCEL); // no Cancel button: refused, the dialog stays open
                for (int i = 0; i < 30; i++) { Shared.Pump(); Thread.Sleep(10); }
                Assert.False(pick.IsCompleted, "IDCANCEL without a Cancel button must not answer");
                Click(dlg, TaskDialogApi.IDOK);
                WaitTask(pick, "A");
                Assert.Equal(0, pick.Result);

                var first = Assert.NotNull(w.Prompt(PromptLevel.Info, "First", null, [PromptButton.Ok("OK")]));
                var firstDialog = WaitDialog(w);
                var second = Assert.NotNull(w.Prompt(PromptLevel.Info, "Second", null, [PromptButton.Ok("OK"), PromptButton.Other("Other")]));
                WaitTask(first, "replaced");
                Assert.True(first.IsCanceled, $"a new prompt cancels the open one (status {first.Status})");
                nint secondDialog = 0;
                for (int i = 0; i < 500; i++)
                {
                    Shared.Pump();
                    secondDialog = w.ActivePromptDialog;
                    if (secondDialog != 0 && secondDialog != firstDialog) break;
                    Thread.Sleep(10);
                }
                Assert.True(secondDialog != 0 && secondDialog != firstDialog, "the second dialog replaced the first");
                Click(secondDialog, -2);
                WaitTask(second, "second");
                Assert.Equal(1, second.Result);

                var pending = Assert.NotNull(w.Prompt(PromptLevel.Critical, "Closing", null, [PromptButton.Ok("OK")]));
                WaitDialog(w);
                w.Close(); closed = true;
                WaitTask(pending, "close");
                Assert.True(pending.IsCanceled, $"closing the window cancels the prompt (status {pending.Status})");
            }
            finally { if (!closed) w.Close(); Shared.Pump(); }
        });

        W(t, "system/appearance: matches the AppsUseLightTheme setting; an unchanged ImmersiveColorSet broadcast fires nothing", () =>
        {
            var raw = Advapi32.ReadDword(Advapi32.HKEY_CURRENT_USER, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme");
            Console.WriteLine($"   AppsUseLightTheme={raw?.ToString() ?? "(missing)"} → {P.Appearance}; auto-hide scrollbars={P.ShouldAutoHideScrollbars}");
            Assert.Equal(raw == 0 ? WindowAppearance.Dark : WindowAppearance.Light, P.Appearance);
            int fired = 0;
            P.OnAppearanceChange(() => fired++);
            var w = Open();
            try
            {
                Assert.Equal(P.Appearance, w.Appearance);
                fixed (char* s = "ImmersiveColorSet") User32.SendMessageW(w.Hwnd, WM.SETTINGCHANGE, 0, (nint)s);
                Shared.Pump();
                Assert.Equal(0, fired);
            }
            finally { w.Close(); Shared.Pump(); }
        });

        W(t, "system/file dialogs: FileOpenDialog/FileSaveDialog objects accept Gpx's options (created on an STA thread, not shown)", () =>
        {
            uint open = WindowsPlatform.ProbeDialogOptions(true, FD.FOS_PICKFOLDERS | FD.FOS_ALLOWMULTISELECT | FD.FOS_FORCEFILESYSTEM);
            uint save = WindowsPlatform.ProbeDialogOptions(false, FD.FOS_OVERWRITEPROMPT | FD.FOS_FORCEFILESYSTEM);
            Console.WriteLine($"   open options 0x{open:X}, save options 0x{save:X}");
            Assert.Equal(FD.FOS_PICKFOLDERS | FD.FOS_ALLOWMULTISELECT, open & (FD.FOS_PICKFOLDERS | FD.FOS_ALLOWMULTISELECT));
            Assert.Equal(FD.FOS_OVERWRITEPROMPT, save & FD.FOS_OVERWRITEPROMPT);
        });

        W(t, "system/keyboard layout: KLID + layout name; WM_INPUTLANGCHANGE notifies observers", () =>
        {
            var kl = P.KeyboardLayout;
            Console.WriteLine($"   keyboard layout: id={kl.Id} name={kl.Name}");
            Assert.True(kl.Id.Length == 8 && kl.Id.All(Uri.IsHexDigit), $"KLID {kl.Id}");
            Assert.True(kl.Name.Length > 0, "name");
            Assert.Equal(kl, Shared.Application.App.KeyboardLayout);
            int fired = 0;
            P.OnKeyboardLayoutChange(() => fired++);
            var w = Open();
            try
            {
                User32.SendMessageW(w.Hwnd, WM.INPUTLANGCHANGE, 0, 0);
                Shared.Pump();
                Assert.Equal(1, fired);
            }
            finally { w.Close(); Shared.Pump(); }
        });
    }
}

/// <summary>Lane B1: the system's default maximum tracking size (what Windows caps a window's frame at when WM_GETMINMAXINFO leaves
/// ptMaxTrackSize alone, as the product and upstream do), in device px for a DPI.</summary>
static partial class MaxTrack
{
    const int SM_CXMAXTRACK = 59, SM_CYMAXTRACK = 60;
    [LibraryImport("user32.dll")] private static partial int GetSystemMetricsForDpi(int index, uint dpi);
    public static (int Width, int Height) For(uint dpi) => (GetSystemMetricsForDpi(SM_CXMAXTRACK, dpi), GetSystemMetricsForDpi(SM_CYMAXTRACK, dpi));
}
#pragma warning restore CA1416
