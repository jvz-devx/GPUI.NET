using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>
/// Lane W2: app lifecycle on Win32 (quit when the last window closes, QuitMode.Default as upstream: quits on Windows) and the UI
/// thread's COM apartment (STA for OLE drag and drop). Quit is observed in child processes (ChildProcess.cs), because "the process
/// exits" cannot be observed inside the shared test platform. WM_CLOSE is posted to the window (synthetic, same message as the close
/// button or Alt+F4; not a real mouse click).
/// </summary>
#pragma warning disable CA1416 // Windows-only bodies are guarded by W()
static class LifecycleTests
{
    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (child process with a Win32 message loop)");
    }

    static string Show((int? Exit, string Stdout, string Stderr) r) =>
        $"exit={(r.Exit?.ToString() ?? "TIMEOUT (killed)")}\n--- stdout\n{r.Stdout.Trim()}\n--- stderr\n{r.Stderr.Trim()}";

    public static void Register(TestRegistry t)
    {
        t.Group("portable", t =>
        {
            t.Test("ole/drag-drop mode text: ole for S_OK and S_FALSE; RPC_E_CHANGED_MODE names the [STAThread] fix", () =>
            {
                Assert.Equal("ole", OleStartup.DragDropMode(0));
                Assert.Equal("ole", OleStartup.DragDropMode(1));
                var mta = OleStartup.DragDropMode(OleStartup.RpcEChangedMode);
                Assert.True(mta.StartsWith("wm-dropfiles (OleInitialize 0x80010106: the UI thread is not STA", StringComparison.Ordinal), mta);
                Assert.True(mta.Contains("[STAThread]", StringComparison.Ordinal), mta);
                Assert.Equal("wm-dropfiles (OleInitialize 0x80004005)", OleStartup.DragDropMode(unchecked((int)0x80004005)));
            });
        });

        t.Group("lifecycle", t =>
        {
            void Quits(string mode, string scenario) => W(t, $"quit/{mode}: WM_CLOSE on the last window ends Application.Run and the child process exits 0", () =>
            {
                var r = ChildProcess.Spawn(scenario);
                Console.WriteLine("   " + Show(r).Replace("\n", "\n   "));
                Assert.Equal(0, r.Exit, Show(r));
                Assert.True(r.Stdout.Contains("child: window-closed"), "on_window_closed ran\n" + Show(r));
                Assert.True(r.Stdout.Contains("child: run-returned closed=True"), "Run returned by itself\n" + Show(r));
                Assert.False(r.Stdout.Contains("still-running-after-close"), "the app quit on WM_CLOSE, not on the 2 s explicit quit\n" + Show(r));
            });
            Quits("Default (upstream: quits on Windows)", "quit-default");
            Quits("LastWindowClosed", "quit-lastwindow");

            W(t, "quit/Explicit: WM_CLOSE closes the window but the app keeps running until App.Quit (child process)", () =>
            {
                var r = ChildProcess.Spawn("quit-explicit");
                Console.WriteLine("   " + Show(r).Replace("\n", "\n   "));
                Assert.Equal(0, r.Exit, Show(r));
                Assert.True(r.Stdout.Contains("child: window-closed"), Show(r));
                Assert.True(r.Stdout.Contains("child: still-running-after-close windows=0"), "still running with no window\n" + Show(r));
                Assert.True(r.Stdout.Contains("child: run-returned"), Show(r));
            });
        });

        t.Group("lifecycle", t =>
        {
            W(t, "popup: WindowKind.AnchoredPopup is rejected with PopupNotSupportedException and opens no window (as upstream)", () =>
            {
                var p = Shared.Platform;
                int before = p.Windows.Count;
                var last = p.LastOpenedPlatformWindow;
                Assert.Throws<PopupNotSupportedException>(() => p.OpenWindow(new WindowOptions { Title = "gpx-popup", Show = false, Focus = false, Kind = WindowKind.AnchoredPopup }));
                Assert.Equal(before, p.Windows.Count, "no HWND was created");
                Assert.True(ReferenceEquals(last, p.LastOpenedPlatformWindow), "LastOpenedPlatformWindow unchanged");
            });
        });

        t.Group("sta", t =>
        {
            W(t, "the test host's Main is [STAThread]: UI thread STA, OleInitialize succeeded, drag-drop mode ole", () =>
            {
                var apt = Thread.CurrentThread.GetApartmentState();
                var p = Shared.Platform;
                Console.WriteLine($"   apartment={apt} OleInitialize=0x{p.OleInitializeResult:X8} mode={p.DragDropMode} exec={WindowsEnvironment.ExecutionMode}");
                Assert.Equal(ApartmentState.STA, apt, "Main thread apartment (JIT and Native AOT must both honour [STAThread])");
                Assert.True(p.OleInitializeResult >= 0, $"OleInitialize 0x{p.OleInitializeResult:X8}");
                Assert.Equal("ole", p.DragDropMode);
            });
            W(t, "an MTA UI thread falls back to WM_DROPFILES and the mode text names the fix (child process)", () =>
            {
                var r = ChildProcess.Spawn("ole-mta", timeoutMs: 30_000);
                Console.WriteLine("   " + Show(r).Replace("\n", "\n   "));
                Assert.Equal(0, r.Exit, Show(r));
                Assert.True(r.Stdout.Contains("apartment=MTA") && r.Stdout.Contains("ole-hr=0x80010106"), Show(r));
                Assert.True(r.Stdout.Contains("drag-drop-mode=wm-dropfiles") && r.Stdout.Contains("[STAThread]"), Show(r));
                Assert.True(r.Stderr.Contains("[gpx-windows] warning: OLE drag and drop is off"), "one warning line on stderr\n" + Show(r));
            });
        });
    }
}
#pragma warning restore CA1416
