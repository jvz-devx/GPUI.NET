using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: between frames the window answers mouse moves from an index of the last frame's hitboxes and hover watches
// (Window.IndexMouseInput, UpdateRenderedMouseHitTest, UpdateHoverWatches) instead of hit testing the frame's hitbox list. The
// reference walks the boxes from the top down with the documented rules: every box under the mouse is hit, an Occlude box
// stops the walk, and the first BlockMouseExceptScroll box from the top ends the hovered ones (it stays hovered itself).
// After every mouse move each box's last OnHover report and its painted hover color must match the reference.
static class DifferentialHoverTests
{
    sealed record Box(float X, float Y, float W, float H, HitboxBehavior Behavior)
    {
        public Bounds Bounds => new(new Point(X, Y), new Size(W, H));
    }

    abstract record Op;
    sealed record Move(float X, float Y) : Op;
    sealed record SetBehavior(int Box, HitboxBehavior Behavior) : Op;

    sealed record Case(List<Box> Boxes, List<Op> Ops)
    {
        public override string ToString() => $"boxes [{string.Join(", ", Boxes)}] ops [{string.Join(", ", Ops)}]";
    }

    static readonly HitboxBehavior[] Behaviors = [HitboxBehavior.Normal, HitboxBehavior.BlockMouse, HitboxBehavior.BlockMouseExceptScroll];

    static Rgba Base(int i) => Rgba.FromRgb((uint)(0x102030 + i * 0x0a0000));
    static Rgba Lit(int i) => Rgba.FromRgb((uint)(0x30a0f0 - i * 0x000a00));

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("hover index: random overlapping boxes, behaviors and mouse moves report and paint the hover a top-down walk gives", () =>
            Prop.ForAll(g =>
            {
                var boxes = g.List(1, 7, g => new Box(g.Int(0, 80), g.Int(0, 60), g.Int(6, 60), g.Int(6, 50), g.Pick(Behaviors)));
                var ops = g.List(1, 30, g => g.Int(0, 5) switch
                {
                    0 => (Op)new SetBehavior(g.Int(0, boxes.Count - 1), g.Pick(Behaviors)),
                    // A corner or edge of a box, or anywhere in the window.
                    1 when boxes[g.Int(0, boxes.Count - 1)] is var b => new Move(b.X + g.Pick(0f, b.W / 2, b.W - 0.5f, b.W), b.Y + g.Pick(0f, b.H / 2, b.H - 0.5f, b.H)),
                    _ => new Move(g.Float(0, 140), g.Float(0, 110)),
                });
                return new Case(boxes, ops);
            }, x =>
            {
                var boxes = x.Boxes.ToList();
                var reported = new bool[boxes.Count];
                using var cx = TestAppContext.New(new Size(140, 110));
                var root = cx.New(() => new FnView((_, _, _) =>
                {
                    var div = Ui.Div().Size(140).Relative();
                    for (int i = 0; i < boxes.Count; i++)
                    {
                        int index = i;
                        var b = boxes[i];
                        var box = Ui.Div().Id($"box{i}").Absolute().Left(b.X).Top(b.Y).W(b.W).H(b.H).Bg(Base(i))
                            .Hover(s => s.Bg(Lit(index))).OnHover((hovered, _, _) => reported[index] = hovered);
                        div.Child(b.Behavior switch
                        {
                            HitboxBehavior.BlockMouse => box.Occlude(),
                            HitboxBehavior.BlockMouseExceptScroll => box.BlockMouseExceptScroll(),
                            _ => box,
                        });
                    }
                    return div;
                }));
                var window = cx.OpenWindow(() => new FnView((_, _, _) => root.ToAnyView())).Window;
                cx.SimulateMouseMove(new Point(139, 109));
                cx.RunUntilParked();
                for (int step = 0; step < x.Ops.Count; step++)
                {
                    var op = x.Ops[step];
                    switch (op)
                    {
                        case Move m:
                            cx.SimulateMouseMove(new Point(m.X, m.Y));
                            break;
                        case SetBehavior s:
                            boxes[s.Box] = boxes[s.Box] with { Behavior = s.Behavior };
                            cx.Update(root.Notify);
                            break;
                    }
                    cx.RunUntilParked();
                    var hovered = Hovered(boxes, window.MousePosition);
                    string where = $"step {step} ({op})";
                    if (op is Move)
                        for (int i = 0; i < boxes.Count; i++)
                            Assert.Equal(hovered[i], reported[i], $"{where}: OnHover of box {i}");
                    var quads = cx.Scene(window)!.Quads.AsSpan().ToArray();
                    Assert.Equal(boxes.Count, quads.Length, $"{where}: quads");
                    for (int i = 0; i < boxes.Count; i++)
                        Assert.Equal(hovered[i] ? Lit(i) : Base(i), quads[i].Background.Color0, $"{where}: color of box {i}");
                }
            }, cases: 300));
    });

    // Boxes paint in list order, so the walk starts at the last one.
    static bool[] Hovered(List<Box> boxes, Point mouse)
    {
        var hovered = new bool[boxes.Count];
        for (int i = boxes.Count - 1; i >= 0; i--)
        {
            if (!boxes[i].Bounds.Contains(mouse)) continue;
            hovered[i] = true;
            if (boxes[i].Behavior != HitboxBehavior.Normal) break;
        }
        return hovered;
    }
}
