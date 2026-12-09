using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// What an animation, a spring and the small utility elements (canvas, empty, container query, anchored) allocate per frame.
// Each test measures the difference between 300 and 100 elements, so the window's fixed cost per frame drops out, and compares
// with the plain div the element wraps or resembles. The console line of each test prints the measured values.
static class AnimationAllocationTests
{
    static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
    static readonly Animation Pulse = new Animation(TimeSpan.FromSeconds(2)).Repeat();
    static readonly Animation[] Chain = [new Animation(TimeSpan.FromSeconds(1)), new Animation(TimeSpan.FromSeconds(2)).Repeat()];
    // No damping: the spring keeps moving, so every frame steps it.
    static readonly SpringAnimation Swing = new SpringAnimation(new SpringConfig(4, 0, 1)).From(0).To(1);
    static readonly string[] Ids = Enumerable.Range(0, 300).Select(index => "item-" + index).ToArray();

    static Div Box() => Ui.Div().W(8).H(8).Bg(Rgba.Black);

    // Bytes one element adds to a frame. The next frame comes from a clock step for animations and from a refresh otherwise.
    static double PerElement(Func<int, IIntoElement> element, bool clock, bool paintOnly = false)
    {
        long Measure(int count)
        {
            using var cx = TestAppContext.New(new Size(2000, 2000));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) =>
            {
                var root = Ui.Div().Flex().FlexWrap().SizeFull();
                for (int index = 0; index < count; index++) root.Child(element(index));
                return root;
            }));
            var window = handle.Window;
            void Frame()
            {
                if (clock) { cx.AdvanceClock(Ms(16)); return; }
                cx.Update(_ => { if (paintOnly) window.RefreshPaint(); else window.Refresh(); });
                cx.RunUntilParked();
            }
            const int steps = 24;
            for (int warmup = 0; warmup < steps; warmup++) Frame();
            long drawn = window.FrameCount;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < steps; index++) Frame();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            // The headless window paces animation frames, so a clock step does not always draw one.
            long frames = window.FrameCount - drawn;
            Assert.True(frames >= steps / 4, $"{frames} frames in {steps} steps");
            return allocated / frames;
        }
        return (Measure(300) - Measure(100)) / 200.0;
    }

    public static void Register(TestRegistry tests) => tests.Group("animation allocations", group =>
    {
        group.Test("a running animation adds its wrapper element to a frame, not a closure or an array per tick", () =>
        {
            // The yardstick is the div the animation wraps, redrawn by a refresh. The wrapper adds itself, its type-erased
            // element, its id on the element path and its dispatch node.
            double plain = PerElement(index => Box().Opacity(0.5f), clock: false);
            double single = PerElement(index => Box().WithAnimation(Ids[index], Pulse, static (box, t) => box.Opacity(t)), clock: true);
            double chain = PerElement(index => Box().WithAnimations(Ids[index], Chain, static (box, _, t) => box.Opacity(t)), clock: true);
            Console.WriteLine($"animation allocations, B per element and frame: div {plain:F0}, with one animation {single:F0} " +
                $"(+{single - plain:F0}), with a chain of two {chain:F0} (+{chain - plain:F0})");
            Assert.True(single - plain <= AnimationWrapperBytes, $"one animation added {single - plain:F0} B per element and frame");
            // A chain copies the list it is given into an array, once per element.
            Assert.True(chain - plain <= AnimationWrapperBytes + 40, $"a chain of two added {chain - plain:F0} B per element and frame");
        });

        group.Test("a moving spring adds its wrapper element to a frame, not a closure per step", () =>
        {
            double plain = PerElement(index => Box().Opacity(0.5f), clock: false);
            double spring = PerElement(index => Box().WithSpring(Ids[index], Swing, static (box, x) => box.Opacity(Math.Clamp(x, 0, 1))), clock: true);
            Console.WriteLine($"spring allocations, B per element and frame: div {plain:F0}, with a spring {spring:F0} (+{spring - plain:F0})");
            Assert.True(spring - plain <= AnimationWrapperBytes, $"a spring added {spring - plain:F0} B per element and frame");
        });

        group.Test("canvas, empty, container query and anchored elements allocate no style and no closure per frame", () =>
        {
            double div = PerElement(index => Ui.Div().W(8).H(8), clock: false);
            double divPaint = PerElement(index => Ui.Div().W(8).H(8), clock: false, paintOnly: true);
            double canvas = PerElement(index => Ui.Canvas(static (_, _, _) => 0, static (_, _, _, _) => { }).W(8).H(8), clock: false);
            double canvasPaint = PerElement(index => Ui.Canvas(static (_, _, _) => 0, static (_, _, _, _) => { }).W(8).H(8), clock: false, paintOnly: true);
            double empty = PerElement(index => Ui.Empty(), clock: false);
            double query = PerElement(index => Ui.ContainerQuery(static (_, _, _) => Ui.Empty()).W(8).H(8), clock: false);
            double anchored = PerElement(index => Ui.Anchored().Position(new Point(index, 4)).Child(Ui.Div().W(8).H(8)), clock: false);
            double attached = PerElement(index => Ui.Anchored().Attach(new Bounds(index, 1990, 8, 8), Anchor.BottomLeft).Child(Ui.Div().W(8).H(8)), clock: false);
            Console.WriteLine($"utility element allocations, B per element and frame (div {div:F0}, paint-only {divPaint:F1}): canvas {canvas:F0}, " +
                $"paint-only {canvasPaint:F1}; empty {empty:F0}; container query around an empty element {query:F0}; " +
                $"anchored div {anchored:F0}; attached and flipped div {attached:F0}");
            // A canvas is a refinement, the element and its type-erased wrapper: less than a div, which also has frame state.
            Assert.True(canvas <= div, $"a canvas allocated {canvas:F0} B per frame, a div {div:F0} B");
            Assert.True(canvasPaint <= divPaint + 16, $"a canvas allocated {canvasPaint:F1} B per paint-only frame, a div {divPaint:F1} B");
            Assert.True(empty <= EmptyElementBytes, $"an empty element allocated {empty:F0} B per frame");
            Assert.True(query <= div + empty, $"a container query allocated {query:F0} B per frame, a div and an empty element {div + empty:F0} B");
            Assert.True(anchored <= div + AnchoredExtraBytes, $"an anchored div allocated {anchored:F0} B per frame, the div alone {div:F0} B");
            Assert.True(attached <= div + AnchoredExtraBytes, $"an attached div allocated {attached:F0} B per frame, the div alone {div:F0} B");
        });

        group.Test("a canvas paints inside its own text style and leaves the one outside untouched", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var red = Rgba.FromRgb(0xff0000);
            var seen = new List<(Rgba Color, Bounds Bounds, int State)>();
            Rgba? after = null;
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(100)
                .Child(Ui.Canvas((bounds, _, _) => (int)bounds.Width, (bounds, state, window, _) => seen.Add((window.TextStyle().Color, bounds, state))).W(30).H(10).TextColor(red))
                .Child(Ui.Canvas((_, _, _) => 0, (_, _, window, _) => after = window.TextStyle().Color).Size(5))));
            var outside = new TextStyle().Color;
            int painted = seen.Count;
            Assert.True(painted >= 1, "the canvas painted");
            Assert.Equal((red, new Bounds(0, 0, 30, 10), 30), seen[^1]);
            Assert.Equal<Rgba?>(outside, after, "the next canvas sees the inherited color again");
            after = null;
            cx.Update(_ => handle.Window.RefreshPaint()); cx.RunUntilParked();
            Assert.Equal(painted + 1, seen.Count);
            Assert.Equal(seen[0], seen[^1], "a paint-only frame paints with the same bounds, state and text style");
            Assert.Equal<Rgba?>(outside, after, "also in the paint-only frame");
        });
    });

    // Measured 2026-12 on the headless platform, Debug and Release; see the console lines.
    const int AnimationWrapperBytes = 280, EmptyElementBytes = 288, AnchoredExtraBytes = 624;
}
