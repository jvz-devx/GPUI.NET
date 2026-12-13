// Window.RequestAnimationPaint: a canvas that draws from App.Now asks for the next refresh as a paint-only frame. Only the views
// whose paint asked paint again; the others replay. Differential: a window with view reuse and one without draw the same scene
// on every frame, and the reused window renders and lays out nothing while the canvas animates.
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Testing.Assert;

namespace Gpx.Core.Tests;

static class AnimationPaintTests
{
    static readonly TimeSpan Refresh = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);

    sealed class Model { public int Value; }

    // Draws a bar whose left edge follows the clock and asks for the next refresh while Running is set.
    sealed class AnimPane : IRender<AnimPane>
    {
        public bool Running = true;
        public IIntoElement Render(Window window, Context<AnimPane> cx)
        {
            bool running = Running;
            return Ui.Div().W(120).H(20).Child(Ui.Canvas<bool>((_, _, _) => true, (b, _, w, app) =>
            {
                float x = app.Now.Ticks / Refresh.Ticks % 100;
                w.PaintQuad(new PaintQuad(new Bounds(b.Left + x, b.Top, 20, b.Height), default, Rgba.FromRgb(0x1f77b4), default, default));
                if (running) w.RequestAnimationPaint();
            }).Size(Length.Full));
        }
    }

    // Text and boxes that read a model while rendering; nothing here changes while the canvas animates.
    sealed class StaticPane(Entity<Model> model, int rows) : IRender<StaticPane>
    {
        public IIntoElement Render(Window window, Context<StaticPane> cx)
        {
            var pane = Ui.Div().FlexCol().Gap(2).Child($"value {model.Read(cx).Value}").Child(Ui.Div().W(60).H(10).Bg(Rgba.FromRgb(0x2ca02c)));
            if (rows > 0) pane.Child(Ui.Canvas<bool>((_, _, _) => true, (b, _, w, _) =>
            {
                for (int i = 0; i < rows; i++)
                {
                    string line = $"row {i}";
                    w.WithElementState<object, bool>(new GlobalElementId(new ElementId("row", i)), (state, _) => (true, state ?? new object()));
                    w.TextSystem.LayoutLine(line, 14, [new FontRun(line.Length, w.TextSystem.ResolveFont(new Font(Font.SystemUi)))]);
                    var p = new Point(b.Left + i % 30 * 5, b.Top + i / 30 * 4);
                    w.PaintQuad(new(new Bounds(p, new Size(4, 3)), default, Rgba.White, default, default));
                    w.PaintUnderline(p, 3, new UnderlineStyle(1), Rgba.Black);
                }
            }).W(160).H(40));
            return pane;
        }
    }

    sealed class Root(Entity<AnimPane> anim, Entity<StaticPane> still) : IRender<Root>
    {
        public IIntoElement Render(Window window, Context<Root> cx) => Ui.Div().Flex().FlexRow().Gap(4).Child(anim).Child(still);
    }

    sealed class Side : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly Window Window;
        public Entity<AnimPane> Anim = null!;
        public Entity<Model> Model = null!;

        // inspectFirst: an inspector watches the first frame and detaches itself, as the bench app's driver does.
        public Side(bool reuse, bool inspectFirst = false, int rows = 0)
        {
            Cx = TestAppContext.New(new Size(400, 100));
            Entity<AnimPane>? anim = null;
            Entity<Model>? model = null;
            Window = Cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = reuse;
                if (inspectFirst) window.Inspector = new FirstFrame();
                anim = app.New(() => new AnimPane());
                model = app.New(() => new Model());
                return app.New(() => new Root(anim, app.New(() => new StaticPane(model, rows))));
            }).Window;
            Anim = anim!;
            Model = model!;
            Cx.RunUntilParked();
        }

        public void Step() { Cx.AdvanceClock(Refresh); Cx.RunUntilParked(); }
        public string Scene() => string.Join("\n", Rows(Cx.Scene(Window)!));
        public void Dispose() => Cx.Dispose();
    }

    sealed class FirstFrame : IWindowInspector
    {
        public bool CaptureNodes => false;
        public void OnFrame(Window window, FrameReport report) => window.Inspector = null;
    }

    static List<string> Rows(Scene scene)
    {
        var rows = new List<(uint Order, string Row)>();
        foreach (var q in scene.Quads.AsSpan()) rows.Add((q.Order, $"quad {q.Bounds} {q.ContentMask} {q.Background.Color0}"));
        foreach (var m in scene.MonochromeSprites.AsSpan()) rows.Add((m.Order, $"glyph {m.Bounds} {m.ContentMask} {m.Color}"));
        return rows.OrderBy(r => r.Order).Select(r => r.Row).ToList();
    }

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("animation paint: a canvas animating with RequestAnimationPaint paints every refresh while its sibling view replays, as rendering every view does", () =>
        {
            using var reused = new Side(reuse: true);
            using var plain = new Side(reuse: false);
            var d = reused.Window.Diagnostics;
            var bars = new HashSet<string>();
            for (int step = 0; step < 12; step++)
            {
                long renders = d.RenderPasses, layouts = d.LayoutPasses, paintOnly = d.PaintOnlyFrames;
                int replays = reused.Window.ViewCache.ViewReuseReplays;
                if (step == 6)
                {
                    // A change the sibling read: both windows render it, then the canvas keeps going.
                    foreach (var s in new[] { reused, plain }) s.Cx.Update(app => s.Model.Update(app, (m, c) => { m.Value++; c.Notify(); }));
                }
                reused.Step();
                plain.Step();
                Equal(plain.Scene(), reused.Scene(), $"step {step}: scene");
                bars.Add(reused.Scene().Split('\n')[0]);
                if (step is > 1 and not 6 and not 7)
                {
                    Equal(renders, d.RenderPasses, $"step {step}: no view renders while the canvas animates");
                    Equal(layouts, d.LayoutPasses, $"step {step}: no layout while the canvas animates");
                    Equal(paintOnly + 1, d.PaintOnlyFrames, $"step {step}: one paint-only frame per refresh");
                    True(reused.Window.ViewCache.ViewReuseReplays > replays, $"step {step}: the sibling view replayed");
                }
            }
            True(bars.Count >= 10, "the bar moved on every frame: " + bars.Count);

            // Stopped: no more frames.
            foreach (var s in new[] { reused, plain }) s.Cx.Update(app => s.Anim.Update(app, (a, c) => { a.Running = false; c.Notify(); }));
            reused.Step();
            long frames = d.Frames;
            for (int i = 0; i < 4; i++) reused.Step();
            Equal(frames, d.Frames, "no frames once the canvas stops asking");
        });

        tests.Test("animation paint: after an inspector that watched the first frame detaches, the sibling view replays", () =>
        {
            using var reused = new Side(reuse: true, inspectFirst: true);
            using var plain = new Side(reuse: false);
            var d = reused.Window.Diagnostics;
            for (int step = 0; step < 8; step++)
            {
                long renders = d.RenderPasses;
                int replays = reused.Window.ViewCache.ViewReuseReplays;
                reused.Step();
                plain.Step();
                Equal(plain.Scene(), reused.Scene(), $"step {step}: scene");
                if (step < 3) continue;
                Equal(renders, d.RenderPasses, $"step {step}: no view renders while the canvas animates");
                True(reused.Window.ViewCache.ViewReuseReplays > replays, $"step {step}: the sibling view replayed");
            }
        });

        tests.Test("animation paint: a moving quad does constant scene and text work beside a growing view", () =>
        {
            foreach (int rows in new[] { 30, 240 })
            {
                using var side = new Side(true, rows: rows);
                var w = side.Window;
                for (int i = 0; i < 10; i++)
                {
                    side.Step();
                    w.Scene.Finish(); // headless presents a paint-order copy, not the renderer's sorted scene
                    if (i < 5) continue;
                    var scene = w.Scene;
                    True(scene.PrimitiveCount >= rows * 2);
                    Equal(0, w.StateTransfers, $"{rows} rows: unchanged state moved");
                    True(scene.Coalesced == 0 && scene.Patched == 1 && w.Replay.SceneReplays == 0 && w.TextSystem.LinesProcessed == 0,
                        $"{rows} rows: coalesced {scene.Coalesced}, patched {scene.Patched}, replayed {w.Replay.SceneReplays}, lines {w.TextSystem.LinesProcessed}");
                }
            }
        });

        tests.Test("animation paint: pure animated canvas skips unchanged root paint and preserves input, shape fallback and State<T>", () =>
        {
            using var reused = new InlineSide(reuse: true);
            using var plain = new InlineSide(reuse: false);
            var w = reused.Window;
            int hits = 0;
            for (int step = 0; step < 6; step++)
            {
                int beforeStatic = reused.Root.StaticPaints;
                int beforeHits = w.AnimPatchHits;
                reused.Step();
                plain.Step();
                Equal(plain.Scene(), reused.Scene(), $"warm step {step}: scene");
                if (step >= 3)
                {
                    Equal(beforeHits + 1, w.AnimPatchHits, $"step {step}: expected animation patch hit");
                    Equal(beforeStatic, reused.Root.StaticPaints, $"step {step}: root static canvas should not paint on fast path");
                    Equal(0, w.StateTransfers, $"step {step}: state transfers");
                    True(w.Scene.Coalesced == 0 && w.Scene.Patched == 1 && w.Replay.SceneReplays == 0 && w.TextSystem.LinesProcessed == 0,
                        $"step {step}: coalesced {w.Scene.Coalesced}, patched {w.Scene.Patched}, replayed {w.Replay.SceneReplays}, lines {w.TextSystem.LinesProcessed}");
                    hits++;
                }
            }
            True(hits >= 3, "expected at least 3 animation patch hits");

            // Click the static button while the fast path is armed: retained hitboxes and listeners must dispatch.
            foreach (var side in new[] { reused, plain })
            {
                side.Cx.SimulateClick(new Point(20, 10), window: side.Window);
                side.Step();
            }
            Equal(1, reused.Root.Clicks, "reused click dispatched");
            Equal(1, plain.Root.Clicks, "plain click dispatched");
            Equal(plain.Scene(), reused.Scene(), "after click: scene");

            // Re-arm fast path over 3 steps.
            for (int step = 0; step < 4; step++) { reused.Step(); plain.Step(); Equal(plain.Scene(), reused.Scene(), $"rearm {step}: scene"); }
            int hitsBeforeShape = w.AnimPatchHits;
            True(hitsBeforeShape > hits, "fast path should re-arm after click");

            // Shape change inside animated canvas without Notify must fall back immediately to Repaint.
            reused.Root.ExtraQuad = plain.Root.ExtraQuad = true;
            reused.Step();
            plain.Step();
            Equal(hitsBeforeShape, w.AnimPatchHits, "shape change must fall back rather than commit patch");
            Equal(plain.Scene(), reused.Scene(), "after shape change: scene");

            // Re-arm, then mutate State<T> read by the root view: must disarm and render the new label.
            reused.Root.ExtraQuad = plain.Root.ExtraQuad = false;
            for (int step = 0; step < 4; step++) { reused.Step(); plain.Step(); Equal(plain.Scene(), reused.Scene(), $"rearm2 {step}: scene"); }
            int hitsBeforeState = w.AnimPatchHits;
            True(hitsBeforeState > hitsBeforeShape, "fast path should re-arm after shape change");
            foreach (var side in new[] { reused, plain }) side.Cx.Update(_ => side.Root.Label.Value = 42);
            reused.Step();
            plain.Step();
            Equal(hitsBeforeState, w.AnimPatchHits, "State<T> write must disarm fast path");
            Equal(plain.Scene(), reused.Scene(), "after State<T> write: scene");

            // Re-arm, then verify a State<T> write during paint still throws on the fast path.
            for (int step = 0; step < 4; step++) { reused.Step(); plain.Step(); }
            int hitsBeforeIllegal = w.AnimPatchHits;
            True(hitsBeforeIllegal > hitsBeforeState, "fast path should re-arm before write-guard check");
            reused.Root.IllegalStateWrite = true;
            Throws<InvalidOperationException>(() => reused.Step());
        });

        tests.Test("animation paint: RequestAnimationPaint outside painting throws and names the fix", () =>
        {
            using var side = new Side(reuse: true);
            var e = Throws<InvalidOperationException>(() => side.Cx.Update(_ => side.Window.RequestAnimationPaint()));
            True(e.Message.Contains("RefreshPaint"), e.Message);
        });
    });

    sealed class InlineRoot(Entity<StaticPane> still) : IRender<InlineRoot>
    {
        public readonly State<int> Label = new(1);
        public int Clicks, StaticPaints;
        public bool ExtraQuad, IllegalStateWrite;

        public IIntoElement Render(Window window, Context<InlineRoot> cx)
        {
            return Ui.Div().Flex().FlexCol().Gap(4)
                .Child(Ui.Div().Id("btn").W(40).H(20).Bg(Rgba.FromRgb(0xcccccc))
                    .OnClick((_, _, app) => cx.Entity.Update(app, (self, c) => { self.Clicks++; c.Notify(); })))
                .Child($"label {Label.Value} clicks {Clicks}")
                .Child(Ui.Canvas<bool>((_, _, _) => true, (b, _, w, _) =>
                {
                    StaticPaints++;
                    w.PaintQuad(new PaintQuad(b, default, Rgba.FromRgb(0xeeeeee), default, default));
                }).W(20).H(10))
                .Child(Ui.Canvas<bool>((_, _, _) => true, (b, _, w, app) =>
                {
                    if (IllegalStateWrite) Label.Value = 99;
                    float x = app.Now.Ticks / Refresh.Ticks % 100;
                    w.PaintQuad(new PaintQuad(new Bounds(b.Left + x, b.Top, 20, b.Height), default, Rgba.FromRgb(0x1f77b4), default, default));
                    if (ExtraQuad)
                        w.PaintQuad(new PaintQuad(new Bounds(b.Left, b.Top, 10, b.Height), default, Rgba.FromRgb(0xd62728), default, default));
                    w.RequestAnimationPaint();
                }).W(120).H(16))
                .Child(still);
        }
    }

    sealed class InlineSide : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly Window Window;
        public readonly InlineRoot Root;

        public InlineSide(bool reuse)
        {
            Cx = TestAppContext.New(new Size(400, 140));
            InlineRoot? root = null;
            Window = Cx.OpenWindow((window, app) =>
            {
                window.ViewReuse = reuse;
                var model = app.New(() => new Model());
                var still = app.New(() => new StaticPane(model, rows: 30));
                return app.New(() => root = new InlineRoot(still));
            }).Window;
            Root = root!;
            Cx.RunUntilParked();
            Window.Scene.Finish();
        }

        public void Step()
        {
            Cx.AdvanceClock(Refresh);
            Cx.RunUntilParked();
            Window.Scene.Finish();
        }

        public string Scene() => string.Join("\n", Rows(Cx.Scene(Window)!));
        public void Dispose() => Cx.Dispose();
    }
}
