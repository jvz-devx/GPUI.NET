using System.Runtime.InteropServices;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416 // every body runs only on Windows
// R11 leak and lifetime hunt on real Win32 windows (hidden).
static partial class HazardWindowTests
{
    static WindowsPlatform P => Shared.Platform;

    static void W(TestRegistry t, string name, Action body) => t.WindowsOnly(name, "Windows only (real HWNDs)", body);

    [LibraryImport("user32.dll")] private static partial int IsMenu(nint menu);

    static WindowsWindow Open(WindowStartState state = WindowStartState.Windowed) => (WindowsWindow)P.OpenWindow(new WindowOptions
        { Title = "gpx-hazard-test", Show = false, Focus = false, StartState = state, Bounds = new Bounds(new Point(60, 60), new Size(300, 200)) });

    static PlatformMenu[] Menus(string name) => [new PlatformMenu(name, [new PlatformMenuItem("Quit", OsAction: "quit")])];

    public static void Register(TestRegistry t)
    {
        // fix "R11-HAZ: Make Win32 window destruction leak-free and exception-safe"
        W(t, "regress/lifetime: a window's menu is destroyed with the window whatever its fullscreen history", () =>
            Prop.ForAll(g => (StartFullscreen: g.Bool(), Toggles: g.Int(0, 3), ReplaceMenus: g.Int(0, 2)), input =>
            {
                var menus = new List<nint>();
                try
                {
                    P.SetMenus(Menus("File"));
                    var w = Open(input.StartFullscreen ? WindowStartState.Fullscreen : WindowStartState.Windowed);
                    Shared.Pump();
                    menus.Add(w.MenuHandle);
                    for (int i = 0; i < input.Toggles; i++) { w.ToggleFullscreen(); Shared.Pump(); }
                    for (int i = 0; i < input.ReplaceMenus; i++) { P.SetMenus(Menus("File" + i)); Shared.Pump(); menus.Add(w.MenuHandle); }
                    Assert.True(menus.All(menu => menu != 0), "every SetMenus installed a menu");
                    bool fullscreen = w.IsFullscreen;
                    w.Close();
                    Shared.Pump();
                    var alive = menus.Where(menu => IsMenu(menu) != 0).ToArray();
                    Assert.Equal(0, alive.Length, $"menus still alive after close (fullscreen at close: {fullscreen})");
                }
                finally { P.SetMenus([]); Shared.Pump(); }
            }, cases: 12));

        // fix "R11-HAZ: Make Win32 window destruction leak-free and exception-safe"
        W(t, "regress/lifetime: a throwing accessibility bridge still lets WM_DESTROY unregister the window and run OnClose", () =>
            Prop.ForAll(g => g.Int(1, 3), windows =>
            {
                for (int i = 0; i < windows; i++)
                {
                    var w = Open();
                    Shared.Pump();
                    int closes = 0;
                    IPlatformWindow pw = w;
                    pw.OnClose = () => closes++;
                    pw.Accessibility = new ThrowingAccessibility();
                    nint hwnd = w.Hwnd;
                    w.Close();
                    Shared.Pump();
                    Assert.False(P.Windows.ContainsKey(hwnd), "a destroyed window stays registered");
                    Assert.Equal(1, closes, "OnClose ran once");
                    Assert.Equal(0, User32.IsWindow(hwnd), "the HWND is gone");
                }
            }, cases: 4));

        // fix "R11-HAZ: Make Win32 window destruction leak-free and exception-safe"
        W(t, "regress/lifetime: a native prompt's Task is cancelled as soon as its window is destroyed", () =>
        {
            if (!TaskDialogLoader.Available) throw new TestSkippedException("task dialogs unavailable: " + WindowsWindow.PromptSupport);
            Prop.ForAll(g => g.Int(1, 2), prompts =>
            {
                var w = Open();
                Shared.Pump();
                var tasks = new List<Task<int>>();
                for (int i = 0; i < prompts; i++)
                    tasks.Add(w.Prompt(PromptLevel.Info, "Continue?", null, [PromptButton.Ok("OK"), PromptButton.Cancel("Cancel")])!);
                for (int i = 0; i < 500 && w.ActivePromptDialog == 0; i++) { Shared.Pump(); Thread.Sleep(10); }
                w.Close(); // no pump: the dispatcher may be gone (platform shutdown), so completion must not depend on it
                Assert.True(tasks.All(task => task.IsCanceled), "prompt tasks cancelled by the close itself");
                for (int i = 0; i < 200 && w.ActivePromptDialog != 0; i++) { Shared.Pump(); Thread.Sleep(10); }
            }, cases: 3);
        });

        SecondPlatform(t);
        FullQueue(t);
        TextSystemShutdown(t);
        SharedOwner(t);
    }

    // fix "R11-HAZ: Keep a dialog owner disabled until its last dialog closes"
    static void SharedOwner(TestRegistry t) =>
        W(t, "regress/lifetime: an owner shared by several dialogs stays disabled until the last one is gone", () =>
            Prop.ForAll(g => (Dialogs: g.Int(2, 3), Order: g.Int(0, 5), Dispose: g.Bool()), input =>
            {
                var owner = Open();
                Shared.Pump();
                var dialogs = new List<WindowsWindow>();
                try
                {
                    // Dialogs opened without taking focus leave the owner as the active window, so each one is owned by it.
                    WindowsWindow.DialogOwnerSourceForTests = () => owner.Hwnd;
                    try
                    {
                        for (int i = 0; i < input.Dialogs; i++)
                            dialogs.Add((WindowsWindow)P.OpenWindow(new WindowOptions
                            {
                                Title = "gpx-hazard-dialog", Kind = WindowKind.Dialog, Show = false, Focus = false,
                                Bounds = new Bounds(new Point(80, 80), new Size(200, 120)),
                            }));
                    }
                    finally { WindowsWindow.DialogOwnerSourceForTests = null; }
                    Assert.True(User32.IsWindowEnabled(owner.Hwnd) == 0, "owner disabled while its dialogs are open");
                    var order = Enumerable.Range(0, dialogs.Count).Select(i => (i + input.Order) % dialogs.Count).ToList();
                    if (input.Order >= 3) order.Reverse();
                    for (int i = 0; i < order.Count; i++)
                    {
                        var dialog = dialogs[order[i]];
                        if (input.Dispose) dialog.Dispose(); else dialog.Close();
                        Shared.Pump();
                        bool last = i == order.Count - 1;
                        Assert.Equal(last, User32.IsWindowEnabled(owner.Hwnd) != 0,
                            last ? "owner enabled after its last dialog" : $"owner enabled with {order.Count - 1 - i} dialog(s) still open");
                    }
                }
                finally
                {
                    foreach (var dialog in dialogs) dialog.Dispose();
                    owner.Close();
                    Shared.Pump();
                }
            }, cases: 12));

    // fixes "R11-HAZ: Dispose the DirectWrite text system when its WindowsPlatform shuts down" and
    // "R11-HAZ: Create no DirectWrite text system after its WindowsPlatform shut down"
    static void TextSystemShutdown(TestRegistry t) =>
        W(t, "regress/leak: a WindowsPlatform releases its DirectWrite text system at shutdown and later calls fail cleanly", () =>
            Prop.ForAll(g => (Touch: g.Int(0, 2), Quits: g.Int(1, 2)), input =>
            {
                // Touch: 0 = text system never created before shutdown, 1 = created, 2 = created and used.
                var platform = new WindowsPlatform(new PlatformShutdownTests.FakeNative(1));
                var text = input.Touch > 0 ? (Gpx.Platform.Windows.Text.DirectWriteTextSystem)platform.TextSystem : null;
                FontId used = default;
                if (input.Touch == 2)
                {
                    used = text!.ResolveFont(new Font(Font.SystemUi));
                    Assert.True(text.GlyphForChar(used, 'a') is not null, "the text system works before shutdown");
                }
                for (int i = 0; i < input.Quits; i++) platform.Quit();
                if (text is null)
                {
                    // Creating one now would leave a DirectWrite factory that nothing disposes.
                    Assert.Throws<ObjectDisposedException>(() => _ = platform.TextSystem);
                    return;
                }
                Assert.True(text.IsDisposed, "the platform's DirectWrite objects outlive its shutdown");
                Assert.Throws<ObjectDisposedException>(() => text.ResolveFont(new Font(Font.SystemUi)));
                Assert.Throws<ObjectDisposedException>(() => text.GlyphForChar(used, 'a'));
                Assert.Throws<ObjectDisposedException>(() => text.GetFontMetrics(used));
                Assert.Throws<ObjectDisposedException>(() => text.LayoutLine("a", 12f, [new FontRun(1, used)]));
                Assert.Throws<ObjectDisposedException>(() => _ = text.AllFontNames());
                text.Dispose(); // a second Dispose does nothing
            }, cases: 6));

    // fix "R11-HAZ: Report a failed dispatcher wake outside the gate and once per run of failures"
    static void FullQueue(TestRegistry t) =>
        W(t, "regress/dispatcher: a full Win32 message queue with a dispatching error handler neither recurses nor loses work", () =>
        {
            Shared.Pump();
            var dispatcher = P.WinDispatcher;
            nint target = dispatcher.MessageWindow;
            var previous = CallbackDiagnostics.OnCallbackException;
            int depth = 0, maxDepth = 0, reports = 0, filled = 0, handlerRan = 0;
            var ran = new int[16];
            try
            {
                // The posted-message quota is 10,000 per thread: fill it so PostMessageW really fails.
                while (filled < 20_000 && User32.PostMessageW(target, 0 /* WM_NULL */, 0, 0) != 0) filled++;
                Assert.True(filled < 20_000, "PostMessageW never failed; the queue quota is not in effect");
                CallbackDiagnostics.OnCallbackException = _ =>
                {
                    reports++;
                    maxDepth = Math.Max(maxDepth, ++depth);
                    try { if (depth <= 8) dispatcher.DispatchOnMainThread(() => handlerRan++); }
                    finally { depth--; }
                };
                for (int i = 0; i < ran.Length; i++) { int index = i; dispatcher.DispatchOnMainThread(() => ran[index]++); }
                Assert.True(maxDepth <= 1, $"the wake-failure handler re-entered itself {maxDepth} deep");
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
                while ((ran.Any(count => count == 0) || handlerRan < reports) && DateTime.UtcNow < deadline)
                {
                    P.PumpMessages(20_000);
                    Thread.Sleep(5);
                }
                Assert.Equal(string.Join(",", Enumerable.Repeat(1, ran.Length)), string.Join(",", ran), $"every item runs once after the {filled}-message flood drains");
                Assert.Equal(reports, handlerRan, "the handler's own dispatches ran");
                Assert.True(reports >= 1, "the full queue was reported");
            }
            finally
            {
                CallbackDiagnostics.OnCallbackException = previous;
                Shared.Pump();
            }
        });

    // fix "R11-HAZ: Route Win32 messages to the platform that owns the window"
    static void SecondPlatform(TestRegistry t) =>
        W(t, "regress/lifetime: another platform created or shut down on the UI thread leaves the first one's windows and dispatcher working", () =>
            Prop.ForAll(g => (Others: g.Int(1, 3), QuitFirst: g.Bool()), input =>
            {
                _ = P; // the shared platform exists before the others
                var others = new List<WindowsPlatform>();
                try
                {
                    for (int i = 0; i < input.Others; i++) others.Add(new WindowsPlatform(new PlatformShutdownTests.FakeNative(1)));
                    if (input.QuitFirst) { foreach (var other in others) other.Quit(); others.Clear(); }
                    int ran = 0;
                    P.Dispatcher.DispatchOnMainThread(() => ran++);
                    var w = Open();
                    Shared.Pump();
                    Assert.Equal(1, ran, "the shared dispatcher drained posted work");
                    int closes = 0;
                    IPlatformWindow pw = w;
                    pw.OnClose = () => closes++;
                    nint hwnd = w.Hwnd;
                    w.Close();
                    Shared.Pump();
                    Assert.False(P.Windows.ContainsKey(hwnd), "a destroyed window stays registered");
                    Assert.Equal(1, closes, "OnClose ran once");
                }
                finally { foreach (var other in others) other.Quit(); }
            }, cases: 8));

    sealed class ThrowingAccessibility : IPlatformAccessibility
    {
        public bool Active { get; set; }
        public AccessibilityTree Tree { get; } = new([], -1);
        public event Action<AccessibilityTree>? TreeChanged
        {
            add { }
            remove => throw new InvalidOperationException("bridge failed while detaching");
        }
        public bool Perform(string nodeId, AccessibilityAction action) => false;
    }
}
