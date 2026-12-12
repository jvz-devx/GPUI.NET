using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

sealed record ReplayPing : IAction;

// PARITY 2.4 (cached views, GPUI reuse_prepaint/reuse_paint): a cache hit replays the subtree's hitboxes, listeners, cursors,
// dispatch nodes, tab stops and scene primitives without Render, layout, prepaint or paint of the subtree.
static class CachedReplayTests
{
    // Counts the phases the window runs on it.
    sealed class Probe : Element<bool, bool>
    {
        public static int Layouts, Prepaints, Paints;
        public override (LayoutId LayoutId, bool State) RequestLayout(GlobalElementId? id, Window window, App cx)
        {
            Layouts++;
            var s = new Style(); s.Refine(new StyleRefinement().Size(Units.Px(4)));
            return (window.RequestLayout(s, [], cx), true);
        }
        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx) { Prepaints++; return true; }
        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx) => Paints++;
        public static void Reset() => Layouts = Prepaints = Paints = 0;
    }

    sealed class Pane : IRender<Pane>
    {
        public int Renders, Downs, Pings;
        public FocusHandle? Field;
        public IIntoElement Render(Window window, Context<Pane> cx)
        {
            Renders++;
            Field ??= cx.FocusHandle().TabStop(true);
            return Ui.Div().Id("pane").SizeFull().KeyContext("Pane").Bg(Rgba.FromRgb(0x336699))
                .OnAction<ReplayPing>((_, _, _) => Pings++)
                .Child(Ui.Div().Id("btn").W(40).H(20).Bg(Rgba.FromRgb(0xff0000)).CursorPointer().OnMouseDown(MouseButton.Left, (_, _, _) => Downs++))
                .Child(Ui.Div().Id("field").W(40).H(20).TrackFocus(Field))
                .Child(new Probe());
        }
    }

    sealed class Shell : IRender<Shell>
    {
        public required IIntoElement Cached;
        public int Ticks;
        public IIntoElement Render(Window window, Context<Shell> cx) =>
            Ui.Div().SizeFull().Flex().Children(Ui.Div().W(50).Child("tick " + Ticks), Ui.Div().W(100).H(60).Child(Cached));
    }

    sealed class Grid : IRender<Grid>
    {
        public int Renders;
        public IIntoElement Render(Window window, Context<Grid> cx)
        {
            Renders++;
            var rows = new List<IIntoElement>();
            for (int r = 0; r < 40; r++)
            {
                var row = Ui.Div().Flex().H(14);
                for (int c = 0; c < 40; c++)
                {
                    int i = r * 40 + c;
                    row = row.Child(Ui.Div().Id(("cell", i)).W(18).H(14).Bg(Rgba.FromRgb(i % 2 == 0 ? 0xeeeeeeu : 0xddddddu)).CursorPointer()
                        .OnClick((_, _, _) => { }).Child((i % 100).ToString()));
                }
                rows.Add(row);
            }
            return Ui.Div().SizeFull().Children(rows.ToArray());
        }
    }

    static void Tick(TestAppContext cx, Entity<Shell> shell)
    {
        cx.Update(app => shell.Update(app, (s, c) => { s.Ticks++; c.Notify(); }));
        cx.RunUntilParked();
    }

    static Entity<FnView> View(TestAppContext cx, Func<IIntoElement> build) => cx.New(() => new FnView((_, _, _) => build()));
    static AnyView Cache(Entity<FnView> view) => view.ToAnyView().Cached(style => style.Size(40));
    static void Tick(TestAppContext cx, WindowHandle<FnView> handle) { handle.RootView.Notify(cx.App); cx.RunUntilParked(); }

    static IIntoElement Hitboxes(int count) => Ui.Canvas((bounds, window, _) =>
    {
        for (int index = 0; index < count; index++) window.InsertHitbox(bounds);
        return true;
    }, (bounds, _, window, _) =>
    {
        for (int index = 0; index < count; index++) window.PaintQuad(new PaintQuad { Bounds = bounds });
    }).Size(1);

    static void CollectReplayGarbage()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Hitboxes, WeakReference Owners, WeakReference Paint, int Count) LargestReplayBuffers(Window window)
    {
        var records = H.RenderedState(window).Values.OfType<Window.IViewCacheState>()
            .Select(state => state switch
            {
                CachedViewElement<FnView>.CacheState cached => (cached.Prepaint, cached.Paint),
                ViewElement<FnView>.ReuseState plain => (plain.Prepaint, plain.Paint),
                _ => throw new InvalidOperationException($"Unexpected view state: {state.GetType()}")
            })
            .Where(candidate => candidate.Prepaint is not null)   // a plain view's state holds no records until it records
            .MaxBy(candidate => candidate.Prepaint!.Buffer.Hitboxes.Length);
        var prepaint = records.Prepaint!.Buffer;
        return (new(prepaint.Hitboxes), new(prepaint.Owners), new(records.Paint!.Buffer), prepaint.Hitboxes.Length);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool IsSamePath(WeakReference<GlobalElementId> previous, GlobalElementId current) =>
        previous.TryGetTarget(out var original) && ReferenceEquals(original, current);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ReplaceRecordedListener(TestAppContext cx)
    {
        var old = new WeakReference(null);
        var child = View(cx, () =>
        {
            var payload = new object();
            old.Target = payload;
            return Ui.Div().Size(40).OnMouseDown(MouseButton.Left, (_, _, _) => GC.KeepAlive(payload));
        });
        var root = cx.OpenWindow(() => new FnView((_, _, _) => child));
        root.Window.ViewReuse = true;
        for (int i = 0; i < 3; i++) Tick(cx, root);
        Assert.True(root.Window.ViewReuseReplays > 0, "the child replayed its original listener");
        child.Update(cx.App, (v, _) => v.RenderFn = static (_, _, _) => Ui.Div().Size(40));
        for (int i = 0; i < 6; i++)
        {
            child.Notify(cx.App);
            cx.RunUntilParked();
        }
        return old;
    }

    public static void Register(TestRegistry t) => t.Group("cached-replay", t =>
    {
        t.Test("invalidated plain views release old listeners even when they render every frame", () =>
        {
            using var cx = TestAppContext.New();
            var old = ReplaceRecordedListener(cx);
            CollectReplayGarbage();
            Assert.False(old.IsAlive, "the last replay still holds a retired callback");
            GC.KeepAlive(cx);
        });

        t.Test("rework: replayed children don't retain the buffers from 24 bulky sibling generations", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            const int generations = 24, bulk = 4096;
            var children = new List<IIntoElement>();
            bool bulky = true;
            var parent = View(cx, () => Ui.Div().Size(40).Children(children).Child(Hitboxes(bulky ? bulk : 0)));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Cache(parent)));
            var retired = new List<(WeakReference Hitboxes, WeakReference Owners, WeakReference Paint, int Count)>();
            for (int generation = 1; generation <= generations; generation++)
            {
                children.Add(Cache(View(cx, () => Hitboxes(1))));
                parent.Notify(cx.App);
                cx.RunUntilParked();
                var previous = LargestReplayBuffers(handle.Window);
                Assert.Equal(bulk + generation, previous.Count);
                retired.Add(previous);
            }
            bulky = false;
            parent.Notify(cx.App);
            cx.RunUntilParked();
            Tick(cx, handle);
            Assert.Equal(generations, LargestReplayBuffers(handle.Window).Count);
            CollectReplayGarbage();
            int alive = retired.Count(old => old.Hitboxes.IsAlive);
            Assert.Equal(0, alive, $"{retired.Where(old => old.Hitboxes.IsAlive).Sum(old => old.Count)} obsolete hitboxes remain live");
            Assert.True(retired.All(old => !old.Owners.IsAlive && !old.Paint.IsAlive), "obsolete owner and paint buffers collect too");
        });

        t.Test("rework: replaying a child outside its old capture group releases the old group", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var child = View(cx, () => Hitboxes(1));
            bool withBulk = true;
            var parent = View(cx, () => Ui.Div().Size(40).Children(Cache(child), Hitboxes(withBulk ? 4096 : 0)));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => withBulk ? Cache(parent) : parent));
            var obsolete = LargestReplayBuffers(handle.Window);
            withBulk = false;
            int replays = handle.Window.CachedViewReplays;
            Tick(cx, handle);
            Tick(cx, handle);
            Assert.Equal(replays + 2, handle.Window.CachedViewReplays, "the child still replays at the same path");
            CollectReplayGarbage();
            Assert.Equal(1, LargestReplayBuffers(handle.Window).Count);
            Assert.True(!obsolete.Hitboxes.IsAlive && !obsolete.Owners.IsAlive && !obsolete.Paint.IsAlive);
        });

        t.Test("rework: warm replay preserves live path identity and evicts an unmounted path", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            WeakReference<GlobalElementId>? first = null;
            bool sawOriginal = false, mounted = true;
            var leaf = View(cx, () => mounted ? Ui.Canvas((_, window, _) => window.WithElementId("leaf-path", id =>
            {
                if (first is null) first = new(id!);
                else sawOriginal = IsSamePath(first, id!);
                return true;
            }), (_, _, _, _) => { }).Size(1) : Ui.Empty());
            var outer = View(cx, () => Ui.Div().Size(40).Child(Cache(leaf)));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Cache(outer)));
            int before = handle.Window.CachedViewReplays;
            Tick(cx, handle);
            Assert.Equal(before + 1, handle.Window.CachedViewReplays);
            leaf.Notify(cx.App);
            cx.RunUntilParked();
            Assert.True(sawOriginal, "invalidation after replay must reuse the live path");
            mounted = false;
            leaf.Notify(cx.App);
            cx.RunUntilParked();
            Tick(cx, handle);
            CollectReplayGarbage();
            Assert.False(first!.TryGetTarget(out _), "the genuinely unmounted path must collect while the enclosing cache still replays");
        });

        t.Test("cache hit replays hit testing, listeners, cursor, focus/tab stops, key dispatch and the scene with no Render, layout, prepaint or paint of the subtree", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            Entity<Pane> pane = null!;
            var h = cx.OpenWindow((w, app) => { pane = app.New(() => new Pane()); return app.New(() => new Shell { Cached = pane.ToAnyView().Cached(s => s.SizeFull()) }); });
            var w = h.Window;
            cx.Update(app => app.BindKeys(new KeyBinding("ctrl-p", new ReplayPing(), "Pane")));
            cx.SimulateMouseMove(new Point(60, 5));           // over the button (pane starts at x = 50)
            cx.Update(app => cx.Read(pane).Field!.Focus(w));
            cx.RunUntilParked();
            int renders = cx.Read(pane).Renders;
            var before = cx.Scene()!; int prims = before.PrimitiveCount, quads = before.Quads.Count;
            Probe.Reset();

            Tick(cx, h.RootView);
            Assert.Equal(1, w.CachedViewReplays, "the unchanged pane was replayed");
            Assert.Equal(renders, cx.Read(pane).Renders, "no Render");
            Assert.Equal((0, 0, 0), (Probe.Layouts, Probe.Prepaints, Probe.Paints), "no layout, prepaint or paint inside the cached subtree");
            var after = cx.Scene()!;
            Assert.Equal(prims, after.PrimitiveCount, "same primitives");
            Assert.Equal(quads, after.Quads.Count, "same quads");
            var px = cx.Capture(w)!.GetPixel(60, 5);
            Assert.True(px.R > 0.9f && px.G < 0.1f, $"replayed button pixels are red, got {px}");
            Assert.Equal(CursorStyle.PointingHand, w.CurrentCursorStyle, "replayed cursor region");
            Assert.True(cx.Read(pane).Field!.IsRendered(w), "replayed focusable node keeps focus rendered");
            Assert.True(w.TabOrder.Contains(cx.Read(pane).Field!), "replayed tab stop");

            cx.SimulateKeystrokes("ctrl-p");
            Assert.Equal(1, cx.Read(pane).Pings, "key binding in the replayed \"Pane\" context reached the replayed action listener");
            Tick(cx, h.RootView);
            int replays = w.CachedViewReplays;
            cx.SimulateMouseDown(new Point(60, 5));
            Assert.Equal(1, cx.Read(pane).Downs, "mouse down hit-tested against replayed hitboxes reached the replayed listener");
            Assert.True(replays >= 2, $"replayed frames before the click: {replays}");
        });

        t.Test("replay is skipped (kept tree laid out and painted again) in paint-only frames, after RefreshPaint, or when turned off; a11y on still replays", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            Entity<Pane> pane = null!;
            var h = cx.OpenWindow((w, app) => { pane = app.New(() => new Pane()); return app.New(() => new Shell { Cached = pane.ToAnyView().Cached(s => s.SizeFull()) }); });
            var w = h.Window;
            Probe.Reset();
            w.RefreshPaint(); cx.RunUntilParked();
            Assert.True(Probe.Paints == 1 && w.CachedViewReplays == 0, "paint-only frame paints the kept tree");
            // A RefreshPaint absorbed by a full frame also disables replay for that frame.
            Probe.Reset();
            cx.Update(app => { h.RootView.Update(app, (s, c) => { s.Ticks++; c.Notify(); }); w.RefreshPaint(); });
            cx.RunUntilParked();
            Assert.True(Probe.Layouts == 1 && Probe.Paints == 1 && w.CachedViewReplays == 0, $"full frame after RefreshPaint: layouts {Probe.Layouts}, paints {Probe.Paints}, replays {w.CachedViewReplays}");
            Probe.Reset(); Tick(cx, h.RootView);
            Assert.True(Probe.Paints == 0 && w.CachedViewReplays == 1, "next clean frame replays");
            w.CachedViewReplay = false;
            Probe.Reset(); Tick(cx, h.RootView);
            Assert.True(Probe.Layouts == 1 && Probe.Paints == 1 && w.CachedViewReplays == 1, "CachedViewReplay = false lays out and paints the kept tree");
            Assert.Equal(1, cx.Read(pane).Renders, "Render still skipped on every hit");
            w.CachedViewReplay = true;
            w.AccessibilityActive = true; cx.RunUntilParked();
            Probe.Reset(); Tick(cx, h.RootView);
            Assert.True(Probe.Paints == 0, "with a11y on (its Refresh re-recorded the subtree with nodes), the next frame replays");
        });

        t.Test("with accessibility on, a replayed subtree keeps its accessibility nodes, focus and actions", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            Entity<FnView> pane = null!;
            int pressed = 0;
            var h = cx.OpenWindow((w, app) =>
            {
                pane = app.New(() => new FnView((v, ww, c) => Ui.Div().Id("list").SizeFull().Role(AccessibilityRole.List).AriaLabel("Items")
                    .Child(Ui.Div().Id("ok").W(40).H(20).Role(AccessibilityRole.Button).AriaLabel("OK").OnClick((_, _, _) => pressed++))));
                return app.New(() => new Shell { Cached = pane.ToAnyView().Cached(s => s.SizeFull()) });
            });
            var w = h.Window;
            w.AccessibilityActive = true; cx.RunUntilParked();
            var painted = w.AccessibilityTree;
            int replays = w.CachedViewReplays;
            Tick(cx, h.RootView);
            Assert.Equal(replays + 1, w.CachedViewReplays, "replayed with a11y on");
            var replayed = w.AccessibilityTree;
            Assert.True(replayed.SameAs(painted), "same accessibility tree after replay");
            var ok = replayed.Nodes.First(n => n.Label == "OK");
            Assert.Equal("Items", replayed.Nodes[ok.Parent].Label, "parent link kept");
            Assert.True(w.PerformAccessibilityAction(ok.Id, AccessibilityAction.Click, cx.App), "replayed action handler");
            Assert.Equal(1, pressed, "click through the replayed accessibility action");
        });

        t.Test("a view nested in a replayed subtree still re-renders the cached view when notified", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            Entity<FnView> inner = null!, outer = null!;
            string text = "one";
            var h = cx.OpenWindow((w, app) =>
            {
                inner = app.New(() => new FnView((v, ww, c) => Ui.Div().Child(text)));
                outer = app.New(() => new FnView((v, ww, c) => Ui.Div().SizeFull().Child(inner)));
                return app.New(() => new Shell { Cached = outer.ToAnyView().Cached(s => s.SizeFull()) });
            });
            var w = h.Window;
            Tick(cx, h.RootView); Tick(cx, h.RootView);
            Assert.True(w.CachedViewReplays >= 2, "replayed");
            Tick(cx, h.RootView);
            int before = cx.Read(outer).Renders;
            text = "two";
            cx.Update(app => inner.Update(app, (v, c) => c.Notify()));
            cx.RunUntilParked();
            Assert.Equal(before + 1, cx.Read(outer).Renders, "the cached outer view rendered again after its nested view notified");
        });

        t.Test("text shaped by a replayed subtree stays in the line cache, so its next render does not reshape", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 100));
            Entity<FnView> pane = null!;
            int version = 0;
            var h = cx.OpenWindow((w, app) =>
            {
                pane = app.New(() => new FnView((v, ww, c) => Ui.Div().Id("v" + version).SizeFull().Child("alpha beta").Child("gamma delta")));
                return app.New(() => new Shell { Cached = pane.ToAnyView().Cached(s => s.SizeFull()) });
            });
            h.Window.RefreshPaint(); cx.RunUntilParked();   // a non-replayed hit first (its kept Text elements do not ask the line cache)
            for (int i = 0; i < 4; i++) Tick(cx, h.RootView); // replayed frames (the line cache keeps two frames)
            Assert.True(h.Window.CachedViewReplays >= 4, "replayed");
            long misses = cx.App.Core.TextSystem.CacheMisses;
            version++;
            cx.Update(app => pane.Update(app, (v, c) => c.Notify()));
            cx.RunUntilParked();
            Assert.Equal(misses, cx.App.Core.TextSystem.CacheMisses, "re-render after replays reuses the shaped lines");
        });

        t.Test("a large unchanged cached subtree (1600 cells) replays every cell's text without rendering, like a re-layout/paint of the kept tree", () =>
        {
            using var cx = TestAppContext.New(new Size(800, 600));
            Entity<Grid> grid = null!;
            var h = cx.OpenWindow((w, app) => { grid = app.New(() => new Grid()); return app.New(() => new Shell { Cached = grid.ToAnyView().Cached(s => s.SizeFull()) }); });
            var w = h.Window;
            int replays = w.CachedViewReplays;
            for (int i = 0; i < 3; i++) Tick(cx, h.RootView);
            Assert.Equal(replays + 3, w.CachedViewReplays, "every parent re-render replayed the grid");
            var replayed = cx.Scene()!;
            int sprites = replayed.MonochromeSprites.Count, prims = replayed.PrimitiveCount;
            Assert.True(sprites > 1600, $"replayed frame still has every cell's text ({sprites} glyph sprites)");
            w.CachedViewReplay = false;
            Tick(cx, h.RootView);
            Assert.Equal(replays + 3, w.CachedViewReplays, "replay off: the kept tree is laid out and painted again");
            Assert.Equal(prims, cx.Scene()!.PrimitiveCount, "replay and re-layout/paint of the kept tree build the same scene");
            Assert.Equal(1, cx.Read(grid).Renders, "the grid rendered once");
        });
    });
}
