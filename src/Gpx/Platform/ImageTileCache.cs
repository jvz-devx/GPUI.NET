namespace Gpx;

/// <summary>UI-thread LRU shared by all windows. A cache entry holds a packed tile's lease or one extra
/// reference to a dedicated photo page. Neither replaces the renderer's own frame references.</summary>
internal sealed class ImageTileCache
{
    readonly record struct Entry(AtlasMaintenance.Collector Atlas, AtlasTileLease Lease, long Bytes);

    readonly Dictionary<WindowImages, AtlasMaintenance.Collector> _windows = new();
    readonly LinkedList<Entry> _recent = new();
    readonly Dictionary<AtlasTileLease, LinkedListNode<Entry>> _tiles = new();
    long? _budget = 64L << 20;
    internal long Bytes { get; private set; }
    internal long Evictions { get; private set; }
    internal long? ByteBudget
    {
        get => _budget;
        set
        {
            if (value is < 0) throw new ArgumentOutOfRangeException(nameof(value));
            _budget = value;
            Trim();
        }
    }

    internal bool Contains(AtlasTileLease lease) => _tiles.ContainsKey(lease);

    // Read the finished scene, not just atlas lookups: replayed views draw without looking up their tiles.
    internal void Present(WindowImages owner, Scene scene, AtlasMaintenance.Collector atlas)
    {
        if (!ReferenceEquals(_windows.GetValueOrDefault(owner), atlas))
        {
            Detach(owner); // Renderer replacement.
            _windows.Add(owner, atlas);
        }
        if (_budget == 0) return;
        foreach (ref readonly var sprite in scene.PolychromeSprites.AsSpan())
        {
            if (sprite.Tile.Lease is not { ImageId: not 0 } lease) continue;
            if (_tiles.TryGetValue(lease, out var node))
            {
                if (node.Next is null) continue;
                _recent.Remove(node);
                _recent.AddLast(node);
                continue;
            }
            var bounds = sprite.Tile.Bounds;
            long bytes = (long)bounds.Width * bounds.Height * 4;
            if (bytes > _budget) continue;
            if (lease is FrameAtlasImageLease photo && atlas.Images?.TryRetain(photo) != true) continue;
            _tiles.Add(lease, _recent.AddLast(new Entry(atlas, lease, bytes)));
            Bytes += bytes;
        }
        Trim();
    }

    void Trim()
    {
        while (Bytes > _budget) Evict(_recent.First!);
    }

    internal void Clear()
    {
        while (_recent.First is { } first) Evict(first);
    }

    // Metal shares one atlas across windows. Keep its tiles until the last window using it closes.
    internal void Detach(WindowImages owner)
    {
        if (_windows.Remove(owner, out var atlas) && !_windows.ContainsValue(atlas))
            RemoveWhere(entry => ReferenceEquals(entry.Atlas, atlas));
    }

    internal void DropImage(ulong id) => RemoveWhere(entry => entry.Lease.ImageId / ImageCache.FrameStride == id);

    void RemoveWhere(Predicate<Entry> match)
    {
        for (var node = _recent.First; node is not null;)
        {
            var next = node.Next;
            if (match(node.Value)) Evict(node);
            node = next;
        }
    }

    void Evict(LinkedListNode<Entry> node)
    {
        var entry = node.Value;
        _recent.Remove(node);
        _tiles.Remove(entry.Lease);
        Bytes -= entry.Bytes;
        Evictions++;
        if (entry.Lease is FrameAtlasImageLease photo) entry.Atlas.Images!.Release(photo);
        else entry.Atlas.Software?.ForgetImage(entry.Lease.Tile.TileId);
    }
}
