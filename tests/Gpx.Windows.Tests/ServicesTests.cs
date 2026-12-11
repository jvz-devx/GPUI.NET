using System.Runtime.InteropServices;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>WM_DISPLAYCHANGE reports, open_with_system through the launcher seam (nothing is opened) and the typed clipboard. No
/// display setting changes; the real clipboard is only written by a child on its own window station.</summary>
#pragma warning disable CA1416 // every body runs only on Windows
static unsafe class ServicesTests
{
    static WindowsPlatform P => Shared.Platform;

    static void W(TestRegistry t, string name, Action body) => t.WindowsOnly(name, "Windows only (Win32 platform services)", body);

    static void PumpUntil(Func<bool> done, string what, int ms = 5000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (sw.ElapsedMilliseconds > ms) Assert.Fail($"timed out after {ms} ms waiting for {what}");
            Shared.Pump(1);
            Thread.Sleep(1);
        }
    }

    [UnmanagedCallersOnly]
    static int CollectWindow(nint hwnd, nint data)
    {
        try { if (GCHandle.FromIntPtr(data).Target is List<nint> list) list.Add(hwnd); }
        catch (Exception) { return 0; }
        return 1;
    }

    static List<nint> ThreadWindows(uint threadId)
    {
        var list = new List<nint>();
        var h = GCHandle.Alloc(list);
        try { User32.EnumThreadWindows(threadId, &CollectWindow, GCHandle.ToIntPtr(h)); }
        finally { h.Free(); }
        return list;
    }

    static nint DisplayChangeLParam(PlatformDisplay d) =>
        (nint)(((int)(d.Bounds.Size.Height * d.ScaleFactor) << 16) | ((int)(d.Bounds.Size.Width * d.ScaleFactor) & 0xFFFF));

    public static void Register(TestRegistry t)
    {
        W(t, "displays/broadcast window: a hidden top-level tool window on the UI thread (not message-only), so WM_DISPLAYCHANGE broadcasts reach the platform with no Gpx window open", () =>
        {
            nint bw = P.BroadcastWindow, mw = P.WinDispatcher.MessageWindow;
            Assert.True(bw != 0 && User32.IsWindow(bw) != 0, "broadcast window created");
            Assert.Equal(0, User32.IsWindowVisible(bw), "never shown");
            Assert.True((User32.GetWindowLongPtrW(bw, User32.GWL_EXSTYLE) & (nint)User32.WS_EX_TOOLWINDOW) != 0, "WS_EX_TOOLWINDOW: no taskbar button, no Alt+Tab entry");
            Assert.Equal(User32.GetDesktopWindow(), User32.GetAncestor(bw, User32.GA_PARENT), "top-level: its parent is the desktop");
            Assert.NotEqual(User32.GetDesktopWindow(), User32.GetAncestor(mw, User32.GA_PARENT), "the dispatcher window is message-only (gets no broadcasts)");
            uint tid = User32.GetWindowThreadProcessId(bw, null);
            Assert.Equal(Kernel32.GetCurrentThreadId(), tid, "owned by the UI thread");
            var top = ThreadWindows(tid);
            Console.WriteLine($"   UI thread top-level windows: {top.Count} (broadcast 0x{bw:X}, message-only 0x{mw:X})");
            Assert.True(top.Contains(bw), "EnumThreadWindows (top-level windows, the broadcast targets) lists it");
            Assert.False(top.Contains(mw), "and not the message-only window");
        });

        W(t, "displays/WM_DISPLAYCHANGE: callbacks run on the UI thread after the message returned, once per message; the App re-reads Displays and reports a changed refresh rate as Changed(RefreshRate), and the change back", () =>
        {
            IPlatformBackend ip = P;
            var app = Shared.Application.App;
            nint bw = P.BroadcastWindow;
            int fired = 0, onUi = 0;
            ip.OnDisplaysChange(() => { fired++; if (P.Dispatcher.IsMainThread) onUi++; });
            var events = new List<DisplayEvent>();
            using var sub = app.ObserveDisplays((e, _) => events.Add(e));
            var primary = P.Displays.First(d => d.IsPrimary);
            nint lp = DisplayChangeLParam(primary);
            Console.WriteLine($"   Gpx windows open: {P.Windows.Count}; primary id={primary.Id} hz={primary.RefreshHz} bounds={primary.Bounds}");

            // Sync the App's snapshot with the current list first (earlier tests may have left it at start-up state).
            User32.SendMessageW(bw, User32.WM_DISPLAYCHANGE, 32, lp);
            PumpUntil(() => fired == 1, "first callback");
            events.Clear(); fired = 0; onUi = 0;

            int msgs = P.DisplayChangeMessages, dispatches = P.DisplayChangeDispatches;
            User32.SendMessageW(bw, User32.WM_DISPLAYCHANGE, 32, lp);
            Assert.Equal(msgs + 1, P.DisplayChangeMessages, "the broadcast window handled WM_DISPLAYCHANGE");
            Assert.Equal(0, fired, "nothing runs inside the message (upstream posts WM_GPUI_DISPLAYS_CHANGED for the same reason)");
            Shared.Pump();
            Assert.Equal(1, fired, "one callback per message");
            Assert.Equal(1, onUi, "on the UI thread");
            Assert.Equal(dispatches + 1, P.DisplayChangeDispatches);
            Assert.Equal(0, events.Count, "same displays: the App reports nothing");

            P.DisplaysForTest = list => list.Select(d => d.Id == primary.Id ? d with { RefreshHz = d.RefreshHz + 1 } : d).ToList();
            try
            {
                // The system delivers broadcasts from another thread (a sent message, processed when the UI thread pumps).
                var sender = new Thread(() => User32.SendMessageW(bw, User32.WM_DISPLAYCHANGE, 32, lp)) { IsBackground = true };
                sender.Start();
                PumpUntil(() => fired == 2, "callback for the cross-thread WM_DISPLAYCHANGE");
                Assert.True(sender.Join(5000), "SendMessage returned");
                Assert.SequenceEqual(new[] { new DisplayEvent(DisplayEventKind.Changed, primary.Id, DisplayChanges.RefreshRate) }, events, "App.ObserveDisplays");
                Assert.Equal(primary.RefreshHz + 1, app.Displays.First(d => d.Id == primary.Id).RefreshHz, "App.Displays re-read");
            }
            finally
            {
                P.DisplaysForTest = null;
                User32.SendMessageW(bw, User32.WM_DISPLAYCHANGE, 32, lp);
                Shared.Pump();
            }
            Assert.Equal(3, fired);
            Assert.Equal(2, events.Count, "the change back is reported too");
            Assert.Equal(new DisplayEvent(DisplayEventKind.Changed, primary.Id, DisplayChanges.RefreshRate), events[1]);
            Assert.Equal(primary.RefreshHz, app.Displays.First(d => d.Id == primary.Id).RefreshHz, "restored");
        });

        W(t, "open-with-system: App.OpenWithSystem → ShellExecuteW(0, \"open\", path, null, null, SW_SHOWDEFAULT) on a background STA thread via the launcher seam (nothing is opened); the result lands in LastShellError on the UI thread; empty paths never reach the shell", () =>
        {
            var app = Shared.Application.App;
            int ui = Environment.CurrentManagedThreadId;
            var calls = new List<(ShellExecuteRequest R, int Tid, ApartmentState Apt, bool Bg)>();
            var real = P.ShellLauncher;
            P.ShellLauncher = r =>
            {
                lock (calls) calls.Add((r, Environment.CurrentManagedThreadId, Thread.CurrentThread.GetApartmentState(), Thread.CurrentThread.IsBackground));
                return r.File.EndsWith("missing.txt", StringComparison.Ordinal) ? 2 : 42; // 2 = SE_ERR_FNF
            };
            try
            {
                int done0 = P.OpenWithSystemCompleted;
                var path = Path.Combine(Path.GetTempPath(), "gpx w4 öpen-with-system.txt"); // never created: the seam records, nothing runs
                app.OpenWithSystem(path);
                PumpUntil(() => P.OpenWithSystemCompleted == done0 + 1, "first completion");
                Assert.Equal(1, calls.Count);
                var c = calls[0];
                Console.WriteLine($"   request {c.R}; thread {c.Tid} ({c.Apt}, background={c.Bg}); UI thread {ui}");
                Assert.Equal(new ShellExecuteRequest(0, "open", path, null, null, User32.SW_SHOWDEFAULT), c.R);
                Assert.True(c.Tid != ui && c.Bg, "background thread, not the UI thread");
                Assert.Equal(ApartmentState.STA, c.Apt, "single-threaded apartment for shell extensions");
                Assert.Null(P.LastShellError, "success clears the error");

                app.OpenWithSystem(@"C:\gpx-w4\missing.txt");
                PumpUntil(() => P.OpenWithSystemCompleted == done0 + 2, "second completion");
                Assert.Equal(@"ShellExecuteW(open, C:\gpx-w4\missing.txt) failed with code 2", P.LastShellError);

#pragma warning disable GPX0103 // the test checks the runtime rejection
                Assert.Throws<ArgumentException>(() => app.OpenWithSystem(""));
#pragma warning restore GPX0103
                Assert.False(P.OpenWithSystem(""), "the platform ignores an empty path too (upstream returns early)");
                Thread.Sleep(20); Shared.Pump();
                Assert.Equal(2, calls.Count, "no shell call for empty paths");
            }
            finally { P.ShellLauncher = real; }
        });

        W(t, "clipboard/private typed items: text with metadata + PNG image round trip through IPlatform.WriteToClipboard/ReadFromClipboard; the system clipboard is never written (sequence number unchanged)", () =>
        {
            Assert.True(WindowsPlatform.UsesPrivateClipboard, "the test process uses the private clipboard");
            IPlatformBackend ip = P;
            uint seq = User32.GetClipboardSequenceNumber();
            var png = new ClipboardImage(ImageFormat.Png, ClipboardCodec.EncodePng(new RgbaImage(2, 1, [255, 0, 0, 255, 0, 0, 255, 128])));
            ip.WriteToClipboard(new ClipboardItem(new ClipboardString("a\r\nb", "{\"k\":1}"), png, ClipboardItem.FromPaths([@"C:\x"]).Entries[0]));
            var got = Assert.NotNull(ip.ReadFromClipboard());
            Assert.Equal(2, got.Entries.Count);
            Assert.Equal(new ClipboardString("a\nb", "{\"k\":1}"), got.Entries[0]);
            Assert.Equal<ClipboardEntry>(png, got.Entries[1]);
            Assert.Equal("a\nb", P.ReadClipboardText());
            P.WriteClipboardText("plain");
            Assert.Equal(ClipboardItem.FromString("plain"), ip.ReadFromClipboard());
            P.WriteClipboardText("hello π 😀");
            Assert.Equal("hello π 😀", P.ReadClipboardText(), "non-ASCII and surrogate-pair text round-trips");
            ip.WriteToClipboard(new ClipboardItem());
            Assert.Null(ip.ReadFromClipboard(), "an empty item clears it");
            Assert.Equal(seq, User32.GetClipboardSequenceNumber(), "system clipboard untouched");
        });

        W(t, "clipboard/isolated window station: real Win32 clipboard round trips (PNG, BMP→PNG copy, GIF, SVG, text+metadata, stale metadata, CF_DIB, CF_HDROP, empty) in a child process on its own window station; this window station's clipboard is not touched", () =>
        {
            string station = User32.ObjectName(User32.GetProcessWindowStation()) ?? "?";
            uint before = User32.GetClipboardSequenceNumber();
            var (exit, stdout, stderr) = ChildProcess.Spawn("clipboard-isolated");
            uint after = User32.GetClipboardSequenceNumber();
            Console.WriteLine($"   parent station {station}: clipboard sequence {before} -> {after}; child exit {exit?.ToString() ?? "timeout"}");
            foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)) Console.WriteLine("   " + line.TrimEnd());
            if (stderr.Trim().Length > 0) Console.WriteLine("   stderr: " + stderr.Trim());
            Assert.Equal(before, after, "this window station's clipboard was not written (GetClipboardSequenceNumber unchanged)");
            if (exit == 10 && stderr.TrimEnd('\r', '\n') == ChildProcess.CreateStationFailure + "5")
                throw new TestSkippedException("CreateWindowStationW returned ERROR_ACCESS_DENIED (5). A limited token can prevent isolated window station creation. Run in session 0 or with permission to create a station.");
            // Windows 11 26200 in an interactive session with a UAC-filtered (non-elevated) token: CreateWindowStationW fails with last
            // error 0. The same child passes in that session with an elevated token, so only a non-elevated run skips on it.
            bool elevated = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            if (exit == 10 && !elevated && stderr.TrimEnd('\r', '\n') == ChildProcess.CreateStationFailure + "0")
                throw new TestSkippedException("CreateWindowStationW failed with last error 0 under a non-elevated token (interactive session, UAC-filtered). Run elevated or in session 0 to create an isolated station.");
            Assert.Equal((int?)0, exit, "child exit code (10-15 = isolation failed before any clipboard call, 20 = a round trip failed)");
            Assert.True(stdout.Contains("child: isolated station=GpxClipboardTest-", StringComparison.Ordinal), "child ran on its private window station");
            Assert.False(stdout.Contains("child: FAIL", StringComparison.Ordinal), "every round trip passed");
            Assert.True(stdout.Contains("child: done", StringComparison.Ordinal), "child finished");
        });
    }
}
#pragma warning restore CA1416
