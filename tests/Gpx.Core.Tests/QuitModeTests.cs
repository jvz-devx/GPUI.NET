using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.1.9: QuitMode × platform family. Upstream (crates/gpui/src/app.rs, window removal):
//   Explicit => never, LastWindowClosed => always, Default => cfg!(not(target_os = "macos")).
// The headless test platform keeps running under Default, as upstream's test platform ignores quit.
static class QuitModeTests
{
    static IIntoElement Empty(FnView v, Window w, Context<FnView> c) => Ui.Div();

    static readonly QuitMode[] Modes = [QuitMode.Default, QuitMode.LastWindowClosed, QuitMode.Explicit];
    static readonly QuitPlatformKind[] Kinds = [QuitPlatformKind.MacOS, QuitPlatformKind.Windows, QuitPlatformKind.Linux, QuitPlatformKind.Headless];

    static bool Expected(QuitMode mode, QuitPlatformKind kind) => mode switch
    {
        QuitMode.Explicit => false,
        QuitMode.LastWindowClosed => true,
        _ => kind is QuitPlatformKind.Windows or QuitPlatformKind.Linux,
    };

    public static void Register(TestRegistry t) => t.Group("quitmode", t =>
    {
        t.Test("policy table: Explicit never, LastWindowClosed always, Default quits on Windows/Linux only", () =>
        {
            foreach (var m in Modes)
                foreach (var k in Kinds)
                    Assert.Equal(Expected(m, k), QuitPolicy.QuitsWhenLastWindowCloses(m, k), $"{m} on {k}");
            Assert.False(QuitPolicy.QuitsWhenLastWindowCloses(QuitMode.Default, QuitPlatformKind.MacOS), "macOS Default keeps running");
            Assert.True(QuitPolicy.QuitsWhenLastWindowCloses(QuitMode.Default, QuitPlatformKind.Windows), "Windows Default quits");
            Assert.True(QuitPolicy.QuitsWhenLastWindowCloses(QuitMode.Default, QuitPlatformKind.Linux), "Linux Default quits");
        });

        t.Test("a new headless App is Default on Headless; closing the last of two windows follows the policy for every mode and platform family", () =>
        {
            using (var fresh = TestAppContext.New())
            {
                Assert.Equal(QuitPlatformKind.Headless, fresh.App.Core.QuitPlatform, "the headless platform is the Headless family");
                Assert.Equal(QuitMode.Default, fresh.App.Core.QuitMode, "a new App starts in Default mode");
            }
            foreach (var m in Modes)
                foreach (var k in Kinds)
                {
                    string on = $"{m} on {k}";
                    using var cx = TestAppContext.New();
                    cx.App.Core.QuitPlatform = k;   // simulate this platform family on the headless platform
                    cx.App.SetQuitMode(m);
                    var closed = new List<WindowId>();
                    cx.App.OnWindowClosed((_, id) => closed.Add(id));
                    var a = cx.OpenWindow(() => new FnView(Empty));
                    var b = cx.OpenWindow(() => new FnView(Empty));
                    a.Window.Close();
                    Assert.False(cx.Platform.IsQuit, $"{on}: one window still open, never quits");
                    Assert.Equal(1, closed.Count, on);
                    cx.PlatformWindow(b.Window).SimulateUserClose();   // the user closes the last window
                    Assert.Equal(2, closed.Count, $"{on}: on_window_closed ran for both windows");
                    Assert.Equal(Expected(m, k), cx.Platform.IsQuit, $"{on}: quit after last window");
                    if (Expected(m, k)) Assert.Equal(0, cx.App.EntityCount, $"{on}: quit released every entity");
                    else
                    {
                        var c = cx.OpenWindow(() => new FnView(Empty));   // the app is still usable
                        Assert.True(c.IsOpen, $"{on}: the app is still usable");
                    }
                }
        });

        t.Test("Default on Windows: window-closed observers run before the quit, and one that opens a window keeps the app running", () =>
        {
            using var cx = TestAppContext.New();
            cx.App.Core.QuitPlatform = QuitPlatformKind.Windows;
            var order = new List<string>();
            bool reopen = true;
            cx.App.OnQuit(_ => order.Add("quit"));
            cx.App.OnWindowClosed((app, _) =>
            {
                order.Add("closed");
                if (reopen) { reopen = false; app.OpenWindow(new WindowOptions(), (w, c) => c.New(() => new FnView(Empty))); }
            });
            var a = cx.OpenWindow(() => new FnView(Empty));
            a.Window.Close();
            Assert.False(cx.Platform.IsQuit, "an observer opened a new window: no quit");
            Assert.Equal(1, cx.App.Windows.Count);
            cx.App.Windows[0].Close();
            Assert.True(cx.Platform.IsQuit, "last window closed: quit");
            Assert.SequenceEqual(new[] { "closed", "closed", "quit" }, order);
        });

        t.Test("Explicit on Windows: App.Quit still quits, closing windows does not", () =>
        {
            using var cx = TestAppContext.New();
            cx.App.Core.QuitPlatform = QuitPlatformKind.Windows;
            cx.App.SetQuitMode(QuitMode.Explicit);
            var a = cx.OpenWindow(() => new FnView(Empty));
            cx.PlatformWindow(a.Window).SimulateUserClose();
            Assert.False(cx.Platform.IsQuit);
            cx.App.Quit();
            Assert.True(cx.Platform.IsQuit);
        });

        t.Test("a vetoed close (OnShouldClose = false) never quits, even in LastWindowClosed", () =>
        {
            using var cx = TestAppContext.New();
            cx.App.SetQuitMode(QuitMode.LastWindowClosed);
            var a = cx.OpenWindow(() => new FnView(Empty));
            a.Window.OnShouldClose((_, _) => false);
            cx.PlatformWindow(a.Window).SimulateUserClose();
            Assert.True(a.IsOpen, "veto keeps the window");
            Assert.False(cx.Platform.IsQuit);
        });
    });
}
