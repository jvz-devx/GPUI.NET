using Gpx.Testing;

namespace Gpx.Core.Tests;

static class NativeAtlasPressureTests
{
    public static void Register(TestRegistry tests) => tests.Test("pinned native atlas pages use background collection past the ceiling", () =>
    {
        const int side = 1024;
        const AtlasTextureKind kind = AtlasTextureKind.Polychrome;
        var budget = new AtlasPageBudget();
        var residency = new AtlasResidency(tile => budget.Remove(tile.TextureId.Kind, side));
        var held = new AtlasTile[200];
        int requests = AtlasPageBudget.NativeCollectionRequests;

        for (int index = 0; index < held.Length; index++)
        {
            budget.MakeRoom(kind, side, residency, nativePage: true);
            budget.Add(kind, side);
            held[index] = residency.Track(new AtlasTile(new AtlasTextureId((uint)index, kind), (uint)index, 0,
                new IntBounds(0, 0, side, side)));
            budget.OnNativePageAdded();
        }

        Assert.Equal(800L * 1024 * 1024, budget.Bytes);
        Assert.True(residency.EmergencyCollections <= 1, $"admission forced {residency.EmergencyCollections} full collections");
        Assert.True(SpinWait.SpinUntil(() => AtlasPageBudget.NativeCollectionRequests > requests, TimeSpan.FromSeconds(5)),
            "native pressure did not request background collection");
        GC.KeepAlive(held);
    });
}
