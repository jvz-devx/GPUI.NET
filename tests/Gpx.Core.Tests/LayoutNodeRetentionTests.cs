namespace Gpx.Core.Tests;

static class LayoutNodeRetentionTests
{
    public static void Register(TestRegistry tests) => tests.Group("layout node retention", group =>
    {
        group.AppTest("shrinking the full layout releases discarded measurement payloads", seed: 1, context =>
        {
            var payloads = new List<WeakReference<byte[]>>();
            int rows = 0;
            var window = context.OpenWindow(() => new FnView((_, _, _) =>
            {
                var root = Ui.Div().Flex().FlexCol();
                for (int row = 0; row < rows; row++) root.Child(new Measured(payloads));
                return root;
            })).Window;

            rows = 512;
            window.Draw();
            Assert.Equal(513, window.Diagnostics.LayoutNodes);
            rows = 0;
            for (int frame = 0; frame < 60; frame++) window.Draw();
            Assert.Equal(1, window.Diagnostics.LayoutNodes);
            Assert.Equal(512, payloads.Count);
            H.ForceCollection();
            Assert.Equal(0, payloads.Count(payload => payload.TryGetTarget(out _)), "live removed measurement payloads");
            GC.KeepAlive(window);
        });

        group.Test("truncating paint-only nodes releases style, measurement and reuse key", () =>
        {
            var engine = new LayoutEngine();
            var root = engine.RequestLayout(new Style(), 16, []);
            engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
            var shot = AddMeasuredNode(engine);
            engine.Truncate(1);
            H.ForceCollection();
            Assert.Equal(0, shot.Count(reference => reference.TryGetTarget(out _)), "live paint-only node references");
            engine.Clear();
            root = engine.RequestLayout(new Style(), 16, []);
            engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
            Assert.True(engine.LastComputeReused);
        });

        group.Test("the kept row pool shrinks after a wide list leaves the window", () =>
        {
            bool show = true;
            var state = new ListState(1);
            using var cx = H.Window(out var h, (_, _, _) => show
                ? Ui.List(state, (_, _, _) => Ui.Div().H(30).Children(
                    Enumerable.Range(0, 1000).Select(_ => Ui.Div().W(10).H(10)))).SizeFull()
                : Ui.Div());
            var pool = RowPool(h.Window.ViewCache);
            Assert.True(pool.PoolStats.Nodes >= 1000, "wide row used the scratch pool");
            show = false;
            for (int i = 0; i < 10; i++) cx.RefreshAndDrain(h.Window);
            Assert.True(pool.PoolStats.Capacity <= 256, $"scratch still holds {pool.PoolStats.Capacity} slots");
        });

        group.Test("oversized pool sheds backing storage after sustained shrink", () =>
        {
            var engine = new LayoutEngine();
            var baseline = GC.GetTotalMemory(forceFullCollection: true);
            BuildLargeLayout(engine);
            var high = GC.GetTotalMemory(forceFullCollection: true) - baseline;
            var peak = engine.PoolStats.Nodes;
            for (int frame = 0; frame < 10; frame++)
            {
                engine.Clear();
                var root = engine.RequestLayout(new Style(), 16, []);
                engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
                if (frame == 0)
                {
                    Assert.Equal(peak, engine.PoolStats.Nodes, "a single small frame should not trim the pool");
                    Assert.True(engine.PoolStats.Caches <= 1, "retired measurement caches should already be gone");
                }
                if (frame > 0) Assert.True(engine.LastComputeReused, "small frames should still reuse layout");
            }
            var retained = GC.GetTotalMemory(forceFullCollection: true) - baseline;
            var (nodes, slots, caches) = engine.PoolStats;
            Console.WriteLine($"layout pool: {peak:N0} peak nodes, {high:N0} B peak; {nodes:N0} nodes, {slots:N0} slots, {caches:N0} caches, {retained:N0} B after shrink");
            Assert.Equal(20_001, peak);
            Assert.True(nodes <= 256 && slots <= 256 && caches <= 1 && retained < 512 * 1024,
                "one-node layouts should retain at most 256 pool slots, one active cache, and 512 KiB managed heap");
        });
    });

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_rowScratch")]
    static extern ref LayoutEngine RowPool(WindowViewCache cache);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BuildLargeLayout(LayoutEngine engine)
    {
        var children = new LayoutId[20_000];
        var style = new Style();
        for (int index = 0; index < children.Length; index++)
            children[index] = engine.RequestMeasuredLayout(style, 16, static (_, _) => new Size(1, 1));
        var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column }, 16, children);
        engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference<object>[] AddMeasuredNode(LayoutEngine engine)
    {
        var style = new Style();
        var payload = new byte[128 * 1024];
        var reuseKey = new object();
        engine.RequestMeasuredLayout(style, 16, (_, _) => new Size(1, payload.Length), reuseKey);
        return [new(style), new(payload), new(reuseKey)];
    }

    sealed class Measured : Element<bool, bool>
    {
        readonly byte[] _payload = new byte[128 * 1024];

        public Measured(List<WeakReference<byte[]>> payloads) => payloads.Add(new(_payload));

        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App app) =>
            (window.RequestMeasuredLayout(new Style(), app, (_, _, _, _) => new Size(1, _payload.Length / (128 * 1024))), true);

        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App app) => true;

        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App app) { }
    }
}
