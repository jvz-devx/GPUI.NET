#pragma warning disable GPXRENDER
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: AtlasResidency keeps a warm set of atlas keys in a linked list with a running byte total and a per-page count,
// moves an entry to the end at most once per Collect (its stamp), and trims from the front when the entry, byte or page budget
// is over. The reference keeps each key's state in a plain dictionary and, on every trim, scans for the least recently moved
// warm entry and recounts bytes and pages. Every lease stays referenced, so nothing is retired by the GC during a case.
static class DifferentialAtlasTests
{
    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("atlas residency: random remember, lookup, collect, budget and shed sequences keep the warm set a scan of the entries keeps", () =>
            Prop.ForAll(g => g.List(1, 60, NextOp), ops =>
            {
                var atlas = new AtlasResidency(null) { EntryBudget = 4, ByteBudget = 24, PageBudget = 2 };
                var model = new Model { EntryBudget = 4, ByteBudget = 24, PageBudget = 2 };
                var held = new List<AtlasTile>();   // keeps every lease alive
                uint nextTile = 1;
                for (int step = 0; step < ops.Count; step++)
                {
                    var op = ops[step];
                    string where = $"step {step} ({op})";
                    switch (op)
                    {
                        case Remember r:
                        {
                            Placed? placed = null;
                            AtlasTile? tile = null;
                            if (r.Page is int page)
                            {
                                uint id = nextTile++;
                                var tracked = atlas.Track(new AtlasTile(new AtlasTextureId((uint)page, KindOf(r.Key)), id, 0, new IntBounds(0, 0, 4, 4)));
                                held.Add(tracked);
                                tile = tracked;
                                placed = new Placed(id, KindOf(r.Key) == AtlasTextureKind.Polychrome ? 100 + page : page);
                            }
                            atlas.Remember(KeyOf(r.Key), tile, r.Bytes);
                            model.Remember(r.Key, placed, r.Bytes);
                            break;
                        }
                        case Lookup l:
                        {
                            bool found = atlas.TryGet(KeyOf(l.Key), out var tile);
                            var (wantFound, want) = model.TryGet(l.Key);
                            Assert.Equal(wantFound, found, $"{where}: found");
                            Assert.Equal(want?.Id, tile?.TileId, $"{where}: tile");
                            break;
                        }
                        case Collect:
                            atlas.Collect();
                            model.Collect();
                            break;
                        case Budgets b:
                            atlas.EntryBudget = model.EntryBudget = b.Entries;
                            atlas.ByteBudget = model.ByteBudget = b.Bytes;
                            atlas.PageBudget = model.PageBudget = b.Pages;
                            break;
                        case Shed:
                            atlas.ShedWarm();
                            model.Shed();
                            break;
                    }
                    Assert.Equal(model.Keys.Count, atlas.KeyCount, $"{where}: key count");
                    Assert.Equal(held.Count, atlas.LiveCount, $"{where}: live tiles");
                }
                // Every key once more, in a random order: each lookup can warm a cold tile entry and trim others.
                foreach (int key in Enumerable.Range(0, Keys).OrderBy(k => (k * 7 + ops.Count) % Keys))
                {
                    bool found = atlas.TryGet(KeyOf(key), out var tile);
                    var (wantFound, want) = model.TryGet(key);
                    Assert.Equal(wantFound, found, $"final lookup {key}: found");
                    Assert.Equal(want?.Id, tile?.TileId, $"final lookup {key}: tile");
                }
                GC.KeepAlive(held);
            }, cases: 400));
    });

    const int Keys = 8;

    // Keys 0 to 3 are glyphs, 4 and 5 emoji glyphs on polychrome pages (warm like any glyph), 6 and 7 image keys, which never
    // become warm and are never remembered without a tile. A polychrome page and a monochrome page of the same index are two pages.
    static AtlasKey KeyOf(int key) => key < 6
        ? new AtlasKey(KindOf(key), new RenderGlyphParams(default, new GlyphId((uint)key + 1), 12, 0, 0, 1, key >= 4))
        : AtlasKey.ForImage((ulong)key);

    static AtlasTextureKind KindOf(int key) => key >= 4 ? AtlasTextureKind.Polychrome : AtlasTextureKind.Monochrome;

    static bool IsImage(int key) => key >= 6;

    abstract record Op;
    sealed record Remember(int Key, int? Page, long Bytes) : Op;
    sealed record Lookup(int Key) : Op;
    sealed record Collect : Op;
    sealed record Budgets(int Entries, long Bytes, int Pages) : Op;
    sealed record Shed : Op;

    static Op NextOp(Gen g) => g.Int(0, 19) switch
    {
        < 6 => NextRemember(g, g.Int(0, Keys - 1)),
        < 15 => new Lookup(g.Int(0, Keys - 1)),
        < 17 => new Collect(),
        < 19 => new Budgets(g.Int(-1, 6), g.Int(0, 40), g.Int(0, 3)),
        _ => new Shed(),
    };

    static Remember NextRemember(Gen g, int key) =>
        new(key, IsImage(key) || g.Chance(0.6) ? g.Int(0, 3) : null, g.Int(0, 12));

    readonly record struct Placed(uint Id, int Page);

    sealed class Entry
    {
        public Placed? Tile;
        public long Bytes;
        public bool Warm;
        public int Stamp;
        public long Moved;   // when it last moved to the warm end; the trim victim is the warm entry with the smallest value
    }

    sealed class Model
    {
        public readonly Dictionary<int, Entry> Keys = [];
        public int EntryBudget, PageBudget;
        public long ByteBudget;
        int _stamp;
        long _clock;

        public void Remember(int key, Placed? tile, long bytes)
        {
            if (tile is null && (IsImage(key) || EntryBudget <= 0)) return;
            if (Keys.TryGetValue(key, out var previous)) Cool(key, previous);
            var entry = new Entry { Tile = tile, Bytes = bytes };
            Keys[key] = entry;
            Warm(key, entry);
        }

        // Found, and the tile a lookup returns. A cold entry with a tile (its lease is alive) is found and warmed again; a cold
        // entry without one exists only when it could not become warm.
        public (bool, Placed?) TryGet(int key)
        {
            if (!Keys.TryGetValue(key, out var entry)) return (false, null);
            if (entry.Warm)
            {
                if (entry.Stamp != _stamp)
                {
                    entry.Stamp = _stamp;
                    entry.Moved = ++_clock;
                }
                return (true, entry.Tile);
            }
            if (entry.Tile is { } tile)
            {
                Warm(key, entry);
                return (true, tile);
            }
            return (true, null);
        }

        public void Collect()
        {
            _stamp++;
            Trim();
        }

        public void Shed()
        {
            foreach (var (key, entry) in Keys.Where(e => e.Value.Warm).OrderBy(e => e.Value.Moved).ToList()) Cool(key, entry);
        }

        void Warm(int key, Entry entry)
        {
            if (IsImage(key) || entry.Bytes > ByteBudget || EntryBudget <= 0) return;
            entry.Warm = true;
            entry.Stamp = _stamp;
            entry.Moved = ++_clock;
            Trim();
        }

        void Trim()
        {
            while (true)
            {
                var warm = Keys.Where(e => e.Value.Warm).ToList();
                if (warm.Count == 0) return;
                long bytes = warm.Sum(e => e.Value.Bytes);
                int pages = warm.Where(e => e.Value.Tile is not null).Select(e => e.Value.Tile!.Value.Page).Distinct().Count();
                if (warm.Count <= EntryBudget && bytes <= ByteBudget && pages <= PageBudget) return;
                var oldest = warm.MinBy(e => e.Value.Moved);
                Cool(oldest.Key, oldest.Value);
            }
        }

        void Cool(int key, Entry entry)
        {
            if (!entry.Warm) return;
            entry.Warm = false;
            if (entry.Tile is null) Keys.Remove(key);
        }
    }
}
