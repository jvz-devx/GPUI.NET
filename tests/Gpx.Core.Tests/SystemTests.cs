using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.1 (window bounds/positioning, minimized/maximized, display) and the core facade of 3.3 (appearance, displays,
// open_url, reveal_path, path prompts, keyboard layout, auto-hide scrollbars) against the headless platform's simulation.
sealed record SysPing : IAction;
sealed record SysPong : IAction;

static class SystemTests
{
    public static void Register(TestRegistry t) => t.Group("system", t =>
    {
        t.Test("appearance change re-renders windows, runs window observers then app observers; unchanged appearance does nothing", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            int renders = 0;
            var order = new List<string>();
            var h = cx.OpenWindow(() => new FnView((v, w, c) => { renders++; return Ui.Div().Size(10).Child(w.Appearance.ToString()); }));
            var win = h.Window;
            Assert.Equal(WindowAppearance.Light, win.Appearance);
            Assert.Equal(WindowAppearance.Light, cx.App.Appearance);
            var s1 = win.ObserveAppearance((w, app) => order.Add("window:" + w.Appearance));
            using var s2 = cx.App.ObserveAppearance(app => order.Add("app:" + app.Appearance));
            var model = cx.New<Counter>(c => new Counter());
            cx.Update(app => model.Update(app, (m, c) => c.ObserveWindowAppearance(win, (mm, w, cc) => mm.Count++).Detach()));
            int before = renders;
            cx.Platform.SimulateAppearanceChange(WindowAppearance.Dark);
            cx.RunUntilParked();
            Assert.Equal(before + 1, renders, "re-rendered once");
            Assert.SequenceEqual(new[] { "window:Dark", "app:Dark" }, order);
            Assert.Equal(WindowAppearance.Dark, win.Appearance);
            Assert.Equal(1, cx.Read(model).Count, "entity observer (cx.ObserveWindowAppearance)");
            s1.Dispose();
            cx.Platform.SimulateAppearanceChange(WindowAppearance.Dark);
            cx.RunUntilParked();
            Assert.Equal(before + 1, renders, "no re-render when the window's appearance did not change");
            Assert.SequenceEqual(new[] { "window:Dark", "app:Dark", "app:Dark" }, order);
        });

        t.Test("moving a window runs bounds observers (GPUI on_moved); no move, no callback; no re-render", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            int renders = 0, moved = 0;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => { renders++; return Ui.Div().SizeFull(); }));
            var win = h.Window;
            using var sub = win.ObserveBounds((w, app) => moved++);
            int before = renders;
            win.SetScreenPosition(new Point(40, 30));
            cx.RunUntilParked();
            Assert.Equal(1, moved, "SetScreenPosition");
            cx.PlatformWindow(win).SimulateMove(new Point(60, 30));
            cx.RunUntilParked();
            Assert.Equal(2, moved, "OS move");
            Assert.Equal(new Point(60, 30), win.ScreenBounds.Origin);
            cx.PlatformWindow(win).SimulateMove(new Point(60, 30));
            cx.RunUntilParked();
            Assert.Equal(2, moved, "same position: no callback");
            Assert.Equal(before, renders, "a move alone does not re-render");
        });
        t.Test("WindowOptions start state, display, restore bounds and platform hints (GPUI WindowBounds, display_id, app_id, tabbing_identifier)", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            cx.Platform.SimulatedDisplays.Add(new PlatformDisplay(2, false, new Bounds(new Point(1920, 0), new Size(1280, 800)),
                new Bounds(new Point(1920, 0), new Size(1280, 800)), 1, 120));
            var centered = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { DisplayId = 2 });
            Assert.Equal(new Bounds(new Point(2510, 350), new Size(100, 100)), centered.Window.ScreenBounds, "no Bounds: centered on display 2");
            Assert.Equal(2u, centered.Window.Display!.Id);
            Assert.Equal(new Bounds(new Point(2460, 350), new Size(200, 100)), cx.App.CenteredBounds(new Size(200, 100), 2), "App.CenteredBounds");
            Assert.Equal(new Bounds(new Point(860, 502.5f), new Size(200, 100)), cx.App.CenteredBounds(new Size(200, 100)), "primary display's visible area (below the menu bar)");

            var restore = new Bounds(new Point(100, 100), new Size(300, 200));
            var max = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Bounds = restore, StartState = WindowStartState.Maximized });
            Assert.True(max.Window.IsMaximized, "opens maximized");
            Assert.Equal(new Size(1920, 1055), max.Window.ViewportSize, "fills the visible area");
            Assert.Equal(restore, cx.PlatformWindow(max.Window).RestoreBounds, "Bounds is the restore size");

            var full = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()),
                new WindowOptions { Bounds = restore, StartState = WindowStartState.Fullscreen, AppId = "dev.gpx.test", TabbingIdentifier = "docs",
                    Decorations = WindowDecorations.Client, Minimizable = false });
            var pw = cx.PlatformWindow(full.Window);
            Assert.True(pw.IsFullscreen && !full.Window.IsMaximized, "opens fullscreen");
            Assert.Equal(new Size(1920, 1080), full.Window.ViewportSize, "covers the whole display");
            Assert.True(pw.Options is { AppId: "dev.gpx.test", TabbingIdentifier: "docs", Decorations: WindowDecorations.Client, Minimizable: false }, "hints reach the platform");
        });

        t.Test("WindowBounds round-trips state and restore bounds; pixel snapping; WithRemSize; system bell", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 2);
            var restore = new Bounds(new Point(100, 80), new Size(300, 200));
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Bounds = restore });
            var w = h.Window;
            Assert.Equal(new WindowBounds(WindowStartState.Windowed, restore), w.WindowBounds(), "windowed");
            w.Zoom();
            Assert.Equal(new WindowBounds(WindowStartState.Maximized, restore), w.WindowBounds(), "maximized keeps the pre-zoom bounds");
            var saved = w.WindowBounds();
            var h2 = cx.OpenWindow(() => new FnView((v, ww, c) => Ui.Div().SizeFull()), new WindowOptions { Bounds = saved.Restore, StartState = saved.State });
            Assert.Equal(saved, h2.Window.WindowBounds(), "reopening with the saved WindowBounds restores the state");
            Assert.Equal(10.5f, w.PixelSnap(10.4f), "scale 2: half-pixel grid");
            Assert.Equal(new Bounds(new Point(0.5f, 1), new Size(10, 9.5f)), w.PixelSnap(new Bounds(new Point(0.4f, 1.1f), new Size(10.1f, 9.4f))), "edges snap");
            float inner = 0;
            w.WithRemSize(20, () => { inner = w.RemSize; });
            Assert.True(inner == 20 && w.RemSize == 16, "WithRemSize scopes the rem size");
            w.PlaySystemBell();
            Assert.Equal(1, cx.PlatformWindow(w).SystemBells, "bell reaches the platform");
        });

        t.Test("screen bounds, positioning, display lookup, minimize and zoom state", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 2);
            cx.Platform.SimulatedDisplays.Add(new PlatformDisplay(2, false, new Bounds(new Point(1920, 0), new Size(1280, 800)),
                new Bounds(new Point(1920, 0), new Size(1280, 800)), 1, 120));
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()),
                new WindowOptions { Bounds = new Bounds(new Point(100, 50), new Size(300, 200)) });
            var win = h.Window;
            Assert.Equal(new Bounds(new Point(100, 50), new Size(300, 200)), win.ScreenBounds);
            Assert.Equal(new Bounds(Point.Zero, new Size(300, 200)), win.Bounds, "layout bounds stay origin 0");
            Assert.Equal(1u, win.Display!.Id);
            Assert.Equal(2, cx.App.Displays.Count);
            Assert.Equal(1u, cx.App.PrimaryDisplay!.Id);
            Assert.Equal(120f, cx.App.FindDisplay(2)!.RefreshHz);
            Assert.Null(cx.App.FindDisplay(9));
            win.SetScreenPosition(new Point(2000, 100));
            Assert.Equal(new Point(2000, 100), win.ScreenBounds.Origin);
            Assert.Equal(2u, win.Display!.Id, "moved onto the second display");
            Assert.False(win.IsMaximized);
            win.Zoom();
            Assert.True(win.IsMaximized);
            win.Minimize();
            Assert.True(win.IsMinimized);
            Assert.False(win.IsWindowActive, "minimizing deactivates");
            win.Activate();
            Assert.False(win.IsMinimized);
        });

        t.Test("open_url validates, reveal_path, path prompts (answered and cancelled), keyboard layout observer, auto-hide scrollbars", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var app = cx.App;
            app.OpenUrl("https://zed.dev/docs");
            Assert.SequenceEqual(new[] { "https://zed.dev/docs" }, cx.Platform.OpenedUrls);
            var ex = Assert.Throws<ArgumentException>(() => app.OpenUrl("zed.dev"));
            Assert.True(ex.Message.Contains("Fix:"), ex.Message);
            app.RevealPath("/tmp/x.txt");
            Assert.SequenceEqual(new[] { "/tmp/x.txt" }, cx.Platform.RevealedPaths);
            Assert.Null(app.PromptForPaths(new PathPromptOptions()).Result, "no responder = cancelled");
            cx.Platform.PathPromptResponder = o => o.Multiple ? new[] { "/a", "/b" } : new[] { "/a" };
            Assert.SequenceEqual(new[] { "/a", "/b" }, app.PromptForPaths(new PathPromptOptions(Multiple: true)).Result!);
            Assert.True(cx.Platform.PathPrompts[^1].Multiple);
            cx.Platform.NewPathPromptResponder = (dir, name) => dir + "/" + (name ?? "untitled");
            Assert.Equal("/docs/report.txt", app.PromptForNewPath("/docs", "report.txt").Result);
            Assert.Equal("U.S.", app.KeyboardLayout.Name);
            var layouts = new List<string>();
            using var sub = app.ObserveKeyboardLayout(a => layouts.Add(a.KeyboardLayout.Id));
            cx.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout("com.apple.keylayout.Dvorak", "Dvorak"));
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { "com.apple.keylayout.Dvorak" }, layouts);
            Assert.False(app.ShouldAutoHideScrollbars);
            cx.Platform.ShouldAutoHideScrollbars = true;
            Assert.True(app.ShouldAutoHideScrollbars);
        });

        t.Test("menu validation follows the focused path / app listeners; dock menu; window background, edited flag, window move", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            Assert.False(cx.Platform.SimulateValidateMenuAction(new SysPing()), "no listener anywhere: disabled");
            cx.App.OnAction<SysPing>((a, app) => { });
            Assert.True(cx.Platform.SimulateValidateMenuAction(new SysPing()), "app-level listener: enabled (no window)");
            Assert.False(cx.Platform.SimulateValidateMenuAction(new SysPong()));
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull().Child(Ui.Div().Id("child").Size(10).OnAction<SysPong>((a, ww, app) => { }))),
                new WindowOptions { WindowBackground = WindowBackgroundAppearance.Blurred });
            var win = h.Window;
            Assert.Equal(win.IsActionAvailable(new SysPong(), cx.App), cx.Platform.SimulateValidateMenuAction(new SysPong()), "same route as menu dispatch (active window's focus target)");
            Assert.True(cx.Platform.SimulateValidateMenuAction(new SysPing()), "app listener still counts with a window open");
            var pw = cx.PlatformWindow(win);
            cx.App.SetDockMenu([new PlatformMenuItem("New Window", new SysPing())]);
            Assert.Equal("New Window", cx.Platform.DockMenu[0].Title);
            Assert.Equal(WindowBackgroundAppearance.Blurred, pw.BackgroundAppearance);
            win.SetBackgroundAppearance(WindowBackgroundAppearance.Transparent);
            Assert.Equal(WindowBackgroundAppearance.Transparent, pw.BackgroundAppearance);
            Assert.False(win.IsWindowEdited);
            win.SetWindowEdited(true);
            Assert.True(win.IsWindowEdited);
            win.StartWindowMove();
            Assert.Equal(1, pw.WindowMoveRequests);
        });
    });
}
