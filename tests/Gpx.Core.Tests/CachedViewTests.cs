using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.4b: AnyView.Cached — Render runs only when the view (or a view inside it) is notified, its bounds/mask/text
// style change, or the window is refreshed.
static class CachedViewTests
{
    sealed class Pane : IRender<Pane>
    {
        public int Renders;
        public string Text = "pane";
        public IIntoElement Render(Window window, Context<Pane> cx) { Renders++; return Ui.Div().SizeFull().Child(Text); }
    }

    sealed class Shell : IRender<Shell>
    {
        public required Entity<Pane> Pane;
        public int Ticks, Renders;
        public float PaneWidth = 100;
        public IIntoElement Render(Window window, Context<Shell> cx)
        {
            Renders++;
            return Ui.Div().SizeFull().Flex().Children(
                Ui.Div().W(Units.Px(50)).Child("tick " + Ticks),
                Ui.Div().W(Units.Px(PaneWidth)).H(Units.Px(40)).Child(Pane.ToAnyView().Cached(s => s.SizeFull())));
        }
    }

    public static void Register(TestRegistry t) => t.Group("cached", t =>
    {
        t.Test("cached view skips Render when its parent re-renders; notify, resize and refresh re-render it", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            Entity<Pane> pane = null!;
            var h = cx.OpenWindow((w, app) => { pane = app.New(() => new Pane()); return app.New(() => new Shell { Pane = pane }); });
            var shell = h.RootView;
            Assert.Equal(1, cx.Read(pane).Renders);
            Assert.Equal(1, h.Window.CachedViewMisses);

            // Parent re-renders 3 times: the cached pane does not.
            for (int i = 0; i < 3; i++) { cx.Update(app => shell.Update(app, (s, c) => { s.Ticks++; c.Notify(); })); cx.RunUntilParked(); }
            Assert.Equal(4, cx.Read(shell).Renders);
            Assert.Equal(1, cx.Read(pane).Renders, "clean cached view is not rendered again");
            Assert.Equal(3, h.Window.CachedViewHits);
            // The reused tree still paints: its text is in the scene.
            Assert.True(cx.Scene()!.MonochromeSprites.Count > 0, "reused subtree painted its text");

            // Notifying the pane re-renders it (and its ancestors).
            cx.Update(app => pane.Update(app, (p, c) => { p.Text = "changed"; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(2, cx.Read(pane).Renders);
            Assert.Equal(5, cx.Read(shell).Renders, "ancestor view of a notified view renders too");

            // Bounds change → re-render.
            cx.Update(app => shell.Update(app, (s, c) => { s.PaneWidth = 120; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(3, cx.Read(pane).Renders, "new bounds");

            // Window.Refresh() invalidates all caches.
            h.Window.Refresh();
            cx.RunUntilParked();
            Assert.Equal(4, cx.Read(pane).Renders, "refresh");
        });

        t.Test("paint-only frames and element state inside a cached view keep working", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            int clicks = 0;
            Entity<FnView> inner = null!;
            var h = cx.OpenWindow((w, app) =>
            {
                inner = app.New(() => new FnView((v, ww, c) => Ui.Div().Id("btn").Size(Units.Px(30)).OnClick((e, w2, a) => clicks++)));
                return app.New(() => new FnView((v, ww, c) => Ui.Div().SizeFull().Child(inner.ToAnyView().Cached(s => s.Size(Units.Px(60))))));
            });
            int renders = cx.Read(inner).Renders;
            h.Window.RefreshPaint();
            cx.RunUntilParked();
            Assert.Equal(renders, cx.Read(inner).Renders, "paint-only frame does not render");
            cx.SimulateClick(new Point(10, 10));
            cx.RunUntilParked();
            Assert.Equal(1, clicks, "input inside a reused cached subtree reaches its listener");
        });

        t.Test("an animation inside a cached view keeps advancing", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            var values = new List<float>();
            Entity<FnView> inner = null!;
            var h = cx.OpenWindow((w, app) =>
            {
                inner = app.New(() => new FnView((v, ww, c) => Ui.Div().WithAnimation("a", new Animation(TimeSpan.FromSeconds(1)), (d, x) => { values.Add(x); return d; })));
                return app.New(() => new FnView((v, ww, c) => Ui.Div().SizeFull().Child(inner.ToAnyView().Cached(s => s.SizeFull()))));
            });
            cx.AdvanceClock(TimeSpan.FromMilliseconds(500));
            Assert.True(MathF.Abs(values[^1] - 0.5f) < 1e-4f, "animated value " + values[^1]);
        });
    });
}
