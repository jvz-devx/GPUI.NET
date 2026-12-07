using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class LayoutOriginTests
{
    internal static void Register(TestRegistry tests) => tests.Test("layout rejects a foreign window's active index", () =>
    {
        using var context = TestAppContext.New(seed: 1);
        LayoutId ownerId = default, otherId = default;
        var owner = context.OpenWindow(() => new FnView((_, _, _) => new CaptureId(13, id => ownerId = id))).Window;
        var other = context.OpenWindow(() => new FnView((_, _, _) => new CaptureId(23, id => otherId = id))).Window;
        Assert.Equal(ownerId.Value, otherId.Value);
        Assert.Equal(13f, owner.LayoutBounds(ownerId).Size.Width);
        Assert.Equal(23f, other.LayoutBounds(new LayoutId(ownerId.Value)).Size.Width);
        Assert.Throws<ArgumentException>(() => other.LayoutBounds(ownerId));

        var ownerEngine = new LayoutEngine();
        var otherEngine = new LayoutEngine();
        var foreign = ownerEngine.RequestLayout(new Style(), 16, []);
        otherEngine.RequestLayout(new Style(), 16, []);
        Assert.True(otherEngine.StyleOf(foreign) is null);
        Assert.Throws<ArgumentException>(() => otherEngine.ComputeLayout(foreign, AvailableSize.MaxContent, 1));
        Assert.Throws<ArgumentException>(() => otherEngine.RequestLayout(new Style(), 16, [foreign]));
        Assert.Equal(1, otherEngine.NodeCount);
    });

    sealed class CaptureId(float width, Action<LayoutId> capture) : Element<bool, bool>
    {
        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App app)
        {
            var result = window.RequestMeasuredLayout(new Style(), app, (_, _, _, _) => new Size(width, 10));
            capture(result);
            return (result, true);
        }

        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App app) => true;

        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App app) { }
    }
}
