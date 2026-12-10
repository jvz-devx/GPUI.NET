namespace Gpx;

/// <summary>Skyline bottom-left packer shared by the wgpu and Metal atlases. Extend() enlarges the area after a texture growth
/// (wgpu only; Metal pages have a fixed size).</summary>
internal sealed class AtlasSkyline
{
    readonly List<(int X, int Y, int W)> _nodes;
    int _width, _height;

    public AtlasSkyline(int width, int height) { _width = width; _height = height; _nodes = [(0, 0, width)]; }

    public void Extend(int width, int height)
    {
        if (width > _width)
        {
            var last = _nodes[^1];
            if (last.Y == 0) _nodes[^1] = (last.X, 0, last.W + width - _width);
            else _nodes.Add((_width, 0, width - _width));
            _width = width;
        }
        _height = Math.Max(_height, height);
    }

    public bool TryAllocate(int w, int h, out int x, out int y)
    {
        x = y = 0;
        int best = -1, bestY = int.MaxValue, bestWidth = int.MaxValue;
        for (int i = 0; i < _nodes.Count; i++)
        {
            int top = FitAt(i, w, h);
            if (top < 0) continue;
            if (top < bestY || (top == bestY && _nodes[i].W < bestWidth)) { best = i; bestY = top; bestWidth = _nodes[i].W; x = _nodes[i].X; }
        }
        if (best < 0) return false;
        y = bestY;
        _nodes.Insert(best, (x, y + h, w));
        // Trim the nodes now covered by the new segment.
        for (int i = best + 1; i < _nodes.Count;)
        {
            var prev = _nodes[i - 1]; var n = _nodes[i];
            int prevEnd = prev.X + prev.W;
            if (n.X >= prevEnd) break;
            int overlap = prevEnd - n.X;
            if (n.W <= overlap) { _nodes.RemoveAt(i); continue; }
            _nodes[i] = (n.X + overlap, n.Y, n.W - overlap);
            break;
        }
        // Merge neighbours at equal height.
        for (int i = 0; i + 1 < _nodes.Count;)
        {
            if (_nodes[i].Y == _nodes[i + 1].Y) { _nodes[i] = (_nodes[i].X, _nodes[i].Y, _nodes[i].W + _nodes[i + 1].W); _nodes.RemoveAt(i + 1); }
            else i++;
        }
        return true;
    }

    int FitAt(int index, int w, int h)
    {
        int x = _nodes[index].X;
        if (x + w > _width) return -1;
        int remaining = w, top = 0;
        for (int i = index; remaining > 0; i++)
        {
            if (i >= _nodes.Count) return -1;
            top = Math.Max(top, _nodes[i].Y);
            if (top + h > _height) return -1;
            remaining -= _nodes[i].W;
        }
        return top;
    }
}
