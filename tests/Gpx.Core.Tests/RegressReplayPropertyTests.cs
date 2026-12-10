using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>Stateful property tests for cached-view replay. Each case runs a random sequence of operations on a small tree of
/// cached views in two windows: one replays cached views, the other has replay off and is refreshed in full after every
/// step. After each step both must show the same pixels, scene primitives, hitboxes, input registrations and delivered clicks.
/// Every property weights its operations toward the sequence one fix needs and names that fix.</summary>
static class RegressReplayPropertyTests
{
    static readonly Rgba[] Palette =
    [
        Rgba.FromRgb(0x336699), Rgba.FromRgb(0x993366), Rgba.FromRgb(0x669933), Rgba.FromRgb(0x996633),
        Rgba.FromRgb(0x339999), Rgba.FromRgb(0x999933), Rgba.FromRgb(0x663399), Rgba.FromRgb(0xcc6633),
    ];
    static readonly Rgba Hot = Rgba.FromRgb(0xf07518), Pressed = Rgba.FromRgb(0x12aa48), HoverColor = Rgba.FromRgb(0xffcc00);
    static Rgba Color(int index) => Palette[((index % Palette.Length) + Palette.Length) % Palette.Length];

    enum Kind
    {
        Move, Press, Click, NotifyRoot, NotifyParent, NotifyChild, NotifyLeaf, NotifyOther, Model, Hide, ToggleGroup, ToggleChild,
        Resize, RefreshPaint, Collect, AllowDrop, Scroll, Wheel,
    }

    readonly record struct Op(Kind Kind, int A, float F)
    {
        public override string ToString() => Kind switch
        {
            Kind.Move or Kind.Click => F == 0 ? $"{Kind}({A})" : $"{Kind}({MouseX[A]},{F})",
            Kind.NotifyChild => $"{Kind}({A})",
            Kind.Resize => $"{Kind}({A},{F})",
            Kind.Scroll or Kind.Wheel => $"{Kind}({F})",
            _ => Kind.ToString(),
        };
    }

    // The tree's fixed shape for one case.
    readonly record struct Shape(bool ParentGroupHover, bool ParentGroupActive, bool ParentOwnsGroup, bool ChildGroupHover,
        bool ChildCached, bool LeafTwice, bool OuterGroup)
    {
        public override string ToString() =>
            $"pHover={ParentGroupHover} pActive={ParentGroupActive} pOwns={ParentOwnsGroup} cHover={ChildGroupHover} cCached={ChildCached} leaf2={LeafTwice} outer={OuterGroup}";
    }

    sealed class Model { public int Color; }

    //  root (200x140): [outer group div (130x100): parent P (100x100, cached) | black sibling 30x100] over a drag source (60x30),
    //  beside [other view U (60x60, cached) over quiet view Q (60x40, cached)].
    //  P: a hover row (1rem high, click listener) and the child C (80x50, cached or inline); C: a hover box (2rem x 1rem) and the
    //  inline leaf L (20x10); U: a canvas painting untracked state and a model read in paint, a hover box and optionally L again;
    //  Q: divs and text only (it replays on RefreshPaint frames), a drop target whose CanDrop reads untracked state.
    static readonly Point[] Points =
    [
        new(195, 135), new(115, 50), new(50, 8), new(90, 80), new(10, 20), new(60, 50), new(150, 50), new(150, 10), new(150, 70),
        new(150, 90), new(30, 115),
    ];

    sealed class Arm : IDisposable
    {
        public required TestAppContext Cx;
        public required bool Replay;
        public Window Window = null!;
        public Entity<FnView> Root = null!, Parent = null!, Child = null!, Leaf = null!, Other = null!, Quiet = null!;
        public Entity<Model> Source = null!;
        public List<Entity<FnView>> Rows = [];
        public readonly ScrollHandle Scroll = new();
        public readonly List<string> Clicks = [];
        public bool Hidden, ChildMounted = true, OuterGroup, Pressed, AllowDrop = true;
        public int CanvasColor;
        public Point Mouse = new(195, 135);
        public void Dispose() => Cx.Dispose();
    }

    static IIntoElement Embed(Entity<FnView> view, float width, float height) =>
        view.ToAnyView().Cached(style => style.W(width).H(height).FlexNone());

    static Arm Open(Shape shape, float scale, bool replay)
    {
        var arm = new Arm { Cx = TestAppContext.New(new Size(200, 140), scale), Replay = replay, OuterGroup = shape.OuterGroup };
        var cx = arm.Cx;
        arm.Source = cx.New(() => new Model());
        arm.Leaf = cx.New(() => new FnView((view, _, _) => Ui.Div().W(20).H(10).FlexNone().Bg(Color(view.Value + 2))));
        arm.Child = cx.New(() => new FnView((view, _, app) =>
        {
            var div = Ui.Div().W(80).H(50).FlexNone().FlexCol().Bg(Color(view.Value + arm.Source.Read(app).Color))
                .Child(Ui.Div().Id("child-hover").W(Length.Rems(2)).H(Length.Rems(1)).FlexNone().Bg(Color(view.Value + 5)).Hover(s => s.Bg(HoverColor)))
                .Child(arm.Leaf.ToAnyView());
            return shape.ChildGroupHover ? div.GroupHover("g", s => s.Opacity(0.5f)) : div;
        }));
        arm.Parent = cx.New(() => new FnView((view, _, _) =>
        {
            var body = Ui.Div().Id("p").W(100).H(100).FlexNone().FlexCol().Bg(Color(view.Value + 1))
                .Child(Ui.Div().Id("row").W(80).H(Length.Rems(1)).FlexNone().Bg(Color(view.Value + 3)).Hover(s => s.Bg(HoverColor))
                    .OnClick((_, _, _) => arm.Clicks.Add("row")));
            if (shape.ParentGroupHover) body = body.GroupHover("g", s => s.Bg(Hot));
            if (shape.ParentGroupActive) body = body.GroupActive("g", s => s.Bg(Pressed));
            if (arm.ChildMounted)
            {
                var child = shape.ChildCached ? Embed(arm.Child, 80, 50) : Ui.Div().W(80).H(50).FlexNone().Child(arm.Child.ToAnyView());
                body = body.Child(shape.ParentOwnsGroup ? Ui.Div().Id("own").Group("g").W(80).H(50).FlexNone().Child(child) : child);
            }
            return body;
        }));
        arm.Other = cx.New(() => new FnView((view, _, _) => Ui.Div().W(60).H(60).FlexNone().FlexCol()
            .Child(Ui.Canvas(static (_, _, _) => true, (bounds, _, window, app) =>
                window.PaintQuad(Ui.Fill(bounds, Color(arm.CanvasColor + 3 * arm.Source.Read(app).Color)))).W(60).H(20))
            .Child(Ui.Div().Id("other-hover").W(40).H(20).FlexNone().Bg(Color(view.Value + 4)).Hover(s => s.Bg(HoverColor)))
            .Child(shape.LeafTwice ? arm.Leaf.ToAnyView() : Ui.Div())));
        arm.Quiet = cx.New(() => new FnView((view, _, _) => Ui.Div().Id("quiet").W(60).H(40).FlexNone().FlexRow().Bg(Color(view.Value + 7))
            .DragOver<string>(s => s.Bg(Hot)).CanDrop((_, _, _) => arm.AllowDrop).OnDrop<string>((_, _, _) => arm.Clicks.Add("drop"))
            .Child(Ui.Div().W(20).H(20).FlexNone().Bg(Color(view.Value + 1))).Child("q")));
        var handle = cx.OpenWindow(() => new FnView((view, _, _) =>
        {
            var wrap = Ui.Div().W(100).H(100).FlexNone().Child(Embed(arm.Parent, 100, 100));
            if (arm.Hidden) wrap = wrap.Invisible();
            var outer = Ui.Div().Id("outer").W(130).H(100).FlexNone().FlexRow().Bg(Color(view.Value + 6))
                .Child(wrap).Child(Ui.Div().W(30).H(100).FlexNone().Bg(Rgba.Black));
            if (arm.OuterGroup) outer = outer.Group("g");
            var source = Ui.Div().Id("source").W(60).H(30).FlexNone().Bg(Color(view.Value + 2))
                .OnDrag("payload", (_, _, _, app) => app.New(() => new FnView((_, _, _) => Ui.Empty())));
            return Ui.Div().SizeFull().Bg(Rgba.White).FlexRow()
                .Child(Ui.Div().W(130).H(140).FlexNone().FlexCol().Child(outer).Child(source))
                .Child(Ui.Div().W(60).H(140).FlexNone().FlexCol().Child(Embed(arm.Other, 60, 60)).Child(Embed(arm.Quiet, 60, 40)));
        }));
        arm.Window = handle.Window;
        arm.Root = handle.RootView;
        arm.Window.CachedViewReplay = replay;
        cx.SimulateMouseMove(arm.Mouse);
        cx.RunUntilParked();
        return arm;
    }

    static void Bump(Arm arm, Entity<FnView> view) => arm.Cx.Update(app => view.Update(app, (v, c) => { v.Value++; c.Notify(); }));

    static void Apply(Arm arm, Op op)
    {
        var cx = arm.Cx;
        switch (op.Kind)
        {
            case Kind.Move:
                arm.Mouse = Points[op.A];
                cx.SimulateMouseMove(arm.Mouse, arm.Pressed ? MouseButton.Left : null);
                break;
            case Kind.Press:
                if (arm.Pressed) cx.SimulateMouseUp(arm.Mouse);
                else cx.SimulateMouseDown(arm.Mouse);
                arm.Pressed = !arm.Pressed;
                break;
            case Kind.Click:
                if (arm.Pressed) { cx.SimulateMouseUp(arm.Mouse); arm.Pressed = false; }
                arm.Mouse = Points[op.A];
                cx.SimulateClick(arm.Mouse);
                break;
            case Kind.NotifyRoot: Bump(arm, arm.Root); break;
            case Kind.NotifyParent: Bump(arm, arm.Parent); break;
            case Kind.NotifyChild: Bump(arm, arm.Child); break;
            case Kind.NotifyLeaf: Bump(arm, arm.Leaf); break;
            case Kind.NotifyOther: Bump(arm, arm.Other); break;
            case Kind.Model: arm.Source.Update(cx.App, (model, app) => { model.Color++; app.Notify(); }); break;
            case Kind.Hide: arm.Hidden = !arm.Hidden; Bump(arm, arm.Root); break;
            case Kind.ToggleGroup: arm.OuterGroup = !arm.OuterGroup; Bump(arm, arm.Root); break;
            case Kind.ToggleChild: arm.ChildMounted = !arm.ChildMounted; Bump(arm, arm.Parent); break;
            case Kind.AllowDrop:
                arm.AllowDrop = !arm.AllowDrop;   // untracked: only a repaint shows it
                arm.Window.RefreshPaint();
                break;
            case Kind.Resize:
                cx.PlatformWindow(arm.Window).SimulateResize(op.A == 0 ? new Size(200, 140) : new Size(220, 150), op.F);
                break;
            case Kind.RefreshPaint:
                arm.CanvasColor++;   // untracked: only a repaint shows it
                arm.Window.RefreshPaint();
                break;
            case Kind.Collect:
                arm.Window.CollectInputNodes = !arm.Window.CollectInputNodes;
                arm.Window.RefreshPaint();
                break;
        }
        if (!arm.Replay) arm.Window.Refresh();
        cx.RunUntilParked();
    }

    static void Same(Arm on, Arm off, string label)
    {
        Assert.True(on.Cx.Capture(on.Window)!.Pixels.AsSpan().SequenceEqual(off.Cx.Capture(off.Window)!.Pixels), $"{label}: pixels differ");
        Assert.Equal(ScrollReplayTests.SceneText(off.Cx.Scene(off.Window)!), ScrollReplayTests.SceneText(on.Cx.Scene(on.Window)!), $"{label}: scene");
        Assert.Equal(ScrollReplayTests.InputText(off.Window), ScrollReplayTests.InputText(on.Window), $"{label}: input");
        Assert.Equal(string.Join(",", off.Clicks), string.Join(",", on.Clicks), $"{label}: clicks");
    }

    // Runs ops in a replaying window and a fully refreshed one and compares after every step. Returns the replays it saw.
    static int Run(Shape shape, float scale, List<Op> ops)
    {
        using var on = Open(shape, scale, replay: true);
        using var off = Open(shape, scale, replay: false);
        Same(on, off, "first frame");
        int replays = on.Window.CachedViewReplays;
        for (int i = 0; i < ops.Count; i++)
        {
            Apply(on, ops[i]);
            Apply(off, ops[i]);
            Same(on, off, $"step {i + 1} {ops[i]}");
        }
        return on.Window.CachedViewReplays - replays;
    }

    static Op Pick(Gen g, (Kind Kind, int Weight)[] weights, int[]? points = null)
    {
        int total = weights.Sum(w => w.Weight), roll = g.Int(0, total - 1);
        var kind = weights[^1].Kind;
        foreach (var (k, w) in weights)
        {
            if (roll < w) { kind = k; break; }
            roll -= w;
        }
        return kind switch
        {
            Kind.Move or Kind.Click => new(kind, points is null ? g.Int(0, Points.Length - 1) : g.Pick(points), 0),
            Kind.Resize => new(kind, g.Int(0, 1), g.Pick(1f, 1.5f, 2f)),
            _ => new(kind, 0, 0),
        };
    }

    static Shape RandomShape(Gen g) => new(g.Bool(), g.Chance(0.3), g.Chance(0.3), g.Bool(), g.Chance(0.75), g.Bool(), g.Chance(0.75));

    sealed record Case(Shape Shape, float Scale, List<Op> Ops)
    {
        public override string ToString() => $"{Shape} scale={Scale} ops=[{string.Join(", ", Ops)}]";
    }

    static void Check(Func<Gen, (Shape Shape, float Scale, List<Op> Ops)> generate, int cases)
    {
        int replays = 0;
        Prop.ForAll(g => { var (shape, scale, ops) = generate(g); return new Case(shape, scale, ops); },
            c => replays += Run(c.Shape, c.Scale, c.Ops), cases);
        Assert.True(replays > 0, "no cached view ever replayed: the property does not reach the replay path");
    }

    // ---- scroll moves: a scrolling column of cached rows (Window.ReplayPrepaint/ReplayPaint with a delta) ----

    // Row kinds: 0 and 4 divs only (movable), 1 with text, 2 with a click listener, 3 with a shadow, 5 with a mouse-down-out
    // listener (it reads the hitbox bounds it was painted with).
    static Div Row(int index, int kind, int value, List<string> clicks)
    {
        var row = Ui.Div().W(240).H(40).FlexNone().Flex().Gap(4).P(4).Bg(Color(index + value))
            .Border(2).BorderColor(Color(index + 3)).Rounded(6)
            .Child(Ui.Div().W(24).H(24).FlexNone().Bg(Color(index + 5)).Hover(s => s.Bg(HoverColor)))
            .Child(Ui.Div().W(60).H(28).FlexNone().OverflowHidden().Child(Ui.Div().W(90).H(12).Bg(Color(index + 6))))
            .Child(Ui.Div().W(20).H(20).FlexNone().Rounded(10).Bg(Color(index + 7)).CursorPointer());
        return kind switch
        {
            1 => row.Child("row"),
            2 => row.Id(("row", index)).OnClick((_, _, _) => clicks.Add($"row{index}")),
            3 => row.ShadowSm(),
            5 => row.Id(("out", index)).OnMouseDownOut((_, _, _) => clicks.Add($"out{index}")),
            _ => row,
        };
    }

    sealed record ScrollCase(float Scale, int Space, int[] Kinds, List<Op> Ops)
    {
        public override string ToString() => $"scale={Scale} space={Space} kinds=[{string.Join(",", Kinds)}] ops=[{string.Join(", ", Ops)}]";
    }

    static readonly float[] MouseX = [20, 110, 150, 290];

    static Arm OpenScroll(ScrollCase c, bool replay)
    {
        var arm = new Arm { Cx = TestAppContext.New(new Size(300, 200), c.Scale), Replay = replay };
        var rows = new List<Entity<FnView>>();
        for (int i = 0; i < c.Kinds.Length; i++)
        {
            int index = i;
            rows.Add(arm.Cx.New(() => new FnView((view, _, _) => Row(index, c.Kinds[index], view.Value, arm.Clicks))));
        }
        arm.Rows = rows;
        var handle = arm.Cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().FlexCol()
            .Child(Ui.Div().H(c.Space).FlexNone())
            .Child(Ui.Div().Id("column").W(280).H(180).FlexNone().OverflowYScroll().TrackScroll(arm.Scroll).FlexCol().Gap(4)
                .Children(rows.Select(v => (IIntoElement)Embed(v, 240, 40))))));
        arm.Window = handle.Window;
        arm.Root = handle.RootView;
        arm.Window.CachedViewReplay = replay;
        arm.Cx.SimulateMouseMove(arm.Mouse);
        arm.Cx.RunUntilParked();
        return arm;
    }

    static void ApplyScroll(Arm arm, Op op)
    {
        var cx = arm.Cx;
        switch (op.Kind)
        {
            case Kind.Scroll: arm.Scroll.Offset = new Point(0, op.F); break;
            case Kind.Wheel: cx.SimulateScroll(new Point(100, 100), new Point(0, op.F)); break;
            case Kind.Move:
                arm.Mouse = new Point(MouseX[op.A], op.F);
                cx.SimulateMouseMove(arm.Mouse);
                break;
            case Kind.Click:
                arm.Mouse = new Point(MouseX[op.A], op.F);
                cx.SimulateClick(arm.Mouse);
                break;
            case Kind.NotifyChild: Bump(arm, arm.Rows[op.A % arm.Rows.Count]); break;
            case Kind.RefreshPaint: arm.Window.RefreshPaint(); break;
        }
        if (!arm.Replay) arm.Window.Refresh();
        cx.RunUntilParked();
    }

    static Op PickScroll(Gen g)
    {
        int roll = g.Int(0, 15);
        return roll switch
        {
            < 6 => new(Kind.Scroll, 0, g.Chance(0.7) ? -g.Int(0, 220) : g.Chance(0.5) ? -g.Int(0, 880) / 4f : -g.Float(0, 220)),
            < 8 => new(Kind.Wheel, 0, g.Pick(-20f, -14f, 34f, -7.5f, g.Int(-40, 40))),
            < 11 => new(Kind.Move, g.Pick(0, 0, 0, 1, 2, 3), g.Int(0, 199)),
            < 13 => new(Kind.Click, g.Pick(0, 0, 1, 2, 3), g.Int(0, 199)),
            < 15 => new(Kind.NotifyChild, g.Int(0, 7), 0),
            _ => new(Kind.RefreshPaint, 0, 0),
        };
    }

    // ---- groups defined inside the cached view that uses them (5dc6058) ----

    sealed record InnerCase(int[] Rows, bool OuterSameName, List<Op> Ops)
    {
        public override string ToString() => $"rows=[{string.Join(",", Rows)}] outerSameName={OuterSameName} ops=[{string.Join(", ", Ops)}]";
    }

    static readonly Point[] CellPoints = [new(20, 10), new(20, 50), new(20, 90), new(150, 110), new(190, 30), new(280, 185)];

    // A cached cell that defines group "cell" and whose rows use it (0 group hover, 1 group active, 2 own hover, 3 plain), inside
    // an outer div whose group is "cell" too or another name, next to an unrelated cached view.
    static Arm OpenInner(InnerCase c, bool replay)
    {
        var arm = new Arm { Cx = TestAppContext.New(new Size(300, 200)), Replay = replay };
        var cell = arm.Cx.New(() => new FnView((view, _, _) =>
        {
            var div = Ui.Div().Id("cell").Group("cell").W(160).H(120).FlexNone().FlexCol().Bg(Color(view.Value));
            for (int i = 0; i < c.Rows.Length; i++)
            {
                var row = Ui.Div().Id(("row", i)).W(150).H(30).FlexNone().Bg(Color(view.Value + i + 1));
                div = div.Child(c.Rows[i] switch
                {
                    0 => row.GroupHover("cell", s => s.Bg(Hot)),
                    1 => row.GroupActive("cell", s => s.Bg(Pressed)),
                    2 => row.Hover(s => s.Bg(HoverColor)),
                    _ => row,
                });
            }
            return div;
        }));
        arm.Other = arm.Cx.New(() => new FnView((view, _, _) => Ui.Div().Size(20).FlexNone().Bg(Color(view.Value + 4))));
        var handle = arm.Cx.OpenWindow(() => new FnView((view, _, _) => Ui.Div().SizeFull().Bg(Rgba.White).FlexRow()
            .Child(Ui.Div().Id("outer").Group(c.OuterSameName ? "cell" : "other").FlexRow().Bg(Color(view.Value + 6))
                .Child(Embed(cell, 160, 120)).Child(Ui.Div().Size(60).FlexNone().Bg(Rgba.Black)))
            .Child(Embed(arm.Other, 20, 20))));
        arm.Window = handle.Window;
        arm.Root = handle.RootView;
        arm.Window.CachedViewReplay = replay;
        arm.Cx.SimulateMouseMove(arm.Mouse);
        arm.Cx.RunUntilParked();
        return arm;
    }

    static void ApplyInner(Arm arm, Op op)
    {
        var cx = arm.Cx;
        switch (op.Kind)
        {
            case Kind.Move:
                arm.Mouse = CellPoints[op.A];
                cx.SimulateMouseMove(arm.Mouse, arm.Pressed ? MouseButton.Left : null);
                break;
            case Kind.Press:
                if (arm.Pressed) cx.SimulateMouseUp(arm.Mouse);
                else cx.SimulateMouseDown(arm.Mouse);
                arm.Pressed = !arm.Pressed;
                break;
            default: Bump(arm, arm.Root); break;
        }
        if (!arm.Replay) arm.Window.Refresh();
        cx.RunUntilParked();
    }

    // ---- headless surface host: native targets created after CPU frames ----

    static readonly uint[] SurfaceColors = [0x336699, 0x993366, 0x669933, 0xcc6633, 0x00ff00];

    static void SurfaceTarget(List<int> ops)
    {
        using var cx = TestAppContext.New(new Size(100, 100));
        var source = SurfaceSource.Create(cx.App);
        var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(100).Bg(Rgba.White).Child(Ui.Surface(source).Size(40))));
        cx.RunUntilParked();
        HeadlessNativeTarget? target = null;
        Rgba? shown = null, cpu = null;
        int color = 0;
        for (int i = 0; i < ops.Count; i++)
        {
            uint hex = SurfaceColors[++color % SurfaceColors.Length];
            byte r = (byte)(hex >> 16), gr = (byte)(hex >> 8), b = (byte)hex;
            var c = Rgba.FromRgb(hex);
            switch (ops[i])
            {
                case 0:
                    var frame = source.TryBeginFrame()!;
                    var pixels = frame.Pixels;
                    for (int p = 0; p < pixels.Length; p += 4) { pixels[p] = r; pixels[p + 1] = gr; pixels[p + 2] = b; pixels[p + 3] = 255; }
                    frame.Submit();
                    shown = cpu = c;
                    break;
                case 1:
                    target = source.TryCreateNativeTarget(out var why) as HeadlessNativeTarget;
                    Assert.True(target is not null, why ?? "no target");
                    shown = cpu ?? Rgba.White;   // a new target starts empty: the newest CPU frame is uploaded again, if any
                    break;
                default:
                    if (target is null) continue;
                    var texture = target.Pixels;
                    for (int p = 0; p < texture.Length; p += 4) { texture[p] = r; texture[p + 1] = gr; texture[p + 2] = b; texture[p + 3] = 255; }
                    Assert.True(source.PresentNative(target), "present on the current target");
                    shown = c;
                    break;
            }
            cx.Update(app => handle.RootView.Notify(app));
            cx.RunUntilParked();
            if (shown is { } expected) Assert.Equal(expected, cx.Capture(handle.Window)!.GetPixel(20, 20), $"step {i + 1}");
        }
    }

    static void CheckScroll(Func<Gen, ScrollCase> generate, int cases)
    {
        int moves = 0;
        Prop.ForAll(generate, c =>
        {
            using var on = OpenScroll(c, replay: true);
            using var off = OpenScroll(c, replay: false);
            Same(on, off, "first frame");
            int before = on.Window.CachedViewTranslations;
            for (int i = 0; i < c.Ops.Count; i++)
            {
                ApplyScroll(on, c.Ops[i]);
                ApplyScroll(off, c.Ops[i]);
                Same(on, off, $"step {i + 1} {c.Ops[i]}");
            }
            moves += on.Window.CachedViewTranslations - before;
        }, cases);
        Assert.True(moves > 0, "no row was ever replayed moved: the property does not reach the moved-replay path");
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", g =>
    {
        // e3b28ff, 5dc6058
        g.Test("replay-groups: cached views bound to a group inside or outside them paint what a full redraw paints", () =>
            Check(r => (RandomShape(r), 1f, r.List(1, 10, x => Pick(x,
            [
                (Kind.Move, 6), (Kind.Press, 2), (Kind.NotifyRoot, 4), (Kind.NotifyParent, 2), (Kind.NotifyChild, 2),
                (Kind.ToggleGroup, 2), (Kind.ToggleChild, 1), (Kind.NotifyOther, 1), (Kind.Resize, 1),
            ]))), cases: 60));

        // bfcc24e
        g.Test("replay-hover: a cached hover view hidden, passed by the mouse and shown again paints what a full redraw paints", () =>
            // Episodes of: mouse somewhere, hide the pane, move the mouse (onto or off a hover target), maybe something else, show it.
            Check(r => (RandomShape(r), 1f, r.List(1, 3, x => new[] { new Op(Kind.Move, x.Pick(0, 2, 4, 5), 0), new Op(Kind.Hide, 0, 0),
                    new Op(Kind.Move, x.Pick(0, 2, 4, 5), 0) }
                .Concat(x.Chance(0.3) ? new[] { Pick(x, [(Kind.NotifyOther, 1), (Kind.Click, 1), (Kind.NotifyParent, 1)], [0, 6]) } : Array.Empty<Op>())
                .Append(new Op(Kind.Hide, 0, 0)).ToList()).SelectMany(o => o).ToList()), cases: 60));

        // 1baa7aa
        g.Test("replay-deps: nested and repeated cached views reading models and inline leaves paint what a full redraw paints", () =>
            Check(r => (RandomShape(r), 1f, r.List(1, 10, x => Pick(x,
            [
                (Kind.Model, 4), (Kind.NotifyLeaf, 4), (Kind.NotifyRoot, 3), (Kind.NotifyParent, 2), (Kind.NotifyChild, 2),
                (Kind.NotifyOther, 2), (Kind.ToggleChild, 2), (Kind.RefreshPaint, 1), (Kind.Move, 1),
            ]))), cases: 60));

        // 17611a0
        g.Test("replay-refresh-paint: RefreshPaint frames and input-node collection paint what a full redraw paints", () =>
            Check(r => (RandomShape(r), 1f, r.List(1, 10, x => Pick(x,
            [
                (Kind.RefreshPaint, 5), (Kind.Collect, 3), (Kind.NotifyRoot, 2), (Kind.NotifyParent, 1), (Kind.Move, 3),
                (Kind.Model, 1), (Kind.NotifyOther, 1), (Kind.AllowDrop, 1),
            ]))), cases: 60));

        // 17611a0: a RefreshPaint frame during a drag replays nothing (drag-over styles and CanDrop run user code).
        g.Test("replay-drag: RefreshPaint frames during a drag over a cached drop target paint what a full redraw paints", () =>
            Check(r => (RandomShape(r), 1f, new List<Op> { new(Kind.Move, 10, 0), new(Kind.Press, 0, 0), new(Kind.Move, r.Pick(8, 9), 0) }
                .Concat(r.List(1, 8, x => Pick(x,
                [
                    (Kind.AllowDrop, 4), (Kind.Move, 3), (Kind.RefreshPaint, 2), (Kind.NotifyOther, 1), (Kind.Press, 1),
                ], [0, 6, 8, 9]))).ToList()), cases: 40));

        // 5dc6058: e3b28ff refused replay for any group style; a view whose group styles resolve to a group inside it replays.
        g.Test("replay-groups-inner: a cached view using only its own group replays on every unrelated notify and paints what a full redraw paints", () =>
            Prop.ForAll(r => new InnerCase(r.List(1, 3, x => x.Int(0, 3)).ToArray(), r.Bool(),
                r.List(2, 10, x => x.Int(0, 3) switch
                {
                    0 or 1 => new Op(Kind.Move, x.Int(0, CellPoints.Length - 1), 0),
                    2 => new Op(Kind.Press, 0, 0),
                    _ => new Op(Kind.NotifyRoot, 0, 0),
                })), c =>
            {
                using var on = OpenInner(c, replay: true);
                using var off = OpenInner(c, replay: false);
                Same(on, off, "first frame");
                for (int i = 0; i < c.Ops.Count; i++)
                {
                    int replays = on.Window.CachedViewReplays;
                    ApplyInner(on, c.Ops[i]);
                    ApplyInner(off, c.Ops[i]);
                    Same(on, off, $"step {i + 1} {c.Ops[i]}");
                    if (c.Ops[i].Kind == Kind.NotifyRoot)
                        Assert.Equal(replays + 2, on.Window.CachedViewReplays, $"step {i + 1}: the cell and the unrelated view replay");
                }
            }, cases: 60));

        // R12-REPLAY headless fix: HeadlessWindow kept a surface's CPU frame when a native target was created and then threw on the
        // re-upload of that frame which core sends after creating a target (the wgpu store replaces the entry).
        g.Test("surface-target: a native target created after CPU frames never rejects the re-upload and shows the newest frame", () =>
            Prop.ForAll(r => r.List(1, 8, x => x.Int(0, 2)), SurfaceTarget, cases: 60));

        // 6c5d313
        g.Test("replay-scroll-move: cached rows moved by whole or fractional scrolls paint and hit-test as a full redraw does", () =>
            CheckScroll(r => new ScrollCase(r.Pick(1f, 1.5f, 2f), r.Pick(0, 0, 1, 2), r.List(8, 8, x => x.Chance(0.6) ? 0 : x.Int(1, 5)).ToArray(),
                r.List(2, 12, PickScroll)), cases: 60));

        // 6c5d313: a row with mouse listeners never replays moved (a listener keeps the hitbox bounds it was painted with). Episodes:
        // park the mouse beside the column, scroll by whole pixels, click on the rows.
        g.Test("replay-scroll-listeners: mouse-down-out listeners of scrolled cached rows fire as after a full redraw", () =>
            CheckScroll(r => new ScrollCase(r.Pick(1f, 2f), 0, r.List(8, 8, x => x.Pick(0, 5, 5)).ToArray(),
                r.List(1, 4, x => new[] { new Op(Kind.Move, 3, x.Int(0, 199)), new Op(Kind.Scroll, 0, -x.Int(0, 220)), new Op(Kind.Click, x.Pick(0, 1), x.Int(0, 199)) })
                    .SelectMany(o => o).ToList()), cases: 40));
    });
}
