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
    sealed class StaticPane(Entity<Model> model) : IRender<StaticPane>
    {
        public IIntoElement Render(Window window, Context<StaticPane> cx) =>
            Ui.Div().FlexCol().Gap(2).Child($"value {model.Read(cx).Value}").Child(Ui.Div().W(60).H(10).Bg(Rgba.FromRgb(0x2ca02c)));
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
        public Side(bool reuse, bool inspectFirst = false)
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
                return app.New(() => new Root(anim, app.New(() => new StaticPane(model))));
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

        tests.Test("animation paint: RequestAnimationPaint outside painting throws and names the fix", () =>
        {
            using var side = new Side(reuse: true);
            var e = Throws<InvalidOperationException>(() => side.Cx.Update(_ => side.Window.RequestAnimationPaint()));
            True(e.Message.Contains("RefreshPaint"), e.Message);
        });
    });
}
