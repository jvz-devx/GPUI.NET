using System.Globalization;

namespace Gpx.Testing;

/// <summary>Seeded property checks for regression tests. <c>Prop.ForAll(g =&gt; (g.Int(0, 9), g.Float(-1, 1)), x =&gt; { ... })</c>
/// runs the check on <see cref="DefaultCases"/> generated inputs. The run is deterministic: case i uses a seed derived from the
/// test-chosen base seed (or <c>GPX_PROP_SEED</c>) and i, so a pr-check run always sees the same inputs. A failure names the input
/// and its case seed; rerun just that input with <c>GPX_PROP_SEED=&lt;case seed&gt; GPX_PROP_CASES=1</c>.
/// <c>GPX_PROP_CASES</c> raises or lowers the case count for local fuzzing.</summary>
public static class Prop
{
    public const int DefaultCases = 200;
    public const ulong DefaultSeed = 0x6770785F70726F70;

    public static void ForAll<T>(Func<Gen, T> generate, Action<T> check, int cases = DefaultCases, ulong seed = DefaultSeed)
    {
        ArgumentNullException.ThrowIfNull(generate);
        ArgumentNullException.ThrowIfNull(check);
        TestRunner.RequireSynchronous(check);
        bool replay = TryEnv("GPX_PROP_SEED", out ulong envSeed);
        if (replay) seed = envSeed;
        if (TryEnv("GPX_PROP_CASES", out ulong envCases) && envCases > 0) cases = (int)Math.Min(envCases, int.MaxValue);
        for (int i = 0; i < cases; i++)
        {
            // With GPX_PROP_SEED and one case, the given seed is the case seed itself, so a reported case replays exactly.
            ulong caseSeed = replay && cases == 1 ? seed : Gen.Mix(seed + (ulong)i * 0x9E3779B97F4A7C15UL);
            var g = new Gen(caseSeed);
            T input = generate(g);
            try { check(input); }
            catch (TestSkippedException) { throw; }
            catch (Exception e)
            {
                string detail = e is AssertionException ? e.Message : e.GetType().Name + ": " + e.Message;
                throw new AssertionException(
                    $"property failed on case {i + 1}/{cases} (replay: GPX_PROP_SEED=0x{caseSeed:x16} GPX_PROP_CASES=1) " +
                    $"input <{Describe(input)}>: {detail}");
            }
        }
    }

    static bool TryEnv(string name, out ulong value)
    {
        value = 0;
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        raw = raw.Trim();
        return raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.TryParse(raw.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    static string Describe<T>(T value) => value switch
    {
        null => "null",
        string s => "\"" + s + "\"",
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        System.Collections.IEnumerable e and not string => "[" + string.Join(", ", e.Cast<object?>().Select(x => Describe(x))) + "]",
        System.Runtime.CompilerServices.ITuple t => "(" + string.Join(", ", Enumerable.Range(0, t.Length).Select(i => Describe(t[i]))) + ")",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}

/// <summary>Input generator for <see cref="Prop.ForAll"/> (SplitMix64, the same sequence on every OS and runtime). Integer and
/// float draws pick a range edge or zero about one time in eight, where off-by-one and sign bugs live.</summary>
public sealed class Gen(ulong seed)
{
    ulong _state = seed;

    internal static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public ulong NextULong() => Mix(_state += 0x9E3779B97F4A7C15UL);

    /// <summary>A uniform double in [0, 1).</summary>
    public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

    public bool Bool() => (NextULong() & 1) != 0;

    /// <summary>True with probability <paramref name="p"/>.</summary>
    public bool Chance(double p) => NextDouble() < p;

    /// <summary>An int in [min, max], both inclusive.</summary>
    public int Int(int min, int max)
    {
        if (min > max) throw new ArgumentException($"min {min} > max {max}");
        if ((NextULong() & 7) == 0)
        {
            switch (NextULong() % 3)
            {
                case 0: return min;
                case 1: return max;
                default: if (min <= 0 && 0 <= max) return 0; break;
            }
        }
        ulong span = (ulong)((long)max - min) + 1;
        return (int)((long)min + (long)(NextULong() % span));
    }

    /// <summary>A finite float in [min, max].</summary>
    public float Float(float min, float max)
    {
        if (!float.IsFinite(min) || !float.IsFinite(max) || min > max) throw new ArgumentException($"bad float range [{min}, {max}]");
        if ((NextULong() & 7) == 0)
        {
            switch (NextULong() % 3)
            {
                case 0: return min;
                case 1: return max;
                default: if (min <= 0 && 0 <= max) return 0; break;
            }
        }
        return Math.Clamp((float)(min + (max - (double)min) * NextDouble()), min, max);
    }

    /// <summary>One of <paramref name="items"/>.</summary>
    public T Pick<T>(params T[] items)
    {
        if (items.Length == 0) throw new ArgumentException("nothing to pick from");
        return items[(int)(NextULong() % (ulong)items.Length)];
    }

    /// <summary>A list of <paramref name="minLength"/> to <paramref name="maxLength"/> items.</summary>
    public List<T> List<T>(int minLength, int maxLength, Func<Gen, T> item)
    {
        int n = Int(minLength, maxLength);
        var list = new List<T>(n);
        for (int i = 0; i < n; i++) list.Add(item(this));
        return list;
    }

    /// <summary>A string of <paramref name="minLength"/> to <paramref name="maxLength"/> chars drawn from
    /// <paramref name="alphabet"/> (defaults to ASCII letters, digits, space, newline, tab, an accented letter, a CJK char and a
    /// surrogate-pair emoji; a pair counts as two chars and is never split).</summary>
    public string String(int minLength, int maxLength, string? alphabet = null)
    {
        int n = Int(minLength, maxLength);
        var sb = new System.Text.StringBuilder(n);
        if (alphabet is not null)
        {
            if (alphabet.Length == 0) throw new ArgumentException("empty alphabet");
            for (int i = 0; i < n; i++) sb.Append(alphabet[(int)(NextULong() % (ulong)alphabet.Length)]);
            return sb.ToString();
        }
        while (sb.Length < n)
        {
            switch (NextULong() % 16)
            {
                case 0: sb.Append(' '); break;
                case 1: sb.Append('\n'); break;
                case 2: sb.Append('\t'); break;
                case 3: sb.Append('é'); break;
                case 4: sb.Append('漢'); break;
                case 5: if (sb.Length + 2 <= n) sb.Append("😀"); else sb.Append('z'); break;
                default: sb.Append("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"[(int)(NextULong() % 62)]); break;
            }
        }
        return sb.ToString();
    }
}
