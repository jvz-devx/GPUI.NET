using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class CachedDependencyTests
{
    static readonly Rgba Ink = Rgba.FromRgb(0x273b4f), Changed = Rgba.FromRgb(0xe4c3a2), Marker = Rgba.FromRgb(0xc01020);

    sealed class Model
    {
        public Rgba Color = Ink;
        public float Width = 12;
    }

    sealed class Measured(Func<App, float> width, Action<float> laidOut) : Element<bool, bool>
    {
        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App app) =>
            (window.RequestMeasuredLayout(new Style(), app, (_, _, _, cx) => new Size(width(cx), 10), "stable"), true);

        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App app)
        {
            laidOut(bounds.Size.Width);
            return true;
        }

        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App app) =>
            window.PaintQuad(new PaintQuad { Bounds = bounds, Background = Marker });
    }

    static TestAppContext Harness() => TestAppContext.New(new Size(150, 100));
    static Entity<FnView> View(TestAppContext cx, Func<Window, App, IIntoElement> build) => cx.New(() => new FnView((_, w, app) => build(w, app)));
    static WindowHandle<FnView> Open(TestAppContext cx, Func<Window, App, IIntoElement> build) =>
        cx.OpenWindow(() => new FnView((_, w, app) => build(w, app)));
    static AnyView Cached(Entity<FnView> view) => view.ToAnyView().Cached(style => style.Size(20));
    static void Set(TestAppContext cx, Entity<Model> source, Rgba color) =>
        source.Update(cx.App, (value, app) => { value.Color = color; app.Notify(); });
    static void Tick(TestAppContext cx, WindowHandle<FnView> handle) { handle.RootView.Notify(cx.App); cx.RunUntilParked(); }
    static int Count(TestAppContext cx, Window window, Rgba color) => H.Quads(cx.Scene(window)!).Count(q => q.Background.Color0 == color);

    static Canvas<bool> PaintMount(Entity<FnView> view) => Ui.Canvas((_, _, _) => true, (bounds, _, window, app) =>
    {
        var element = view.IntoElement();
        element.PrepaintAsRoot(bounds.Origin, AvailableSize.Definite(bounds.Size), window, app);
        element.Paint(window, app);
    }).Size(20);

    public static void Register(TestRegistry tests) => tests.Group("cached dependencies", group =>
    {
        foreach (bool replay in new[] { false, true })
            group.Test($"global projected model reads invalidate nested occurrences, replay={replay}", () =>
            {
                foreach (string phase in new[] { "render", "measure", "prepaint", "paint" })
                {
                    using var cx = Harness();
                    var source = cx.New(() => new Model());
                    cx.App.SetGlobal(source);
                    Rgba Color(App app) => app.Global<Entity<Model>>().Read(app, (model, _) => model.Color);
                    float measured = 0;
                    var inner = View(cx, (_, app) => phase switch
                    {
                        "render" => Ui.Div().SizeFull().Bg(Color(app)),
                        "measure" => new Measured(a => a.Global<Entity<Model>>().Read(a, (model, _) => model.Width), width => measured = width),
                        "prepaint" => Ui.Canvas((_, _, a) => Color(a), (bounds, color, w, _) => w.PaintQuad(new PaintQuad { Bounds = bounds, Background = color })).SizeFull(),
                        _ => Ui.Canvas((_, _, _) => false, (bounds, _, w, a) => w.PaintQuad(new PaintQuad { Bounds = bounds, Background = Color(a) })).SizeFull(),
                    });
                    var outer = View(cx, (_, _) => Cached(inner));
                    var handle = Open(cx, (_, _) => Cached(outer));
                    var window = handle.Window;
                    window.CachedViewReplay = replay;
                    Tick(cx, handle);
                    int renders = cx.Read(outer).Renders;
                    source.Update(cx.App, (model, app) => { model.Color = Changed; model.Width = 18; app.Notify(); });
                    cx.RunUntilParked();
                    Assert.Equal(renders + 1, cx.Read(outer).Renders, phase);
                    if (phase == "measure") Assert.Equal(18f, measured);
                    else Assert.Equal(1, Count(cx, window, Changed), phase);
                }
            });

        foreach (string mode in new[] { "inline", "paint", "animated then notify", "animation only" })
            group.Test($"one leaf invalidates both keyed panes: {mode}", () =>
            {
                using var cx = Harness();
                Rgba color = Ink;
                var leaf = View(cx, (window, _) =>
                {
                    if (color == Ink && mode.StartsWith("animat", StringComparison.Ordinal))
                    {
                        window.RequestAnimationFrame();
                        window.OnNextFrame((_, app) => color = Changed);
                    }
                    return Ui.Div().SizeFull().Bg(color);
                });
                Entity<FnView> Pane() => View(cx, (_, _) => mode == "paint" ? PaintMount(leaf) : leaf);
                var left = Pane(); var right = Pane();
                var handle = Open(cx, (_, _) => Ui.Div().SizeFull().Flex().Children(
                    Ui.Div().Id("left").Child(Cached(left)), Ui.Div().Id("right").Child(Cached(right))));
                if (mode == "animated then notify")
                {
                    color = Ink;
                    handle.Window.Refresh();
                    cx.Draw(handle.Window);
                    color = Changed;
                    leaf.Notify(cx.App);
                }
                else if (mode != "animation only")
                {
                    Tick(cx, handle);
                    color = Changed;
                    leaf.Notify(cx.App);
                }
                cx.RunUntilParked();
                Assert.Equal(2, Count(cx, handle.Window, Changed));
            });

        group.Test("three nested pairs track a shared leaf without retaining a removed pane's reads", () =>
        {
            using var cx = Harness();
            var privateSource = cx.New(() => new Model());
            var panes = new List<IIntoElement>();
            Rgba color = Ink;
            var leaf = View(cx, (_, _) => Ui.Div().SizeFull().Bg(color));
            Entity<FnView>? removed = null;
            for (int index = 0; index < 3; index++)
            {
                bool last = index == 2;
                var inner = View(cx, (_, app) => { if (last) privateSource.Read(app); return leaf; });
                var outer = View(cx, (_, _) => Cached(inner));
                panes.Add(Ui.Div().Id(("pane", index)).Child(Cached(outer)));
                if (last) removed = inner;
            }
            bool showLast = true;
            var handle = Open(cx, (_, _) => Ui.Div().SizeFull().Flex().Children(panes.Take(showLast ? 3 : 2)));
            Tick(cx, handle);
            color = Changed; leaf.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(3, Count(cx, handle.Window, Changed));
            int renders = cx.Read(removed!).Renders;
            showLast = false;
            handle.RootView.Notify(cx.App);   // the root reads showLast outside any entity
            color = Ink; leaf.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(2, Count(cx, handle.Window, Ink));
            color = Changed; leaf.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(2, Count(cx, handle.Window, Changed));
            Assert.Equal(renders, cx.Read(removed!).Renders);
            long frames = handle.Window.FrameCount;
            privateSource.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(frames, handle.Window.FrameCount);
        });

        foreach (int levels in new[] { 0, 1, 2 })
            group.Test($"paint-mounted leaf updates its observing pane with {levels} defers", () =>
            {
                using var cx = Harness();
                Rgba color = Ink, paneColor = Ink;
                var leaf = View(cx, (_, _) => Ui.Div().SizeFull().Bg(color));
                var pane = cx.New<FnView>(app =>
                {
                    app.Observe(leaf, (_, _, _) => paneColor = color).Detach();
                    return new FnView((_, _, _) =>
                    {
                        IIntoElement content = PaintMount(leaf);
                        for (int level = 0; level < levels; level++) content = Ui.Deferred(content);
                        return Ui.Div().SizeFull().Bg(paneColor).Child(content);
                    });
                });
                var outer = levels == 2 ? View(cx, (_, _) => Cached(pane)) : pane;
                var handle = Open(cx, (_, _) => Cached(outer));
                Tick(cx, handle);
                color = Changed;
                leaf.Notify(cx.App);
                cx.RunUntilParked();
                Assert.Equal(2, Count(cx, handle.Window, Changed));
            });

        group.Test("a recreated outer view imports a replayed inner's paint reads and records its own new model", () =>
        {
            using var cx = Harness();
            var source = cx.New(() => new Model());
            Rgba childColor = Ink;
            bool readNow = false;
            var leaf = View(cx, (_, _) => Ui.Div().SizeFull().Bg(childColor));
            var inner = View(cx, (_, _) => PaintMount(leaf));
            var outer = View(cx, (_, _) => Ui.Div().SizeFull().Children(Cached(inner), Ui.Canvas((_, _, _) => false,
                (bounds, _, w, app) => { if (readNow) w.PaintQuad(new PaintQuad { Bounds = bounds, Background = source.Read(app).Color }); }).Size(10)));
            var handle = Open(cx, (_, _) => Cached(outer));
            Tick(cx, handle);
            int replayed = handle.Window.CachedViewReplays;
            readNow = true;
            outer.Notify(cx.App);
            cx.RunUntilParked();
            Assert.Equal(replayed + 1, handle.Window.CachedViewReplays, "inner replays in rebuilt outer");
            Tick(cx, handle);
            Set(cx, source, Changed);
            cx.RunUntilParked();
            Assert.Equal(1, Count(cx, handle.Window, Changed));
            childColor = Changed;
            leaf.Notify(cx.App);
            cx.RunUntilParked();
            Assert.Equal(2, Count(cx, handle.Window, Changed));
        });

        group.Test("first-frame weak read wakes exactly one follow-up when retired later in paint", () =>
        {
            using var cx = Harness();
            var model = cx.New(() => new Model());
            var weak = model.Downgrade();
            var pane = View(cx, (_, app) => Ui.Div().SizeFull().Bg(weak.Upgrade()?.Read(app).Color ?? Changed));
            var control = View(cx, (_, _) => Ui.Div().SizeFull().Bg(Marker));
            var handle = Open(cx, (_, _) => Ui.Div().SizeFull().Flex().Children(Cached(pane), Cached(control),
                Ui.Canvas((_, _, _) => false, (_, _, _, app) => { if (weak.Upgrade() is not null) model.Release(app); })));
            Assert.Equal(2, cx.Read(pane).Renders);
            Assert.Equal(1, cx.Read(control).Renders, "retirement does not refresh unrelated caches");
            Assert.Equal(1, Count(cx, handle.Window, Changed));
            Tick(cx, handle);
            Assert.Equal(2, cx.Read(pane).Renders, "missing slot is dropped by the rebuild");
        });

        group.Test("a draw inside an observer cannot validate output before later observers run", () =>
        {
            using var cx = Harness();
            var source = cx.New(() => new Model());
            Rgba color = Ink;
            var pane = View(cx, (_, app) => { source.Read(app); return Ui.Div().SizeFull().Bg(color); });
            var handle = Open(cx, (_, _) => Cached(pane));
            using var draw = cx.App.Observe(source, (_, _) => cx.Draw(handle.Window));
            using var update = cx.App.Observe(source, (_, _) => color = Changed);
            source.Notify(cx.App);
            cx.RunUntilParked();
            Assert.Equal(1, Count(cx, handle.Window, Changed));
        });

        group.Test("top-level keyed measure which reads an entity is remeasured across a root tick", () =>
        {
            using var cx = Harness();
            var source = cx.New(() => new Model());
            int measures = 0;
            float measured = 0;
            var handle = Open(cx, (_, _) => new Measured(app => { measures++; return source.Read(app).Width; }, width => measured = width));
            Assert.Equal(12f, measured);
            int before = measures;
            Tick(cx, handle);
            Assert.True(measures > before);
            source.Update(cx.App, (model, app) => { model.Width = 22; app.Notify(); });
            cx.RunUntilParked();
            Assert.Equal(22f, measured);
        });

        group.Test("retiring a committed weak read rebuilds the fallback and doesn't alias a replacement", () =>
        {
            using var cx = Harness();
            var source = cx.New(() => new Model());
            var weak = source.Downgrade();
            var pane = View(cx, (_, app) => Ui.Div().SizeFull().Bg(weak.Upgrade()?.Read(app).Color ?? Changed));
            var handle = Open(cx, (_, _) => Cached(pane));
            Tick(cx, handle);
            source.Release(cx.App);
            cx.RunUntilParked();
            Assert.Equal(1, Count(cx, handle.Window, Changed));
            int renders = cx.Read(pane).Renders;
            Tick(cx, handle);
            Assert.Equal(renders, cx.Read(pane).Renders);
            var replacement = cx.New(() => new Model());
            Assert.True(source.Id != replacement.Id);
            weak = replacement.Downgrade();
            pane.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(1, Count(cx, handle.Window, Ink));
            Set(cx, replacement, Marker); cx.RunUntilParked();
            Assert.Equal(1, Count(cx, handle.Window, Marker));
        });

        group.Test("duplicate view mounts are separate under keyed parents when only one pane moves", () =>
        {
            using var cx = Harness();
            var view = View(cx, (_, _) => Ui.Div().SizeFull().Bg(Marker));
            float spacer = 10;
            var handle = Open(cx, (_, _) => Ui.Div().SizeFull().Flex().Children(Ui.Div().Id("fixed").Child(Cached(view)),
                Ui.Div().W(spacer), Ui.Div().Id("moves").Child(Cached(view))));
            int renders = cx.Read(view).Renders, replays = handle.Window.CachedViewReplays;
            spacer = 30;
            Tick(cx, handle);
            Assert.Equal(renders + 1, cx.Read(view).Renders);
            Assert.Equal(replays + 1, handle.Window.CachedViewReplays);
            Assert.SequenceEqual(new[] { 0f, 50f }, H.Quads(cx.Scene()!).Select(quad => quad.Bounds.Origin.X));
        });

        group.Test("paint-only replacement drops old prepaint membership but preserves root layout reads", () =>
        {
            using var cx = Harness();
            var previous = cx.New(() => new Model()); var next = cx.New(() => new Model { Color = Changed });
            var layout = cx.New(() => new Model());
            var active = previous;
            var pane = View(cx, (_, _) => Ui.Canvas((_, _, app) => active.Read(app).Color,
                (bounds, color, w, _) => w.PaintQuad(new PaintQuad { Bounds = bounds, Background = color })).SizeFull());
            var handle = Open(cx, (_, app) => { layout.Read(app); return Cached(pane); });
            active = next;
            handle.Window.RefreshPaint();
            cx.RunUntilParked();
            Assert.Equal(1, Count(cx, handle.Window, Changed));
            long frames = handle.Window.FrameCount;
            previous.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(frames, handle.Window.FrameCount);
            layout.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(frames + 1, handle.Window.FrameCount);
            Set(cx, next, Ink); cx.RunUntilParked();
            Assert.Equal(1, Count(cx, handle.Window, Ink));
        });

        group.Test("paint-only scrolling removes dependencies read by a non-sample keyed row", () =>
        {
            using var cx = Harness();
            var source = cx.New(() => new Model());
            var row = View(cx, (_, app) => Ui.Div().SizeFull().Bg(source.Read(app).Color));
            var scroll = new UniformListScrollHandle();
            var handle = Open(cx, (_, _) => Ui.UniformList("rows", 100, (range, _, _) => range.Select(index =>
                (IIntoElement)Ui.Div().Id($"row-{index}").H(20).Child(index == 1 ? Cached(row) : Ui.Empty())))
                .TrackScroll(scroll).SizeFull());
            Assert.Equal(1, Count(cx, handle.Window, Ink));
            scroll.ScrollToItem(30);
            cx.RunUntilParked();
            Assert.Equal(0, Count(cx, handle.Window, Ink));
            long frames = handle.Window.FrameCount;
            source.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(frames, handle.Window.FrameCount);
        });

        group.Test("nested window draw from a deferred capture does not leak dependencies", () =>
        {
            using var cx = Harness();
            var firstModel = cx.New(() => new Model()); var secondModel = cx.New(() => new Model());
            var secondPane = View(cx, (_, app) => Ui.Div().SizeFull().Bg(secondModel.Read(app).Color));
            var second = Open(cx, (_, _) => Cached(secondPane));
            bool nestedDraw = true;
            var firstPane = View(cx, (_, _) => Ui.Deferred(Ui.Deferred(Ui.Canvas((_, _, app) =>
            {
                if (nestedDraw) { nestedDraw = false; cx.Draw(second.Window); }
                return firstModel.Read(app).Color;
            }, (bounds, color, w, _) => w.PaintQuad(new PaintQuad { Bounds = bounds, Background = color })).SizeFull())));
            var first = Open(cx, (_, _) => Cached(firstPane));
            long firstFrames = first.Window.FrameCount, secondFrames = second.Window.FrameCount;
            Set(cx, firstModel, Changed); cx.RunUntilParked();
            Assert.Equal(1, Count(cx, first.Window, Changed));
            Assert.Equal(secondFrames, second.Window.FrameCount);
            Set(cx, secondModel, Changed); cx.RunUntilParked();
            Assert.Equal(firstFrames + 1, first.Window.FrameCount);
            Assert.Equal(1, Count(cx, second.Window, Changed));
        });

        group.Test("failed deferred paint cannot publish its reads or leave a stale replay", () =>
        {
            using var cx = Harness();
            var failed = cx.New(() => new Model());
            var pane = View(cx, (_, _) => Ui.Div().SizeFull().Bg(Ink));
            bool fail = false;
            var handle = Open(cx, (_, _) => Ui.Div().SizeFull().Children(Cached(pane), Ui.Deferred(Ui.Canvas((_, _, _) => true,
                (_, _, _, app) => { if (fail) { _ = failed.Read(app); throw new InvalidOperationException("failed paint"); } }))));
            fail = true;
            Assert.Equal("failed paint", Assert.Throws<InvalidOperationException>(() => cx.Draw(handle.Window)).Message);
            fail = false;
            long frames = handle.Window.FrameCount;
            failed.Notify(cx.App); cx.RunUntilParked();
            Assert.Equal(frames, handle.Window.FrameCount);
            int renders = cx.Read(pane).Renders;
            Tick(cx, handle);
            Assert.Equal(renders + 1, cx.Read(pane).Renders, "next full frame doesn't accept partial cache state");
            Assert.Equal(1, Count(cx, handle.Window, Ink));
        });

        group.Test("cross-app inner cached element rejects foreign contexts in every direct phase", () =>
        {
            using var owner = Harness(); using var foreign = Harness();
            var handle = Open(owner, (_, _) => Ui.Div());
            var pane = View(owner, (_, _) => Ui.Div());
            var direct = Cached(pane).IntoElement().Inner;
            var id = new GlobalElementId(direct.ElementId!.Value);
            Assert.Throws<InvalidOperationException>(() => direct.PaintErased(id, default, handle.Window, foreign.App));
            Assert.Throws<InvalidOperationException>(() => direct.RequestLayoutErased(id, handle.Window, foreign.App));
            Assert.Throws<InvalidOperationException>(() => direct.PrepaintErased(id, default, handle.Window, foreign.App));
            var foreignElement = Cached(View(foreign, (_, _) => Ui.Div())).IntoElement().Inner;
            Assert.Throws<InvalidOperationException>(() => foreignElement.RequestLayoutErased(id, handle.Window, owner.App));
        });
    });
}
