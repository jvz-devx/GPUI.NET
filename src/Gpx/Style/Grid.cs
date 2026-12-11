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

/// <summary>A template of <see cref="Repeat"/> equal flexible tracks with the given minimum (GPUI: GridTemplate).</summary>
public readonly record struct GridTemplate(ushort Repeat, GridTemplateMinSize MinSize = GridTemplateMinSize.Zero);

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
