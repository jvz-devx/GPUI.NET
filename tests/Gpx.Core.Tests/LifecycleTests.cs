using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.1 (App/Window lifecycle), 2.2 (entity/context semantics), 2.3 (executor/task cancellation).
static class LifecycleTests
{
    static IIntoElement Empty(FnView v, Window w, Context<FnView> c) => Ui.Div();

    public static void Register(TestRegistry t) => t.Group("lifecycle", t =>
    {
        t.Test("open/close N windows releases window-owned entities", () =>
        {
            using var cx = TestAppContext.New();
            var handles = new List<WindowHandle<FnView>>();
            var children = new List<Entity<Counter>>();
            for (int i = 0; i < 5; i++)
                handles.Add(cx.OpenWindow((w, app) =>
                {
                    children.Add(app.New(() => new Counter { Count = i }));
                    return app.New(() => new FnView(Empty));
                }));
            Assert.Equal(5, cx.App.Windows.Count);
            Assert.Equal(5, cx.App.WindowHandles.Count);
            Assert.Equal(10, cx.App.EntityCount);
            var closed = new List<WindowId>();
            cx.App.OnWindowClosed((app, id) => closed.Add(id));
            for (int i = 0; i < 5; i += 2) handles[i].Window.Close();
            Assert.Equal(2, cx.App.Windows.Count);
            Assert.True(handles[0].RootView.IsReleased && children[0].IsReleased && children[2].IsReleased && children[4].IsReleased);
            Assert.False(children[1].IsReleased || children[3].IsReleased);
            Assert.Equal(4, cx.App.EntityCount);
            Assert.SequenceEqual(new[] { handles[0].Id, handles[2].Id, handles[4].Id }, closed);
            Assert.False(handles[0].IsOpen);
            var ex = Assert.Throws<InvalidOperationException>(() => handles[0].Update(cx.App, (v, w, c) => { }));
            Assert.True(ex.Message.Contains("Fix:"), ex.Message);
            Assert.Equal(2, cx.Platform.OpenWindows.Count, "platform windows closed");
        });

        t.Test("quit mode LastWindowClosed quits after last window; Default keeps running", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.OpenWindow(() => new FnView(Empty));
            a.Window.Close();
            Assert.False(cx.Platform.IsQuit, "default mode keeps the app running (macOS)");
            cx.App.SetQuitMode(QuitMode.LastWindowClosed);
            var b = cx.OpenWindow(() => new FnView(Empty));
            var c = cx.OpenWindow(() => new FnView(Empty));
            b.Window.Close();
            Assert.False(cx.Platform.IsQuit);
            cx.PlatformWindow(c.Window).SimulateUserClose();
            Assert.True(cx.Platform.IsQuit, "quit after last window closed");
            Assert.Equal(0, cx.App.EntityCount);
        });

        t.Test("AnyWindowHandle downcast/update and active window tracking", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.OpenWindow(() => new FnView(Empty));
            var b = cx.OpenWindow(() => new FnView(Empty));
            Assert.True(cx.App.ActiveWindow == b.Window, "newest focused window is active");
            AnyWindowHandle any = a.Window.Handle;
            Assert.True(any.Equals(a), "handle equality");
            Assert.True(any.Downcast<FnView>() == a);
            Assert.True(any.RootViewType == typeof(FnView));
            var title = any.Update(cx.App, (w, app) => { w.SetTitle("A"); w.Activate(); return "ok"; });
            Assert.Equal("ok", title);
            Assert.Equal("A", cx.PlatformWindow(a.Window).Title);
            Assert.True(cx.App.ActiveWindow == a.Window && !b.Window.IsActive, "activate switches key window");
            a.Window.Minimize();
            Assert.True(cx.PlatformWindow(a.Window).IsMinimized && !a.Window.IsActive);
            a.Window.Zoom(); Assert.True(cx.PlatformWindow(a.Window).IsZoomed);
            a.Window.ToggleFullscreen(); Assert.True(a.Window.IsFullscreen);
        });

        t.Test("min size clamps resize; bounds and activation observers", () =>
        {
            using var cx = TestAppContext.New();
            var h = cx.OpenWindow(() => new FnView(Empty), new WindowOptions { Bounds = new Bounds(new Point(0, 0), new Size(300, 200)), MinSize = new Size(200, 150) });
            var log = new List<string>();
            h.Update(cx.App, (v, w, c) =>
            {
                c.ObserveWindowBounds(w, (vv, ww, cc) => log.Add($"bounds {ww.ViewportSize.Width}x{ww.ViewportSize.Height}"));
                c.ObserveWindowActivation(w, (vv, ww, cc) => log.Add("active " + ww.IsActive));
            });
            h.Window.Resize(new Size(100, 400));
            Assert.Equal(200f, h.Window.ViewportSize.Width, "clamped to min width");
            Assert.Equal(400f, h.Window.Bounds.Size.Height);
            cx.PlatformWindow(h.Window).SimulateActivation(false);
            Assert.SequenceEqual(["bounds 200x400", "active False"], log);
        });

        t.Test("observe_new sees entities with their window", () =>
        {
            using var cx = TestAppContext.New();
            var seen = new List<string>();
            var sub = cx.App.ObserveNew<Counter>((c, w, ccx) => { c.Count = 7; seen.Add(w is null ? "no window" : "window " + w.Id.Value); });
            var e = cx.New(() => new Counter());
            Assert.Equal(7, cx.Read(e).Count);
            var h = cx.OpenWindow((w, app) => { app.New(() => new Counter()); return app.New(() => new FnView(Empty)); });
            sub.Dispose();
            cx.New(() => new Counter());
            Assert.SequenceEqual(["no window", "window " + h.Id.Value], seen);
        });

        t.Test("observe_self, subscribe_self, defer_in, on_release_in", () =>
        {
            using var cx = TestAppContext.New();
            var h = cx.OpenWindow(() => new FnView(Empty));
            var log = new List<string>();
            var e = cx.New<Counter>(c =>
            {
                c.ObserveSelf((s, sc) => log.Add("self notified " + s.Count));
                c.SubscribeSelf<string>((s, ev, sc) => log.Add("self event " + ev));
                c.OnReleaseIn(h.Window, (s, w, app) => log.Add("released in window " + w.Id.Value));
                return new Counter();
            });
            cx.Update(app => e.Update(app, (c, ec) =>
            {
                c.Count = 3; ec.Notify(); ec.Emit("hi");
                ec.DeferIn(h.Window, (s, w, sc) => log.Add("deferred in " + w.Id.Value));
                log.Add("update end");
            }));
            cx.Update(app => e.Release(app));
            Assert.SequenceEqual(["update end", "self notified 3", "self event hi", "deferred in " + h.Id.Value, "released in window " + h.Id.Value], log);
        });

        t.Test("entity shared across windows redraws both", () =>
        {
            using var cx = TestAppContext.New();
            var shared = cx.New(() => new Counter());
            IIntoElement R(FnView v, Window w, Context<FnView> c) => Ui.Text("n=" + shared.Read(c).Count);
            var a = cx.OpenWindow(() => new FnView(R));
            var b = cx.OpenWindow(() => new FnView(R));
            cx.Draw(a.Window); cx.Draw(b.Window);
            long fa = a.Window.FrameCount, fb = b.Window.FrameCount;
            cx.Update(app => shared.Update(app, (c, ec) => { c.Count++; ec.Notify(); }));
            Assert.True(a.Window.IsDirty && b.Window.IsDirty, "both windows invalidated");
            cx.Draw(a.Window); cx.Draw(b.Window);
            Assert.Equal(fa + 1, a.Window.FrameCount);
            Assert.Equal(fb + 1, b.Window.FrameCount);
        });

        t.Test("globals: set/update/observe_global/clear", () =>
        {
            using var cx = TestAppContext.New();
            var log = new List<string>();
            cx.App.ObserveGlobal<List<int>>(app => log.Add("changed " + (app.TryGlobal<List<int>>()?.Count ?? -1)));
            cx.App.SetGlobal(new List<int> { 1 });
            cx.App.UpdateGlobal<List<int>>((g, app) => g.Add(2));
            cx.App.ClearGlobals();
            Assert.False(cx.App.HasGlobal<List<int>>());
            Assert.SequenceEqual(["changed 1", "changed 2", "changed -1"], log);
            var ex = Assert.Throws<InvalidOperationException>(() => cx.App.Global<List<int>>());
            Assert.True(ex.Message.Contains("Fix:"), ex.Message);
        });

        t.Test("spawned task is cancelled when its entity is released", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
            bool resumed = false;
            CancellationToken token = default;
            Task? task = null;
            cx.Update(app => e.Update(app, (c, ec) =>
            {
                token = ec.SpawnToken;
                task = ec.Spawn(async (weak, acx) => { await acx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(5)); resumed = true; });
            }));
            cx.RunUntilParked();
            cx.Update(app => e.Release(app));
            Assert.True(task!.IsCanceled, "task cancelled on release");
            Assert.True(token.IsCancellationRequested);
            cx.AdvanceClock(TimeSpan.FromSeconds(10));
            Assert.False(resumed, "continuation after release never runs");
        });

        t.Test("app tasks are cancelled at quit", () =>
        {
            var cx = TestAppContext.New();
            bool resumed = false;
            var task = cx.App.Spawn(async app => { await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); resumed = true; });
            cx.RunUntilParked();
            cx.Quit();
            Assert.True(task.IsCanceled);
            Assert.False(resumed);
        });

        t.Test("child entity task survives sibling release; entity tasks independent", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.New(() => new Counter());
            var b = cx.New(() => new Counter());
            Task? ta = null, tb = null;
            cx.Update(app =>
            {
                a.Update(app, (c, ec) => ta = ec.Spawn(async (w, acx) => { await acx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); w.Update(acx, (cc, _) => cc.Count = 1); }));
                b.Update(app, (c, ec) => tb = ec.Spawn(async (w, acx) => { await acx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(1)); }));
            });
            cx.RunUntilParked();
            cx.Update(app => b.Release(app));
            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            Assert.True(ta!.IsCompletedSuccessfully && tb!.IsCanceled);
            Assert.Equal(1, cx.Read(a).Count);
        });
    });
}
