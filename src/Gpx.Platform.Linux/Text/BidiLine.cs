// Caret / hit-test map for a shaped line with mixed directions. LinuxTextSystem.LayoutLine records, per cluster (the
// smallest UTF-16 range the shaper keeps together: a grapheme, or a ligature such as Arabic lam-alef), its logical range, its
// horizontal extent on the line and its direction. The core's ShapedLine (src/Gpx/Text) maps caret ↔ x assuming
// left-to-right glyph order; this map is the bidi-aware version.
// Conventions (same as CoreText's primary caret): the caret for index i sits at the LEADING edge of the cluster that starts at i
// (left edge for LTR, right edge for RTL); index == Text.Length sits at the TRAILING edge of the last logical cluster.
using System.Globalization;

namespace Gpx.Platform.Linux.Text;

/// <summary>One shaped cluster: UTF-16 range [Start, End), horizontal extent [X0, X1) in logical px, and direction.</summary>
internal readonly record struct BidiCluster(int Start, int End, float X0, float X1, bool Rtl);

/// <summary>Bidi-aware caret and hit-test mapping for a line laid out by <see cref="LinuxTextSystem.LayoutLine"/>.</summary>
/// <remarks>Every shaped line records one, but only callers of <see cref="LinuxTextSystem.GetBidiLine"/> read it, so the logical cluster
/// list, the visual order, the grapheme boundaries and all-zero levels are built on first use. Each is computed from immutable inputs
/// and published once, so concurrent readers see the same arrays.</remarks>
internal sealed class BidiLine
{
    readonly (BidiCluster[] Clusters, float X)[] _pieces; // shaped segments in visual order: clusters relative to the segment, its x
    byte[]? _levels;
    BidiCluster[]? _clusters;   // logical order (by Start)
    int[]? _visual;             // cluster indices sorted by X0
    bool[]? _boundary;          // text-element (grapheme) boundaries, length Text.Length + 1

    /// <summary>A line of segments in visual order, each with its clusters (logical order, x relative to the segment) and its x on the
    /// line; levels null means all 0.</summary>
    internal BidiLine(string text, int paragraphLevel, byte[]? levels, (BidiCluster[] Clusters, float X)[] pieces, float width)
    {
        Text = text; ParagraphLevel = paragraphLevel; _levels = levels; _pieces = pieces; Width = width;
    }

    static T Publish<T>(ref T? field, T value) where T : class => Interlocked.CompareExchange(ref field, value, null) ?? value;

    BidiCluster[] Sorted => _clusters ?? Publish(ref _clusters, BuildClusters());
    int[] Visual => _visual ?? Publish(ref _visual, BuildVisual(Sorted));
    bool[] Boundary => _boundary ?? Publish(ref _boundary, BuildBoundary(Text));

    BidiCluster[] BuildClusters()
    {
        var clusters = new List<BidiCluster>();
        foreach (var (piece, x) in _pieces)
            foreach (var c in piece) clusters.Add(c with { X0 = c.X0 + x, X1 = c.X1 + x });
        clusters.Sort((a, b) => a.Start.CompareTo(b.Start));
        return [.. clusters];
    }

    static int[] BuildVisual(BidiCluster[] clusters) =>
        Enumerable.Range(0, clusters.Length).OrderBy(i => clusters[i].X0).ThenBy(i => clusters[i].X1).ToArray();

    static bool[] BuildBoundary(string text)
    {
        var boundary = new bool[text.Length + 1];
        boundary[0] = boundary[text.Length] = true;
        for (int i = 0; i < text.Length;)
        {
            int len = StringInfo.GetNextTextElementLength(text.AsSpan(i));
            i += Math.Max(1, len);
            if (i <= text.Length) boundary[i] = true;
        }
        return boundary;
    }

    /// <summary>The laid-out text.</summary>
    public string Text { get; }
    /// <summary>0 = LTR paragraph, 1 = RTL paragraph (rules P2/P3 of UAX #9).</summary>
    public int ParagraphLevel { get; }
    /// <summary>Resolved level per UTF-16 code unit (odd = RTL).</summary>
    public byte[] Levels => _levels ?? Publish(ref _levels, new byte[Text.Length]);
    /// <summary>Line width in logical px.</summary>
    public float Width { get; }
    /// <summary>Clusters in logical order.</summary>
    public IReadOnlyList<BidiCluster> Clusters => Sorted;
    /// <summary>Cluster start indices in visual (left-to-right) order.</summary>
    public int[] VisualClusterStarts() { var clusters = Sorted; return Visual.Select(i => clusters[i].Start).ToArray(); }

    int ClusterAt(int index)
    {
        var clusters = Sorted;
        int lo = 0, hi = clusters.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            var c = clusters[mid];
            if (index < c.Start) hi = mid - 1;
            else if (index >= c.End) lo = mid + 1;
            else return mid;
        }
        return -1;
    }

    /// <summary>Caret x for a UTF-16 index. See the file header for edge conventions.</summary>
    public float XForIndex(int index)
    {
        var clusters = Sorted;
        if (clusters.Length == 0) return 0;
        if (index >= Text.Length) { var last = clusters[^1]; return last.Rtl ? last.X0 : last.X1; }
        int k = ClusterAt(Math.Max(0, index));
        if (k < 0) return 0;
        var c = clusters[k];
        float frac = c.End > c.Start ? (float)(index - c.Start) / (c.End - c.Start) : 0;
        float w = c.X1 - c.X0;
        return c.Rtl ? c.X1 - frac * w : c.X0 + frac * w;
    }

    /// <summary>Start index of the cluster under x, or null when x is outside [0, Width).</summary>
    public int? IndexForX(float x)
    {
        if (x < 0 || x >= Width) return null;
        var clusters = Sorted;
        foreach (var k in Visual) { var c = clusters[k]; if (x >= c.X0 && x < c.X1) return c.Start; }
        return null;
    }

    /// <summary>The caret index whose caret position is closest to x (clicks left of the line go to its visual left end, right of
    /// it to the visual right end; inside a cluster the nearer edge wins, in the cluster's own direction).</summary>
    public int ClosestIndexForX(float x)
    {
        var clusters = Sorted;
        if (clusters.Length == 0) return 0;
        var visual = Visual; var boundary = Boundary;
        var left = clusters[visual[0]]; var right = clusters[visual[^1]];
        if (x <= left.X0) return left.Rtl ? left.End : left.Start;
        if (x >= right.X1) return right.Rtl ? right.Start : right.End;
        foreach (var k in visual)
        {
            var c = clusters[k];
            if (!(x >= c.X0 && x < c.X1)) continue;
            // Candidate caret positions inside the cluster: its grapheme boundaries, spread evenly across the extent.
            int best = c.Start; float bestD = float.MaxValue;
            for (int i = c.Start; i <= c.End; i++)
            {
                if (!boundary[i]) continue;
                float frac = c.End > c.Start ? (float)(i - c.Start) / (c.End - c.Start) : 0;
                float cx = c.Rtl ? c.X1 - frac * (c.X1 - c.X0) : c.X0 + frac * (c.X1 - c.X0);
                float d = MathF.Abs(cx - x);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }
        // x fell into a gap between clusters (zero-width clusters only): nearest leading edge.
        int bi = 0; float bd = float.MaxValue;
        for (int i = 0; i <= Text.Length; i++) { if (!boundary[i]) continue; float d = MathF.Abs(XForIndex(i) - x); if (d < bd) { bd = d; bi = i; } }
        return bi;
    }
}
