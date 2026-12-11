using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: cached views (AnyView.Cached) skip Render, layout, prepaint and paint on a hit and replay what they recorded. Two
// apps run the same views and operations; the first caches the panes and runs only the frames the operations schedule, the second
// renders the panes uncached and refreshes the whole window after every operation. Both scenes must be equal primitive for
// primitive in paint order.
static class DifferentialCachedViewTests
{
    sealed class Model { public int Value; }

    sealed class Pane(int index) : IRender<Pane>
    {
        public int Local, Reads = index % Models;   // the model this pane reads in Render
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

    sealed class Root : IRender<Root>
    {
        public List<Entity<Pane>> Panes = [];
        public int Shift, Tint, Hidden = -1;   // Hidden: the slot whose wrapper is invisible
        public int Faded = -1;                 // the slot whose wrapper paints at Fade opacity
        public float Fade = 1;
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

    const int Models = 3, PaneCount = 4;
    static readonly Rgba[] Palette = [Rgba.FromRgb(0x1f77b4), Rgba.FromRgb(0xff7f0e), Rgba.FromRgb(0x2ca02c), Rgba.FromRgb(0xd62728),
        Rgba.FromRgb(0x9467bd), Rgba.FromRgb(0x8c564b), Rgba.FromRgb(0xe377c2)];
    static Rgba Color(int i) => Palette[(i % Palette.Length + Palette.Length) % Palette.Length];

    sealed class Side : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly Window Window;
        public readonly Entity<Root> Root;
        public readonly Entity<Model>[] Models = new Entity<Model>[DifferentialCachedViewTests.Models];
        public readonly Entity<Pane>[] Panes = new Entity<Pane>[PaneCount + 1];
        public readonly int[] Ink = [0];

        public Side(bool cache)
        {
            Cx = TestAppContext.New(new Size(200, 120));
            Entity<Root>? root = null;
            var handle = Cx.OpenWindow((_, app) =>
            {
                for (int m = 0; m < Models.Length; m++) { int v = m; Models[m] = app.New(() => new Model { Value = v }); }
                for (int p = 0; p < Panes.Length; p++) { int i = p; Panes[p] = app.New(() => new Pane(i) { ModelsOf = Models, Cache = cache, Ink = Ink }); }
                // The last pane lives inside pane 0.
                Panes[0].Update(app, (pane, _) => pane.Inner = Panes[PaneCount]);
                return root = app.New(() => new Root { Panes = [.. Panes.Take(PaneCount)], Cache = cache });
            });
            Window = handle.Window;
            Root = root!;
            Cx.RunUntilParked();
        }

        public void Dispose() => Cx.Dispose();
    }

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("cached views: random model, pane, root, hover, hide, show and paint-only changes draw what uncached views refreshed every time draw", () =>
        {
            long replays = 0;
            Prop.ForAll(g => g.List(1, 25, NextOp), ops =>
            {
                using var cached = new Side(cache: true);
                using var plain = new Side(cache: false);
                // The hover boxes and canvases carry the hover and RefreshPaint checks; a layout that squeezes them to nothing would
                // pass without testing either.
                var quads = cached.Cx.Scene(cached.Window)!.Quads.AsSpan().ToArray();
                Assert.True(quads.Count(q => q.Bounds.Size == new Size(12, 8)) == PaneCount + 1 && quads.Any(q => q.Bounds.Size == new Size(6, 4)),
                    "every hover box and a canvas paint");
                for (int step = 0; step < ops.Count; step++)
                {
                    foreach (var side in new[] { cached, plain }) ops[step].Apply(side);
                    cached.Cx.RunUntilParked();
                    plain.Cx.Update(_ => plain.Window.Refresh());
                    plain.Cx.RunUntilParked();
                    var want = Rows(plain.Cx.Scene(plain.Window)!);
                    var got = Rows(cached.Cx.Scene(cached.Window)!);
                    int at = 0;
                    while (at < want.Count && at < got.Count && want[at] == got[at]) at++;
                    if (at < want.Count || at < got.Count)
                        Assert.Fail($"step {step} ({ops[step]}): cached scene differs at primitive {at} of {want.Count}/{got.Count}: " +
                            $"want {(at < want.Count ? want[at] : "nothing")}, got {(at < got.Count ? got[at] : "nothing")}");
                }
                replays += cached.Window.CachedViewReplays;
            }, cases: 120);
            Assert.True(replays > 0, "the cached side replays");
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

    sealed record RootChange(int Shift, int Tint) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Shift = Shift; r.Tint = Tint; c.Notify(); }));
    }

    sealed record MouseMove(float X, float Y) : Op
    {
        public override void Apply(Side s) { s.Cx.SimulateMouseMove(new Point(X, Y), window: s.Window); }
    }

    // Changes what the canvases paint and asks for a paint-only frame, the documented way to repaint state no entity holds.
    sealed record PaintOnly(int Ink) : Op
    {
        public override void Apply(Side s) { s.Ink[0] = Ink; s.Cx.Update(_ => s.Window.RefreshPaint()); }
    }

    // Hides a slot of the first row (or none) with Visibility.Hidden: its cached pane keeps its state but paints nothing.
    // Paints a slot's wrapper (and so the cached pane in it) at another opacity: a cached pane recorded at one opacity must not
    // replay at another.
    sealed record Fade(int Slot, float Opacity) : Op
    {
        public override void Apply(Side s) =>
            s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Faded = Slot; r.Fade = Opacity; c.Notify(); }));
    }

    sealed record Hide(int Slot) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Hidden = Slot; c.Notify(); }));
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

    // Every primitive in paint order, without its Order value or atlas tile placement.
    static List<string> Rows(Scene scene)
    {
        var rows = new List<(uint Order, string Row)>();
        foreach (var q in scene.Quads.AsSpan()) rows.Add((q.Order, $"quad {q.Bounds} {q.ContentMask} {q.Background.Color0} {q.BorderColor}"));
        foreach (var m in scene.MonochromeSprites.AsSpan()) rows.Add((m.Order, $"glyph {m.Bounds} {m.ContentMask} {m.Color}"));
        foreach (var u in scene.Underlines.AsSpan()) rows.Add((u.Order, $"underline {u.Bounds} {u.Color}"));
        foreach (var sh in scene.Shadows.AsSpan()) rows.Add((sh.Order, $"shadow {sh.Bounds} {sh.Color}"));
        return rows.OrderBy(r => r.Order).Select(r => r.Row).ToList();
    }
}
