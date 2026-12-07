using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class LayoutNodeRetentionTests
{
    public static void Register(TestRegistry tests) => tests.Group("layout node retention", group =>
    {
        group.Test("shrinking the full layout releases discarded measurement payloads", () =>
        {
            using var context = TestAppContext.New(seed: 1);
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
            ForceCollection();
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
            ForceCollection();
            Assert.Equal(0, shot.Count(reference => reference.TryGetTarget(out _)), "live paint-only node references");
            engine.Clear();
            root = engine.RequestLayout(new Style(), 16, []);
            engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
            Assert.True(engine.LastComputeReused);
        });
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference<object>[] AddMeasuredNode(LayoutEngine engine)
    {
        var style = new Style();
        var payload = new byte[128 * 1024];
        var reuseKey = new object();
        engine.RequestMeasuredLayout(style, 16, (_, _) => new Size(1, payload.Length), reuseKey);
        return [new(style), new(payload), new(reuseKey)];
    }

    static void ForceCollection()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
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
