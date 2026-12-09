using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class EntityTests
{
    public static void Register(TestRegistry t) => t.Group("entities", t =>
    {
        t.Test("notify delivers observers after outermost update", () =>
        {
            using var cx = TestAppContext.New();
            var log = new List<string>();
            var a = cx.New(() => new Counter());
            var b = cx.New<Counter>(bcx => { bcx.Observe(a, (self, ae, c) => { self.Log.Add("observed " + ae.Read(c).Count); log.Add("obs"); }); return new Counter(); });
            cx.Update(app => a.Update(app, (c, acx) =>
            {
                c.Count = 1; acx.Notify(); log.Add("after notify 1");
                c.Count = 2; acx.Notify(); log.Add("after notify 2");
            }));
            Assert.SequenceEqual(["after notify 1", "after notify 2", "obs"], log, "notifications deduplicated and deferred");
            Assert.SequenceEqual(["observed 2"], cx.Read(b).Log);
        });

        t.Test("emit/subscribe with typed events, FIFO effects", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.New(() => new Counter());
            var got = new List<string>();
            var b = cx.New<Counter>(bcx =>
            {
                bcx.Subscribe<Counter, CountChanged>(a, (self, em, ev, c) => got.Add("count " + ev.Value));
                bcx.Subscribe<Counter, string>(a, (self, em, ev, c) => got.Add("str " + ev));
                return new Counter();
            });
            cx.Update(app => a.Update(app, (c, acx) =>
            {
                acx.Emit(new CountChanged(1));
                acx.Emit("hello");
                acx.Emit(new CountChanged(2));
                Assert.Equal(0, got.Count, "events are delivered after the update");
            }));
            Assert.SequenceEqual(["count 1", "str hello", "count 2"], got);
        });

        t.Test("subscription dispose stops delivery", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.New(() => new Counter());
            int n = 0;
            var sub = cx.Update(app => app.Subscribe<Counter, CountChanged>(a, (e, ev, c) => n++));
            cx.Update(app => a.Update(app, (c, acx) => acx.Emit(new CountChanged(1))));
            sub.Dispose();
            cx.Update(app => a.Update(app, (c, acx) => acx.Emit(new CountChanged(2))));
            Assert.Equal(1, n);
        });

        t.Test("explicit release: OnRelease, ObserveRelease, Upgrade null, use throws", () =>
        {
            using var cx = TestAppContext.New();
            var log = new List<string>();
            var a = cx.New<Counter>(acx => { acx.OnRelease((c, app) => log.Add("a released " + c.Count)); return new Counter { Count = 7 }; });
            var obs = cx.New<Counter>(ocx => { ocx.ObserveRelease(a, (self, released, app) => log.Add("observer saw " + released.Count)); return new Counter(); });
            var weak = a.Downgrade();
            Assert.NotNull(weak.Upgrade());
            cx.Update(app => a.Release(app));
            Assert.Null(weak.Upgrade());
            Assert.True(a.IsReleased);
            Assert.SequenceEqual(["a released 7", "observer saw 7"], log);
            var ex = Assert.Throws<EntityReleasedException>(() => a.Read(cx.App));
            Assert.True(ex.Message.Contains("released"), ex.Message);
            Assert.Throws<EntityReleasedException>(() => cx.Update(app => a.Update(app, (c, _) => { })));
            Assert.False(weak.TryUpdate(cx.App, (c, _) => { }));
        });

        t.Test("owner release releases owned entities in reverse creation order", () =>
        {
            using var cx = TestAppContext.New();
            var log = new List<string>();
            Entity<Counter>? c1 = null, c2 = null;
            var parent = cx.New<Counter>(pcx =>
            {
                c1 = pcx.New<Counter>(ccx => { ccx.OnRelease((_, _) => log.Add("c1")); return new Counter(); });
                c2 = pcx.New<Counter>(ccx => { ccx.OnRelease((_, _) => log.Add("c2")); return new Counter(); });
                pcx.OnRelease((_, _) => log.Add("parent"));
                return new Counter();
            });
            int before = cx.App.EntityCount;
            cx.Update(app => parent.Release(app));
            Assert.SequenceEqual(["c2", "c1", "parent"], log);
            Assert.True(c1!.IsReleased && c2!.IsReleased);
            Assert.Equal(before - 3, cx.App.EntityCount);
        });

        t.Test("subscriptions cancelled when subscriber released", () =>
        {
            using var cx = TestAppContext.New();
            var a = cx.New(() => new Counter());
            int n = 0;
            var b = cx.New<Counter>(bcx => { bcx.Observe(a, (s, e, c) => n++); return new Counter(); });
            cx.Update(app => a.Update(app, (c, acx) => acx.Notify()));
            cx.Update(app => b.Release(app));
            cx.Update(app => a.Update(app, (c, acx) => acx.Notify()));
            Assert.Equal(1, n);
        });

        t.Test("window close releases root view tree", () =>
        {
            using var cx = TestAppContext.New();
            var log = new List<string>();
            Entity<Counter>? model = null;
            var handle = cx.OpenWindow((w, app) =>
            {
                model = app.New<Counter>(mcx => { mcx.OnRelease((_, _) => log.Add("model")); return new Counter(); });
                return app.New<FnView>(vcx => { vcx.OnRelease((_, _) => log.Add("view")); return new FnView((v, w2, c) => Ui.Div()); });
            });
            var unrelated = cx.New(() => new Counter());
            handle.Window.Close();
            Assert.SequenceEqual(["view", "model"], log);
            Assert.True(model!.IsReleased && handle.RootView.IsReleased);
            Assert.False(unrelated.IsReleased);
            Assert.False(handle.IsOpen);
            Assert.True(cx.PlatformWindow(handle.Window).IsDisposed, "platform window disposed");
        });

        t.Test("app quit releases everything in reverse creation order", () =>
        {
            var cx = TestAppContext.New();
            var log = new List<string>();
            cx.New<Counter>(c => { c.OnRelease((_, _) => log.Add("first")); return new Counter(); });
            cx.New<Counter>(c => { c.OnRelease((_, _) => log.Add("second")); return new Counter(); });
            cx.App.OnQuit(_ => log.Add("onquit"));
            cx.Quit();
            Assert.SequenceEqual(["onquit", "second", "first"], log);
            Assert.Equal(0, cx.App.EntityCount);
            Assert.True(cx.Platform.IsQuit);
        });

        t.Test("entity shared across windows notifies both", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var model = cx.New(() => new Counter());
            var h1 = cx.OpenWindow((w, app) => app.New(() => new FnView((v, w2, c) => Ui.Div().Child(model.Read(c).Count.ToString()))));
            var h2 = cx.OpenWindow((w, app) => app.New(() => new FnView((v, w2, c) => Ui.Div().Child(model.Read(c).Count.ToString()))));
            long f1 = h1.Window.FrameCount, f2 = h2.Window.FrameCount;
            cx.Update(app => model.Update(app, (m, mcx) => { m.Count++; mcx.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(f1 + 1, h1.Window.FrameCount);
            Assert.Equal(f2 + 1, h2.Window.FrameCount);
        });
    });
}
