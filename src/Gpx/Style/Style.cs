// Style model (GPUI: Style / StyleRefinement in gpui/src/style.rs). Lengths are logical pixels unless noted.
namespace Gpx;

/// <summary>Box generation mode.</summary>
public enum Display { /** <summary>Block layout (children stacked).</summary> */ Block, /** <summary>Flexbox container.</summary> */ Flex, /** <summary>Not laid out or painted.</summary> */ None, /** <summary>CSS grid container.</summary> */ Grid }
/// <summary>Whether a laid-out element paints.</summary>
public enum Visibility { /** <summary>Painted.</summary> */ Visible, /** <summary>Keeps its space, not painted.</summary> */ Hidden }
/// <summary>Visible: content may overflow. Clip/Hidden: content is clipped. Scroll: clipped and scrollable (offset from Interactivity).</summary>
public enum Overflow { /** <summary>Content may overflow.</summary> */ Visible, /** <summary>Content is clipped.</summary> */ Clip, /** <summary>Content is clipped (min size 0 in flex).</summary> */ Hidden, /** <summary>Content is clipped and scrollable.</summary> */ Scroll }
/// <summary>Positioning scheme.</summary>
public enum Position { /** <summary>In flow; insets shift it visually.</summary> */ Relative, /** <summary>Out of flow; placed by insets.</summary> */ Absolute }
/// <summary>Main axis of a flex container.</summary>
public enum FlexDirection { /** <summary>Left to right.</summary> */ Row, /** <summary>Top to bottom.</summary> */ Column, /** <summary>Right to left.</summary> */ RowReverse, /** <summary>Bottom to top.</summary> */ ColumnReverse }
/// <summary>Flex line wrapping.</summary>
public enum FlexWrap { /** <summary>One line.</summary> */ NoWrap, /** <summary>Wrap onto new lines.</summary> */ Wrap, /** <summary>Wrap, new lines stack in reverse cross direction.</summary> */ WrapReverse }
/// <summary>Cross-axis alignment (align-items / align-self).</summary>
public enum AlignItems
{
    /// <summary>Cross-axis start in writing-mode terms (top / left), also under flex-wrap: wrap-reverse.</summary>
    Start,
    /// <summary>Cross-axis end in writing-mode terms.</summary>
    End,
    /// <summary>Centered on the cross axis.</summary>
    Center,
    /// <summary>Baseline alignment in rows: items share the line's largest baseline. As in GPUI (Taffy with text measured without
    /// baselines), an item's baseline is the bottom of its box. In columns it acts as Start.</summary>
    Baseline,
    /// <summary>Stretched to fill the line (default).</summary>
    Stretch,
    /// <summary>Start of the flex line's cross axis: the bottom/right under wrap-reverse (GPUI items_start/self_flex_start).</summary>
    FlexStart,
    /// <summary>End of the flex line's cross axis (GPUI items_end/self_flex_end).</summary>
    FlexEnd,
}
/// <summary>Main-axis distribution (justify-content) and line distribution (align-content).</summary>
public enum JustifyContent
{
    /// <summary>Packed toward the writing-mode start (left / top), also for row-reverse / column-reverse (GPUI justify_start).</summary>
    Start,
    /// <summary>Packed toward the writing-mode end (GPUI justify_end).</summary>
    End,
    /// <summary>Centered.</summary>
    Center,
    /// <summary>align-content only: lines share the extra space (default for align-content).</summary>
    Stretch,
    /// <summary>First and last at the edges, equal space between.</summary>
    SpaceBetween,
    /// <summary>Equal space around each item (half at the edges).</summary>
    SpaceAround,
    /// <summary>Equal space between items and at the edges.</summary>
    SpaceEvenly,
    /// <summary>Packed toward the flex main-start (the right / bottom in reverse directions); the default for justify-content.
    /// For align-content: the start of the cross axis, flipped by wrap-reverse (GPUI content_start).</summary>
    FlexStart,
    /// <summary>Packed toward the flex main-end (GPUI content_end for align-content).</summary>
    FlexEnd,
}
/// <summary>Horizontal alignment of text lines.</summary>
public enum TextAlign { /** <summary>Left.</summary> */ Left, /** <summary>Centered.</summary> */ Center, /** <summary>Right.</summary> */ Right }
/// <summary>Line wrapping of text.</summary>
public enum WhiteSpace { /** <summary>Wrap at the available width.</summary> */ Normal, /** <summary>No wrapping.</summary> */ Nowrap }

/// <summary>A drop shadow (GPUI: BoxShadow). Offset/BlurRadius/SpreadRadius in logical px.</summary>
public readonly record struct BoxShadow(Rgba Color, Point Offset, float BlurRadius, float SpreadRadius = 0, bool Inset = false)
{
    /// <summary>The same shadow drawn inside the element, after its background (GPUI: BoxShadow::inset).</summary>
    public BoxShadow AsInset() => this with { Inset = true };
}

/// <summary>
/// Fully resolved style of an element (GPUI: Style). Defaults mirror GPUI: display block, flex row/no-wrap,
/// grow 0, shrink 1, sizes auto, no padding/margin/border.
/// </summary>
public sealed class Style
{
    /// <summary>Box generation: Block, Flex, Grid or None (not laid out, not painted).</summary>
    public Display Display = Display.Block;
    /// <summary>Hidden keeps the layout space but paints nothing.</summary>
    public Visibility Visibility = Visibility.Visible;
    /// <summary>Horizontal overflow: Visible, Hidden (clip) or Scroll (clip + scrollable).</summary>
    public Overflow OverflowX = Overflow.Visible;
    /// <summary>Vertical overflow: Visible, Hidden (clip) or Scroll (clip + scrollable).</summary>
    public Overflow OverflowY = Overflow.Visible;
    /// <summary>Relative (in flow; insets shift it) or Absolute (out of flow; placed by insets in the parent padding box).</summary>
    public Position Position = Position.Relative;
    /// <summary>Top inset for positioned elements (CSS top).</summary>
    public Length InsetTop = Length.Auto;
    /// <summary>Right inset (CSS right).</summary>
    public Length InsetRight = Length.Auto;
    /// <summary>Bottom inset (CSS bottom).</summary>
    public Length InsetBottom = Length.Auto;
    /// <summary>Left inset (CSS left).</summary>
    public Length InsetLeft = Length.Auto;
    /// <summary>Preferred width (auto = from content / flex).</summary>
    public Length Width = Length.Auto;
    /// <summary>Preferred height.</summary>
    public Length Height = Length.Auto;
    /// <summary>Minimum width (auto = content-based minimum for flex items).</summary>
    public Length MinWidth = Length.Auto;
    /// <summary>Minimum height.</summary>
    public Length MinHeight = Length.Auto;
    /// <summary>Maximum width.</summary>
    public Length MaxWidth = Length.Auto;
    /// <summary>Maximum height.</summary>
    public Length MaxHeight = Length.Auto;
    /// <summary>Width / height ratio used when one of the two is auto.</summary>
    public float? AspectRatio = null;
    /// <summary>Debug builds: paint a red outline around this element (GPUI: debug). Ignored in Release builds.</summary>
    public bool Debug;
    /// <summary>Debug builds: paint a red outline around this element and every element below it (GPUI: debug_below).</summary>
    public bool DebugBelow;
    /// <summary>Top margin (auto margins absorb free space).</summary>
    public Length MarginTop = Length.Zero;
    /// <summary>Right margin.</summary>
    public Length MarginRight = Length.Zero;
    /// <summary>Bottom margin.</summary>
    public Length MarginBottom = Length.Zero;
    /// <summary>Left margin.</summary>
    public Length MarginLeft = Length.Zero;
    /// <summary>Top padding.</summary>
    public Length PaddingTop = Length.Zero;
    /// <summary>Right padding.</summary>
    public Length PaddingRight = Length.Zero;
    /// <summary>Bottom padding.</summary>
    public Length PaddingBottom = Length.Zero;
    /// <summary>Left padding.</summary>
    public Length PaddingLeft = Length.Zero;
    /// <summary>Top border width.</summary>
    public Length BorderTop = Length.Zero;
    /// <summary>Right border width.</summary>
    public Length BorderRight = Length.Zero;
    /// <summary>Bottom border width.</summary>
    public Length BorderBottom = Length.Zero;
    /// <summary>Left border width.</summary>
    public Length BorderLeft = Length.Zero;
    /// <summary>Cross-axis alignment of children (null = Stretch).</summary>
    public AlignItems? AlignItems = null;
    /// <summary>Overrides the parent AlignItems for this element.</summary>
    public AlignItems? AlignSelf = null;
    /// <summary>Main-axis distribution of children (null = FlexStart).</summary>
    public JustifyContent? JustifyContent = null;
    /// <summary>Distribution of flex lines / grid tracks on the cross axis (null = Stretch).</summary>
    public JustifyContent? AlignContent = null;
    /// <summary>Gap between columns.</summary>
    public Length GapX = Length.Zero;
    /// <summary>Gap between rows.</summary>
    public Length GapY = Length.Zero;
    /// <summary>Main axis of a flex container.</summary>
    public FlexDirection FlexDirection = FlexDirection.Row;
    /// <summary>Whether flex items wrap onto new lines.</summary>
    public FlexWrap FlexWrap = FlexWrap.NoWrap;
    /// <summary>Initial main size of a flex item before growing/shrinking.</summary>
    public Length FlexBasis = Length.Auto;
    /// <summary>Share of positive free space this item takes.</summary>
    public float FlexGrow = 0;
    /// <summary>Share of negative free space this item gives up.</summary>
    public float FlexShrink = 1;
    /// <summary>Fill painted inside the border box (solid or gradient).</summary>
    public Background? Background = null;
    /// <summary>Border color (transparent or null = no border painted).</summary>
    public Rgba? BorderColor = null;
    /// <summary>Solid or dashed border.</summary>
    public BorderStyle BorderStyle = BorderStyle.Solid;
    /// <summary>Top-left corner radius.</summary>
    public Length RadiusTopLeft = Length.Zero;
    /// <summary>Top-right corner radius.</summary>
    public Length RadiusTopRight = Length.Zero;
    /// <summary>Bottom-right corner radius.</summary>
    public Length RadiusBottomRight = Length.Zero;
    /// <summary>Bottom-left corner radius.</summary>
    public Length RadiusBottomLeft = Length.Zero;
    /// <summary>Drop shadows painted below the background.</summary>
    public List<BoxShadow>? BoxShadows = null;
    /// <summary>Mouse cursor while hovering the element.</summary>
    public CursorStyle? Cursor = null;
    /// <summary>Opacity multiplied into this element and its children (0..1).</summary>
    public float? Opacity = null;
    /// <summary>Hides scrollbars of a scroll container.</summary>
    public bool ScrollbarHidden = false;
    /// <summary>Scroll only along the axis of the input (GPUI: restrict_scroll_to_axis): a vertical wheel does not scroll a horizontal-only
    /// container, and a trackpad gesture stays on the axis it started on unless it clearly turns. Off by default, as upstream.</summary>
    public bool RestrictScrollToAxis = false;
    /// <summary>Space reserved for scrollbars on scrolling axes (GPUI: scrollbar_width): the right edge when OverflowY is Scroll,
    /// the bottom edge when OverflowX is Scroll. Null = 0.</summary>
    public Length? ScrollbarWidth = null;
    /// <summary>Column template of a grid container (GPUI: grid_cols).</summary>
    public GridTemplate? GridCols = null;
    /// <summary>Row template of a grid container (GPUI: grid_rows).</summary>
    public GridTemplate? GridRows = null;
    /// <summary>Placement of this item in its parent grid (GPUI: grid_location).</summary>
    public GridLocation? GridLocation = null;
    /// <summary>Text style refinement inherited by descendants (GPUI: Style.text).</summary>
    public TextStyleRefinement Text = new();

    /// <summary>Applies the set fields of r on top of this style.</summary>
    public Style Refine(StyleRefinement r)
    {
        if (r.Display is { } v_Display) Display = v_Display;
        if (r.Visibility is { } v_Visibility) Visibility = v_Visibility;
        if (r.OverflowX is { } v_OverflowX) OverflowX = v_OverflowX;
        if (r.OverflowY is { } v_OverflowY) OverflowY = v_OverflowY;
        if (r.Position is { } v_Position) Position = v_Position;
        if (r.InsetTop is { } v_InsetTop) InsetTop = v_InsetTop;
        if (r.InsetRight is { } v_InsetRight) InsetRight = v_InsetRight;
        if (r.InsetBottom is { } v_InsetBottom) InsetBottom = v_InsetBottom;
        if (r.InsetLeft is { } v_InsetLeft) InsetLeft = v_InsetLeft;
        if (r.Width is { } v_Width) Width = v_Width;
        if (r.Height is { } v_Height) Height = v_Height;
        if (r.MinWidth is { } v_MinWidth) MinWidth = v_MinWidth;
        if (r.MinHeight is { } v_MinHeight) MinHeight = v_MinHeight;
        if (r.MaxWidth is { } v_MaxWidth) MaxWidth = v_MaxWidth;
        if (r.MaxHeight is { } v_MaxHeight) MaxHeight = v_MaxHeight;
        if (r.AspectRatio is { } v_AspectRatio) AspectRatio = v_AspectRatio;
        if (r.Debug is { } v_Debug) Debug = v_Debug;
        if (r.DebugBelow is { } v_DebugBelow) DebugBelow = v_DebugBelow;
        if (r.MarginTop is { } v_MarginTop) MarginTop = v_MarginTop;
        if (r.MarginRight is { } v_MarginRight) MarginRight = v_MarginRight;
        if (r.MarginBottom is { } v_MarginBottom) MarginBottom = v_MarginBottom;
        if (r.MarginLeft is { } v_MarginLeft) MarginLeft = v_MarginLeft;
        if (r.PaddingTop is { } v_PaddingTop) PaddingTop = v_PaddingTop;
        if (r.PaddingRight is { } v_PaddingRight) PaddingRight = v_PaddingRight;
        if (r.PaddingBottom is { } v_PaddingBottom) PaddingBottom = v_PaddingBottom;
        if (r.PaddingLeft is { } v_PaddingLeft) PaddingLeft = v_PaddingLeft;
        if (r.BorderTop is { } v_BorderTop) BorderTop = v_BorderTop;
        if (r.BorderRight is { } v_BorderRight) BorderRight = v_BorderRight;
        if (r.BorderBottom is { } v_BorderBottom) BorderBottom = v_BorderBottom;
        if (r.BorderLeft is { } v_BorderLeft) BorderLeft = v_BorderLeft;
        if (r.AlignItems is { } v_AlignItems) AlignItems = v_AlignItems;
        if (r.AlignSelf is { } v_AlignSelf) AlignSelf = v_AlignSelf;
        if (r.JustifyContent is { } v_JustifyContent) JustifyContent = v_JustifyContent;
        if (r.AlignContent is { } v_AlignContent) AlignContent = v_AlignContent;
        if (r.GapX is { } v_GapX) GapX = v_GapX;
        if (r.GapY is { } v_GapY) GapY = v_GapY;
        if (r.FlexDirection is { } v_FlexDirection) FlexDirection = v_FlexDirection;
        if (r.FlexWrap is { } v_FlexWrap) FlexWrap = v_FlexWrap;
        if (r.FlexBasis is { } v_FlexBasis) FlexBasis = v_FlexBasis;
        if (r.FlexGrow is { } v_FlexGrow) FlexGrow = v_FlexGrow;
        if (r.FlexShrink is { } v_FlexShrink) FlexShrink = v_FlexShrink;
        if (r.Background is { } v_Background) Background = v_Background;
        if (r.BorderColor is { } v_BorderColor) BorderColor = v_BorderColor;
        if (r.BorderStyle is { } v_BorderStyle) BorderStyle = v_BorderStyle;
        if (r.RadiusTopLeft is { } v_RadiusTopLeft) RadiusTopLeft = v_RadiusTopLeft;
        if (r.RadiusTopRight is { } v_RadiusTopRight) RadiusTopRight = v_RadiusTopRight;
        if (r.RadiusBottomRight is { } v_RadiusBottomRight) RadiusBottomRight = v_RadiusBottomRight;
        if (r.RadiusBottomLeft is { } v_RadiusBottomLeft) RadiusBottomLeft = v_RadiusBottomLeft;
        if (r.BoxShadows is { } v_BoxShadows) BoxShadows = v_BoxShadows;
        if (r.Cursor is { } v_Cursor) Cursor = v_Cursor;
        if (r.Opacity is { } v_Opacity) Opacity = v_Opacity;
        if (r.ScrollbarHidden is { } v_ScrollbarHidden) ScrollbarHidden = v_ScrollbarHidden;
        if (r.RestrictScrollToAxis is { } v_RestrictScrollToAxis) RestrictScrollToAxis = v_RestrictScrollToAxis;
        if (r.ScrollbarWidth is { } v_ScrollbarWidth) ScrollbarWidth = v_ScrollbarWidth;
        if (r.GridCols is { } v_GridCols) GridCols = v_GridCols;
        if (r.GridRows is { } v_GridRows) GridRows = v_GridRows;
        if (r.GridLocation is { } v_GridLocation) GridLocation = v_GridLocation;
        Text.Refine(r.Text);
        return this;
    }

    static readonly Style BaseDefaults = new();

    internal bool MatchesBase(StyleRefinement refinement) =>
        Display == (refinement.Display ?? BaseDefaults.Display) &&
        Visibility == (refinement.Visibility ?? BaseDefaults.Visibility) &&
        OverflowX == (refinement.OverflowX ?? BaseDefaults.OverflowX) &&
        OverflowY == (refinement.OverflowY ?? BaseDefaults.OverflowY) &&
        Position == (refinement.Position ?? BaseDefaults.Position) &&
        InsetTop == (refinement.InsetTop ?? BaseDefaults.InsetTop) &&
        InsetRight == (refinement.InsetRight ?? BaseDefaults.InsetRight) &&
        InsetBottom == (refinement.InsetBottom ?? BaseDefaults.InsetBottom) &&
        InsetLeft == (refinement.InsetLeft ?? BaseDefaults.InsetLeft) &&
        Width == (refinement.Width ?? BaseDefaults.Width) &&
        Height == (refinement.Height ?? BaseDefaults.Height) &&
        MinWidth == (refinement.MinWidth ?? BaseDefaults.MinWidth) &&
        MinHeight == (refinement.MinHeight ?? BaseDefaults.MinHeight) &&
        MaxWidth == (refinement.MaxWidth ?? BaseDefaults.MaxWidth) &&
        MaxHeight == (refinement.MaxHeight ?? BaseDefaults.MaxHeight) &&
        AspectRatio == (refinement.AspectRatio ?? BaseDefaults.AspectRatio) &&
        Debug == (refinement.Debug ?? BaseDefaults.Debug) &&
        DebugBelow == (refinement.DebugBelow ?? BaseDefaults.DebugBelow) &&
        MarginTop == (refinement.MarginTop ?? BaseDefaults.MarginTop) &&
        MarginRight == (refinement.MarginRight ?? BaseDefaults.MarginRight) &&
        MarginBottom == (refinement.MarginBottom ?? BaseDefaults.MarginBottom) &&
        MarginLeft == (refinement.MarginLeft ?? BaseDefaults.MarginLeft) &&
        PaddingTop == (refinement.PaddingTop ?? BaseDefaults.PaddingTop) &&
        PaddingRight == (refinement.PaddingRight ?? BaseDefaults.PaddingRight) &&
        PaddingBottom == (refinement.PaddingBottom ?? BaseDefaults.PaddingBottom) &&
        PaddingLeft == (refinement.PaddingLeft ?? BaseDefaults.PaddingLeft) &&
        BorderTop == (refinement.BorderTop ?? BaseDefaults.BorderTop) &&
        BorderRight == (refinement.BorderRight ?? BaseDefaults.BorderRight) &&
        BorderBottom == (refinement.BorderBottom ?? BaseDefaults.BorderBottom) &&
        BorderLeft == (refinement.BorderLeft ?? BaseDefaults.BorderLeft) &&
        AlignItems == (refinement.AlignItems ?? BaseDefaults.AlignItems) &&
        AlignSelf == (refinement.AlignSelf ?? BaseDefaults.AlignSelf) &&
        JustifyContent == (refinement.JustifyContent ?? BaseDefaults.JustifyContent) &&
        AlignContent == (refinement.AlignContent ?? BaseDefaults.AlignContent) &&
        GapX == (refinement.GapX ?? BaseDefaults.GapX) &&
        GapY == (refinement.GapY ?? BaseDefaults.GapY) &&
        FlexDirection == (refinement.FlexDirection ?? BaseDefaults.FlexDirection) &&
        FlexWrap == (refinement.FlexWrap ?? BaseDefaults.FlexWrap) &&
        FlexBasis == (refinement.FlexBasis ?? BaseDefaults.FlexBasis) &&
        FlexGrow == (refinement.FlexGrow ?? BaseDefaults.FlexGrow) &&
        FlexShrink == (refinement.FlexShrink ?? BaseDefaults.FlexShrink) &&
        Background == (refinement.Background ?? BaseDefaults.Background) &&
        BorderColor == (refinement.BorderColor ?? BaseDefaults.BorderColor) &&
        BorderStyle == (refinement.BorderStyle ?? BaseDefaults.BorderStyle) &&
        RadiusTopLeft == (refinement.RadiusTopLeft ?? BaseDefaults.RadiusTopLeft) &&
        RadiusTopRight == (refinement.RadiusTopRight ?? BaseDefaults.RadiusTopRight) &&
        RadiusBottomRight == (refinement.RadiusBottomRight ?? BaseDefaults.RadiusBottomRight) &&
        RadiusBottomLeft == (refinement.RadiusBottomLeft ?? BaseDefaults.RadiusBottomLeft) &&
        ReferenceEquals(BoxShadows, refinement.BoxShadows) &&
        Cursor == (refinement.Cursor ?? BaseDefaults.Cursor) &&
        Opacity == (refinement.Opacity ?? BaseDefaults.Opacity) &&
        ScrollbarHidden == (refinement.ScrollbarHidden ?? BaseDefaults.ScrollbarHidden) &&
        RestrictScrollToAxis == (refinement.RestrictScrollToAxis ?? BaseDefaults.RestrictScrollToAxis) &&
        ScrollbarWidth == (refinement.ScrollbarWidth ?? BaseDefaults.ScrollbarWidth) &&
        GridCols == (refinement.GridCols ?? BaseDefaults.GridCols) &&
        GridRows == (refinement.GridRows ?? BaseDefaults.GridRows) &&
        GridLocation == (refinement.GridLocation ?? BaseDefaults.GridLocation) &&
        EqualityComparer<Rgba?>.Default.Equals(Text.Color, refinement.Text.Color) &&
        EqualityComparer<string?>.Default.Equals(Text.FontFamily, refinement.Text.FontFamily) &&
        EqualityComparer<Length?>.Default.Equals(Text.FontSize, refinement.Text.FontSize) &&
        EqualityComparer<FontWeight?>.Default.Equals(Text.FontWeight, refinement.Text.FontWeight) &&
        EqualityComparer<FontStyle?>.Default.Equals(Text.FontStyle, refinement.Text.FontStyle) &&
        EqualityComparer<FontFeatures?>.Default.Equals(Text.FontFeatures, refinement.Text.FontFeatures) &&
        EqualityComparer<FontFallbacks?>.Default.Equals(Text.FontFallbacks, refinement.Text.FontFallbacks) &&
        EqualityComparer<Length?>.Default.Equals(Text.LineHeight, refinement.Text.LineHeight) &&
        EqualityComparer<Rgba?>.Default.Equals(Text.BackgroundColor, refinement.Text.BackgroundColor) &&
        EqualityComparer<UnderlineStyle?>.Default.Equals(Text.Underline, refinement.Text.Underline) &&
        EqualityComparer<StrikethroughStyle?>.Default.Equals(Text.Strikethrough, refinement.Text.Strikethrough) &&
        EqualityComparer<WhiteSpace?>.Default.Equals(Text.WhiteSpace, refinement.Text.WhiteSpace) &&
        EqualityComparer<TextOverflow?>.Default.Equals(Text.TextOverflow, refinement.Text.TextOverflow) &&
        EqualityComparer<TextAlign?>.Default.Equals(Text.TextAlign, refinement.Text.TextAlign) &&
        EqualityComparer<int?>.Default.Equals(Text.LineClamp, refinement.Text.LineClamp);

    /// <summary>A deep copy (shadows list and text style copied).</summary>
    public Style Clone()
    {
        var s = new Style();
        s.Display = Display;
        s.Visibility = Visibility;
        s.OverflowX = OverflowX;
        s.OverflowY = OverflowY;
        s.Position = Position;
        s.InsetTop = InsetTop;
        s.InsetRight = InsetRight;
        s.InsetBottom = InsetBottom;
        s.InsetLeft = InsetLeft;
        s.Width = Width;
        s.Height = Height;
        s.MinWidth = MinWidth;
        s.MinHeight = MinHeight;
        s.MaxWidth = MaxWidth;
        s.MaxHeight = MaxHeight;
        s.AspectRatio = AspectRatio;
        s.Debug = Debug; s.DebugBelow = DebugBelow;
        s.MarginTop = MarginTop;
        s.MarginRight = MarginRight;
        s.MarginBottom = MarginBottom;
        s.MarginLeft = MarginLeft;
        s.PaddingTop = PaddingTop;
        s.PaddingRight = PaddingRight;
        s.PaddingBottom = PaddingBottom;
        s.PaddingLeft = PaddingLeft;
        s.BorderTop = BorderTop;
        s.BorderRight = BorderRight;
        s.BorderBottom = BorderBottom;
        s.BorderLeft = BorderLeft;
        s.AlignItems = AlignItems;
        s.AlignSelf = AlignSelf;
        s.JustifyContent = JustifyContent;
        s.AlignContent = AlignContent;
        s.GapX = GapX;
        s.GapY = GapY;
        s.FlexDirection = FlexDirection;
        s.FlexWrap = FlexWrap;
        s.FlexBasis = FlexBasis;
        s.FlexGrow = FlexGrow;
        s.FlexShrink = FlexShrink;
        s.Background = Background;
        s.BorderColor = BorderColor;
        s.BorderStyle = BorderStyle;
        s.RadiusTopLeft = RadiusTopLeft;
        s.RadiusTopRight = RadiusTopRight;
        s.RadiusBottomRight = RadiusBottomRight;
        s.RadiusBottomLeft = RadiusBottomLeft;
        s.BoxShadows = BoxShadows;
        s.Cursor = Cursor;
        s.Opacity = Opacity;
        s.ScrollbarHidden = ScrollbarHidden;
        s.RestrictScrollToAxis = RestrictScrollToAxis;
        s.ScrollbarWidth = ScrollbarWidth;
        s.GridCols = GridCols; s.GridRows = GridRows; s.GridLocation = GridLocation;
        s.Text = Text.Clone();
        if (BoxShadows is not null) s.BoxShadows = new(BoxShadows);
        return s;
    }

    /// <summary>True when the element generates a layout box but paints nothing (display none).</summary>
    public bool IsDisplayNone => Display == Display.None;

    /// <summary>Corner radii resolved to logical px and clamped to half the smaller side of size.</summary>
    public Corners ResolvedCornerRadii(Size size, float remSize)
    {
        float max = MathF.Min(size.Width, size.Height) / 2;
        float R(Length l) => MathF.Max(0, MathF.Min(max, l.ResolveAbsolute(remSize, MathF.Min(size.Width, size.Height))));
        return new Corners(R(RadiusTopLeft), R(RadiusTopRight), R(RadiusBottomRight), R(RadiusBottomLeft));
    }

    /// <summary>Padding resolved to logical px (percentages against percentBase, usually the parent width).</summary>
    public Edges ResolvedPadding(float remSize, float percentBase = 0)
        => new(PaddingTop.ResolveAbsolute(remSize, percentBase), PaddingRight.ResolveAbsolute(remSize, percentBase), PaddingBottom.ResolveAbsolute(remSize, percentBase), PaddingLeft.ResolveAbsolute(remSize, percentBase));

    /// <summary>Clip rectangle implied by overflow (null when both axes are Visible). Non-clipped axes extend far beyond bounds.</summary>
    /// <summary>Clip for children: like <see cref="OverflowMask(Bounds)"/>, inset by the border widths when the border is visible (gpui/src/style.rs overflow_mask).</summary>
    public Bounds? OverflowMask(Bounds bounds, float remSize)
        => OverflowMask(BorderColor is { A: > 0 } ? bounds.Inset(ResolvedBorderWidths(remSize)) : bounds);

    /// <summary>Clip rectangle for overflowing children (null when both axes are visible); see the rem overload for borders.</summary>
    public Bounds? OverflowMask(Bounds bounds)
    {
        bool cx = OverflowX != Overflow.Visible, cy = OverflowY != Overflow.Visible;
        if (!cx && !cy) return null;
        const float Big = 1e7f;
        return Bounds.FromCorners(new Point(cx ? bounds.Left : -Big, cy ? bounds.Top : -Big), new Point(cx ? bounds.Right : Big, cy ? bounds.Bottom : Big));
    }

    /// <summary>Border widths resolved to logical px.</summary>
    public Edges ResolvedBorderWidths(float remSize)
        => new(BorderTop.ResolveAbsolute(remSize), BorderRight.ResolveAbsolute(remSize), BorderBottom.ResolveAbsolute(remSize), BorderLeft.ResolveAbsolute(remSize));

    /// <summary>
    /// Paints box shadows and background, then continuation (children), then the border on top
    /// (order mirrors gpui/src/style.rs Style::paint). Nothing is painted when Visibility is Hidden.
    /// </summary>
    public void Paint(Bounds bounds, Window window, App cx, Action continuation)
        => Paint(bounds, window, cx, continuation, static (_, _, _, _, callback) => callback());

    internal void Paint<T>(Bounds bounds, Window window, App cx, T args, Action<Style, Bounds, Window, App, T> continuation)
    {
        if (Visibility == Visibility.Hidden) return;
#if DEBUG
        // gpui/src/style.rs Style::paint: debug_below sets a flag for the subtree; debug (or the flag) paints a red outline first.
        if (DebugBelow) window.DebugBelowDepth++;
        try
        {
            if (Debug || window.DebugBelowDepth > 0) window.PaintQuad(Ui.Outline(bounds, Rgba.FromRgb(0xFF0000)));
            PaintCore(bounds, window, cx, args, continuation);
        }
        finally { if (DebugBelow) window.DebugBelowDepth--; }
#else
        PaintCore(bounds, window, cx, args, continuation);
#endif
    }

    void PaintCore<T>(Bounds bounds, Window window, App cx, T args, Action<Style, Bounds, Window, App, T> continuation)
    {
        float rem = window.RemSize;
        var radii = ResolvedCornerRadii(bounds.Size, rem);
        if (BoxShadows is { Count: > 0 } shadows) window.PaintShadows(bounds, radii, shadows);
        if (Background is { } bg && !bg.IsTransparent)
            window.PaintQuad(new PaintQuad(bounds, radii, bg, Edges.Zero, Rgba.Transparent, BorderStyle));
        if (BoxShadows is { Count: > 0 } inset) window.PaintInsetShadows(bounds, radii, inset);
        continuation(this, bounds, window, cx, args);
        var borders = ResolvedBorderWidths(rem);
        if (!borders.IsZero && BorderColor is { } bc && !bc.IsTransparent)
            window.PaintQuad(new PaintQuad(bounds, radii, Gpx.Background.Solid(Rgba.Transparent), borders, bc, BorderStyle));
    }
}

/// <summary>A partial style: only set (non-null) fields override (GPUI: StyleRefinement). Styled fluent methods write here.</summary>
public sealed class StyleRefinement : IStyled
{
    /// <summary>Box generation: Block, Flex, Grid or None (not laid out, not painted). Null = not set.</summary>
    public Display? Display;
    /// <summary>Hidden keeps the layout space but paints nothing. Null = not set.</summary>
    public Visibility? Visibility;
    /// <summary>Horizontal overflow: Visible, Hidden (clip) or Scroll (clip + scrollable). Null = not set.</summary>
    public Overflow? OverflowX;
    /// <summary>Vertical overflow: Visible, Hidden (clip) or Scroll (clip + scrollable). Null = not set.</summary>
    public Overflow? OverflowY;
    /// <summary>Relative (in flow; insets shift it) or Absolute (out of flow; placed by insets in the parent padding box). Null = not set.</summary>
    public Position? Position;
    /// <summary>Top inset for positioned elements (CSS top). Null = not set.</summary>
    public Length? InsetTop;
    /// <summary>Right inset (CSS right). Null = not set.</summary>
    public Length? InsetRight;
    /// <summary>Bottom inset (CSS bottom). Null = not set.</summary>
    public Length? InsetBottom;
    /// <summary>Left inset (CSS left). Null = not set.</summary>
    public Length? InsetLeft;
    /// <summary>Preferred width (auto = from content / flex). Null = not set.</summary>
    public Length? Width;
    /// <summary>Preferred height. Null = not set.</summary>
    public Length? Height;
    /// <summary>Minimum width (auto = content-based minimum for flex items). Null = not set.</summary>
    public Length? MinWidth;
    /// <summary>Minimum height. Null = not set.</summary>
    public Length? MinHeight;
    /// <summary>Maximum width. Null = not set.</summary>
    public Length? MaxWidth;
    /// <summary>Maximum height. Null = not set.</summary>
    public Length? MaxHeight;
    /// <summary>Width / height ratio used when one of the two is auto. Null = not set.</summary>
    public float? AspectRatio;
    /// <summary>Debug outline on this element. Null = not set.</summary>
    public bool? Debug;
    /// <summary>Debug outline on this element and all below it. Null = not set.</summary>
    public bool? DebugBelow;
    /// <summary>Top margin (auto margins absorb free space). Null = not set.</summary>
    public Length? MarginTop;
    /// <summary>Right margin. Null = not set.</summary>
    public Length? MarginRight;
    /// <summary>Bottom margin. Null = not set.</summary>
    public Length? MarginBottom;
    /// <summary>Left margin. Null = not set.</summary>
    public Length? MarginLeft;
    /// <summary>Top padding. Null = not set.</summary>
    public Length? PaddingTop;
    /// <summary>Right padding. Null = not set.</summary>
    public Length? PaddingRight;
    /// <summary>Bottom padding. Null = not set.</summary>
    public Length? PaddingBottom;
    /// <summary>Left padding. Null = not set.</summary>
    public Length? PaddingLeft;
    /// <summary>Top border width. Null = not set.</summary>
    public Length? BorderTop;
    /// <summary>Right border width. Null = not set.</summary>
    public Length? BorderRight;
    /// <summary>Bottom border width. Null = not set.</summary>
    public Length? BorderBottom;
    /// <summary>Left border width. Null = not set.</summary>
    public Length? BorderLeft;
    /// <summary>Cross-axis alignment of children (null = Stretch). Null = not set.</summary>
    public AlignItems? AlignItems;
    /// <summary>Overrides the parent AlignItems for this element. Null = not set.</summary>
    public AlignItems? AlignSelf;
    /// <summary>Main-axis distribution of children (null = FlexStart). Null = not set.</summary>
    public JustifyContent? JustifyContent;
    /// <summary>Distribution of flex lines / grid tracks on the cross axis (null = Stretch). Null = not set.</summary>
    public JustifyContent? AlignContent;
    /// <summary>Gap between columns. Null = not set.</summary>
    public Length? GapX;
    /// <summary>Gap between rows. Null = not set.</summary>
    public Length? GapY;
    /// <summary>Main axis of a flex container. Null = not set.</summary>
    public FlexDirection? FlexDirection;
    /// <summary>Whether flex items wrap onto new lines. Null = not set.</summary>
    public FlexWrap? FlexWrap;
    /// <summary>Initial main size of a flex item before growing/shrinking. Null = not set.</summary>
    public Length? FlexBasis;
    /// <summary>Share of positive free space this item takes. Null = not set.</summary>
    public float? FlexGrow;
    /// <summary>Share of negative free space this item gives up. Null = not set.</summary>
    public float? FlexShrink;
    /// <summary>Fill painted inside the border box (solid or gradient). Null = not set.</summary>
    public Background? Background;
    /// <summary>Border color (transparent or null = no border painted). Null = not set.</summary>
    public Rgba? BorderColor;
    /// <summary>Solid or dashed border. Null = not set.</summary>
    public BorderStyle? BorderStyle;
    /// <summary>Top-left corner radius. Null = not set.</summary>
    public Length? RadiusTopLeft;
    /// <summary>Top-right corner radius. Null = not set.</summary>
    public Length? RadiusTopRight;
    /// <summary>Bottom-right corner radius. Null = not set.</summary>
    public Length? RadiusBottomRight;
    /// <summary>Bottom-left corner radius. Null = not set.</summary>
    public Length? RadiusBottomLeft;
    /// <summary>Drop shadows painted below the background. Null = not set.</summary>
    public List<BoxShadow>? BoxShadows;
    /// <summary>Mouse cursor while hovering the element. Null = not set.</summary>
    public CursorStyle? Cursor;
    /// <summary>Opacity multiplied into this element and its children (0..1). Null = not set.</summary>
    public float? Opacity;
    /// <summary>Hides scrollbars of a scroll container. Null = not set.</summary>
    public bool? ScrollbarHidden;
    /// <summary>Scroll only along the axis of the input (GPUI: restrict_scroll_to_axis). Null = not set.</summary>
    public bool? RestrictScrollToAxis;
    /// <summary>Space reserved for scrollbars on scrolling axes. Null = not set.</summary>
    public Length? ScrollbarWidth;
    /// <summary>Column template of a grid container. Null = not set.</summary>
    public GridTemplate? GridCols;
    /// <summary>Row template of a grid container. Null = not set.</summary>
    public GridTemplate? GridRows;
    /// <summary>Placement in the parent grid. Null = not set.</summary>
    public GridLocation? GridLocation;
    /// <summary>Text style refinements inherited by descendants.</summary>
    public TextStyleRefinement Text = new();

    StyleRefinement IStyled.Style => this;

    internal bool AffectsLayout =>
        Display is not null || OverflowX is not null || OverflowY is not null || Position is not null ||
        InsetTop is not null || InsetRight is not null || InsetBottom is not null || InsetLeft is not null ||
        Width is not null || Height is not null || MinWidth is not null || MinHeight is not null ||
        MaxWidth is not null || MaxHeight is not null || AspectRatio is not null || MarginTop is not null ||
        MarginRight is not null || MarginBottom is not null || MarginLeft is not null || PaddingTop is not null ||
        PaddingRight is not null || PaddingBottom is not null || PaddingLeft is not null || BorderTop is not null ||
        BorderRight is not null || BorderBottom is not null || BorderLeft is not null || AlignItems is not null ||
        AlignSelf is not null || JustifyContent is not null || AlignContent is not null || GapX is not null ||
        GapY is not null || FlexDirection is not null || FlexWrap is not null || FlexBasis is not null ||
        FlexGrow is not null || FlexShrink is not null || ScrollbarWidth is not null || GridCols is not null ||
        GridRows is not null || GridLocation is not null ||
        Text.FontFamily is not null || Text.FontSize is not null || Text.FontWeight is not null || Text.FontStyle is not null ||
        Text.FontFeatures is not null || Text.FontFallbacks is not null || Text.LineHeight is not null || Text.WhiteSpace is not null ||
        Text.TextOverflow is not null || Text.TextAlign is not null || Text.LineClamp is not null;

    internal int BaseHash()
    {
        var hash = new HashCode();
        hash.Add(Display);
        hash.Add(Visibility);
        hash.Add(OverflowX);
        hash.Add(OverflowY);
        hash.Add(Position);
        hash.Add(InsetTop);
        hash.Add(InsetRight);
        hash.Add(InsetBottom);
        hash.Add(InsetLeft);
        hash.Add(Width);
        hash.Add(Height);
        hash.Add(MinWidth);
        hash.Add(MinHeight);
        hash.Add(MaxWidth);
        hash.Add(MaxHeight);
        hash.Add(AspectRatio);
        hash.Add(Debug);
        hash.Add(DebugBelow);
        hash.Add(MarginTop);
        hash.Add(MarginRight);
        hash.Add(MarginBottom);
        hash.Add(MarginLeft);
        hash.Add(PaddingTop);
        hash.Add(PaddingRight);
        hash.Add(PaddingBottom);
        hash.Add(PaddingLeft);
        hash.Add(BorderTop);
        hash.Add(BorderRight);
        hash.Add(BorderBottom);
        hash.Add(BorderLeft);
        hash.Add(AlignItems);
        hash.Add(AlignSelf);
        hash.Add(JustifyContent);
        hash.Add(AlignContent);
        hash.Add(GapX);
        hash.Add(GapY);
        hash.Add(FlexDirection);
        hash.Add(FlexWrap);
        hash.Add(FlexBasis);
        hash.Add(FlexGrow);
        hash.Add(FlexShrink);
        hash.Add(Background);
        hash.Add(BorderColor);
        hash.Add(BorderStyle);
        hash.Add(RadiusTopLeft);
        hash.Add(RadiusTopRight);
        hash.Add(RadiusBottomRight);
        hash.Add(RadiusBottomLeft);
        hash.Add(BoxShadows);
        hash.Add(Cursor);
        hash.Add(Opacity);
        hash.Add(ScrollbarHidden);
        hash.Add(RestrictScrollToAxis);
        hash.Add(ScrollbarWidth);
        hash.Add(GridCols);
        hash.Add(GridRows);
        hash.Add(GridLocation);
        hash.Add(Text.Color);
        hash.Add(Text.FontFamily);
        hash.Add(Text.FontSize);
        hash.Add(Text.FontWeight);
        hash.Add(Text.FontStyle);
        hash.Add(Text.FontFeatures);
        hash.Add(Text.FontFallbacks);
        hash.Add(Text.LineHeight);
        hash.Add(Text.BackgroundColor);
        hash.Add(Text.Underline);
        hash.Add(Text.Strikethrough);
        hash.Add(Text.WhiteSpace);
        hash.Add(Text.TextOverflow);
        hash.Add(Text.TextAlign);
        hash.Add(Text.LineClamp);
        return hash.ToHashCode();
    }

    /// <summary>Merges r into this refinement (r wins where set).</summary>
    public StyleRefinement Refine(StyleRefinement r)
    {
        if (r.Display is { } v_Display) Display = v_Display;
        if (r.Visibility is { } v_Visibility) Visibility = v_Visibility;
        if (r.OverflowX is { } v_OverflowX) OverflowX = v_OverflowX;
        if (r.OverflowY is { } v_OverflowY) OverflowY = v_OverflowY;
        if (r.Position is { } v_Position) Position = v_Position;
        if (r.InsetTop is { } v_InsetTop) InsetTop = v_InsetTop;
        if (r.InsetRight is { } v_InsetRight) InsetRight = v_InsetRight;
        if (r.InsetBottom is { } v_InsetBottom) InsetBottom = v_InsetBottom;
        if (r.InsetLeft is { } v_InsetLeft) InsetLeft = v_InsetLeft;
        if (r.Width is { } v_Width) Width = v_Width;
        if (r.Height is { } v_Height) Height = v_Height;
        if (r.MinWidth is { } v_MinWidth) MinWidth = v_MinWidth;
        if (r.MinHeight is { } v_MinHeight) MinHeight = v_MinHeight;
        if (r.MaxWidth is { } v_MaxWidth) MaxWidth = v_MaxWidth;
        if (r.MaxHeight is { } v_MaxHeight) MaxHeight = v_MaxHeight;
        if (r.AspectRatio is { } v_AspectRatio) AspectRatio = v_AspectRatio;
        if (r.Debug is { } v_Debug) Debug = v_Debug;
        if (r.DebugBelow is { } v_DebugBelow) DebugBelow = v_DebugBelow;
        if (r.MarginTop is { } v_MarginTop) MarginTop = v_MarginTop;
        if (r.MarginRight is { } v_MarginRight) MarginRight = v_MarginRight;
        if (r.MarginBottom is { } v_MarginBottom) MarginBottom = v_MarginBottom;
        if (r.MarginLeft is { } v_MarginLeft) MarginLeft = v_MarginLeft;
        if (r.PaddingTop is { } v_PaddingTop) PaddingTop = v_PaddingTop;
        if (r.PaddingRight is { } v_PaddingRight) PaddingRight = v_PaddingRight;
        if (r.PaddingBottom is { } v_PaddingBottom) PaddingBottom = v_PaddingBottom;
        if (r.PaddingLeft is { } v_PaddingLeft) PaddingLeft = v_PaddingLeft;
        if (r.BorderTop is { } v_BorderTop) BorderTop = v_BorderTop;
        if (r.BorderRight is { } v_BorderRight) BorderRight = v_BorderRight;
        if (r.BorderBottom is { } v_BorderBottom) BorderBottom = v_BorderBottom;
        if (r.BorderLeft is { } v_BorderLeft) BorderLeft = v_BorderLeft;
        if (r.AlignItems is { } v_AlignItems) AlignItems = v_AlignItems;
        if (r.AlignSelf is { } v_AlignSelf) AlignSelf = v_AlignSelf;
        if (r.JustifyContent is { } v_JustifyContent) JustifyContent = v_JustifyContent;
        if (r.AlignContent is { } v_AlignContent) AlignContent = v_AlignContent;
        if (r.GapX is { } v_GapX) GapX = v_GapX;
        if (r.GapY is { } v_GapY) GapY = v_GapY;
        if (r.FlexDirection is { } v_FlexDirection) FlexDirection = v_FlexDirection;
        if (r.FlexWrap is { } v_FlexWrap) FlexWrap = v_FlexWrap;
        if (r.FlexBasis is { } v_FlexBasis) FlexBasis = v_FlexBasis;
        if (r.FlexGrow is { } v_FlexGrow) FlexGrow = v_FlexGrow;
        if (r.FlexShrink is { } v_FlexShrink) FlexShrink = v_FlexShrink;
        if (r.Background is { } v_Background) Background = v_Background;
        if (r.BorderColor is { } v_BorderColor) BorderColor = v_BorderColor;
        if (r.BorderStyle is { } v_BorderStyle) BorderStyle = v_BorderStyle;
        if (r.RadiusTopLeft is { } v_RadiusTopLeft) RadiusTopLeft = v_RadiusTopLeft;
        if (r.RadiusTopRight is { } v_RadiusTopRight) RadiusTopRight = v_RadiusTopRight;
        if (r.RadiusBottomRight is { } v_RadiusBottomRight) RadiusBottomRight = v_RadiusBottomRight;
        if (r.RadiusBottomLeft is { } v_RadiusBottomLeft) RadiusBottomLeft = v_RadiusBottomLeft;
        if (r.BoxShadows is { } v_BoxShadows) BoxShadows = v_BoxShadows;
        if (r.Cursor is { } v_Cursor) Cursor = v_Cursor;
        if (r.Opacity is { } v_Opacity) Opacity = v_Opacity;
        if (r.ScrollbarHidden is { } v_ScrollbarHidden) ScrollbarHidden = v_ScrollbarHidden;
        if (r.RestrictScrollToAxis is { } v_RestrictScrollToAxis) RestrictScrollToAxis = v_RestrictScrollToAxis;
        if (r.ScrollbarWidth is { } v_ScrollbarWidth) ScrollbarWidth = v_ScrollbarWidth;
        if (r.GridCols is { } v_GridCols) GridCols = v_GridCols;
        if (r.GridRows is { } v_GridRows) GridRows = v_GridRows;
        if (r.GridLocation is { } v_GridLocation) GridLocation = v_GridLocation;
        Text.Refine(r.Text);
        return this;
    }

    /// <summary>A copy of this refinement.</summary>
    public StyleRefinement Clone() { var c = new StyleRefinement(); c.Refine(this); return c; }
    /// <summary>The default style with this refinement applied.</summary>
    public Style ToStyle() => new Style().Refine(this);
}
