using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Input.Tests;

static class UnfocusedKeyDispatchTests
{
    public static void Register(TestRegistry tests) => tests.Group("unfocused key dispatch", group =>
    {
        group.Test("warm key-up allocation does not scale with the layout tree", () =>
        {
            var allocations = new List<long>();
            foreach (int children in new[] { 128, 1024, 8192 })
            {
                using var context = TestAppContext.New(seed: 1);
                var (window, _) = Open(context, children);
                Assert.Equal(children + 1, window.Diagnostics.LayoutNodes);
                var key = new KeyUpEvent(Keystroke.Parse("a"));
                for (int repeat = 0; repeat < 2048; repeat++) window.DispatchPlatformInput(key, context.App);
                const int rounds = 4096;
                long initialBytes = GC.GetAllocatedBytesForCurrentThread();
                for (int repeat = 0; repeat < rounds; repeat++) window.DispatchPlatformInput(key, context.App);
                allocations.Add((GC.GetAllocatedBytesForCurrentThread() - initialBytes) / rounds);
            }

            Assert.True(allocations.Max() - allocations.Min() <= 64,
                $"bytes per key-up at 129/1025/8193 nodes: {string.Join(" / ", allocations)}");
        });

        group.Test("a window-wide root listener remains on the unfocused path", () =>
        {
            using var context = TestAppContext.New(seed: 1);
            int keyUps = 0;
            var (window, app) = Open(context, 2, () => keyUps++);
            var key = new KeyUpEvent(Keystroke.Parse("a"));
            window.DispatchPlatformInput(key, app);
            window.Draw();
            window.DispatchPlatformInput(key, app);
            Assert.Equal(2, keyUps);
        });

        group.Test("replayed children update the unfocused target", () =>
        {
            var tree = new DispatchTree();
            int parent = tree.PushNode();
            int start = tree.MarkRange();
            int child = tree.PushNode();
            tree.PopNode();
            Assert.Equal(child, tree.UnfocusedTarget());
            // Replay the captured child under the same parent, the way Window.ReplayDispatch does.
            var range = tree.CaptureRange(start);
            Assert.Equal(-1, range[0].Parent);
            tree.PushActive(parent);
            tree.PushNode();
            tree.PopNode();
            tree.PopActive();
            Assert.Equal(parent, tree.UnfocusedTarget());
            tree.Clear();
            Assert.Equal(0, tree.UnfocusedTarget()); // the root
        });
    });

    static (Window Window, App App) Open(TestAppContext context, int children, Action? onKeyUp = null)
    {
        var window = context.OpenWindow(() => new ProbeView(() =>
        {
            var root = Ui.Div();
            if (onKeyUp is not null) root.OnKeyUp((_, _, _) => onKeyUp());
            for (int child = 0; child < children; child++)
                root.Child(Ui.Div().Size(Units.Px(1)).OnMouseDown(MouseButton.Left, static (_, _, _) => { }));
            return root;
        })).Window;
        return (window, context.App);
    }

    sealed class ProbeView(Func<IIntoElement> build) : IRender<ProbeView>
    {
        public IIntoElement Render(Window window, Context<ProbeView> context) => build();
    }
}
