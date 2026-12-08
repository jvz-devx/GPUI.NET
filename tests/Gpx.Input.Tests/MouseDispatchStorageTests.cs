using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Input.Tests;

static class MouseDispatchStorageTests
{
    sealed class PointerView(Func<Window, IIntoElement> render) : IRender<PointerView>
    {
        public IIntoElement Render(Window window, Context<PointerView> cx) => render(window);
    }

    public static void Register(TestRegistry tests) => tests.Group("mouse dispatch storage", group =>
    {
        group.Test("warm event allocations stay flat as listener counts rise", () =>
        {
            var measurements = new List<long>();
            foreach (int listeners in new[] { 0, 100, 1000 })
            {
                using var cx = TestAppContext.New();
                var handle = cx.OpenWindow(() => new PointerView(_ => Ui.Canvas(static (_, _, _) => false, (_, _, window, _) =>
                {
                    for (int index = 0; index < listeners; index++) window.OnMouseEvent<MouseMoveEvent>(static (_, _, _, _) => { });
                }).SizeFull()));
                var window = cx.PlatformWindow();
                var move = new MouseMoveEvent(new Point(-1, -1), null, Modifiers.None);
                for (int index = 0; index < 1000; index++) window.SimulateInput(move);
                long frames = handle.Window.Diagnostics.Frames;
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int index = 0; index < 5000; index++) window.SimulateInput(move);
                measurements.Add((GC.GetAllocatedBytesForCurrentThread() - before) / 5000);
                Assert.Equal(frames, handle.Window.Diagnostics.Frames);
            }
            Assert.True(measurements.Max() <= 96, $"allocated {string.Join(", ", measurements)} bytes/event for 0/100/1000 listeners");
        });

        group.Test("outer and nested dispatch share the original frame and redraw before returning", () =>
        {
            using var cx = TestAppContext.New();
            var observed = new List<string>();
            int version = 0;
            var outer = new MouseMoveEvent(new Point(-1, -1), null, Modifiers.None);
            var nested = new MouseMoveEvent(new Point(-2, -2), null, Modifiers.None);
            var handle = cx.OpenWindow(() => new PointerView(_ =>
            {
                int painted = version;
                return Ui.Canvas(static (_, _, _) => false, (_, _, window, _) =>
                {
                    window.OnMouseEvent<MouseMoveEvent>((input, phase, _, _) =>
                    {
                        observed.Add($"{painted} first {phase}");
                        if (phase != DispatchPhase.Capture) return;
                        if (ReferenceEquals(input, outer))
                        {
                            version = 1;
                            cx.Draw();
                            cx.PlatformWindow().SimulateInput(nested);
                        }
                        else if (ReferenceEquals(input, nested))
                        {
                            version = 2;
                            cx.Draw();
                            cx.Draw();
                        }
                    });
                    window.OnMouseEvent<MouseMoveEvent>((_, phase, _, _) => observed.Add($"{painted} second {phase}"));
                }).SizeFull();
            }));
            var before = handle.Window.FrameCount;
            cx.PlatformWindow().SimulateInput(outer);
            Assert.SequenceEqual(new[] { "0 first Capture", "0 first Capture", "0 second Capture", "0 second Bubble",
                "0 first Bubble", "0 second Capture", "0 second Bubble", "0 first Bubble" }, observed);
            Assert.Equal(before + 1, handle.Window.FrameCount);
            observed.Clear();
            cx.PlatformWindow().SimulateInput(new MouseMoveEvent(new Point(-3, -3), null, Modifiers.None));
            Assert.SequenceEqual(new[] { "2 first Capture", "2 second Capture", "2 second Bubble", "2 first Bubble" }, observed);
        });
    });
}
