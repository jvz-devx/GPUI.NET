// Grid track sizing functions (CSS Grid 1 §7.2: <track-size> = <track-breadth> | minmax(<inflexible-breadth>, <track-breadth>)),
// and the parser behind GridTemplate.Parse, which reads both CSS track lists ("200px 1fr", "repeat(3, minmax(0, 1fr))") and the
// WPF/Avalonia column-definition form ("Auto,*", "200,2*").
using System.Globalization;
using System.Text;

namespace Gpx;

/// <summary>Kind of a <see cref="GridBreadth"/>.</summary>
public enum GridBreadthKind
{
    /// <summary>A length: pixels, rems or a fraction of the grid container's inner size.</summary>
    Length,
    /// <summary>auto: as a minimum, the items' automatic minimum size (usually their min-content size); as a maximum, their
    /// max-content size, and the track also takes a share of leftover space.</summary>
    Auto,
    /// <summary>min-content: the largest min-content contribution of the track's items.</summary>
    MinContent,
    /// <summary>max-content: the largest max-content contribution of the track's items.</summary>
    MaxContent,
    /// <summary>A flexible share of the free space, in fr (only valid as a track's maximum).</summary>
    Fr,
}

/// <summary>One end of a grid track's size range (CSS &lt;track-breadth&gt;): a length, auto, min-content, max-content or, as a
/// maximum only, a flexible share of the free space in fr. Floats and <see cref="Gpx.Length"/>s convert to fixed breadths.</summary>
/// <param name="Kind">What the breadth measures.</param>
/// <param name="Length">The length for <see cref="GridBreadthKind.Length"/>; ignored otherwise.</param>
/// <param name="Factor">The flex factor for <see cref="GridBreadthKind.Fr"/>; ignored otherwise.</param>
public readonly record struct GridBreadth(GridBreadthKind Kind, Length Length = default, float Factor = 0)
{
    /// <summary>auto.</summary>
    public static readonly GridBreadth Auto = new(GridBreadthKind.Auto);
    /// <summary>min-content.</summary>
    public static readonly GridBreadth MinContent = new(GridBreadthKind.MinContent);
    /// <summary>max-content.</summary>
    public static readonly GridBreadth MaxContent = new(GridBreadthKind.MaxContent);
    /// <summary>A fixed length; <see cref="Length.Auto"/> gives <see cref="Auto"/>.</summary>
    /// <param name="length">Pixels, rems, or a fraction of the grid container's inner size (1 = 100%).</param>
    /// <returns>The breadth.</returns>
    public static GridBreadth Fixed(Length length) => length.IsAuto ? Auto : new(GridBreadthKind.Length, length);
    /// <summary>A flexible share of the free space (CSS <c>fr</c>), valid only as a track's maximum.</summary>
    /// <param name="factor">The flex factor; tracks share free space in proportion to it. Must be finite and not negative.</param>
    /// <returns>The breadth.</returns>
    public static GridBreadth Fr(float factor = 1) =>
        float.IsFinite(factor) && factor >= 0 ? new(GridBreadthKind.Fr, default, factor) : throw new ArgumentOutOfRangeException(nameof(factor), factor, "A flex factor must be finite and not negative.");
    /// <summary>A fixed length.</summary>
    /// <param name="length">The length.</param>
    /// <returns><see cref="Fixed(Gpx.Length)"/> of <paramref name="length"/>.</returns>
    public static implicit operator GridBreadth(Length length) => Fixed(length);
    /// <summary>A fixed length in logical pixels.</summary>
    /// <param name="px">Logical pixels.</param>
    /// <returns><see cref="Fixed(Gpx.Length)"/> of <paramref name="px"/> pixels.</returns>
    public static implicit operator GridBreadth(float px) => Fixed(px);

    /// <summary>The CSS form: <c>200px</c>, <c>2rem</c>, <c>50%</c>, <c>auto</c>, <c>min-content</c>, <c>max-content</c> or <c>1fr</c>.</summary>
    /// <returns>The CSS text.</returns>
    public override string ToString() => Kind switch
    {
        GridBreadthKind.Auto => "auto",
        GridBreadthKind.MinContent => "min-content",
        GridBreadthKind.MaxContent => "max-content",
        GridBreadthKind.Fr => Number(Factor) + "fr",
        _ => Length.Kind switch
        {
            LengthKind.Rems => Number(Length.Value) + "rem",
            LengthKind.Fraction => Number(Length.Value * 100) + "%",
            _ => Number(Length.Value) + "px",
        },
    };

    static string Number(float v) => v.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>The size of one grid track (CSS &lt;track-size&gt;): at least <see cref="Min"/> and at most <see cref="Max"/>, as
/// <c>minmax(min, max)</c>. Use the factories: <see cref="Px"/> or <see cref="Fixed"/> for a fixed size, <see cref="Auto"/> to fit
/// the content, <see cref="Fr"/> for a share of the free space, <see cref="MinMax"/> for a range.</summary>
/// <param name="Min">The minimum; <see cref="GridBreadthKind.Fr"/> is not allowed here.</param>
/// <param name="Max">The maximum.</param>
public readonly record struct GridTrack(GridBreadth Min, GridBreadth Max)
{
    /// <summary>auto: as wide as its content needs, and a share of leftover space when no track is flexible.</summary>
    public static readonly GridTrack Auto = new(GridBreadth.Auto, GridBreadth.Auto);
    /// <summary>min-content: as narrow as its content can get.</summary>
    public static readonly GridTrack MinContent = new(GridBreadth.MinContent, GridBreadth.MinContent);
    /// <summary>max-content: as wide as its content without wrapping.</summary>
    public static readonly GridTrack MaxContent = new(GridBreadth.MaxContent, GridBreadth.MaxContent);
    /// <summary>A fixed size in logical pixels (CSS <c>200px</c>).</summary>
    /// <param name="px">Logical pixels.</param>
    /// <returns>The track.</returns>
    public static GridTrack Px(float px) => Fixed(Length.Px(px));
    /// <summary>A fixed size (CSS <c>200px</c>, <c>10rem</c>, <c>25%</c>). A fraction of an axis without a definite size acts
    /// as auto.</summary>
    /// <param name="length">Pixels, rems or a fraction of the grid container's inner size (1 = 100%).</param>
    /// <returns>The track.</returns>
    public static GridTrack Fixed(Length length) => new(GridBreadth.Fixed(length), GridBreadth.Fixed(length));
    /// <summary>A share of the free space (CSS <c>1fr</c>, which is <c>minmax(auto, 1fr)</c>: never narrower than its content's
    /// automatic minimum). Use <c>MinMax(0, GridBreadth.Fr())</c> for a track that may shrink below its content.</summary>
    /// <param name="factor">The flex factor; free space is shared in proportion to it.</param>
    /// <returns>The track.</returns>
    public static GridTrack Fr(float factor = 1) => new(GridBreadth.Auto, GridBreadth.Fr(factor));
    /// <summary>A track between <paramref name="min"/> and <paramref name="max"/> (CSS <c>minmax(min, max)</c>).</summary>
    /// <param name="min">The minimum; must not be fr.</param>
    /// <param name="max">The maximum.</param>
    /// <returns>The track.</returns>
    public static GridTrack MinMax(GridBreadth min, GridBreadth max) =>
        min.Kind == GridBreadthKind.Fr ? throw new ArgumentException("A grid track's minimum cannot be flexible (fr).", nameof(min)) : new(min, max);

    /// <summary>The CSS form: <c>200px</c>, <c>auto</c>, <c>1fr</c> or <c>minmax(100px, 1fr)</c>.</summary>
    /// <returns>The CSS text.</returns>
    public override string ToString() =>
        Min == Max ? Min.ToString()
        : Min.Kind == GridBreadthKind.Auto && Max.Kind == GridBreadthKind.Fr ? Max.ToString()
        : $"minmax({Min}, {Max})";
}

/// <summary>Parses grid track lists (GridTemplate.Parse).</summary>
static class GridTrackParser
{
    const int MaxTracks = ushort.MaxValue;

    internal static GridTrack[] Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var tracks = new List<GridTrack>();
        int pos = 0;
        ParseList(text, ref pos, tracks, endAt: '\0', inRepeat: false);
        if (tracks.Count == 0) throw new FormatException("A grid template needs at least one track.");
        return [.. tracks];
    }

    // repeat() cannot nest (CSS), so the parse is at most two levels deep whatever the input.
    static void ParseList(string text, ref int pos, List<GridTrack> tracks, char endAt, bool inRepeat)
    {
        while (true)
        {
            SkipSeparators(text, ref pos);
            if (pos >= text.Length) { if (endAt != '\0') throw Error(text, pos, $"missing '{endAt}'"); return; }
            if (text[pos] == endAt) return;
            if (text[pos] == ')') throw Error(text, pos, "unexpected ')'");
            string word = Word(text, ref pos);
            if (word.Equals("repeat", StringComparison.OrdinalIgnoreCase))
            {
                if (inRepeat) throw Error(text, pos - word.Length, "repeat() cannot be nested");
                ParseRepeat(text, ref pos, tracks);
            }
            else Add(tracks, word.Equals("minmax", StringComparison.OrdinalIgnoreCase) ? ParseMinMax(text, ref pos) : Single(text, pos, word), text, pos);
        }
    }

    static void Add(List<GridTrack> tracks, GridTrack track, string text, int pos)
    {
        if (tracks.Count >= MaxTracks) throw Error(text, pos, $"more than {MaxTracks} tracks");
        tracks.Add(track);
    }

    static void ParseRepeat(string text, ref int pos, List<GridTrack> tracks)
    {
        Expect(text, ref pos, '(');
        SkipSpace(text, ref pos);
        int at = pos;
        string count = Word(text, ref pos);
        if (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n > MaxTracks)
            throw Error(text, at, $"repeat count '{count}' must be a whole number from 1 to {MaxTracks}");
        SkipSpace(text, ref pos);
        Expect(text, ref pos, ',');
        var body = new List<GridTrack>();
        ParseList(text, ref pos, body, endAt: ')', inRepeat: true);
        pos++;
        if (body.Count == 0) throw Error(text, pos, "repeat() needs at least one track");
        for (int i = 0; i < n; i++) foreach (var t in body) Add(tracks, t, text, pos);
    }

    static GridTrack ParseMinMax(string text, ref int pos)
    {
        Expect(text, ref pos, '(');
        SkipSpace(text, ref pos);
        int at = pos;
        var min = Breadth(text, at, Word(text, ref pos));
        SkipSpace(text, ref pos);
        Expect(text, ref pos, ',');
        SkipSpace(text, ref pos);
        int at2 = pos;
        var max = Breadth(text, at2, Word(text, ref pos));
        SkipSpace(text, ref pos);
        Expect(text, ref pos, ')');
        if (min.Kind == GridBreadthKind.Fr) throw Error(text, at, "the minimum of minmax() cannot be flexible (fr)");
        return new GridTrack(min, max);
    }

    static GridTrack Single(string text, int end, string word)
    {
        var b = Breadth(text, end - word.Length, word);
        return b.Kind == GridBreadthKind.Fr ? new GridTrack(GridBreadth.Auto, b) : new GridTrack(b, b);
    }

    static GridBreadth Breadth(string text, int at, string word)
    {
        if (word.Length == 0) throw Error(text, at, "expected a track size");
        if (word.Equals("auto", StringComparison.OrdinalIgnoreCase)) return GridBreadth.Auto;
        if (word.Equals("min-content", StringComparison.OrdinalIgnoreCase)) return GridBreadth.MinContent;
        if (word.Equals("max-content", StringComparison.OrdinalIgnoreCase)) return GridBreadth.MaxContent;
        if (word == "*") return GridBreadth.Fr(1);
        (string number, string unit) = SplitUnit(word);
        if (!float.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float v) || !float.IsFinite(v))
            throw Error(text, at, $"'{word}' is not a track size (auto, min-content, max-content, 200, 200px, 10rem, 25%, 1fr, *, 2*)");
        return unit.ToLowerInvariant() switch
        {
            "" or "px" => GridBreadth.Fixed(Length.Px(v)),
            "rem" => GridBreadth.Fixed(Length.Rems(v)),
            "%" => GridBreadth.Fixed(Length.Fraction(v / 100)),
            "fr" or "*" => GridBreadth.Fr(v),
            _ => throw Error(text, at, $"unknown unit '{unit}' in '{word}' (px, rem, %, fr or *)"),
        };
    }

    static (string Number, string Unit) SplitUnit(string word)
    {
        int i = 0;
        while (i < word.Length && (char.IsAsciiDigit(word[i]) || word[i] == '.')) i++;
        return (word[..i], word[i..]);
    }

    // A word runs to the next separator or parenthesis.
    static string Word(string text, ref int pos)
    {
        int start = pos;
        while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && text[pos] is not (',' or '(' or ')')) pos++;
        return text[start..pos];
    }

    static void Expect(string text, ref int pos, char c)
    {
        if (pos >= text.Length || text[pos] != c) throw Error(text, pos, $"expected '{c}'");
        pos++;
    }

    static void SkipSpace(string text, ref int pos) { while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++; }
    static void SkipSeparators(string text, ref int pos) { while (pos < text.Length && (char.IsWhiteSpace(text[pos]) || text[pos] == ',')) pos++; }

    static FormatException Error(string text, int pos, string what) => new($"Grid template \"{text}\" at {pos}: {what}.");

    internal static string Format(ReadOnlySpan<GridTrack> tracks)
    {
        var sb = new StringBuilder();
        foreach (var t in tracks) { if (sb.Length > 0) sb.Append(' '); sb.Append(t.ToString()); }
        return sb.ToString();
    }
}
