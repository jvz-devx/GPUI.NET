using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: several hover watches can watch one hitbox (a group's own hover style and every member's group-hover style
// watch the group's hitbox). Between frames Window.UpdateHoverWatches walks every watch of a hitbox through a linked list built
// by IndexMouseInput, and stores each member's group-hover state, which layout reads (the group stack only exists in paint).
// The reference is the rule itself: a member is group-hovered exactly while the mouse is over the group. After every mouse move
// or re-render each member's width (a layout-affecting group-hover style) and color must follow that rule, whichever watch
// of the hitbox comes first.
static class DifferentialHoverWatchTests
{
    sealed record Member(bool Wide, bool Lit);

    abstract record Op;
    sealed record Move(float X, float Y) : Op;
    sealed record Rerender : Op;

    sealed record Case(bool GroupHover, List<Member> Members, List<Op> Ops)
    {
        public override string ToString() =>
            $"group hover {GroupHover}, members [{string.Join(", ", Members)}], ops [{string.Join(", ", Ops)}]";
    }

    static readonly Bounds Group = new(new Point(10, 10), new Size(100, 40));
    const float Narrow = 10, Wide = 20;
    static readonly Rgba GroupBase = Rgba.FromRgb(0x203040), GroupLit = Rgba.FromRgb(0x405060);
    static Rgba Base(int i) => Rgba.FromRgb((uint)(0x102030 + i * 0x0a0000));
    static Rgba Lit(int i) => Rgba.FromRgb((uint)(0x30a0f0 - i * 0x000a00));

    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("hover watches: every watch of one group hitbox follows the mouse, in layout and in paint", () =>
            Prop.ForAll(g =>
            {
                var members = g.List(1, 4, g => new Member(g.Bool(), g.Bool()));
                var ops = g.List(1, 16, g => g.Int(0, 5) switch
                {
                    0 => (Op)new Rerender(),
                    1 or 2 => new Move(g.Float(Group.Origin.X + 1, Group.Origin.X + Group.Size.Width - 1), g.Float(Group.Origin.Y + 1, Group.Origin.Y + Group.Size.Height - 1)),
                    _ => new Move(g.Float(0, 139), g.Float(0, 59)),
                });
                return new Case(g.Bool(), members, ops);
            }, x =>
            {
                using var cx = TestAppContext.New(new Size(140, 60));
                var root = cx.New(() => new FnView((_, _, _) =>
                {
                    var group = Ui.Div().Id("group").Group("g").Absolute().Left(Group.Origin.X).Top(Group.Origin.Y)
                        .W(Group.Size.Width).H(Group.Size.Height).FlexRow().Bg(GroupBase);
                    if (x.GroupHover) group = group.Hover(s => s.Bg(GroupLit));
                    for (int i = 0; i < x.Members.Count; i++)
                    {
                        int index = i;
                        var m = x.Members[i];
                        var member = Ui.Div().Id($"member{i}").W(Narrow).H(20).FlexNone().Bg(Base(i));
                        if (m.Wide && m.Lit) member = member.GroupHover("g", s => s.W(Wide).Bg(Lit(index)));
                        else if (m.Wide) member = member.GroupHover("g", s => s.W(Wide));
                        else if (m.Lit) member = member.GroupHover("g", s => s.Bg(Lit(index)));
                        group.Child(member);
                    }
                    return Ui.Div().Size(140).Relative().Child(group);
                }));
                var window = cx.OpenWindow(() => new FnView((_, _, _) => root.ToAnyView())).Window;
                cx.SimulateMouseMove(new Point(139, 59));
                cx.RunUntilParked();
                for (int step = 0; step < x.Ops.Count; step++)
                {
                    var op = x.Ops[step];
                    if (op is Move m) cx.SimulateMouseMove(new Point(m.X, m.Y));
                    else cx.Update(root.Notify);
                    cx.RunUntilParked();
                    bool hovered = Group.Contains(window.MousePosition);
                    string where = $"step {step} ({op}), mouse {window.MousePosition}, group hovered {hovered}";
                    var quads = cx.Scene(window)!.Quads.AsSpan().ToArray();
                    Assert.Equal(1 + x.Members.Count, quads.Length, $"{where}: quads");
                    Assert.Equal(hovered && x.GroupHover ? GroupLit : GroupBase, quads[0].Background.Color0, $"{where}: group color");
                    for (int i = 0; i < x.Members.Count; i++)
                    {
                        var member = x.Members[i];
                        var quad = quads[1 + i];
                        Assert.Equal(hovered && member.Wide ? Wide : Narrow, quad.Bounds.Size.Width, $"{where}: width of member {i}");
                        Assert.Equal(hovered && member.Lit ? Lit(i) : Base(i), quad.Background.Color0, $"{where}: color of member {i}");
                    }
                }
            }, cases: 200));
    });
}
