using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Notify during a draw follows upstream GPUI (window.rs WindowInvalidator::invalidate_view): a notify of an entity the drawing
// window displays, made from Render, Prepaint or Paint, marks it changed for the next frame but schedules no frame and runs no
// observers. Every notify made outside the draw phases keeps its old behavior; the first test pins those paths.
static class NotifyDuringDrawTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("notify/outside-draw: every notify path outside a draw runs observers once and redraws with the new state", () =>
        {
            foreach (var path in new[] { "update", "click", "spawn", "defer", "next-frame", "observer-chain", "focus-in", "defer-from-render", "undisplayed-from-render" })
            {
                try { Pin(path); }
                catch (Exception failure) { throw new InvalidOperationException($"{path}: {failure.Message}", failure); }
            }
        });

        tests.Test("notify/during-draw: a notify from Render, Prepaint or Paint schedules no frame and runs no observers; the next frame shows it", () =>
        {
            // Every combination runs (40 cases): render is armed only from a full frame, since paint-only frames skip it.
            var failures = new List<string>();
            foreach (var phase in new[] { "render", "prepaint", "paint" })
            foreach (var self in new[] { false, true })
            foreach (var cached in new[] { false, true })
            foreach (var next in new[] { "refresh-paint", "other-notify" })
            foreach (var paintOnlyArm in phase == "render" ? new[] { false } : new[] { false, true })
            {
                var input = (Phase: phase, Self: self, Cached: cached, Next: next, PaintOnlyArm: paintOnlyArm);
                try { DuringDraw(input); }
                catch (Exception failure) { failures.Add($"{input}: {failure.Message}"); }
            }
            if (failures.Count > 0)
                throw new InvalidOperationException($"{failures.Count} of 40 cases failed:\n" + string.Join("\n", failures));
        });

        // R12-REVIEW4 finding 1 (probes P1, P1b, P2). GPUI behaves the same: App::notify only calls the invalidators of
        // windows that tracked the entity on their last frame (app.rs:3444-3478), and invalidate_view during a draw phase
        // only records the id and returns false, with no Notify effect, no dirty flag and no frame (window.rs:177-202).
        // So a reader of a model synced during the draw shows the old value until another frame, and observers are
        // never called for that notify (app.rs:2526 apply_notify_effect is never reached). Upstream is staler for a
        // cached reader: mark_view_dirty walks view ids only (window.rs:2860-2871), so the next frame reuses the cache;
        // here the next frame renders it again.
        tests.Test("notify/during-draw: a model synced while drawing shows on the next frame in other views; its observers never run, even in another window", () =>
        {
            var failures = new List<string>();
            foreach (var shape in new[] { "later-sibling", "later-sibling-cached", "parent-cached", "paint-observer-other-window" })
            {
                try { if (shape == "paint-observer-other-window") ObserverInOtherWindow(); else StaleReader(shape); }
                catch (Exception failure) { failures.Add($"{shape}: {failure.Message}"); }
            }
            if (failures.Count > 0) throw new InvalidOperationException(string.Join("\n", failures));
        });

        // R12-REVIEW4 finding 3 (probe P3). A notify during window A's draw of an entity window B also displays takes the
        // normal path (Window.Views.cs InvalidateDuringDraw's other-window loop). GPUI: B's invalidator is not drawing,
        // so it marks B dirty and pushes the Notify effect, and observers run once (window.rs:177-202).
        tests.Test("notify/during-draw: a model another window displays, changed in Render, Prepaint or Paint, redraws that window and runs observers once", () =>
        {
            var failures = new List<string>();
            foreach (var phase in new[] { "render", "prepaint", "paint" })
            {
                try { OtherWindowShows(phase); }
                catch (Exception failure) { failures.Add($"{phase}: {failure.Message}"); }
            }
            if (failures.Count > 0) throw new InvalidOperationException(string.Join("\n", failures));
        });
    }

    static void StaleReader(string shape)
    {
        using var cx = TestAppContext.New(new Size(200, 200));
        var trigger = cx.New(() => new Counter());
        var model = cx.New(() => new Counter());
        var other = cx.New(() => new Counter());
        int shown = -1;
        IIntoElement Sync(Context<FnView> c)
        {
            int t = trigger.Read(c).Count;
            if (model.Read(c).Count != t) model.Update(c, (m, mc) => { m.Count = t; mc.Notify(); });
            return Ui.Div().Size(10);
        }
        var reader = cx.New(() => new FnView((_, _, c) => { shown = model.Read(c).Count; return Ui.Div().Size(10); }));
        AnyView View() => shape == "later-sibling" ? reader.ToAnyView() : reader.ToAnyView().Cached(s => s.Size(10));
        var syncer = cx.New(() => new FnView((_, _, c) => Sync(c)));
        var handle = cx.OpenWindow(() => new FnView((_, _, c) =>
        {
            _ = other.Read(c).Count;
            if (shape == "parent-cached") { Sync(c); return Ui.Div().Child(View()); }
            return Ui.Div().Child(View()).Child(syncer.ToAnyView());
        }));
        var window = handle.Window;
        cx.RunUntilParked();
        Assert.Equal(0, shown, "first frame");
        int observed = 0;
        using var observer = cx.App.Observe(model, (_, _) => observed++);

        cx.Update(app => trigger.Update(app, (m, c) => { m.Count = 1; c.Notify(); }));
        cx.RunUntilParked();
        Assert.Equal(1, model.Read(cx.App).Count, "the draw synced the model");
        Assert.False(window.IsDirty, "a notify during the draw scheduled a frame");
        Assert.Equal(0, shown, "the reader drawn before the sync shows the old value until another frame");
        Assert.Equal(0, observed, "observers of the synced model");

        cx.Update(app => other.Update(app, (_, c) => c.Notify()));
        cx.RunUntilParked();
        Assert.Equal(1, shown, "the next frame shows the synced value");
        Assert.Equal(0, observed, "observers stay skipped");
        Assert.False(window.IsDirty, "settled");
    }

    static void ObserverInOtherWindow()
    {
        using var cx = TestAppContext.New(new Size(200, 200));
        var model = cx.New(() => new Counter());
        bool arm = false;
        var a = cx.OpenWindow(() => new FnView((_, _, c) =>
        {
            _ = model.Read(c).Count;
            return Ui.Div().Size(50).Child(Ui.Canvas((_, _, _) => 0, (_, _, _, app) =>
            {
                if (arm) { arm = false; model.Update(app, (m, mc) => { m.Count++; mc.Notify(); }); }
            }).Size(10));
        }));
        int copy = 0, shownInB = -1, observed = 0;
        var b = cx.OpenWindow(() => new FnView((_, _, _) => { shownInB = copy; return Ui.Div().Size(10); }));
        using var sub = cx.App.Observe(model, (_, app) => { observed++; copy = model.Read(app).Count; b.RootView.Notify(app); });
        cx.RunUntilParked();
        arm = true;
        cx.Update(_ => a.Window.Refresh());
        cx.RunUntilParked();
        Assert.True(!arm, "paint ran");
        Assert.Equal(1, model.Read(cx.App).Count, "model changed");
        Assert.Equal(0, observed, "an observer of a model changed in paint, kept for another window");
        Assert.Equal(0, shownInB, "window B keeps the copy it had");
        Assert.False(a.Window.IsDirty || b.Window.IsDirty, "no window scheduled a frame");

        cx.Update(app => model.Update(app, (_, c) => c.Notify()));
        cx.RunUntilParked();
        Assert.Equal(1, observed, "a notify outside the draw runs the observer once");
        Assert.Equal(1, shownInB, "window B shows the observed copy");
    }

    static void OtherWindowShows(string phase)
    {
        using var cx = TestAppContext.New(new Size(200, 200));
        var model = cx.New(() => new Counter());
        string? arm = null;
        void Change(App app) { arm = null; model.Update(app, (m, mc) => { m.Count++; mc.Notify(); }); }
        var a = cx.OpenWindow(() => new FnView((_, _, c) =>
        {
            _ = model.Read(c).Count;
            if (arm == "render") Change(c);
            return Ui.Div().Size(50).Child(Ui.Canvas((_, _, app) => { if (arm == "prepaint") Change(app); return 0; },
                (_, _, _, app) => { if (arm == "paint") Change(app); }).Size(10));
        }));
        int shownInB = -1, observed = 0;
        var b = cx.OpenWindow(() => new FnView((_, _, c) => { shownInB = model.Read(c).Count; return Ui.Div().Size(10); }));
        using var sub = cx.App.Observe(model, (_, _) => observed++);
        cx.RunUntilParked();
        Assert.Equal(0, shownInB, "first frame");
        arm = phase;
        cx.Update(_ => a.Window.Refresh());
        cx.RunUntilParked();
        Assert.True(arm is null, "the armed phase ran");
        Assert.Equal(1, model.Read(cx.App).Count, "model changed");
        Assert.Equal(1, observed, "observers run once");
        Assert.Equal(1, shownInB, "window B shows the change");
        Assert.False(a.Window.IsDirty || b.Window.IsDirty, "both windows settled");
    }

    static void DuringDraw((string Phase, bool Self, bool Cached, string Next, bool PaintOnlyArm) input)
    {
        using var cx = TestAppContext.New(new Size(200, 200));
        var model = cx.New(() => new Counter());
        var other = cx.New(() => new Counter());
        string? arm = null;
        int viewRenders = 0, shown = -1;
        Entity<FnView>? inner = null;
        void Change(App app)
        {
            arm = null;
            if (input.Self) inner!.Update(app, (v, c) => { v.Value++; c.Notify(); });
            else model.Update(app, (m, c) => { m.Count++; c.Notify(); });
        }
        inner = cx.New(() => new FnView((v, _, c) =>
        {
            viewRenders++;
            shown = input.Self ? v.Value : model.Read(c).Count;
            if (arm == "render")
            {
                arm = null;
                if (input.Self) { v.Value++; c.Notify(); }
                else model.Update(c, (m, mc) => { m.Count++; mc.Notify(); });
            }
            return Ui.Div().Size(40).Child(Ui.Canvas((_, _, app) => { if (arm == "prepaint") Change(app); return 0; },
                (_, _, _, app) => { if (arm == "paint") Change(app); }).Size(10));
        }));
        var root = cx.OpenWindow(() => new FnView((_, _, c) =>
        {
            _ = other.Read(c).Count;
            return Ui.Div().Size(100).Child(input.Cached ? inner.ToAnyView().Cached(s => s.Size(40)) : inner.ToAnyView());
        }));
        var window = root.Window;
        cx.RunUntilParked();
        int observed = 0;
        var subscription = input.Self ? cx.App.Observe(inner, (_, _) => observed++) : cx.App.Observe(model, (_, _) => observed++);
        int before = shown;

        arm = input.Phase;
        // Render runs only on full frames; prepaint and paint are also armed from a paint-only frame.
        if (input.PaintOnlyArm && input.Phase != "render") window.RefreshPaint();
        else window.Refresh();
        cx.RunUntilParked();
        Assert.True(arm is null, "the armed phase ran");
        int afterDraw = viewRenders;
        Assert.Equal(0, observed, "observers of an entity notified during the draw");
        Assert.False(window.IsDirty, "a notify during the draw scheduled another frame");
        Assert.Equal(before, shown, "the draw that notified showed the old state");

        if (input.Next == "refresh-paint") window.RefreshPaint();
        else cx.Update(app => other.Update(app, (_, c) => c.Notify()));
        cx.RunUntilParked();
        Assert.True(viewRenders > afterDraw, "the next frame rendered the view again");
        Assert.Equal(before + 1, shown, "the next frame shows the change");
        Assert.Equal(0, observed, "observers stay skipped");
        subscription.Dispose();
    }

    static void Pin(string path)
    {
        using var cx = TestAppContext.New(new Size(200, 200));
        var model = cx.New(() => new Counter());
        var source = cx.New(() => new Counter());
        var undisplayed = cx.New(() => new Counter());
        var focus = cx.New<FocusHandle>(c => c.FocusHandle()).Read(cx.App);
        int shown = -1;
        bool renderAction = false;
        Action<App, Context<FnView>>? onRender = null;
        void Bump(App app) => model.Update(app, (m, c) => { m.Count++; c.Notify(); });
        var handle = cx.OpenWindow(() => new FnView((_, _, c) =>
        {
            shown = model.Read(c).Count;
            if (renderAction) { renderAction = false; onRender?.Invoke(c, c); }
            return Ui.Div().Flex().Child(Ui.Div().Id("hit").Size(50).OnClick((_, _, app) => Bump(app))).Child(Ui.Div().Size(10).TrackFocus(focus));
        }));
        var window = handle.Window;
        cx.RunUntilParked();
        int observed = 0, undisplayedObserved = 0;
        using var observer = cx.App.Observe(model, (_, _) => observed++);
        using var undisplayedObserver = cx.App.Observe(undisplayed, (_, _) => undisplayedObserved++);
        using var chain = cx.App.Observe(source, (_, app) => Bump(app));
        using var focusIn = window.OnFocusIn(focus, cx.App, (_, app) => Bump(app));
        int expectedObserved = 1, expectedShown = 1;
        switch (path)
        {
            case "update": cx.Update(Bump); break;
            case "click": cx.SimulateClick(new Point(10, 10), window: window); break;
            case "spawn": cx.App.Spawn(async app => { await Task.Yield(); Bump(app); }); break;
            case "defer": cx.Update(app => app.Defer(Bump)); break;
            case "next-frame": window.OnNextFrame((_, app) => Bump(app)); window.Refresh(); break;
            case "observer-chain": cx.Update(app => source.Update(app, (_, c) => c.Notify())); break;
            case "focus-in": cx.Update(_ => focus.Focus(window)); break;
            case "defer-from-render": onRender = (app, c) => c.Defer(Bump); renderAction = true; window.Refresh(); break;
            case "undisplayed-from-render":
                // An entity no window displays is not "during draw" for any window: its observers run, and no frame follows.
                onRender = (app, _) => undisplayed.Update(app, (_, c) => c.Notify()); renderAction = true; window.Refresh();
                expectedObserved = 0; expectedShown = 0;
                break;
        }
        cx.RunUntilParked();
        Assert.Equal(expectedObserved, observed, "observer runs");
        Assert.Equal(expectedShown, shown, "the state the last frame showed");
        Assert.Equal(path == "undisplayed-from-render" ? 1 : 0, undisplayedObserved, "observer runs of the undisplayed entity");
        Assert.False(window.IsDirty, "the window settled");
    }
}
