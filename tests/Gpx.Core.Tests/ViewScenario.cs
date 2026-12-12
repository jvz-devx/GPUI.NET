namespace Gpx.Core.Tests;

// The two differential suites build different views. Their edits, scheduling and scene oracle
// must stay the same: only the reference side gets a forced refresh after each operation.
abstract class PaneState(int reads)
{
    public int Local, Reads = reads;
}

abstract class RootState
{
    public int Shift, Tint, Hidden = -1, Faded = -1;
    public float Fade = 1;
}

abstract class ViewScenario<TPane, TRoot> where TPane : PaneState where TRoot : RootState, IRender<TRoot>
{
    protected const int PaneCount = 4;
    internal sealed class Model { public int Value; }
    static readonly Rgba[] Palette = [Rgba.FromRgb(0x1f77b4), Rgba.FromRgb(0xff7f0e), Rgba.FromRgb(0x2ca02c), Rgba.FromRgb(0xd62728),
        Rgba.FromRgb(0x9467bd), Rgba.FromRgb(0x8c564b), Rgba.FromRgb(0xe377c2)];
    protected static Rgba Color(int i) => Palette[(i % Palette.Length + Palette.Length) % Palette.Length];

    protected sealed class Side : IDisposable
    {
        public readonly TestAppContext Cx = TestAppContext.New(new Size(200, 120));
        public readonly Window Window;
        public readonly Entity<TRoot> Root;
        public readonly Entity<Model>[] Models;
        public readonly Entity<TPane>[] Panes = new Entity<TPane>[PaneCount + 1];
        public readonly int[] Ink = [0];
        public readonly List<string> Log = [];

        public Side(int models, Func<Side, Window, App, Entity<TRoot>> build)
        {
            Models = new Entity<Model>[models];
            var handle = Cx.OpenWindow<TRoot>((window, app) =>
            {
                for (int i = 0; i < Models.Length; i++)
                {
                    int value = i;
                    Models[i] = app.New(() => new Model { Value = value });
                }
                return build(this, window, app);
            });
            Window = handle.Window;
            Root = handle.RootView;
            Cx.RunUntilParked();
        }

        public void Dispose() => Cx.Dispose();
    }

    protected static void Step(int step, Op op, Side actual, Side plain)
    {
        op.Apply(actual);
        op.Apply(plain);
        actual.Cx.RunUntilParked();
        plain.Cx.UpdateAndDrain(_ => plain.Window.Refresh());
        CheckScene(step, op, actual, plain);
    }

    protected static void CheckScene(int step, Op? op, Side actual, Side plain)
    {
        var want = Rows(plain.Cx.Scene(plain.Window)!);
        var got = Rows(actual.Cx.Scene(actual.Window)!);
        int at = 0;
        while (at < want.Count && at < got.Count && want[at] == got[at]) at++;
        if (at < want.Count || at < got.Count)
            Assert.Fail($"step {step} ({op}): scene differs at primitive {at} of {want.Count}/{got.Count}: " +
                $"want {(at < want.Count ? want[at] : "nothing")}, got {(at < got.Count ? got[at] : "nothing")}");
    }

    protected abstract record Op { public abstract void Apply(Side s); }

    protected sealed record SetModel(int Model, int Value) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Models[Model].Update(app, (m, c) => { m.Value = Value; c.Notify(); }));
    }

    protected sealed record SetLocal(int Pane, int Value) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Panes[Pane].Update(app, (p, c) => { p.Local = Value; c.Notify(); }));
    }

    protected sealed record ReadOther(int Pane, int Model) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Panes[Pane].Update(app, (p, c) => { p.Reads = Model; c.Notify(); }));
    }

    protected sealed record NotifyOnly(int Pane) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Panes[Pane].Notify(app));
    }

    protected sealed record RootChange(int Shift, int Tint) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Shift = Shift; r.Tint = Tint; c.Notify(); }));
    }

    protected sealed record MouseMove(float X, float Y) : Op
    {
        public override void Apply(Side s) { s.Cx.SimulateMouseMove(new Point(X, Y), window: s.Window); }
    }

    // Changes what the canvases paint and asks for a paint-only frame, the documented way to repaint state no entity holds.
    protected sealed record PaintOnly(int Ink) : Op
    {
        public override void Apply(Side s) { s.Ink[0] = Ink; s.Cx.Update(_ => s.Window.RefreshPaint()); }
    }

    // Paints a slot's wrapper (and so the cached pane in it) at another opacity: a cached pane recorded at one opacity must not
    // replay at another.
    protected sealed record Fade(int Slot, float Opacity) : Op
    {
        public override void Apply(Side s) =>
            s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Faded = Slot; r.Fade = Opacity; c.Notify(); }));
    }

    protected sealed record Hide(int Slot) : Op
    {
        public override void Apply(Side s) => s.Cx.Update(app => s.Root.Update(app, (r, c) => { r.Hidden = Slot; c.Notify(); }));
    }

    // Hides a slot, moves the mouse while it is hidden and shows it again: the shown pane must paint the hover state of the new
    // mouse position, not the one it last painted.
    protected sealed record Blink(int Slot, float X, float Y) : Op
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

    // Every primitive in paint order, without its Order value or atlas tile placement.
    protected static List<string> Rows(Scene scene)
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
