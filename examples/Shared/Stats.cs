namespace Gpx.Examples;

/// <summary>Summary statistics over frame-time samples (milliseconds).</summary>
public readonly record struct Summary(int Count, double Mean, double P50, double P95, double P99, double Min, double Max)
{
    public static Summary Of(IReadOnlyList<double> samples)
    {
        if (samples.Count == 0) return default;
        var s = samples.ToArray();
        Array.Sort(s);
        double sum = 0;
        foreach (var v in s) sum += v;
        return new Summary(s.Length, sum / s.Length, Percentile(s, 0.50), Percentile(s, 0.95), Percentile(s, 0.99), s[0], s[^1]);
    }

    // nearest-rank percentile
    internal static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        int rank = (int)Math.Ceiling(p * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}
