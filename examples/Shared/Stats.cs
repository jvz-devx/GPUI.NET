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
        return new Summary(s.Length, sum / s.Length, Pct(s, 0.50), Pct(s, 0.95), Pct(s, 0.99), s[0], s[^1]);
    }

    // nearest-rank percentile
    static double Pct(double[] sorted, double p)
    {
        int rank = (int)Math.Ceiling(p * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}

/// <summary>Fixed-size ring of recent frame times for the on-screen stats panel.</summary>
public sealed class FrameRing(int capacity = 120)
{
    readonly double[] _v = new double[capacity];
    int _n, _i;
    public long Total { get; private set; }
    public void Add(double ms) { _v[_i] = ms; _i = (_i + 1) % _v.Length; if (_n < _v.Length) _n++; Total++; }
    public int Count => _n;
    public double Last => _n == 0 ? 0 : _v[(_i - 1 + _v.Length) % _v.Length];
    public double Mean { get { if (_n == 0) return 0; double s = 0; for (int k = 0; k < _n; k++) s += _v[k]; return s / _n; } }
    public double Max { get { double m = 0; for (int k = 0; k < _n; k++) m = Math.Max(m, _v[k]); return m; } }
    /// <summary>Oldest → newest.</summary>
    public IEnumerable<double> Values { get { for (int k = 0; k < _n; k++) yield return _v[(_i - _n + k + _v.Length) % _v.Length]; } }
}
