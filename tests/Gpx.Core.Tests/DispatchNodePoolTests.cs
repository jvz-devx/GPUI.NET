using System.Reflection;
using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Dispatch nodes (one per painted element per frame) are pooled per dispatch tree. These tests check that a recycled node
// carries nothing from its last frame, that an aborted frame's nodes never reach dispatch, and that a closed window frees them.
static class DispatchNodePoolTests
{
    sealed record PoolAction : IAction;

    public static void Register(TestRegistry tests) => tests.Group("dispatch node pool", tests =>
    {
        tests.Test("a recycled dispatch node has every field cleared and its old listener lists stay intact", () =>
        {
            using var cx = TestAppContext.New(new Size(40, 40));
            var focus = cx.Update(app => app.FocusHandle());
            var tree = new DispatchTree();
            int parent = tree.PushNode();
            tree.SetKeyContext(KeyContext.Parse("Editor"));
            tree.SetFocus(focus);
            tree.Active.ElementId = new GlobalElementId();
            tree.OnKeyEvent((_, _, _, _) => { });
            tree.OnAction(typeof(PoolAction), (_, _, _, _) => { });
            tree.OnModifiersChanged((_, _, _) => { });
            int child = tree.PushNode();
            tree.PopNode();
            tree.PopNode();
            var used = new[] { tree.Node(0), tree.Node(parent), tree.Node(child) };
            var keys = used[1].KeyListeners!;
            var actions = used[1].ActionListeners!;
            var modifiers = used[1].ModifiersListeners!;
            Assert.Equal(child, used[1].OnlyChild);

            tree.Clear();
            Assert.Equal(3, tree.PooledNodes);
            Assert.Equal(0, tree.Count);
            Assert.Null(tree.FocusableNode(focus.Id));

            int next = tree.PushNode();
            int sibling = tree.PushNode();
            Assert.Equal(3, tree.Count);
            Assert.Equal(0, tree.PooledNodes);
            for (int id = 0; id < tree.Count; id++)
            {
                var node = tree.Node(id);
                Assert.True(used.Any(old => ReferenceEquals(old, node)), $"node {id} should come from the pool");
                Assert.Null(node.Context);
                Assert.Null(node.ElementId);
                Assert.Null(node.Focus);
                Assert.Null(node.KeyListeners);
                Assert.Null(node.ActionListeners);
                Assert.Null(node.ModifiersListeners);
            }
            Assert.Equal(-1, tree.Node(0).Parent);
            Assert.Equal(0, tree.Node(next).Parent);
            Assert.Equal(next, tree.Node(sibling).Parent);
            Assert.Equal(next, tree.Node(0).OnlyChild);
            Assert.Equal(sibling, tree.Node(next).OnlyChild);
            Assert.Equal(DispatchNode.NoChild, tree.Node(sibling).OnlyChild);
            Assert.Equal(1, keys.Count);
            Assert.Equal(1, actions.Count);
            Assert.Equal(1, modifiers.Count);
        });

        tests.Test("the dispatch node pool sheds after sustained small frames and keeps what a steady frame uses", () =>
        {
            var tree = new DispatchTree();
            void Frame(int nodes)
            {
                tree.Clear();
                for (int index = 0; index < nodes; index++) { tree.PushNode(); tree.PopNode(); }
            }
            Frame(4000);
            Frame(4000);
            Frame(10);
            tree.Clear();
            Assert.True(tree.PooledNodes >= 4001, "a single small frame should not trim the pool");
            for (int frame = 0; frame < 10; frame++) Frame(10);
            tree.Clear();
            Assert.True(tree.PooledNodes <= 256, $"pool kept {tree.PooledNodes} nodes after sustained 11-node frames");
            for (int frame = 0; frame < 20; frame++) Frame(1000);
            tree.Clear();
            Assert.Equal(1001, tree.PooledNodes);
            tree.ReleasePool();
            Assert.Equal(0, tree.PooledNodes);
        });

        tests.Test("an exception mid-frame keeps the aborted frame's key and action listeners out of dispatch", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var focus = cx.Update(app => app.FocusHandle());
            var log = new List<string>();
            bool boom = false;
            int generation = 0;
            var root = cx.New(() => new FnView((_, _, _) =>
            {
                int g = generation;
                return Ui.Div().SizeFull().FlexRow()
                    .Child(Ui.Div().Id("keys").Size(20).TrackFocus(focus).KeyContext("Pool")
                        .OnKeyDown((_, _, _) => log.Add($"key{g}"))
                        .OnAction<PoolAction>((_, _, _) => log.Add($"action{g}")))
                    .Child(Ui.Canvas((_, _, _) => 0, (_, _, _, _) => { if (boom) throw new InvalidOperationException("dispatch pool boom"); }).Size(5));
            }));
            var window = cx.OpenWindow((_, _) => root).Window;
            cx.Update(_ => window.Focus(focus));
            cx.RunUntilParked();
            cx.SimulateKeystrokes("a", window);
            Assert.SequenceEqual(["key0"], log);

            log.Clear();
            generation = 1;
            boom = true;
            bool threw = false;
            try
            {
                cx.Update(app => root.Notify(app));
                cx.RunUntilParked();
            }
            catch (InvalidOperationException error) when (error.Message == "dispatch pool boom") { threw = true; }
            Assert.True(threw, "the frame should abort");

            boom = false;
            generation = 2;
            cx.Update(app => root.Notify(app));
            cx.RunUntilParked();
            cx.SimulateKeystrokes("a", window);
            cx.Update(app => window.DispatchActionNow(new PoolAction(), app));
            Assert.SequenceEqual(["key2", "action2"], log);
        });

        tests.Test("a closed window releases its dispatch nodes and their pools", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200));
            var window = cx.OpenWindow(() => new FnView((_, _, _) =>
            {
                var children = new IIntoElement[300];
                for (int index = 0; index < children.Length; index++) children[index] = Ui.Div().Size(4).Bg(Rgba.Black);
                return Ui.Div().Flex().FlexWrap().SizeFull().Children(children);
            })).Window;
            for (int frame = 0; frame < 4; frame++) cx.Draw(window);
            var nodes = TrackNodes(window);
            Assert.True(nodes.Count > 300, $"tracked {nodes.Count} nodes");
            cx.Update(_ => window.Close());
            cx.RunUntilParked();
            ForceCollection();
            Assert.Equal(0, nodes.Count(node => node.TryGetTarget(out _)), "live dispatch nodes after close");
            GC.KeepAlive(window);
        });
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<WeakReference<DispatchNode>> TrackNodes(Window window)
    {
        var list = new List<WeakReference<DispatchNode>>();
        foreach (var name in new[] { "_renderedInput", "_nextInput" })
        {
            var frame = (InputFrame)typeof(Window).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var tree = frame.Dispatch;
            // Steady frames: the rendered tree rented every pooled node, so its nodes are all listed here.
            if (name == "_renderedInput") Assert.Equal(0, tree.PooledNodes);
            for (int id = 0; id < tree.Count; id++) list.Add(new(tree.Node(id)));
            // Pooled nodes: rent them all, then hand them back by clearing the tree again (only for the idle next frame).
            if (name == "_nextInput")
            {
                int pooled = tree.PooledNodes;
                for (int index = 0; index < pooled; index++) { tree.PushNode(); tree.PopNode(); }
                for (int id = 0; id < tree.Count; id++) list.Add(new(tree.Node(id)));
                tree.Clear();
            }
        }
        return list;
    }

    static void ForceCollection()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
