namespace Gpx.Core.Tests;

// Differential: cached views (AnyView.Cached) skip Render, layout, prepaint and paint on a hit and replay what they recorded. Two
// apps run the same views and operations; the first caches the panes and runs only the frames the operations schedule, the second
// renders the panes uncached and refreshes the whole window after every operation. Both scenes must be equal primitive for
// primitive in paint order.
sealed class DifferentialCachedViewTests : ViewScenario<DifferentialCachedViewTests.Pane, DifferentialCachedViewTests.Root>
{

    internal sealed class Pane(int index) : PaneState(index % Models), IRender<Pane>
    {
        public Entity<Model>[] ModelsOf = [];
        public Entity<Pane>? Inner;                  // a pane nested in this one
        public bool Cache;
        public int[] Ink = [0];                      // paint-time state outside any entity, read by the odd panes' canvas

        public IIntoElement Render(Window window, Context<Pane> cx)
        {
            int value = ModelsOf[Reads].Read(cx).Value;
            var box = Ui.Div().Id($"pane{index}").W(40 + Local % 3 * 7).H(24).FlexCol().Bg(Color(value + Local))
                .Child(Ui.Div().Id($"hot{index}").W(12).H(8).FlexShrink0().Bg(Color(index)).Hover(s => s.Bg(Color(index + 5))))
                .Child($"{index}:{value}/{Local}");
            if (index % 2 == 1)
            {
                var ink = Ink;
                box.Child(Ui.Canvas(static (_, _, _) => 0, (bounds, _, w, _) => w.PaintQuad(Ui.Fill(bounds, Color(ink[0])))).W(6).H(4).FlexShrink0());
            }
            if (Inner is { } inner)
                box.Child(Cache ? inner.ToAnyView().Cached(s => s.W(30).H(12)) : Ui.Div().W(30).H(12).Child(inner.ToAnyView()));
            return box;
        }
    }

    internal sealed class Root : RootState, IRender<Root>
    {
        public List<Entity<Pane>> Panes = [];
        public bool Cache;

        public IIntoElement Render(Window window, Context<Root> cx)
        {
            var root = Ui.Div().Size(200).FlexRow().FlexWrap().Bg(Color(Tint));
            for (int i = 0; i < Panes.Count; i++)
            {
                var view = Panes[(i + Shift) % Panes.Count].ToAnyView();
                // The uncached pane sits in a div with the style the cached one lays its outer box out with.
                var slot = Ui.Div().W(60).H(44).Child(Cache ? view.Cached(s => s.W(60).H(44)) : Ui.Div().W(60).H(44).Child(view));
                if (i == Faded) slot.Opacity(Fade);
                root.Child(i == Hidden ? slot.Invisible() : slot);
            }
            return root;
        }
    }

    const int Models = 3;
    static Side OpenSide(bool cache) => new(Models, (side, _, app) =>
    {
        for (int p = 0; p < side.Panes.Length; p++)
        {
            int index = p;
            side.Panes[p] = app.New(() => new Pane(index) { ModelsOf = side.Models, Cache = cache, Ink = side.Ink });
        }
        side.Panes[0].Update(app, (pane, _) => pane.Inner = side.Panes[PaneCount]);
        return app.New(() => new Root { Panes = [.. side.Panes.Take(PaneCount)], Cache = cache });
    });

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("cached views: random model, pane, root, hover, hide, show and paint-only changes draw what uncached views refreshed every time draw", () =>
        {
            long replays = 0;
            Prop.ForAll(g => g.List(1, 25, NextOp), ops =>
            {
                using var cached = OpenSide(cache: true);
                using var plain = OpenSide(cache: false);
                // The hover boxes and canvases carry the hover and RefreshPaint checks; a layout that squeezes them to nothing would
                // pass without testing either.
                var quads = cached.Cx.Scene(cached.Window)!.Quads.AsSpan().ToArray();
                Assert.True(quads.Count(q => q.Bounds.Size == new Size(12, 8)) == PaneCount + 1 && quads.Any(q => q.Bounds.Size == new Size(6, 4)),
                    "every hover box and a canvas paint");
                CheckScene(-1, null, cached, plain);
                for (int step = 0; step < ops.Count; step++)
                    Step(step, ops[step], cached, plain);
                replays += cached.Window.CachedViewReplays;
            }, cases: 120);
            Assert.True(replays > 0, "the cached side replays");
        });
    });

    static Op NextOp(Gen g) => g.Int(0, 15) switch
    {
        < 3 => new SetModel(g.Int(0, Models - 1), g.Int(0, 6)),
        < 5 => new SetLocal(g.Int(0, PaneCount), g.Int(0, 6)),
        5 => new ReadOther(g.Int(0, PaneCount), g.Int(0, Models - 1)),
        6 => new NotifyOnly(g.Int(0, PaneCount)),
        7 => new RootChange(g.Int(0, PaneCount - 1), g.Int(0, 3)),
        8 => new PaintOnly(g.Int(0, 6)),
        9 => g.Chance(0.5) ? new Hide(g.Int(-1, 2)) : new Fade(g.Int(-1, PaneCount - 1), g.Pick(1f, 0.5f, 0.25f)),
        10 or 11 => g.Int(0, 2) is var slot && g.Bool()
            ? new Blink(slot, slot * 60 + g.Float(0, 14), g.Float(0, 10)) : new Blink(slot, g.Float(0, 200), g.Float(0, 120)),
        // Over the hover boxes of the first row of panes, or anywhere.
        _ => g.Bool() ? new MouseMove(g.Int(0, 2) * 60 + g.Float(0, 14), g.Float(0, 10)) : new MouseMove(g.Float(0, 200), g.Float(0, 120)),
    };
}
