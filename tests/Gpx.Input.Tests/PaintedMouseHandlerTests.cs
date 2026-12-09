using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

// Focus-on-press, click, drag, OnHover and active-state handlers are registered per paint as static handlers over a per-paint
// state object. These tests pin their capture/bubble order against the element's own listeners and bound their allocations.
static class PaintedMouseHandlerTests
{
    sealed class View(Func<IIntoElement> render) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) => render();
    }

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
            var window = cx.OpenWindow(() => new View(() => Div().Id("root").SizeFull().FlexRow()
                .Child(Logged(Div().Id("parent").W(100).H(100).Bg(Gray).Active(s => s.Bg(White)), "parent")
                    .Child(Logged(Div().Id("child").Size(40).Bg(Black).TrackFocus(focus).Active(s => s.Bg(Green)), "child")))
                .Child(Div().Id("other").Size(40).Bg(Black).OnMouseDownOut((_, _, _) => log.Add("other down out"))))).Window;

            void Step(string label, Action act)
            {
                log.Add($"-- {label}");
                act();
                var quads = cx.Scene(window)!.Quads.AsSpan();
                log.Add($"   parent={Name(quads[0].Background.Color0)} child={Name(quads[1].Background.Color0)} focused={focus.IsFocused(window)}");
            }
            Step("move onto child", () => cx.SimulateMouseMove(new Point(20, 20), window: window));
            Step("press child", () => cx.SimulateMouseDown(new Point(20, 20), window: window));
            Step("release child", () => cx.SimulateMouseUp(new Point(20, 20), window: window));
            Step("move onto parent", () => cx.SimulateMouseMove(new Point(70, 70), window: window));
            Step("press parent", () => cx.SimulateMouseDown(new Point(70, 70), window: window));
            Step("release on child", () => cx.SimulateMouseUp(new Point(20, 20), window: window));
            Step("press other", () => cx.SimulateMouseDown(new Point(120, 20), window: window));
            Step("release other", () => cx.SimulateMouseUp(new Point(120, 20), window: window));
            Assert.SequenceEqual(Expected, log, "log:\n" + string.Join("\n", log));
        });

        tests.Test("hover moves over 1000 hoverable divs allocate at most 200 bytes per div", () => VerifyHoverAllocations(click: false, limit: 200));
        tests.Test("hover moves over 1000 hoverable clickable divs allocate at most 300 bytes per div", () => VerifyHoverAllocations(click: true, limit: 300));
    });

    static string Name(Rgba color) => color == Black ? "black" : color == White ? "white" : color == Green ? "green" : color == Gray ? "gray" : color.ToString();

    static readonly string[] Expected =
    [
        "-- move onto child",
        "child hover True",
        "parent hover True",
        "   parent=gray child=black focused=False",
        "-- press child",
        "parent down capture",
        "child down capture",
        "other down out",
        "child down bubble",
        "parent down bubble",
        "   parent=gray child=green focused=True",
        "-- release child",
        "parent up capture",
        "child up capture",
        "child click",
        "child up bubble",
        "parent click",
        "parent up bubble",
        "   parent=gray child=black focused=True",
        "-- move onto parent",
        "child hover False",
        "   parent=gray child=black focused=True",
        "-- press parent",
        "parent down capture",
        "other down out",
        "parent down bubble",
        "   parent=white child=black focused=True",
        "-- release on child",
        "parent up capture",
        "child up capture",
        "child up bubble",
        "parent click",
        "parent up bubble",
        "   parent=gray child=black focused=True",
        "-- press other",
        "   parent=gray child=black focused=True",
        "-- release other",
        "   parent=gray child=black focused=True",
    ];

    static void VerifyHoverAllocations(bool click, int limit)
    {
        const int count = 1000, moves = 40;
        using var cx = TestAppContext.New(new Size(1280, 800));
        var window = cx.OpenWindow(() => new View(() =>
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

        var scene = cx.Scene(window)!;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < moves; index++) scene.Clone();
        long cloneBytes = GC.GetAllocatedBytesForCurrentThread() - start;

        long paintFrames = window.Diagnostics.PaintOnlyFrames;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < moves; index++) Move();
        double perDiv = (GC.GetAllocatedBytesForCurrentThread() - start - cloneBytes) / (double)(moves * count);
        Assert.Equal(paintFrames + moves, window.Diagnostics.PaintOnlyFrames);
        Console.WriteLine($"hover allocations ({(click ? "hover-click" : "hover")}): {perDiv:F1} B/div");
        Assert.True(perDiv <= limit, $"allocated {perDiv:F1} B/div; budget {limit} B/div");
    }
}
