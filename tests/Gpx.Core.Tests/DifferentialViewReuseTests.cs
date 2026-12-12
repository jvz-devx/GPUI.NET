using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: plain view reuse (Window.ViewReuse) keeps a view's element tree while nothing its Render read changed and replays
// its prepaint and paint records while its boxes and reads are unchanged. Two apps run the same views and operations; the first
// reuses views and runs only the frames the operations schedule, the second renders every view on every frame (reuse off) and
// refreshes the whole window after every operation. Scenes must be equal primitive for primitive in paint order, and the input
// state (clicks and keys handled, hover, cursor, focus, tab order, dispatch path) must match.
static class DifferentialViewReuseTests
{
    sealed class Model { public int Value; }
    // A global the nested pane reads while it renders, without observing it.
    sealed class Accent { public int Value; }
    // A global the odd panes' ink canvas reads while painting.
    sealed class PaintAccent { public int Value; }

    // A stateless component that reads a model while it renders. In a kept tree it renders again during layout, so its read
    // reaches the view through what the layout read, not what Render read. Its size is fixed: only that read can see the change.
    sealed class Badge(Entity<Model> model, int index) : IRenderOnce
    {
        public IIntoElement Render(Window window, App cx) =>
            Ui.Div().W(6).H(5).FlexShrink0().Bg(Color(model.Read(cx).Value + index));
    }

    // A stateless component whose color shows a scroll offset. In a kept tree it renders during layout, so the offset is a paint
    // input of the view's layout; its size is fixed, so no box moves when the offset changes.
    sealed class ScrollTint(ScrollHandle handle, int index) : IRenderOnce
    {
        public IIntoElement Render(Window window, App cx) =>
            Ui.Div().W(5).H(3).FlexShrink0().Bg(Color((int)-handle.Offset.Y % 7 + index));
    }

    sealed class Pane(int index) : IRender<Pane>
    {
        public int Local, Reads = index % RenderModels, Untracked;
        public Entity<Model>[] ModelsOf = [];
        public Entity<Pane>? Inner;      // a plain view nested in this one
        public int[] Ink = [0];          // paint-time state outside any entity, read by the odd panes' canvas
        public ScrollHandle? Scroll;     // the root's scroll handle: pane 3 shows its offset (a paint input read while rendering)
        public List<string> Log = [];
        public FocusHandle? Field;
        public readonly ScrollHandle InnerScroll = new();
        public ScrollHandle SideScroll = new();  // pane 2's second scroll area, shown by pane 3 (layout) and pane 4 (prepaint)

        public IIntoElement Render(Window window, Context<Pane> cx)
        {
            int value = ModelsOf[Reads].Read(cx).Value;
            Field ??= cx.FocusHandle().TabStop(true);
            var clicks = window.UseKeyedState(new ElementId("clicks", index), cx, () => new Model());
            int clicked = clicks.Read(cx).Value;
            var log = Log;
            var box = Ui.Div().Id($"pane{index}").W(34 + Local % 3 * 7).H(36).FlexCol().Bg(Color(value + Local + clicked + Untracked));
            // Pane 2 scrolls its own content at its top: its prepaint reads its scroll offset.
            if (index == 2)
                box.Child(Ui.Div().Id("inner-scroll").W(20).H(8).FlexShrink0().FlexCol().OverflowYScroll().TrackScroll(InnerScroll)
                    .Child(Ui.Div().W(20).H(5).FlexShrink0().Bg(Color(value + 3))).Child(Ui.Div().W(20).H(30).FlexShrink0().Bg(Color(value + 4))))
                    .Child(Ui.Div().Id("side-scroll").W(10).H(6).FlexShrink0().FlexCol().OverflowYScroll().TrackScroll(SideScroll)
                        .Child(Ui.Div().W(10).H(40).FlexShrink0().Bg(Color(value + 5))));
            // Pane 3 shows pane 2's side offset through a component that renders during layout; the nested pane 4 reads it while
            // prepainting a canvas. Neither moves a box when it changes.
            var side = SideScroll;
            if (index == 3) box.Child(new ScrollTint(side, index));
            if (index == PaneCount)
                box.Child(Ui.Canvas((_, _, _) => (int)-side.Offset.Y % 7, (bounds, v, w, _) => w.PaintQuad(Ui.Fill(bounds, Color(v + 1)))).W(5).H(3).FlexShrink0());
            box
                .Child(Ui.Div().Id($"hot{index}").W(12.15f).H(8).FlexShrink0().Bg(Color(index)).Hover(s => s.Bg(Color(index + 5)))
                    .CursorPointer().OnClick((_, _, app) =>
                    {
                        log.Add($"click {index}");
                        clicks.Update(app, (m, c) => { m.Value++; c.Notify(); });
                    }))
                .Child(Ui.Div().Id($"field{index}").W(8).H(3).FlexShrink0().TrackFocus(Field).OnKeyDown((e, _, _) => log.Add($"key {index} {e.Keystroke}")))
                .Child($"{index}:{value}/{Local}")
                .Child(new Badge(ModelsOf[(Reads + 1) % RenderModels], index));
            // Pane 1 reads the inherited text style while it renders.
            if (index == 1) box.Child(Ui.Div().W(4).H(3).FlexShrink0().Bg(window.TextStyle().Color));
            // Pane 1 shows whether its field has focus (focus changes refresh the window). Pane 3's text is in px and it has a
            // rem-sized corner radius and a canvas that paints a rem-wide quad, both in boxes of fixed size, so a rem change moves
            // no box in it but changes what it paints.
            if (index == 1) box.Child(Ui.Div().W(4).H(3).FlexShrink0().Bg(Color(Field.IsFocused(window) ? 5 : 0)));
            if (index == 3) box.TextSize(Length.Px(10)).LineHeight(Length.Px(12))
                .Child(Ui.Div().W(8).H(6).FlexShrink0().Rounded(Length.Rems(0.2f)).Bg(Color(index + 1)))
                .Child(Ui.Canvas(static (_, _, _) => 0, (bounds, _, w, _) =>
                    w.PaintQuad(Ui.Fill(new Bounds(bounds.Origin.X, bounds.Origin.Y, w.RemSize / 4, bounds.Size.Height), Color(2)))).W(8).H(3).FlexShrink0());
            if (index == PaneCount) box.Child(Ui.Div().W(5).H(3).FlexShrink0().Bg(Color(cx.TryGlobal<Accent>()?.Value ?? 0)));
            if (index == 3 && Scroll is { } scroll) box.Child(Ui.Div().W(4 + (int)-scroll.Offset.Y % 5).H(3).FlexShrink0().Bg(Color(index)));
            var models = ModelsOf;
            if (index % 2 == 1)
            {
                var ink = Ink;
                box.Child(Ui.Canvas(static (_, _, _) => 0, (bounds, _, w, app) =>
                    w.PaintQuad(Ui.Fill(bounds, Color(ink[0] + (app.TryGlobal<PaintAccent>()?.Value ?? 0))))).W(6).H(3).FlexShrink0());
                // Reads a model nothing else reads, while painting.
                box.Child(Ui.Canvas(static (_, _, _) => 0, (bounds, _, w, app) => w.PaintQuad(Ui.Fill(bounds, Color(models[PaintModel].Read(app).Value + 1))))
                    .W(5).H(3).FlexShrink0());
            }
            else
            {
                // Reads a model nothing else reads, while prepainting.
                box.Child(Ui.Canvas((_, _, app) => models[PrepaintModel].Read(app).Value, (bounds, v, w, _) => w.PaintQuad(Ui.Fill(bounds, Color(v + 2))))
                    .W(5).H(3).FlexShrink0());
            }
            if (Inner is { } inner) box.Child(inner);
            return box;
        }
    }

    sealed class Root : IRender<Root>
    {
        public List<Entity<Pane>> Panes = [];
        public int Shift, Tint, TextTint, Hidden = -1, Faded = -1, Clipped = -1, Twice = -1;
        public float Fade = 1, Clip = 60, Pad;   // Pad: fractional values move the panes by less than a pixel
        public ScrollHandle Scroll = new();

        public IIntoElement Render(Window window, Context<Root> cx)
        {
            var content = Ui.Div().W(200).FlexRow().FlexWrap().FlexShrink0().TextColor(Color(TextTint))
                .Child(Ui.Div().W(Pad).H(10).FlexShrink0());   // a sibling whose width moves the panes after it
            for (int i = 0; i < Panes.Count; i++)
            {
                var pane = Panes[(i + Shift) % Panes.Count];
                var slot = Ui.Div().FlexShrink0().Child(pane);
                if (i == Clipped) slot.W(Clip).OverflowHidden();
                if (i == Faded) slot.Opacity(Fade);
                content.Child(i == Hidden ? slot.Invisible() : slot);
                if (i == Twice) content.Child(Ui.Div().FlexShrink0().Child(pane));
            }
            content.Child(Ui.Div().W(200).H(150).FlexShrink0());   // room to scroll
            return Ui.Div().Id("scroll").W(200).H(110).FlexCol().OverflowYScroll().TrackScroll(Scroll).Bg(Color(Tint)).Child(content);
        }
    }

    // Kit registers its overlays (dialogs, popovers, toasts) while components render, and Kit.Root collects them every frame.
    // A dialog inside a child view must stay up and painted while that view is kept and a sibling notifies every frame.
    sealed class DialogPane : IRender<DialogPane>
    {
        public bool Open;
        public IIntoElement Render(Window window, Context<DialogPane> cx) => Ui.Div().W(120).H(60).Child("pane")
            .Child(Gpx.ComponentKit.Kit.Dialog("d", Open).Title("Discard?").Description("Edits will be lost.")
                .OnOpenChange((v, w, app) => cx.Entity.Update(app, (p, c) => { p.Open = v; c.Notify(); })));
    }

    sealed class Ticker : IRender<Ticker>
    {
        public int Count;
        public IIntoElement Render(Window window, Context<Ticker> cx) => Ui.Div().W(60).H(20).Child($"tick {Count}");
    }

    sealed class KitRootView(Entity<DialogPane> pane, Entity<Ticker> ticker) : IRender<KitRootView>
    {
        public IIntoElement Render(Window window, Context<KitRootView> cx) =>
            Gpx.ComponentKit.Kit.Root(Ui.Div().Flex().FlexRow().Child(pane).Child(ticker));
    }

    static void KitOverlays()
    {
        (TestAppContext Cx, Window Window, Entity<DialogPane> Pane, Entity<Ticker> Ticker) Open(bool reuse)
        {
            var cx = TestAppContext.New(new Size(400, 300));
            Entity<DialogPane>? pane = null; Entity<Ticker>? ticker = null;
            var handle = cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = reuse;
                pane = app.New(() => new DialogPane());
                ticker = app.New(() => new Ticker());
                return app.New(() => new KitRootView(pane, ticker));
            });
            cx.RunUntilParked();
            return (cx, handle.Window, pane!, ticker!);
        }
        var reused = Open(true);
        var plain = Open(false);
        try
        {
            var closed = Rows(plain.Cx.Scene(plain.Window)!).Count;
            Action<App, (TestAppContext Cx, Window Window, Entity<DialogPane> Pane, Entity<Ticker> Ticker)>[] steps =
            [
                (app, s) => s.Pane.Update(app, (p, c) => { p.Open = true; c.Notify(); }),
                (app, s) => s.Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); }),
                (app, s) => s.Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); }),
                (app, s) => s.Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); }),
                (app, s) => s.Pane.Update(app, (p, c) => { p.Open = false; c.Notify(); }),
                (app, s) => s.Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); }),
            ];
            for (int i = 0; i < steps.Length; i++)
            {
                reused.Cx.Update(app => steps[i](app, reused));
                reused.Cx.RunUntilParked();
                plain.Cx.Update(app => { steps[i](app, plain); plain.Window.Refresh(); });
                plain.Cx.RunUntilParked();
                var want = Rows(plain.Cx.Scene(plain.Window)!);
                var got = Rows(reused.Cx.Scene(reused.Window)!);
                if (i is >= 0 and <= 3) Assert.True(want.Count > closed, $"step {i}: the dialog is painted on the side that renders every view");
                Assert.Equal(string.Join("\n", want), string.Join("\n", got), $"step {i}: scene with view reuse");
            }
            Assert.True(reused.Window.ViewReuseHits > 0, "the dialog pane was kept while the ticker notified");
        }
        finally { reused.Cx.Dispose(); plain.Cx.Dispose(); }
    }

    // A trapped Kit focus scope in a child view. A kept view tree renders the same scope again on every layout.
    sealed class ScopePane : IRender<ScopePane>
    {
        public Div? Content;
        public IIntoElement Render(Window window, Context<ScopePane> cx)
        {
            Content = Ui.Div().FlexRow().Child(Gpx.ComponentKit.Kit.Button("a").Id("a")).Child(Gpx.ComponentKit.Kit.Button("b").Id("b"));
            return Ui.Div().W(160).H(60).Child(new Gpx.ComponentKit.Base.FocusScope("scope", Content).Trap());
        }
    }

    sealed class ScopeRootView(Entity<ScopePane> pane, Entity<Ticker> ticker) : IRender<ScopeRootView>
    {
        public IIntoElement Render(Window window, Context<ScopeRootView> cx) =>
            Gpx.ComponentKit.Kit.Root(Ui.Div().Flex().FlexRow().Child(pane).Child(ticker));
    }

    // The scope's content Div is the same object on every kept layout: the Tab listeners it gets must not pile up, and Tab
    // must cycle the scope's stops as it does when every view renders every frame.
    static void KitFocusScope()
    {
        (TestAppContext Cx, Window Window, Entity<ScopePane> Pane, Entity<Ticker> Ticker) Open(bool reuse)
        {
            var cx = TestAppContext.New(new Size(400, 300));
            Entity<ScopePane>? pane = null; Entity<Ticker>? ticker = null;
            var handle = cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = reuse;
                pane = app.New(() => new ScopePane());
                ticker = app.New(() => new Ticker());
                return app.New(() => new ScopeRootView(pane, ticker));
            });
            cx.RunUntilParked();
            return (cx, handle.Window, pane!, ticker!);
        }
        var reused = Open(true);
        var plain = Open(false);
        try
        {
            int Listeners((TestAppContext Cx, Window Window, Entity<ScopePane> Pane, Entity<Ticker> Ticker) s) => s.Cx.Update(app =>
            {
                var i = s.Pane.Read(app).Content!.Interactivity;
                return i.KeyDownListeners.Count + i.ActionListeners.Count;
            });
            static string FocusSlot(Window w)
            {
                var s = w.InputSnapshot();
                return $"{(s.Focused is { } f ? s.TabOrder.ToList().IndexOf(f) : -2)} of {s.TabOrder.Count()}";
            }
            int first = Listeners(reused);
            for (int i = 0; i < 12; i++)
            {
                foreach (var s in new[] { reused, plain })
                {
                    s.Cx.Update(app => s.Ticker.Update(app, (t, c) => { t.Count++; c.Notify(); }));
                    if (i % 3 == 2) s.Cx.SimulateKeystrokes("tab");
                    s.Cx.RunUntilParked();
                }
                Assert.Equal(first, Listeners(reused), $"frame {i}: listeners on the kept scope's content");
                Assert.Equal(FocusSlot(plain.Window), FocusSlot(reused.Window), $"frame {i}: focus after Tab");
                Assert.Equal(string.Join("\n", Rows(plain.Cx.Scene(plain.Window)!)), string.Join("\n", Rows(reused.Cx.Scene(reused.Window)!)), $"frame {i}: scene");
            }
            Assert.True(reused.Window.ViewReuseHits > 0, "the scope pane was kept while the ticker notified");
        }
        finally { reused.Cx.Dispose(); plain.Cx.Dispose(); }
    }

    const int RenderModels = 3, PrepaintModel = 3, PaintModel = 4, Models = 5, PaneCount = 4;
    static readonly Rgba[] Palette = [Rgba.FromRgb(0x1f77b4), Rgba.FromRgb(0xff7f0e), Rgba.FromRgb(0x2ca02c), Rgba.FromRgb(0xd62728),
        Rgba.FromRgb(0x9467bd), Rgba.FromRgb(0x8c564b), Rgba.FromRgb(0xe377c2)];
    static Rgba Color(int i) => Palette[(i % Palette.Length + Palette.Length) % Palette.Length];

    sealed class Side : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly Window Window;
        public readonly Entity<Root> Root;
        public readonly Entity<Model>[] Models = new Entity<Model>[DifferentialViewReuseTests.Models];
        public readonly Entity<Pane>[] Panes = new Entity<Pane>[PaneCount + 1];
        public readonly int[] Ink = [0];
        public readonly List<string> Log = [];
        public readonly bool Reuse;

        public Side(bool reuse)
        {
            Reuse = reuse;
            Cx = TestAppContext.New(new Size(200, 120));
            Entity<Root>? root = null;
            var handle = Cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = reuse;
                for (int m = 0; m < Models.Length; m++) { int v = m; Models[m] = app.New(() => new Model { Value = v }); }
                var scroll = new ScrollHandle();
                var side = new ScrollHandle();
                for (int p = 0; p < Panes.Length; p++) { int i = p; Panes[p] = app.New(() => new Pane(i) { ModelsOf = Models, Ink = Ink, Log = Log, Scroll = scroll, SideScroll = side }); }
                // The last pane lives inside pane 0.
                Panes[0].Update(app, (pane, _) => pane.Inner = Panes[PaneCount]);
                return root = app.New(() => new Root { Panes = [.. Panes.Take(PaneCount)], Scroll = scroll });
            });
            Window = handle.Window;
            Root = root!;
            Cx.RunUntilParked();
        }

        public void Dispose() => Cx.Dispose();
    }

    // Runs ops on both sides; returns the reuse side's (hits, replays).
    static (int Hits, int Replays) Run(List<Op> ops, Action<Side>? after = null)
    {
        using var reused = new Side(reuse: true);
        using var plain = new Side(reuse: false);
        Check(-1, null, reused, plain);
        for (int step = 0; step < ops.Count; step++)
        {
            foreach (var side in new[] { reused, plain }) ops[step].Apply(side);
            reused.Cx.RunUntilParked();
            plain.Cx.Update(_ => plain.Window.Refresh());
            plain.Cx.RunUntilParked();
            Check(step, ops[step], reused, plain);
        }
        after?.Invoke(reused);
        return (reused.Window.ViewReuseHits, reused.Window.ViewReuseReplays);
    }

    static void Check(int step, Op? op, Side reused, Side plain)
    {
        var want = Rows(plain.Cx.Scene(plain.Window)!);
        var got = Rows(reused.Cx.Scene(reused.Window)!);
        int at = 0;
        while (at < want.Count && at < got.Count && want[at] == got[at]) at++;
        if (at < want.Count || at < got.Count)
            Assert.Fail($"step {step} ({op}): reused scene differs at primitive {at} of {want.Count}/{got.Count}: " +
                $"want {(at < want.Count ? want[at] : "nothing")}, got {(at < got.Count ? got[at] : "nothing")}");
        Assert.Equal(string.Join(", ", plain.Log), string.Join(", ", reused.Log), $"step {step} ({op}): handled input");
        Assert.Equal(Input(plain), Input(reused), $"step {step} ({op}): input state");
    }

    // Focus ids differ between the apps: name each focus handle by its pane.
    static string Input(Side side)
    {
        var s = side.Window.InputSnapshot();
        var names = new Dictionary<FocusId, string>();
        side.Cx.Update(app =>
        {
            for (int p = 0; p < side.Panes.Length; p++)
                if (side.Panes[p].Read(app).Field is { } field) names[field.Id] = $"field{p}";
        });
        string Name(FocusId? id) => id is { } f ? names.GetValueOrDefault(f, "?") : "none";
        var path = s.DispatchPath;
        foreach (var (id, name) in names) path = path.Replace("#" + id.Value, name);
        return $"focused={Name(s.Focused)} path={path} hovered={s.HoveredHitboxes.Count} cursor={s.Cursor} tabs={string.Join(",", s.TabOrder.Select(t => Name(t)))}";
    }

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("plain view reuse: random model, pane, root, text style, clip, scroll, hover, click, key and paint-only changes draw and dispatch what rendering every view every frame does", () =>
        {
            long hits = 0, replays = 0;
            Prop.ForAll(g => g.List(1, 25, NextOp), ops =>
            {
                var (h, r) = Run(ops);
                hits += h;
                replays += r;
            }, cases: 150);
            Assert.True(hits > 0 && replays > 0, $"the reuse side skips renders ({hits}) and replays ({replays})");
        });

        // Pane 1 sits right of pane 0 at x = Pad + 34. Pad 3.3 and 3.4 round its box to the same pixels, but not its hover box,
        // whose right edge is at x + 12.15: only the laid-out boxes inside the pane show the move.
        tests.Test("plain view reuse: a sub-pixel move that keeps a pane's own box in place repaints the boxes inside it", () =>
            Run([new Root2(0, 3.3f, -1), new SetModel(0, 5), new SetModel(0, 6), new Root2(0, 3.4f, -1), new SetModel(0, 2), new Root2(0, 3.3f, -1)]));

        // Pane 2's own scroll area is at its top-left, at x = 68 while the panes are unshifted and 34 wide.
        tests.Test("plain view reuse: a pane whose own content scrolled paints the new offset", () =>
            Run([new SetModel(0, 5), new SetModel(0, 6), new Wheel(75, 4, -7), new SetModel(0, 2), new Wheel(75, 4, -20), new SetModel(0, 3)],
                side => Assert.True(side.Cx.Update(app => side.Panes[2].Read(app).InnerScroll.Offset.Y) < 0, "pane 2's own content scrolled")));

        // Globals record nothing when read. The nested pane reads one while rendering and the odd panes' ink canvases read another
        // while painting; a change shows on the next frame, full or paint-only, as it does when every view renders and paints.
        tests.Test("plain view reuse: a changed global shows in views that read it while rendering or painting", () =>
            Run([new SetModel(0, 5), new SetModel(0, 6), new SetAccent(3, 1), new PaintAccentScroll(2), new SetModel(0, 2),
                new PaintAccentScroll(5), new SetAccent(4, 0), new SetModel(0, 3)]));

        // Pane 2's side scroll area moves no box in panes 3 and 4, which show its offset from layout and prepaint.
        tests.Test("plain view reuse: an offset read while laying out or prepainting shows in views whose boxes stay in place", () =>
            Run([new SetModel(2, 5), new SetModel(2, 6), new WheelSide(-7), new SetModel(2, 2), new WheelSide(-20), new SetModel(2, 3),
                new WheelSide(7)],
                side => Assert.True(side.Cx.Update(app => side.Panes[2].Read(app).SideScroll.Offset.Y) < 0, "pane 2's side area scrolled")));

        // Pane 3's corner radius is in rems inside a box of fixed size: a rem change moves no box but changes what it paints.
        tests.Test("plain view reuse: a rem size change repaints rem-sized paint in boxes that stay in place", () =>
            Run([new SetModel(2, 5), new SetModel(2, 6), new SetRem(20, 0), new SetModel(2, 2), new SetRem(12, 2), new SetModel(2, 3)]));

        tests.Test("plain view reuse: a Kit dialog in a kept child view stays up while a sibling view notifies every frame", KitOverlays);
        tests.Test("plain view reuse: a trapped Kit focus scope in a kept view adds its Tab listeners once and cycles as without reuse", KitFocusScope);

        tests.Test("plain view reuse: while one pane changes every frame, the others replay", () =>
        {
            using var side = new Side(reuse: true);
            for (int frame = 0; frame < 4; frame++)
            {
                int hits = side.Window.ViewReuseHits, replays = side.Window.ViewReuseReplays;
                new SetLocal(2, frame * 3).Apply(side);   // same width: pane 3 stays put
                side.Cx.RunUntilParked();
                // Pane 2 renders; the root and panes 0 (with its inner pane), 1 and 3 keep their trees. From the second frame on the
                // panes replay (the first frame without a render records); the root holds pane 2, so it cannot.
                Assert.Equal(5, side.Window.ViewReuseHits - hits, $"frame {frame}: kept trees");
                if (frame > 0) Assert.Equal(3, side.Window.ViewReuseReplays - replays, $"frame {frame}: replays (pane 0 holds the inner pane's)");
            }
        });
    });

    // ---------------------------------------------------------------- operations

    abstract record Op { public abstract void Apply(Side s); }

    sealed record SetModel(int Model, int Value) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Models[Model].Update(app, (m, c) => { m.Value = Value; c.Notify(); }));
    }

    sealed record SetLocal(int Pane, int Value) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Panes[Pane].Update(app, (p, c) => { p.Local = Value; c.Notify(); }));
    }

    sealed record ReadOther(int Pane, int Model) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Panes[Pane].Update(app, (p, c) => { p.Reads = Model; c.Notify(); }));
    }

    sealed record NotifyOnly(int Pane) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Panes[Pane].Notify(app));
    }

    // Changes state Render reads without a notify, then refreshes the window: the documented way to show such state.
    sealed record Untracked(int Pane, int Value) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app =>
        {
            s.Panes[Pane].Update(app, (p, _) => p.Untracked = Value);
            s.Window.Refresh();
        });
    }

    // Sets a global the nested pane reads without observing it, then notifies another pane: the next frame must show the new value
    // in the nested pane too, as a frame that renders every view does.
    sealed record SetAccent(int Value, int Pane) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app =>
        {
            app.SetGlobal(new Accent { Value = Value });
            s.Panes[Pane].Notify(app);
        });
    }

    // Sets a global the ink canvases read while painting, without notifying anything, then scrolls pane 2's own content: the
    // paint-only frame that draws must paint the odd panes with the new value, as painting every view does. When pane 2 is
    // hidden or clipped and the wheel scrolls the root instead, the root's notify draws a full frame (pane 3 read its offset);
    // when the wheel scrolls nothing, no frame draws, so a RefreshPaint asks for one.
    sealed record PaintAccentScroll(int Value) : Op
    {
        public override void Apply(Side s)
        {
            s.Cx.Update(app => app.SetGlobal(new PaintAccent { Value = Value }));
            var pane = s.Cx.Update(app => s.Panes[2].Read(app));
            var root = pane.Scroll!;
            var (before, inner) = (root.Offset, pane.InnerScroll.Offset);
            s.Cx.SimulateScroll(pane.InnerScroll.Bounds.Center, new Point(0, inner.Y < 0 ? 5 : -5), default, s.Window);
            s.Cx.RunUntilParked();
            if (root.Offset != before) s.Cx.Update(app => s.Root.Notify(app));
            else if (pane.InnerScroll.Offset == inner) s.Cx.Update(_ => s.Window.RefreshPaint());
        }
    }

    // Wheels over pane 2's side scroll area, then notifies the root for a full frame, where pane 0 (which read the offset
    // while laying out) and pane 4 (while prepainting) show the new offset although none of their boxes moved.
    sealed record WheelSide(float Dy) : Op
    {
        public override void Apply(Side s)
        {
            var side = s.Cx.Update(app => s.Panes[2].Read(app).SideScroll);
            new Wheel(side.Bounds.Center.X, side.Bounds.Center.Y, Dy).Apply(s);
        }
    }

    // Sets the rem size (which requests no frame) and notifies a pane, so the next frame lays out at the new size.
    sealed record SetRem(float Rem, int Pane) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => { s.Window.RemSize = Rem; s.Panes[Pane].Notify(app); });
    }

    sealed record RootChange(int Shift, int Tint) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Shift = Shift; r.Tint = Tint; c.Notify(); }));
    }

    sealed record Root2(int TextTint, float Pad, int Twice) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.TextTint = TextTint; r.Pad = Pad; r.Twice = Twice; c.Notify(); }));
    }

    // Narrows the clip around one slot (the pane keeps its bounds; its content mask changes).
    sealed record ClipSlot(int Slot, float Width) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Clipped = Slot; r.Clip = Width; c.Notify(); }));
    }

    sealed record Fade(int Slot, float Opacity) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Faded = Slot; r.Fade = Opacity; c.Notify(); }));
    }

    sealed record Hide(int Slot) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Hidden = Slot; c.Notify(); }));
    }

    sealed record MouseMove(float X, float Y) : Op
    {
        public override void Apply(Side s) => s.Cx.SimulateMouseMove(new Point(X, Y), window: s.Window);
    }

    sealed record Click(float X, float Y) : Op
    {
        public override void Apply(Side s) => s.Cx.SimulateClick(new Point(X, Y), default, MouseButton.Left, s.Window);
    }

    sealed record Keys(string Keystrokes) : Op
    {
        public override void Apply(Side s) => s.Cx.SimulateKeystrokes(Keystrokes, s.Window);
    }

    sealed record Wheel(float X, float Y, float Dy) : Op
    {
        // A wheel scroll draws paint-only frames, which run no Render anywhere; the root's notify after it draws a full frame,
        // where pane 3, which read the offset while rendering, must render again.
        public override void Apply(Side s)
        {
            s.Cx.SimulateScroll(new Point(X, Y), new Point(0, Dy), default, s.Window);
            s.Cx.RunUntilParked();
            s.Cx.Update(app => s.Root.Notify(app));
        }
    }

    // Changes what the canvases paint and asks for a paint-only frame, the documented way to repaint state no entity holds.
    sealed record PaintOnly(int Ink) : Op
    {
        public override void Apply(Side s) { s.Ink[0] = Ink; s.Cx.Update(_ => s.Window.RefreshPaint()); }
    }

    // Hides a slot, moves the mouse while it is hidden and shows it again: the shown pane must paint the hover state of the new
    // mouse position, not the one it last painted.
    sealed record Blink(int Slot, float X, float Y) : Op
    {
        public override void Apply(Side s)
        {
            new Hide(Slot).Apply(s);
            s.Cx.RunUntilParked();
            new MouseMove(X, Y).Apply(s);
            s.Cx.RunUntilParked();
            new Hide(-1).Apply(s);
        }
    }

    static Op NextOp(Gen g) => g.Int(0, 19) switch
    {
        < 3 => new SetModel(g.Int(0, Models - 1), g.Int(0, 6)),
        < 5 => new SetLocal(g.Int(0, PaneCount), g.Int(0, 6)),
        5 => new ReadOther(g.Int(0, PaneCount), g.Int(0, RenderModels - 1)),
        6 => g.Int(0, 2) switch
        {
            0 => new NotifyOnly(g.Int(0, PaneCount)),
            1 => new Untracked(g.Int(0, PaneCount), g.Int(0, 6)),
            _ => new SetAccent(g.Int(0, 6), g.Int(0, PaneCount - 1)),
        },
        17 => g.Int(0, 2) switch
        {
            0 => new PaintAccentScroll(g.Int(0, 6)),
            1 => new SetRem(g.Pick(16f, 16f, 12f, 20f), g.Int(0, PaneCount)),
            _ => new WheelSide(g.Pick(-20f, -7f, 7f, 20f)),
        },
        7 => new RootChange(g.Int(0, PaneCount - 1), g.Int(0, 3)),
        8 => new Root2(g.Int(0, 4), g.Pick(0f, 3f, 3.3f, 3.4f, 3.4f, 8f), g.Chance(0.3) ? g.Int(0, PaneCount - 1) : -1),
        9 => new PaintOnly(g.Int(0, 6)),
        10 => g.Chance(0.5) ? new Hide(g.Int(-1, 2)) : new Fade(g.Int(-1, PaneCount - 1), g.Pick(1f, 0.5f, 0.25f)),
        11 => new ClipSlot(g.Int(-1, PaneCount - 1), g.Pick(60f, 20f, 10f)),
        12 => g.Int(0, 2) is var slot && g.Bool()
            ? new Blink(slot, slot * 40 + g.Float(0, 14), g.Float(0, 10)) : new Blink(slot, g.Float(0, 200), g.Float(0, 120)),
        13 => new Wheel(g.Float(0, 200), g.Chance(0.5) ? g.Float(0, 8) : g.Float(0, 110), g.Pick(-20f, -7f, 7f, 20f)),
        14 or 15 => new Click(g.Float(0, 200), g.Float(0, 120)),
        16 => new Keys(g.Pick("tab", "a", "shift-tab", "b")),
        // Over the hover boxes of the first row of panes, or anywhere.
        _ => g.Bool() ? new MouseMove(g.Int(0, 3) * 40 + g.Float(0, 14), g.Float(0, 10)) : new MouseMove(g.Float(0, 200), g.Float(0, 120)),
    };

    // Every primitive in paint order, without its Order value or atlas tile placement.
    static List<string> Rows(Scene scene)
    {
        var rows = new List<(uint Order, string Row)>();
        foreach (var q in scene.Quads.AsSpan())
            rows.Add((q.Order, $"quad {q.Bounds} {q.ContentMask} {q.Background.Color0} {q.BorderColor} {q.CornerRadii} {q.BorderWidths} {q.BorderStyle}"));
        foreach (var m in scene.MonochromeSprites.AsSpan()) rows.Add((m.Order, $"glyph {m.Bounds} {m.ContentMask} {m.Color}"));
        foreach (var u in scene.Underlines.AsSpan()) rows.Add((u.Order, $"underline {u.Bounds} {u.Color}"));
        foreach (var sh in scene.Shadows.AsSpan()) rows.Add((sh.Order, $"shadow {sh.Bounds} {sh.Color}"));
        return rows.OrderBy(r => r.Order).Select(r => r.Row).ToList();
    }
}
