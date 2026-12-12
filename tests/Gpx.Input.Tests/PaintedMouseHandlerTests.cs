namespace Gpx.Input.Tests;

// Focus-on-press, click, drag, OnHover and active-state handlers are registered per paint as static handlers over a per-paint
// state object. These tests pin their capture/bubble order against the element's own listeners and bound their allocations.
static class PaintedMouseHandlerTests
{
    static readonly Rgba Black = Rgba.FromRgb(0x000000), White = Rgba.FromRgb(0xffffff), Green = Rgba.FromRgb(0x00ff00),
        Gray = Rgba.FromRgb(0x808080);

    public static void Register(TestRegistry tests) => tests.Group("painted mouse handlers", tests =>
    {
        tests.Test("element listeners, focus, click, hover and active state keep their capture and bubble order", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 100));
            var log = new List<string>();
            var focus = cx.Update(app => app.FocusHandle());
            Div Logged(Div div, string name) => div
                .CaptureAnyMouseDown((_, _, _) => log.Add($"{name} down capture"))
                .OnAnyMouseDown((_, _, _) => log.Add($"{name} down bubble"))
                .CaptureAnyMouseUp((_, _, _) => log.Add($"{name} up capture"))
                .OnAnyMouseUp((_, _, _) => log.Add($"{name} up bubble"))
                .OnClick((_, _, _) => log.Add($"{name} click"))
                .OnHover((hovered, _, _) => log.Add($"{name} hover {hovered}"));
            var window = cx.OpenWindow(() => new TestView((_, _) => Div().Id("root").SizeFull().FlexRow()
                .Child(Logged(Div().Id("parent").W(100).H(100).Bg(Gray).Active(s => s.Bg(White)), "parent")
                    .Child(Logged(Div().Id("child").Size(40).Bg(Black).TrackFocus(focus).Active(s => s.Bg(Green)), "child")))
                .Child(Div().Id("other").Size(40).Bg(Black).OnMouseDownOut((_, _, _) => log.Add("other down out"))))).Window;

            var expected = new List<string>();
            void Step(string label, Action act, string state, params string[] events)
            {
                log.Add($"-- {label}");
                act();
                var quads = cx.Scene(window)!.Quads.AsSpan();
                log.Add($"   parent={Name(quads[0].Background.Color0)} child={Name(quads[1].Background.Color0)} focused={focus.IsFocused(window)}");
                expected.Add($"-- {label}");
                expected.AddRange(events);
                expected.Add(state);
            }

            var child = new Point(20, 20);
            var parent = new Point(70, 70);
            var other = new Point(120, 20);
            const string focused = "   parent=gray child=black focused=True";
            Step("move onto child", () => cx.SimulateMouseMove(child, window: window), "   parent=gray child=black focused=False",
                "child hover True", "parent hover True");
            Step("press child", () => cx.SimulateMouseDown(child, window: window), "   parent=gray child=green focused=True",
                "parent down capture", "child down capture", "other down out", "child down bubble", "parent down bubble");
            Step("release child", () => cx.SimulateMouseUp(child, window: window), focused,
                "parent up capture", "child up capture", "child click", "child up bubble", "parent click", "parent up bubble");
            Step("move onto parent", () => cx.SimulateMouseMove(parent, window: window), focused, "child hover False");
            Step("press parent", () => cx.SimulateMouseDown(parent, window: window), "   parent=white child=black focused=True",
                "parent down capture", "other down out", "parent down bubble");
            Step("release on child", () => cx.SimulateMouseUp(child, window: window), focused,
                "parent up capture", "child up capture", "child up bubble", "parent click", "parent up bubble");
            Step("press other", () => cx.SimulateMouseDown(other, window: window), focused);
            Step("release other", () => cx.SimulateMouseUp(other, window: window), focused);
            Assert.SequenceEqual(expected, log, "log:\n" + string.Join("\n", log));
        });

        tests.Test("hover moves over 1000 hoverable divs allocate at most 200 bytes per div", () => VerifyHoverAllocations(click: false, limit: 200));
        tests.Test("hover moves over 1000 hoverable clickable divs allocate at most 300 bytes per div", () => VerifyHoverAllocations(click: true, limit: 300));
    });

    static string Name(Rgba color) => color == Black ? "black" : color == White ? "white" : color == Green ? "green" : color == Gray ? "gray" : color.ToString();

    static void VerifyHoverAllocations(bool click, int limit)
    {
        const int count = 1000, moves = 40;
        using var cx = TestAppContext.New(new Size(1280, 800));
        var window = cx.OpenWindow(() => new TestView((_, _) =>
        {
            var children = new IIntoElement[count];
            for (int index = 0; index < count; index++)
            {
                var div = Div().Id(index).W(24).H(20).Bg(Rgba.FromRgb((uint)index * 2654435761u & 0xffffffu)).Hover(static s => s.Bg(White));
                if (click) div.OnClick(static (_, _, _) => { });
                children[index] = div;
            }
            return Div().Flex().FlexWrap().SizeFull().Children(children);
        })).Window;
        var centers = cx.Scene(window)!.Quads.AsSpan().ToArray().Select(q => q.Bounds.Origin + new Point(q.Bounds.Size.Width / 2, q.Bounds.Size.Height / 2)).ToArray();
        int step = 0;
        void Move() => cx.SimulateMouseMove(centers[(step++ * 37) % centers.Length], window: window);
        for (int index = 0; index < 20; index++) Move();

        long paintFrames = 0;
        long moveBytes = Alloc.Measure(() => { for (int index = 0; index < moves; index++) Move(); }, setup: () => paintFrames = window.Diagnostics.PaintOnlyFrames);
        double perDiv = moveBytes / (double)(moves * count);
        Assert.Equal(paintFrames + moves, window.Diagnostics.PaintOnlyFrames);
        Console.WriteLine($"hover allocations ({(click ? "hover-click" : "hover")}): {perDiv:F1} B/div");
        Assert.True(perDiv <= limit, $"allocated {perDiv:F1} B/div; budget {limit} B/div");
    }
}
