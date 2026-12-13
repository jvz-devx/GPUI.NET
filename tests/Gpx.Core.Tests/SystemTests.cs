namespace Gpx.Core.Tests;

// PARITY 2.1 (window bounds/positioning, minimized/maximized, display) and the core facade of 3.3 (appearance, displays,
// open_url, reveal_path, path prompts, keyboard layout, auto-hide scrollbars) against the headless platform's simulation.
sealed record SysPing : IAction;
sealed record SysPong : IAction;
[System.Text.Json.Serialization.JsonSerializable(typeof(int[]))]
internal sealed partial class M2ClipboardJson : System.Text.Json.Serialization.JsonSerializerContext;

static class SystemTests
{
    public static void Register(TestRegistry t) => t.Group("system", t =>
    {
        t.AppTest("appearance change re-renders windows, runs window observers then app observers; unchanged appearance does nothing", new Size(100, 100), 1, cx =>
        {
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

        t.AppTest("moving a window runs bounds observers (GPUI on_moved); no move, no callback; no re-render", new Size(100, 100), 1, cx =>
        {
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
        t.AppTest("WindowOptions start state, display, restore bounds and platform hints (GPUI WindowBounds, display_id, app_id, tabbing_identifier)", new Size(100, 100), 1, cx =>
        {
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

        t.AppTest("WindowBounds round-trips state and restore bounds; pixel snapping; WithRemSize; system bell", new Size(100, 100), 2, cx =>
        {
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

        t.AppTest("screen bounds, positioning, display lookup, minimize and zoom state", new Size(100, 100), 2, cx =>
        {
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
            Assert.False(win.IsActive, "minimizing deactivates");
            win.Activate();
            Assert.False(win.IsMinimized);
        });

        t.AppTest("open_url validates, reveal_path, path prompts (answered and cancelled), keyboard layout observer, auto-hide scrollbars", new Size(100, 100), 1, cx =>
        {
            var app = cx.App;
            app.OpenUrl("https://zed.dev/docs");
            Assert.SequenceEqual(new[] { "https://zed.dev/docs" }, cx.Platform.OpenedUrls);
#pragma warning disable GPX0103 // the test checks the runtime rejection
            var ex = Assert.Throws<ArgumentException>(() => app.OpenUrl("zed.dev"));
#pragma warning restore GPX0103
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
            Assert.Equal(ScrollbarSettings.Default, app.ScrollbarSettings);
            var seenScrollbars = new List<ScrollbarSettings>();
            using var scrollSub = app.ObserveScrollbarSettings(a => seenScrollbars.Add(a.ScrollbarSettings));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.JumpToClick));
            cx.RunUntilParked();
            Assert.True(app.ShouldAutoHideScrollbars);
            Assert.Equal(new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.JumpToClick), app.ScrollbarSettings);
            Assert.SequenceEqual([new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.JumpToClick)], seenScrollbars);
            cx.Platform.ShouldAutoHideScrollbars = false;
            Assert.False(app.ShouldAutoHideScrollbars);
        });

        t.AppTest("menu validation follows the focused path / app listeners; dock menu; window background, edited flag, window move", new Size(100, 100), 1, cx =>
        {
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

        // Lane M: native tab actions from the system Window menu and WindowKind.AnchoredPopup (upstream @7c643f45), headless.
        t.AppTest("system tabs: Window-menu tab actions (merge, next/previous with wrap, tab bar toggle, move) reach ObserveSystemWindowTabActions", new Size(100, 100), 1, cx =>
        {
            WindowHandle<FnView> Open(string title) => cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Title = title, TabbingIdentifier = "docs" });
            var a = Open("A"); var b = Open("B"); var c = Open("C");
            var pa = cx.PlatformWindow(a.Window); var pb = cx.PlatformWindow(b.Window); var pc = cx.PlatformWindow(c.Window);
            var seen = new List<string>();
            using var sa = a.Window.ObserveSystemWindowTabActions((act, w, app) => seen.Add("A:" + act));
            using var sb = b.Window.ObserveSystemWindowTabActions((act, w, app) => seen.Add("B:" + act));

            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.MergeAllWindows);
            Assert.Equal(3, a.Window.TabbedWindows()?.Count ?? 0, "merged: three tabs");
            Assert.True(ReferenceEquals(pa.SelectedTab, pa), "the merging window stays selected");
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.SelectNextTab);
            Assert.True(ReferenceEquals(pa.SelectedTab, pb) && ReferenceEquals(pc.SelectedTab, pb), "next: B, the same for every tab of the group");
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.SelectPreviousTab);
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.SelectPreviousTab);
            Assert.True(ReferenceEquals(pa.SelectedTab, pc), "previous twice from B: wraps to the last tab");
            Assert.True(a.Window.TabBarVisible, "tab bar shown with three tabs");
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.ToggleTabBar);
            Assert.True(!a.Window.TabBarVisible, "toggled off");
            pb.SimulateSystemWindowTabAction(SystemWindowTabAction.MoveTabToNewWindow);
            Assert.True(b.Window.TabbedWindows() is null && a.Window.TabbedWindows()?.Count == 2, "B moved out");
            Assert.Equal("A:MergeAllWindows,A:SelectNextTab,A:SelectPreviousTab,A:SelectPreviousTab,A:ToggleTabBar,B:MoveTabToNewWindow",
                string.Join(",", seen), "each action reported once, to the window it was sent to");
            sa.Dispose();
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.ToggleTabBar);
            Assert.Equal(6, seen.Count, "disposed subscription: no call");

            var nested = new List<SystemWindowTabAction>();
            using var trigger = a.Window.ObserveSystemWindowTabActions((act, _, _) =>
            {
                if (act == SystemWindowTabAction.SelectNextTab)
                    pa.SimulateSystemWindowTabAction(SystemWindowTabAction.SelectPreviousTab);
            });
            using var observer = a.Window.ObserveSystemWindowTabActions((act, _, _) => nested.Add(act));
            pa.SimulateSystemWindowTabAction(SystemWindowTabAction.SelectNextTab);
            Assert.SequenceEqual(new[] { SystemWindowTabAction.SelectPreviousTab, SystemWindowTabAction.SelectNextTab },
                nested, "a nested tab action must not overwrite the outer action for later observers");
        });

        t.AppTest("window kind: WindowKind.AnchoredPopup is rejected like upstream (PopupNotSupportedException); PopupOptions defaults", new Size(100, 100), 1, cx =>
        {
            var parent = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Title = "parent" });
            var popup = new PopupOptions(parent.Window.Handle, new Bounds(10, 20, 80, 24), PopupAnchor.BottomLeft, PopupGravity.BottomRight,
                PopupConstraintAdjustment.FlipY | PopupConstraintAdjustment.SlideX);
            var opts = new WindowOptions { Kind = WindowKind.AnchoredPopup, Popup = popup, Bounds = new Bounds(0, 0, 120, 90) };
            int before = cx.App.WindowHandles.Count;
            var ex = Assert.Throws<PopupNotSupportedException>(() => cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), opts));
            Assert.Equal("this platform cannot open WindowKind.AnchoredPopup windows; use an in-window overlay instead", ex.Message);
            Assert.Equal(before, cx.App.WindowHandles.Count, "no window was created");
            var d = new PopupOptions(parent.Window.Handle, new Bounds(0, 0, 1, 1));
            Assert.True(d.Anchor == PopupAnchor.Center && d.Gravity == PopupGravity.Center && d.ConstraintAdjustment == PopupConstraintAdjustment.None
                && d.Offset == default && !d.Grab, "defaults as upstream (Center, Center, no adjustment, no offset, no grab)");
            Assert.True((int)PopupConstraintAdjustment.SlideX == 1 && (int)PopupConstraintAdjustment.ResizeY == 32, "flag values as upstream");
        });

        // M2 window chrome (lead): core forwarders + headless simulation of the GPUI PlatformWindow members (upstream @7c643f45).
        t.AppTest("M2 chrome: title, document path, titlebar double-click per setting, traffic lights, titlebar visibility, controls, decorations", new Size(100, 100), 1, cx =>
        {
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Title = "Doc", Bounds = new Bounds(10, 10, 300, 200) });
            var w = h.Window; var pw = cx.PlatformWindow(w);
            Assert.Equal("Doc", w.WindowTitle(), "window_title");
            w.SetTitle("Renamed");
            Assert.Equal("Renamed", w.WindowTitle(), "set_window_title reaches the platform");
            Assert.True(w.IsResizable && w.IsMinimizable, "defaults: resizable, minimizable");
            Assert.True(w.DocumentPath is null, "no document path by default");
            w.SetDocumentPath("/tmp/report.txt");
            Assert.Equal("/tmp/report.txt", w.DocumentPath);
            w.SetDocumentPath(null);
            Assert.True(w.DocumentPath is null, "null clears it");

            pw.TitlebarDoubleClickAction = "None";
            w.TitlebarDoubleClick();
            Assert.True(!w.IsMaximized && !w.IsMinimized, "None: nothing");
            pw.TitlebarDoubleClickAction = "Maximize";
            w.TitlebarDoubleClick();
            Assert.True(w.IsMaximized, "Maximize: zoom");
            w.TitlebarDoubleClick();
            Assert.True(!w.IsMaximized, "again: unzoom");
            pw.TitlebarDoubleClickAction = "Minimize";
            w.TitlebarDoubleClick();
            Assert.True(w.IsMinimized, "Minimize: minimize");
            w.Activate();

            var fixedWin = cx.OpenWindow(() => new FnView((v, ww, c) => Ui.Div().SizeFull()), new WindowOptions { Resizable = false, Minimizable = false });
            var fpw = cx.PlatformWindow(fixedWin.Window);
            Assert.True(!fixedWin.Window.IsResizable && !fixedWin.Window.IsMinimizable, "is_resizable/is_minimizable follow WindowOptions");
            fpw.TitlebarDoubleClickAction = "Maximize"; fixedWin.Window.TitlebarDoubleClick();
            fpw.TitlebarDoubleClickAction = "Minimize"; fixedWin.Window.TitlebarDoubleClick();
            Assert.True(!fixedWin.Window.IsMaximized && !fixedWin.Window.IsMinimized, "not resizable/minimizable: the setting does nothing");
            Assert.Equal(2, fpw.TitlebarDoubleClicks);

            w.SetTrafficLightPosition(new Point(12, 18));
            Assert.Equal(new Point(12, 18), pw.TrafficLightPosition, "set_traffic_light_position");
            w.SetNativeTitlebarVisibility(false);
            Assert.True(!pw.NativeTitlebarVisible, "set_native_titlebar_visibility(false)");
            Assert.Equal(new WindowControls(), w.WindowControls(), "default controls: all");
            Assert.True(w.WindowControls() is { Fullscreen: true, Maximize: true, Minimize: true, WindowMenu: true }, "all true");
            Assert.Equal(Decorations.Server, w.WindowDecorations(), "server decorations by default");
            w.RequestDecorations(WindowDecorations.Client);
            Assert.Equal(WindowDecorations.Client, w.WindowDecorations().Kind, "request_decorations (headless grants it like a compositor would)");
        });

        t.AppTest("M2 chrome: visibility observers, request_attention only while inactive, native tabs merge/move, native window state round-trip", new Size(100, 100), 1, cx =>
        {
            var a = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Title = "A", TabbingIdentifier = "docs", Bounds = new Bounds(10, 10, 300, 200) });
            var b = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Title = "B", TabbingIdentifier = "docs" });
            var other = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().SizeFull()), new WindowOptions { Title = "C", TabbingIdentifier = "other" });
            var pa = cx.PlatformWindow(a.Window);
            var seen = new List<WindowVisibility>();
            using var sub = a.Window.ObserveWindowVisibility((vis, w, app) => seen.Add(vis));
            Assert.True(a.Window.IsVisible, "visible at open");
            pa.SimulateVisibility(WindowVisibility.Hidden);
            pa.SimulateVisibility(WindowVisibility.Hidden);
            cx.RunUntilParked();
            Assert.True(!a.Window.IsVisible && a.Window.Visibility == WindowVisibility.Hidden, "covered: hidden");
            pa.SimulateVisibility(WindowVisibility.Visible);
            cx.RunUntilParked();
            Assert.Equal("Hidden,Visible", string.Join(",", seen), "one call per change");

            a.Window.Activate();
            a.Window.RequestAttention();
            Assert.Equal(0, pa.AttentionRequests, "active window: no attention request (upstream returns early)");
            b.Window.Activate();
            a.Window.RequestAttention();
            Assert.Equal(1, pa.AttentionRequests, "inactive: requested");

            Assert.True(a.Window.TabbedWindows() is null && !a.Window.TabBarVisible, "not tabbed yet");
            a.Window.MergeAllWindows();
            var tabs = a.Window.TabbedWindows()!;
            Assert.Equal("A,B", string.Join(",", tabs.Select(t => t.Title)), "merge_all_windows: same tabbing identifier only");
            Assert.True(tabs[1].Handle == b.Window.Handle && a.Window.TabBarVisible, "tabs map to Gpx window handles; tab bar visible");
            b.Window.MoveTabToNewWindow();
            Assert.True(a.Window.TabbedWindows() is null && !a.Window.TabBarVisible, "move_tab_to_new_window: back to one window");
            a.Window.SetTabbingIdentifier("other");
            a.Window.MergeAllWindows();
            Assert.Equal("A,C", string.Join(",", a.Window.TabbedWindows()!.Select(t => t.Title)), "set_tabbing_identifier changes the group");

            var state = a.Window.NativeWindowState()!;
            a.Window.Resize(new Size(500, 400));
            cx.PlatformWindow(a.Window).SetScreenPosition(new Point(40, 50));
            a.Window.RestoreNativeWindowState(state);
            Assert.Equal(new Bounds(10, 10, 300, 200), a.Window.ScreenBounds, "restore_native_window_state puts the window back");
            a.Window.RestoreNativeWindowState("garbage"u8);
            Assert.Equal(new Bounds(10, 10, 300, 200), a.Window.ScreenBounds, "invalid state is ignored");
        });
        // ---- Clipboard parity, power/thermal state, frame-interval policy (headless simulation of the platform side)
        t.Test("clipboard: ClipboardItem follows upstream (text joining, path fallback, single-entry metadata, combined string, equality, JSON)", () =>
        {
            Assert.Equal("a", ClipboardItem.FromString("a").Text);
            Assert.Null(new ClipboardItem().Text, "no entries, no text");
            Assert.Null(ClipboardItem.FromString("").Text, "an empty string is no text (upstream text() → None)");
            var mixed = new ClipboardItem(new ClipboardString("a", "m1"), new ClipboardExternalPaths(["/x"]), new ClipboardString("b", "m2"));
            Assert.Equal("ab", mixed.Text, "string entries joined, paths ignored when there is text");
            Assert.Equal("/x/y", ClipboardItem.FromPaths(["/x", "/y"]).Text, "paths joined (no separator) when there is no string, as upstream");
            Assert.Null(mixed.Metadata, "metadata only for exactly one string entry");
            Assert.Equal("m", ClipboardItem.FromStringWithMetadata("t", "m").Metadata);
            Assert.Equal(new ClipboardString("ab", "m1"), mixed.CombinedString(), "combined string keeps the first metadata");
            Assert.Null(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Png, [1])).CombinedString());

            Assert.Equal(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Png, [1, 2])), ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Png, [1, 2])), "images compare by bytes");
            Assert.True(ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Png, [1, 2])) != ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Jpeg, [1, 2])), "and format");
            Assert.Equal(ClipboardItem.FromPaths(["/a", "/b"]), ClipboardItem.FromPaths(new List<string> { "/a", "/b" }), "paths compare by value");
            Assert.True(ClipboardItem.FromString("x") != ClipboardItem.FromStringWithMetadata("x", "m"), "metadata is part of equality");
            Assert.Equal(ClipboardItem.FromString("x").GetHashCode(), new ClipboardItem("x").GetHashCode());

            var json = ClipboardItem.FromStringWithJsonMetadata("t", new[] { 3, 4 }, M2ClipboardJson.Default.Int32Array);
            Assert.Equal("[3,4]", json.Metadata);
            Assert.SequenceEqual(new[] { 3, 4 }, ((ClipboardString)json.Entries[0]).MetadataJson(M2ClipboardJson.Default.Int32Array)!);
            Assert.Null(new ClipboardString("t", "not json").MetadataJson(M2ClipboardJson.Default.Int32Array), "unparsable metadata → default");

            Assert.Equal(0xE71FA2190541574BUL, ClipboardString.TextHash("abc"), "text hash: FNV-1a 64 of UTF-8, stable across runs");
            Assert.Equal(0xA35FF71F960240E0UL, ClipboardString.TextHash("héllo"));
            foreach (var f in ImageFormats.All) Assert.Equal(f, ImageFormats.FromMimeType(f.MimeType()), f.ToString());
            Assert.SequenceEqual(new[] { "png", "jpg", "webp", "gif", "svg", "bmp", "tiff", "ico", "pnm" }, ImageFormats.All.Select(f => f.Extension()));
            Assert.Equal(ImageFormat.Png, ImageFormats.All[0], "reading preference starts with PNG");
            Assert.Equal("the platform refused to let the app read the clipboard: nope", new ClipboardReadException(ClipboardReadError.Denied, "nope").Message);
            Assert.Equal("no clipboard is available to read from", new ClipboardReadException(ClipboardReadError.Unavailable).Message);
        });

        t.AppTest("clipboard: headless clipboard, Find pasteboard and PRIMARY keep items as written; App wrappers; async read delay and error", cx =>
        {
            var app = cx.App;
            var item = ClipboardItem.FromStringWithMetadata("needle", "{\"case\":true}");
            app.WriteToClipboard(item);
            Assert.Equal(item, app.ReadFromClipboard(), "metadata survives");
            Assert.Equal("needle", cx.ClipboardText, "plain-text view of the same clipboard");
            app.WriteToClipboard("plain");
            Assert.Equal(ClipboardItem.FromString("plain"), app.ReadFromClipboard());
            var img = ClipboardItem.FromImage(new ClipboardImage(ImageFormat.Gif, [1, 2, 3]));
            app.WriteToClipboard(img);
            Assert.Equal(img, app.ReadFromClipboard());
            Assert.Null(cx.ClipboardText, "an image has no text");
            app.WriteToClipboard(new ClipboardItem());
            Assert.Null(app.ReadFromClipboard(), "an empty item clears");

            Assert.Null(app.ReadFromFindPasteboard());
            app.WriteToFindPasteboard(ClipboardItem.FromString("find me"));
            Assert.Equal("find me", app.ReadFromFindPasteboard()!.Text);
            Assert.Null(app.ReadFromClipboard(), "the find pasteboard is separate");
            app.WriteToPrimary(ClipboardItem.FromString("sel"));
            Assert.Equal("sel", ((IPlatformBackend)cx.Platform).ReadPrimaryText());
            Assert.Null(app.ReadFromClipboard(), "PRIMARY is separate");

            app.WriteToClipboard("later");
            cx.Platform.SimulatedClipboardReadDelayMs = 50;
            var pending = app.ReadFromClipboardAsync();
            cx.RunUntilParked();
            Assert.False(pending.IsCompleted, "an asynchronous clipboard completes only when its contents arrive");
            cx.AdvanceClock(TimeSpan.FromMilliseconds(50));
            Assert.True(pending.IsCompletedSuccessfully && pending.Result!.Text == "later", "completed with the item");
            cx.Platform.SimulatedClipboardReadDelayMs = null;
            cx.Platform.SimulatedClipboardReadError = new ClipboardReadException(ClipboardReadError.Denied, "user declined");
            var denied = app.ReadFromClipboardAsync();
            Assert.True(denied.IsFaulted && denied.Exception!.InnerException is ClipboardReadException { Error: ClipboardReadError.Denied } e
                && e.Message == "the platform refused to let the app read the clipboard: user declined", "permission-gated read fails with ClipboardReadError.Denied");
        });

        t.AppTest("system notifications: thermal/power simulation notifies deferred on the main thread; frame-interval policy and WindowOptions defaults as upstream", cx =>
        {
            IPlatformBackend ip = cx.Platform;
            Assert.True(ip.ThermalState == ThermalState.Nominal && ip.PowerMode == PowerMode.Unknown, "defaults");
            int thermal = 0, power = 0;
            ip.OnThermalStateChange(() => { Assert.True(ip.Dispatcher.IsMainThread, "main thread"); thermal++; });
            ip.OnPowerModeChange(() => power++);
            cx.Platform.SimulateThermalStateChange(ThermalState.Serious);
            Assert.True(ip.ThermalState == ThermalState.Serious && thermal == 0, "state visible at once, callback deferred");
            cx.RunUntilParked();
            Assert.Equal(1, thermal);
            cx.Platform.SimulatePowerModeChange(PowerMode.LowPower);
            cx.RunUntilParked();
            Assert.True(power == 1 && thermal == 1 && ip.PowerMode == PowerMode.LowPower, "power callback only");

            var o = new WindowOptions();
            Assert.True(o.InactiveFrameInterval == TimeSpan.FromMicroseconds(33_333) && o.LowPowerFrameInterval == TimeSpan.FromMicroseconds(33_333)
                && o.ThermalFrameInterval == TimeSpan.FromMicroseconds(16_667), "upstream defaults ≈30/30/60 fps");
            TimeSpan? Min(bool throttle, bool inactive, ThermalState ts, PowerMode pm, WindowOptions? w = null) =>
                FrameIntervalPolicy.MinimumFrameInterval(w ?? o, throttle, inactive, ts, pm);
            var ms33 = TimeSpan.FromMicroseconds(33_333); var ms16 = TimeSpan.FromMicroseconds(16_667);
            Assert.Null(Min(false, true, ThermalState.Critical, PowerMode.LowPower), "required presentations are never limited");
            Assert.Null(Min(true, false, ThermalState.Nominal, PowerMode.Unknown), "active, nominal: no limit");
            foreach (var pm in new[] { PowerMode.Unknown, PowerMode.Balanced, PowerMode.HighPower })
            {
                Assert.Null(Min(true, false, ThermalState.Nominal, pm), pm + ": no limit");
                Assert.Equal(ms16, Min(true, false, ThermalState.Serious, pm), pm + " + Serious: thermal limit");
            }
            Assert.Equal(ms33, Min(true, false, ThermalState.Nominal, PowerMode.LowPower), "low power");
            Assert.Equal(ms33, Min(true, false, ThermalState.Critical, PowerMode.LowPower), "longest applicable limit wins");
            Assert.Null(Min(true, false, ThermalState.Fair, PowerMode.Unknown), "Fair does not limit");
            Assert.Equal(ms33, Min(true, true, ThermalState.Nominal, PowerMode.Unknown), "inactive without high-rate input");
            var custom = new WindowOptions { InactiveFrameInterval = TimeSpan.FromMilliseconds(10), LowPowerFrameInterval = null, ThermalFrameInterval = TimeSpan.FromMilliseconds(100) };
            Assert.Equal(TimeSpan.FromMilliseconds(100), Min(true, true, ThermalState.Critical, PowerMode.LowPower, custom), "custom: thermal 100 > inactive 10; low power disabled");
            Assert.Equal(TimeSpan.FromMilliseconds(10), Min(true, true, ThermalState.Nominal, PowerMode.LowPower, custom), "null limit takes no part");
            var off = new WindowOptions { InactiveFrameInterval = null, LowPowerFrameInterval = null, ThermalFrameInterval = null };
            Assert.Null(Min(true, true, ThermalState.Critical, PowerMode.LowPower, off), "all limits disabled");
        });
    });
}
