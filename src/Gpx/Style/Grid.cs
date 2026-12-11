// Grid style model (GPUI: style.rs grid_cols/grid_rows/grid_location, styled.rs grid helpers; Taffy grid semantics).
namespace Gpx;

/// <summary>Minimum size of generated grid tracks (GPUI: TemplateColumnMinSize).</summary>
public enum GridTemplateMinSize
{
    /// <summary>Tracks may shrink to zero: repeat(n, minmax(0, 1fr)).</summary>
    Zero,
    /// <summary>Tracks are at least the min-content width of their items: repeat(n, minmax(min-content, 1fr)).</summary>
    MinContent,
    /// <summary>Tracks are at least the max-content width of their items: repeat(n, minmax(max-content, 1fr)).</summary>
    MaxContent,
}

/// <summary>The explicit tracks of a grid axis. Either <see cref="Repeat"/> equal flexible tracks with the given minimum (GPUI:
/// GridTemplate, <c>repeat(n, minmax(min, 1fr))</c>), or a list of tracks of any size from <see cref="Of"/> or <see cref="Parse"/>:
/// <c>GridTemplate.Parse("200, *")</c> for a fixed sidebar beside a flexible column, <c>"Auto, *"</c> for labels beside fields.
/// Templates compare by value.</summary>
/// <param name="Repeat">The number of equal flexible tracks. For a track list it is the number of tracks; setting it (with
/// <c>with</c>) makes the template the equal-tracks form.</param>
/// <param name="MinSize">The minimum of the equal flexible tracks; a track list does not use it.</param>
public readonly record struct GridTemplate(ushort Repeat, GridTemplateMinSize MinSize = GridTemplateMinSize.Zero)
{
    // One reference, so the struct stays 8 bytes: every Style and StyleRefinement holds two templates inline. null is
    // repeat(0, ...) with a zero minimum (the default), an EqualTracks the equal-tracks form, a GridTrack[] a track list.
    readonly object? _data = EqualTracks.Of(Repeat, MinSize);

    GridTemplate(GridTrack[] tracks) : this(0) => _data = tracks;

    /// <summary>The number of equal flexible tracks, or of the tracks in a list.</summary>
    public ushort Repeat
    {
        get => _data switch { GridTrack[] t => (ushort)t.Length, EqualTracks e => e.Repeat, _ => 0 };
        init => _data = EqualTracks.Of(value, MinSize);
    }

    /// <summary>The minimum of the equal flexible tracks; <see cref="GridTemplateMinSize.Zero"/> for a track list.</summary>
    public GridTemplateMinSize MinSize
    {
        get => _data is EqualTracks e ? e.MinSize : GridTemplateMinSize.Zero;
        init => _data = EqualTracks.Of(Repeat, value);
    }

    /// <summary>The equal-tracks form, shared per (repeat, minimum) so that GridCols(n) on every render allocates nothing.</summary>
    sealed class EqualTracks(ushort repeat, GridTemplateMinSize minSize)
    {
        const int MaxCached = 1024;
        static readonly System.Collections.Concurrent.ConcurrentDictionary<(ushort, GridTemplateMinSize), EqualTracks> s_cache = new();
        public readonly ushort Repeat = repeat;
        public readonly GridTemplateMinSize MinSize = minSize;

        public static EqualTracks? Of(ushort repeat, GridTemplateMinSize minSize)
        {
            if (repeat == 0 && minSize == GridTemplateMinSize.Zero) return null;
            if (s_cache.TryGetValue((repeat, minSize), out var cached)) return cached;
            // Bounded: past MaxCached distinct forms each template gets its own object (equality is by value either way).
            return s_cache.Count < MaxCached ? s_cache.GetOrAdd((repeat, minSize), static k => new EqualTracks(k.Item1, k.Item2)) : new EqualTracks(repeat, minSize);
        }
    }

    /// <summary>A template of the given tracks, in order: <c>GridTemplate.Of(GridTrack.Px(200), GridTrack.Fr())</c>.</summary>
    /// <param name="tracks">One to 65535 tracks; the template keeps a copy.</param>
    /// <returns>The template.</returns>
    public static GridTemplate Of(params ReadOnlySpan<GridTrack> tracks)
    {
        if (tracks.IsEmpty) throw new ArgumentException("A grid template needs at least one track.", nameof(tracks));
        if (tracks.Length > ushort.MaxValue) throw new ArgumentException($"A grid template has at most {ushort.MaxValue} tracks.", nameof(tracks));
        foreach (var t in tracks)
        {
            if (t.Min.Kind == GridBreadthKind.Fr) throw new ArgumentException("A grid track's minimum cannot be flexible (fr).", nameof(tracks));
            if (t.Max.Kind == GridBreadthKind.Fr && !(float.IsFinite(t.Max.Factor) && t.Max.Factor >= 0))
                throw new ArgumentException("A flex factor must be finite and not negative.", nameof(tracks));
        }
        return new GridTemplate(tracks.ToArray());
    }

    /// <summary>Reads a track list in CSS syntax (<c>200px 1fr</c>, <c>auto minmax(100px, 2fr)</c>, <c>repeat(3, 1fr)</c>) or in
    /// the WPF/Avalonia column-definition form (<c>Auto,*</c>, <c>200,2*</c>). Tracks are separated by commas or spaces. A bare
    /// number is pixels; units are px, rem, % (of the grid's inner size) and fr; <c>*</c> is 1fr and <c>2*</c> is 2fr; keywords
    /// are auto, min-content and max-content, in any case.</summary>
    /// <param name="template">The track list.</param>
    /// <returns>The template.</returns>
    /// <exception cref="FormatException">The text is not a track list; the message names the position.</exception>
    public static GridTemplate Parse(string template) => new(GridTrackParser.Parse(template));

    /// <summary>The number of explicit tracks.</summary>
    public int Count => Repeat;

    /// <summary>Track <paramref name="index"/>: from the list, or <c>minmax(MinSize, 1fr)</c> for the equal-tracks form.</summary>
    /// <param name="index">From 0 to <see cref="Count"/> - 1.</param>
    public GridTrack this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            if (_data is GridTrack[] t) return t[index];
            var min = MinSize switch { GridTemplateMinSize.MinContent => GridBreadth.MinContent, GridTemplateMinSize.MaxContent => GridBreadth.MaxContent, _ => GridBreadth.Fixed(Length.Zero) };
            return new GridTrack(min, GridBreadth.Fr(1));
        }
    }

    /// <summary>The track list, or null for the equal-tracks form; the layout engine reads it without copying.</summary>
    internal GridTrack[]? Tracks => _data as GridTrack[];

    /// <summary>Equal when both are the same equal-tracks form or list the same tracks.</summary>
    /// <param name="other">The other template.</param>
    /// <returns>True when the templates describe the same tracks the same way.</returns>
    public bool Equals(GridTemplate other) =>
        ReferenceEquals(_data, other._data)
        || (_data is GridTrack[] a ? other._data is GridTrack[] b && a.AsSpan().SequenceEqual(b)
            : other._data is not GridTrack[] && Repeat == other.Repeat && MinSize == other.MinSize);

    /// <summary>A hash consistent with <see cref="Equals(GridTemplate)"/>.</summary>
    /// <returns>The hash.</returns>
    public override int GetHashCode()
    {
        if (_data is not GridTrack[] tracks) return HashCode.Combine(Repeat, MinSize);
        var h = new HashCode();
        foreach (var t in tracks) h.Add(t);
        return h.ToHashCode();
    }

    /// <summary>The CSS form: <c>repeat(3, minmax(0, 1fr))</c>, or the track list, such as <c>200px 1fr</c>.</summary>
    /// <returns>The CSS text.</returns>
    public override string ToString() => _data is GridTrack[] t ? GridTrackParser.Format(t)
        : $"repeat({Repeat}, minmax({MinSize switch { GridTemplateMinSize.MinContent => "min-content", GridTemplateMinSize.MaxContent => "max-content", _ => "0" }}, 1fr))";
}

/// <summary>Kind of a grid line placement.</summary>
public enum GridPlacementKind { /** <summary>Placed by the auto-placement algorithm.</summary> */ Auto, /** <summary>At a grid line (1-based; negative counts from the end).</summary> */ Line, /** <summary>Spans a number of tracks.</summary> */ Span }

/// <summary>Start or end of an item's placement (GPUI: GridPlacement): auto, a 1-based line (negative counts from the end), or a span.</summary>
public readonly record struct GridPlacement(GridPlacementKind Kind, short Value)
{
    /// <summary>Automatic placement.</summary>
    public static readonly GridPlacement Auto = new(GridPlacementKind.Auto, 0);
    /// <summary>Line n (1 = first line, -1 = last explicit line).</summary>
    public static GridPlacement Line(short n) => new(GridPlacementKind.Line, n);
    /// <summary>Span n tracks (at least 1; spans past short.MaxValue are short.MaxValue).</summary>
    public static GridPlacement Span(ushort n) => new(GridPlacementKind.Span, (short)Math.Clamp(n, (ushort)1, (ushort)short.MaxValue));
}

/// <summary>Start and end placement along one axis.</summary>
public readonly record struct GridLine(GridPlacement Start, GridPlacement End)
{
    /// <summary>Auto start and end.</summary>
    public static readonly GridLine Auto = new(GridPlacement.Auto, GridPlacement.Auto);
}

/// <summary>Where an item sits in its parent grid (GPUI: GridLocation).</summary>
public readonly record struct GridLocation(GridLine Column, GridLine Row)
{
    /// <summary>Auto-placed.</summary>
    public static readonly GridLocation Auto = new(GridLine.Auto, GridLine.Auto);
}

/// <summary>Grid fluent methods (upstream names: grid, grid_cols, col_span, ...).</summary>
public static class GridStyledExtensions
{
    static GridLocation Loc(IStyled e) => e.Style.GridLocation ?? GridLocation.Auto;
    /// <summary>display: grid (GPUI: grid).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Grid<T>(this T e) where T : IStyled { e.Style.Display = Display.Grid; return e; }
    /// <summary>n equal columns, minmax(0, 1fr) (GPUI: grid_cols).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of columns.</param>
    public static T GridCols<T>(this T e, ushort n) where T : IStyled { e.Style.GridCols = new GridTemplate(n); return e; }
    /// <summary>n equal columns at least their items' min-content width (GPUI: grid_cols_min_content).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of columns.</param>
    public static T GridColsMinContent<T>(this T e, ushort n) where T : IStyled { e.Style.GridCols = new GridTemplate(n, GridTemplateMinSize.MinContent); return e; }
    /// <summary>n equal columns at least their items' max-content width (GPUI: grid_cols_max_content).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of columns.</param>
    public static T GridColsMaxContent<T>(this T e, ushort n) where T : IStyled { e.Style.GridCols = new GridTemplate(n, GridTemplateMinSize.MaxContent); return e; }
    /// <summary>Columns from a track list: <c>.GridCols("200, *")</c> for a 200 px sidebar beside a flexible column,
    /// <c>.GridCols("Auto, *")</c> for labels beside fields. CSS (<c>200px 1fr</c>, <c>minmax(100px, 1fr)</c>) and WPF-style
    /// (<c>Auto,*,2*</c>) lists both work; see <see cref="GridTemplate.Parse"/>.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="template">The track list.</param>
    /// <exception cref="FormatException">The text is not a track list.</exception>
    public static T GridCols<T>(this T e, string template) where T : IStyled { e.Style.GridCols = GridTemplate.Parse(template); return e; }
    /// <summary>Columns from tracks, left to right: <c>.GridCols(GridTrack.Px(200), GridTrack.Fr())</c>.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="tracks">The tracks.</param>
    public static T GridCols<T>(this T e, params ReadOnlySpan<GridTrack> tracks) where T : IStyled { e.Style.GridCols = GridTemplate.Of(tracks); return e; }
    /// <summary>Rows from a track list such as <c>"Auto, *, Auto"</c> (header, body, footer); see <see cref="GridTemplate.Parse"/>.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="template">The track list.</param>
    /// <exception cref="FormatException">The text is not a track list.</exception>
    public static T GridRows<T>(this T e, string template) where T : IStyled { e.Style.GridRows = GridTemplate.Parse(template); return e; }
    /// <summary>Rows from tracks, top to bottom: <c>.GridRows(GridTrack.Auto, GridTrack.Fr(), GridTrack.Auto)</c>.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="tracks">The tracks.</param>
    public static T GridRows<T>(this T e, params ReadOnlySpan<GridTrack> tracks) where T : IStyled { e.Style.GridRows = GridTemplate.Of(tracks); return e; }
    /// <summary>n equal rows (GPUI: grid_rows).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of rows.</param>
    public static T GridRows<T>(this T e, ushort n) where T : IStyled { e.Style.GridRows = new GridTemplate(n); return e; }
    /// <summary>GPUI: grid_rows_min_content.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of rows.</param>
    public static T GridRowsMinContent<T>(this T e, ushort n) where T : IStyled { e.Style.GridRows = new GridTemplate(n, GridTemplateMinSize.MinContent); return e; }
    /// <summary>GPUI: grid_rows_max_content.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of rows.</param>
    public static T GridRowsMaxContent<T>(this T e, ushort n) where T : IStyled { e.Style.GridRows = new GridTemplate(n, GridTemplateMinSize.MaxContent); return e; }

    static T Col<T>(T e, GridLine l) where T : IStyled { e.Style.GridLocation = Loc(e) with { Column = l }; return e; }
    static T Row<T>(T e, GridLine l) where T : IStyled { e.Style.GridLocation = Loc(e) with { Row = l }; return e; }
    /// <summary>GPUI: col_start.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="line">The 1-based grid line; negative counts from the end (-1 is the last explicit line).</param>
    public static T ColStart<T>(this T e, short line) where T : IStyled => Col(e, Loc(e).Column with { Start = GridPlacement.Line(line) });
    /// <summary>GPUI: col_start_auto.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ColStartAuto<T>(this T e) where T : IStyled => Col(e, Loc(e).Column with { Start = GridPlacement.Auto });
    /// <summary>GPUI: col_end.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="line">The 1-based grid line; negative counts from the end (-1 is the last explicit line).</param>
    public static T ColEnd<T>(this T e, short line) where T : IStyled => Col(e, Loc(e).Column with { End = GridPlacement.Line(line) });
    /// <summary>GPUI: col_end_auto.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ColEndAuto<T>(this T e) where T : IStyled => Col(e, Loc(e).Column with { End = GridPlacement.Auto });
    /// <summary>Span n columns (GPUI: col_span).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of columns to span; 0 counts as 1.</param>
    public static T ColSpan<T>(this T e, ushort n) where T : IStyled => Col(e, new GridLine(GridPlacement.Span(n), GridPlacement.Span(n)));
    /// <summary>From the first to the last line (GPUI: col_span_full).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ColSpanFull<T>(this T e) where T : IStyled => Col(e, new GridLine(GridPlacement.Line(1), GridPlacement.Line(-1)));
    /// <summary>GPUI: row_start.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="line">The 1-based grid line; negative counts from the end (-1 is the last explicit line).</param>
    public static T RowStart<T>(this T e, short line) where T : IStyled => Row(e, Loc(e).Row with { Start = GridPlacement.Line(line) });
    /// <summary>GPUI: row_start_auto.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T RowStartAuto<T>(this T e) where T : IStyled => Row(e, Loc(e).Row with { Start = GridPlacement.Auto });
    /// <summary>GPUI: row_end.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="line">The 1-based grid line; negative counts from the end (-1 is the last explicit line).</param>
    public static T RowEnd<T>(this T e, short line) where T : IStyled => Row(e, Loc(e).Row with { End = GridPlacement.Line(line) });
    /// <summary>GPUI: row_end_auto.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T RowEndAuto<T>(this T e) where T : IStyled => Row(e, Loc(e).Row with { End = GridPlacement.Auto });
    /// <summary>GPUI: row_span.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="n">The number of rows to span; 0 counts as 1.</param>
    public static T RowSpan<T>(this T e, ushort n) where T : IStyled => Row(e, new GridLine(GridPlacement.Span(n), GridPlacement.Span(n)));
    /// <summary>GPUI: row_span_full.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T RowSpanFull<T>(this T e) where T : IStyled => Row(e, new GridLine(GridPlacement.Line(1), GridPlacement.Line(-1)));
}
