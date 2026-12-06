using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.4.4 (use_state / use_keyed_state), 2.5.17 (debug / debug_below), 2.1.4 (window_stack), 2.4.9 (Empty).
static class StateTests
{
    sealed class Pane : IRender<Pane>
    {
        public int Renders;
        public Entity<Counter>? State;
        public IIntoElement Render(Window window, Context<Pane> cx)
        {
            Renders++;
            State = window.UseState(cx, () => new Counter());
            return Ui.Div().SizeFull().Child("n" + State.Read(cx).Count);
        }
    }

    sealed class Shell : IRender<Shell>
    {
        public required Entity<Pane> Pane;
        public int Ticks;
        public IIntoElement Render(Window window, Context<Shell> cx)
            => Ui.Div().SizeFull().Flex().Children(Ui.Div().W(Units.Px(50)).Child("t" + Ticks), Ui.Div().W(Units.Px(100)).H(Units.Px(40)).Child(Pane.ToAnyView().Cached(s => s.SizeFull())));
    }

    static bool IsRed(Rgba c) => c.R > 0.99f && c.G < 0.01f && c.B < 0.01f && c.A > 0.99f;

    public static void Register(TestRegistry t) => t.Group("state", t =>
    {
        t.Test("use_keyed_state keeps one entity while rendered, notify re-renders the owner, released when no longer rendered", () =>
        {
            bool show = true;
            Entity<Counter>? seen = null;
            var (cx, h) = H.Window((v, w, c) => { seen = show ? w.UseKeyedState<Counter>("count", c, (ww, cc) => new Counter { Count = 1 }) : null; return Ui.Div().SizeFull(); }, 200, 100);
            using var _ = cx;
            var first = seen!;
            Assert.Equal(1, cx.Read(first).Count);
            h.Window.Refresh(); cx.RunUntilParked();
            Assert.True(ReferenceEquals(first, seen) || first.Id == seen!.Id, "same entity on the next frame");
            int renders = cx.Read(h.RootView).Renders;
            cx.Update(app => first.Update(app, (s, c) => { s.Count = 2; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(renders + 1, cx.Read(h.RootView).Renders, "notify of the state re-renders the view that owns it");
            show = false; h.Window.Refresh(); cx.RunUntilParked();
            Assert.True(first.IsReleased, "state entity released after a frame without the element");
            show = true; h.Window.Refresh(); cx.RunUntilParked();
            Assert.False(seen!.Id == first.Id, "a new entity after the element comes back");
            Assert.Equal(1, cx.Read(seen).Count);
            var ex = Assert.Throws<InvalidOperationException>(() => cx.Update(app => h.Window.UseKeyedState("x", app, () => new Counter())));
            Assert.True(ex.Message.Contains("Fix:"), ex.Message);
        });

        t.Test("use_state inside a cached view survives cache hits and its notify re-renders the cached view", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            Entity<Pane> pane = null!;
            var h = cx.OpenWindow((w, app) => { pane = app.New(() => new Pane()); return app.New(() => new Shell { Pane = pane }); });
            var state = cx.Read(pane).State!;
            for (int i = 0; i < 3; i++) { cx.Update(app => h.RootView.Update(app, (s, c) => { s.Ticks++; c.Notify(); })); cx.RunUntilParked(); }
            Assert.Equal(1, cx.Read(pane).Renders, "cached pane not rendered again");
            Assert.False(state.IsReleased, "state kept while Render is skipped");
            cx.Update(app => state.Update(app, (s, c) => { s.Count = 5; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(2, cx.Read(pane).Renders, "state notify re-renders the cached view");
            Assert.True(cx.Read(pane).State!.Id == state.Id, "same state entity");
        });

        t.Test("debug outlines the element; debug_below outlines it and every element below (debug builds)", () =>
        {
#if DEBUG
            var (cx, h) = H.Window((v, w, c) => Ui.Div().SizeFull().Flex().Children(
                Ui.Div().Size(Units.Px(20)).Debug(),
                Ui.Div().Size(Units.Px(40)).DebugBelow().Child(Ui.Div().Size(Units.Px(10))),
                Ui.Div().Size(Units.Px(30))), 200, 100);
            using var _ = cx;
            var red = H.Quads(cx.Scene()!).Where(q => IsRed(q.BorderColor) && !q.BorderWidths.IsZero).Select(q => q.Bounds).ToList();
            Assert.Equal(3, red.Count, string.Join(", ", red));
            Assert.True(red.Contains(new Bounds(0, 0, 20, 20)) && red.Contains(new Bounds(20, 0, 40, 40)) && red.Contains(new Bounds(20, 0, 10, 10)));
#endif
        });

        t.Test("debug label: a hovered interactive element under debug shows its global id at its top-left (debug builds, S #13)", () =>
        {
#if DEBUG
            var (cx, h) = H.Window((v, w, c) => Ui.Div().SizeFull().Flex().Children(
                Ui.Div().Id("card").Size(Units.Px(60)).CursorPointer().Debug(),
                Ui.Div().Id("plain").Size(Units.Px(60)).CursorPointer()), 200, 100);
            using var _ = cx;
            MonochromeSprite[] Glyphs() => cx.Scene()!.MonochromeSprites.AsSpan().ToArray();
            cx.SimulateMouseMove(new Point(180, 90)); h.Window.Refresh(); cx.RunUntilParked();   // the mouse starts at (0,0), inside "card"
            Assert.Equal(0, Glyphs().Length, "no label while not hovered");
            cx.SimulateMouseMove(new Point(30, 30)); h.Window.Refresh(); cx.RunUntilParked();
            var label = Glyphs();
            Assert.True(label.Length >= "card".Length, $"label glyphs: {label.Length}");
            Assert.True(label.All(g => g.Bounds.Left >= 0 && g.Bounds.Right <= 200 && g.Bounds.Top >= -1 && g.Bounds.Bottom <= 12), "10px text at the element's top-left");
            cx.SimulateMouseMove(new Point(90, 30)); h.Window.Refresh(); cx.RunUntilParked();
            Assert.Equal(0, Glyphs().Length, "hovering an element without debug shows nothing");
#endif
        });

        t.Test("window_stack lists windows front to back by activation", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div()));
            var b = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div()));
            Assert.True(cx.App.WindowStack[0].Window == b.Window && cx.App.WindowStack[1].Window == a.Window, "newest first");
            a.Window.Activate(); cx.RunUntilParked();
            Assert.True(cx.App.WindowStack[0].Window == a.Window, "activated window moves to the front");
            a.Window.Close();
            Assert.Equal(1, cx.App.WindowStack.Count);
        });

        t.Test("entity and window calls off the main thread throw with a fix (DX2)", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
            string? Off(Action a)
            {
                try { Task.Run(a).Wait(); return null; }
                catch (AggregateException ex) { return ex.InnerException?.Message; }
            }
            foreach (var (name, act) in new (string, Action)[] {
                ("update", () => e.Update(cx.App, (c, ctx) => c.Count++)),
                ("read", () => e.Read(cx.App)),
                ("new", () => cx.App.New(() => new Counter())),
                ("notify", () => cx.App.Notify(e.Id)) })
            {
                var msg = Off(act);
                Assert.True(msg is not null && msg.Contains("not the main (UI) thread") && msg.Contains("Fix:"), name + ": " + msg);
            }
            Assert.Equal(0, cx.Read(e).Count, "nothing ran off-thread");
        });

        t.Test("Empty takes no space and paints nothing", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Flex().Children(Ui.Empty(), Ui.Div().Id("box").Size(Units.Px(10)).Bg(Rgba.Black)), 200, 100);
            using var _ = cx;
            var quads = H.Quads(cx.Scene()!);
            Assert.Equal(1, quads.Length);
            Assert.Equal(0f, quads[0].Bounds.Left, "the sibling starts at x = 0");
        });
    });
}
