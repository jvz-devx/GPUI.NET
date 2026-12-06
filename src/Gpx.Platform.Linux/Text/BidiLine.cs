// Caret / hit-test map for a shaped line with mixed directions (agent L2). LinuxTextSystem.LayoutLine records, per cluster (the
// smallest UTF-16 range the shaper keeps together: a grapheme, or a ligature such as Arabic lam-alef), its logical range, its
// horizontal extent on the line and its direction. The core's ShapedLine (src/Gpx/Text, agent B) maps caret ↔ x assuming
// left-to-right glyph order; this map is the bidi-aware version (see coord/issues/L2-bidi-caret-for-B.md).
// Conventions (same as CoreText's primary caret): the caret for index i sits at the LEADING edge of the cluster that starts at i
// (left edge for LTR, right edge for RTL); index == Text.Length sits at the TRAILING edge of the last logical cluster.
using System.Globalization;

namespace Gpx.Platform.Linux.Text;

/// <summary>One shaped cluster: UTF-16 range [Start, End), horizontal extent [X0, X1) in logical px, and direction.</summary>
public readonly record struct BidiCluster(int Start, int End, float X0, float X1, bool Rtl);

/// <summary>Bidi-aware caret and hit-test mapping for a line laid out by <see cref="LinuxTextSystem.LayoutLine"/>.</summary>
public sealed class BidiLine
{
    readonly BidiCluster[] _clusters;   // logical order (by Start)
    readonly int[] _visual;             // cluster indices sorted by X0
    readonly bool[] _boundary;          // text-element (grapheme) boundaries, length Text.Length + 1

    internal BidiLine(string text, int paragraphLevel, byte[] levels, List<BidiCluster> clusters, float width)
    {
        Text = text; ParagraphLevel = paragraphLevel; Levels = levels; Width = width;
        clusters.Sort((a, b) => a.Start.CompareTo(b.Start));
        _clusters = [.. clusters];
        _visual = Enumerable.Range(0, _clusters.Length).OrderBy(i => _clusters[i].X0).ThenBy(i => _clusters[i].X1).ToArray();
        _boundary = new bool[text.Length + 1];
        _boundary[0] = _boundary[text.Length] = true;
        for (int i = 0; i < text.Length;)
        {
            int len = StringInfo.GetNextTextElementLength(text.AsSpan(i));
            i += Math.Max(1, len);
            if (i <= text.Length) _boundary[i] = true;
        }
    }

    /// <summary>The laid-out text.</summary>
    public string Text { get; }
    /// <summary>0 = LTR paragraph, 1 = RTL paragraph (rules P2/P3 of UAX #9).</summary>
    public int ParagraphLevel { get; }
    /// <summary>Resolved level per UTF-16 code unit (odd = RTL).</summary>
    public byte[] Levels { get; }
    /// <summary>Line width in logical px.</summary>
    public float Width { get; }
    /// <summary>Clusters in logical order.</summary>
    public IReadOnlyList<BidiCluster> Clusters => _clusters;
    /// <summary>Cluster start indices in visual (left-to-right) order.</summary>
    public int[] VisualClusterStarts() => _visual.Select(i => _clusters[i].Start).ToArray();

    int ClusterAt(int index)
    {
        int lo = 0, hi = _clusters.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            var c = _clusters[mid];
            if (index < c.Start) hi = mid - 1;
            else if (index >= c.End) lo = mid + 1;
            else return mid;
        }
        return -1;
    }

    /// <summary>Caret x for UTF-16 index (see the file header for the leading/trailing edge convention).</summary>
    public float XForIndex(int index)
    {
        if (_clusters.Length == 0) return 0;
        if (index >= Text.Length) { var last = _clusters[^1]; return last.Rtl ? last.X0 : last.X1; }
        int k = ClusterAt(Math.Max(0, index));
        if (k < 0) return 0;
        var c = _clusters[k];
        float frac = c.End > c.Start ? (float)(index - c.Start) / (c.End - c.Start) : 0;
        float w = c.X1 - c.X0;
        return c.Rtl ? c.X1 - frac * w : c.X0 + frac * w;
    }

    /// <summary>Start index of the cluster under x, or null when x is outside [0, Width).</summary>
    public int? IndexForX(float x)
    {
        if (x < 0 || x >= Width) return null;
        foreach (var k in _visual) { var c = _clusters[k]; if (x >= c.X0 && x < c.X1) return c.Start; }
        return null;
    }

    /// <summary>The caret index whose caret position is closest to x (clicks left of the line go to its visual left end, right of
    /// it to the visual right end; inside a cluster the nearer edge wins, in the cluster's own direction).</summary>
    public int ClosestIndexForX(float x)
    {
        if (_clusters.Length == 0) return 0;
        var left = _clusters[_visual[0]]; var right = _clusters[_visual[^1]];
        if (x <= left.X0) return left.Rtl ? left.End : left.Start;
        if (x >= right.X1) return right.Rtl ? right.Start : right.End;
        foreach (var k in _visual)
        {
            var c = _clusters[k];
            if (!(x >= c.X0 && x < c.X1)) continue;
            // Candidate caret positions inside the cluster: its grapheme boundaries, spread evenly across the extent.
            int best = c.Start; float bestD = float.MaxValue;
            for (int i = c.Start; i <= c.End; i++)
            {
                if (!_boundary[i]) continue;
                float frac = c.End > c.Start ? (float)(i - c.Start) / (c.End - c.Start) : 0;
                float cx = c.Rtl ? c.X1 - frac * (c.X1 - c.X0) : c.X0 + frac * (c.X1 - c.X0);
                float d = MathF.Abs(cx - x);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }
        // x fell into a gap between clusters (zero-width clusters only): nearest leading edge.
        int bi = 0; float bd = float.MaxValue;
        for (int i = 0; i <= Text.Length; i++) { if (!_boundary[i]) continue; float d = MathF.Abs(XForIndex(i) - x); if (d < bd) { bd = d; bi = i; } }
        return bi;
    }
}
