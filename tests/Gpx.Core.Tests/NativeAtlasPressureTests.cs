using System.Runtime.CompilerServices;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class NativeAtlasPressureTests
{
    const int Side = 1024;
    const long PageBytes = (long)Side * Side * 4;
    const AtlasTextureKind Kind = AtlasTextureKind.Polychrome;

    public static void Register(TestRegistry tests) => tests.Group("native atlas pressure", tests =>
    {
        tests.Test("pinned native atlas pages use background collection past the ceiling", () =>
        {
            var (budget, residency) = Create();
            var held = new AtlasTile[200];
            int requests = AtlasPageBudget.NativeCollectionRequests;

            for (int index = 0; index < held.Length; index++) AdmitInto(budget, residency, held, index, (uint)index);

            Assert.Equal(800L * 1024 * 1024, budget.Bytes);
            Assert.True(residency.EmergencyCollections <= 1, $"admission forced {residency.EmergencyCollections} full collections");
            Assert.True(SpinWait.SpinUntil(() => AtlasPageBudget.NativeCollectionRequests > requests, TimeSpan.FromSeconds(5)),
                "native pressure did not request background collection");
            GC.KeepAlive(held);
        });

        // The EmergencyAtlasPressure setup (pins three pages past the ceiling, then unpaced admissions), with each page leased
        // until `window` later admissions. Leases that outlive a young sweep are promoted before they are dropped. The
        // background case starts the churn during a background GC, which defers young sweeps that do not wait for it.
        foreach (var (window, background) in new[] { (0, false), (0, true), (16, false), (40, false) })
            tests.Test(background ? "unpaced native admissions during a background GC keep dropped pages within the ceiling"
                : $"unpaced native admissions with {window}-page leases stay bounded", () =>
            {
                var (budget, residency) = Create();
                long ceiling = budget.EmergencyCeiling;
                var pins = new AtlasTile[checked((int)(ceiling / PageBytes) + 3)];
                for (int index = 0; index < pins.Length; index++) AdmitInto(budget, residency, pins, index, (uint)index);
                long pinned = budget.Bytes;
                int pinnedEmergencies = residency.EmergencyCollections;
                Assert.True(pinnedEmergencies <= 1, $"pinning forced {pinnedEmergencies} full collections");

                const int admissions = 600;
                var ring = new AtlasTile[Math.Max(window, 1)];
                // Small objects keep the background GC marking while the churn runs.
                object[]? ballast = background ? new object[1 << 19] : null;
                for (int index = 0; ballast is not null && index < ballast.Length; index++) ballast[index] = new byte[40];
                if (background) GC.Collect(GC.MaxGeneration, GCCollectionMode.Default, blocking: false);
                long peak = 0;
                for (int index = 0; index < admissions; index++)
                {
                    AdmitInto(budget, residency, window == 0 ? null : ring, index % ring.Length, (uint)(pins.Length + index));
                    peak = Math.Max(peak, budget.Bytes);
                }

                long live = pinned + window * PageBytes;
                // Pages that die young stay within the ceiling; promoted ones within the full-collection backstop (16 steps of 64 MiB).
                long allowed = window == 0 ? ceiling : ceiling + 16 * 64L * 1024 * 1024;
                Assert.True(peak - live <= allowed, $"window {window}: {(peak - live) / (1024 * 1024)} MiB over the live set");
                int full = residency.EmergencyCollections - pinnedEmergencies;
                Assert.True(full <= (window == 0 ? 0 : admissions * PageBytes / (16 * 64L * 1024 * 1024) + 1),
                    $"window {window}: {full} full collections during churn");

                Array.Clear(ring);
                Assert.True(residency.EmergencyCollect());
                Assert.Equal(pinned, budget.Bytes);
                GC.KeepAlive(pins);
                GC.KeepAlive(ballast);
            });
    });

    static (AtlasPageBudget Budget, AtlasResidency Residency) Create()
    {
        var budget = new AtlasPageBudget();
        return (budget, new AtlasResidency(tile => budget.Remove(tile.TextureId.Kind, Side)));
    }

    // Admits one leased page through the native path (MakeRoom, Add, Track, OnNativePageAdded) and stores its lease in
    // holder[slot], replacing (dropping) the previous one; a null holder drops the lease at once.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void AdmitInto(AtlasPageBudget budget, AtlasResidency residency, AtlasTile[]? holder, int slot, uint id)
    {
        budget.MakeRoom(Kind, Side, residency, nativePage: true);
        budget.Add(Kind, Side);
        var tile = residency.Track(new AtlasTile(new AtlasTextureId(id, Kind), id, 0, new IntBounds(0, 0, Side, Side)));
        budget.OnNativePageAdded();
        if (holder is not null) holder[slot] = tile;
    }
}
