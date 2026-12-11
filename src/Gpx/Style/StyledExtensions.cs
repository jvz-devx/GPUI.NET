// Fluent style setters that are not one value of a scale. tools/stylegen/generate.py writes the scale setters
// (Styled.cs) into the other part of StyledExtensions.
namespace Gpx;

/// <summary>Elements (and StyleRefinement itself) whose style can be set with the fluent extension methods.</summary>
public interface IStyled
{
    /// <summary>The style refinement the fluent methods write into.</summary>
    StyleRefinement Style { get; }
}

/// <summary>Fluent style setters for any <see cref="IStyled"/> (GPUI: Styled).</summary>
public static partial class StyledExtensions
{
    /// <summary>display: flex.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Flex<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; return e; }
    /// <summary>Sets Display to Display.Block.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Block<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Block; return e; }
    /// <summary>display: none (not laid out, not painted).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Hidden<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.None; return e; }
    /// <summary>Sets Visibility to Visibility.Visible.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Visible<T>(this T e) where T : IStyled { var s = e.Style; s.Visibility = Visibility.Visible; return e; }
    /// <summary>Laid out but not painted.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Invisible<T>(this T e) where T : IStyled { var s = e.Style; s.Visibility = Visibility.Hidden; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.Column.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexCol<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.Column; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.Row.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexRow<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.Row; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.ColumnReverse.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexColReverse<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.ColumnReverse; return e; }
    /// <summary>Sets Display to Display.Flex; FlexDirection to FlexDirection.RowReverse.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexRowReverse<T>(this T e) where T : IStyled { var s = e.Style; s.Display = Display.Flex; s.FlexDirection = FlexDirection.RowReverse; return e; }
    /// <summary>Sets FlexWrap to FlexWrap.Wrap.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexWrap<T>(this T e) where T : IStyled { var s = e.Style; s.FlexWrap = Gpx.FlexWrap.Wrap; return e; }
    /// <summary>Sets FlexWrap to FlexWrap.WrapReverse.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexWrapReverse<T>(this T e) where T : IStyled { var s = e.Style; s.FlexWrap = Gpx.FlexWrap.WrapReverse; return e; }
    /// <summary>Sets FlexWrap to FlexWrap.NoWrap.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexNowrap<T>(this T e) where T : IStyled { var s = e.Style; s.FlexWrap = Gpx.FlexWrap.NoWrap; return e; }
    /// <summary>flex: 1 1 0%.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Flex1<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 1; s.FlexShrink = 1; s.FlexBasis = Length.Fraction(0); return e; }
    /// <summary>Sets FlexGrow to 1; FlexShrink to 1; FlexBasis to auto.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexAuto<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 1; s.FlexShrink = 1; s.FlexBasis = Length.Auto; return e; }
    /// <summary>Sets FlexGrow to 0; FlexShrink to 1; FlexBasis to auto.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexInitial<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 0; s.FlexShrink = 1; s.FlexBasis = Length.Auto; return e; }
    /// <summary>Sets FlexGrow to 0; FlexShrink to 0; FlexBasis to auto.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexNone<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 0; s.FlexShrink = 0; s.FlexBasis = Length.Auto; return e; }
    /// <summary>Sets FlexGrow from v.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="v">The grow factor; 1 when omitted.</param>
    public static T FlexGrow<T>(this T e, float v = 1) where T : IStyled { var s = e.Style; s.FlexGrow = v; return e; }
    /// <summary>Sets FlexGrow to 0.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexGrow0<T>(this T e) where T : IStyled { var s = e.Style; s.FlexGrow = 0; return e; }
    /// <summary>Sets FlexShrink from v.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="v">The shrink factor; 1 when omitted.</param>
    public static T FlexShrink<T>(this T e, float v = 1) where T : IStyled { var s = e.Style; s.FlexShrink = v; return e; }
    /// <summary>Sets FlexShrink to 0.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexShrink0<T>(this T e) where T : IStyled { var s = e.Style; s.FlexShrink = 0; return e; }
    /// <summary>Sets FlexBasis from v.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="v">The flex basis: the item's main-axis size before growing or shrinking.</param>
    public static T FlexBasis<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.FlexBasis = v; return e; }
    /// <summary>Aligns items to the start of each flex line's cross axis (GPUI items_start = align-items: flex-start).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ItemsStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.FlexStart; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Start.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T SelfStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Start; return e; }
    /// <summary>Aligns items to the end of each flex line's cross axis (GPUI items_end = align-items: flex-end).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ItemsEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.FlexEnd; return e; }
    /// <summary>align-self: flex-start (GPUI self_flex_start).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T SelfFlexStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.FlexStart; return e; }
    /// <summary>align-self: flex-end (GPUI self_flex_end).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T SelfFlexEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.FlexEnd; return e; }
    /// <summary>Sets AlignSelf to AlignItems.End.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T SelfEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.End; return e; }
    /// <summary>Sets AlignItems to AlignItems.Center.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ItemsCenter<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.Center; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Center.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T SelfCenter<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Center; return e; }
    /// <summary>Sets AlignItems to AlignItems.Baseline.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ItemsBaseline<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.Baseline; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Baseline.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T SelfBaseline<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Baseline; return e; }
    /// <summary>Sets AlignItems to AlignItems.Stretch.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ItemsStretch<T>(this T e) where T : IStyled { var s = e.Style; s.AlignItems = Gpx.AlignItems.Stretch; return e; }
    /// <summary>Sets AlignSelf to AlignItems.Stretch.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T SelfStretch<T>(this T e) where T : IStyled { var s = e.Style; s.AlignSelf = Gpx.AlignItems.Stretch; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.Start.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T JustifyStart<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.Start; return e; }
    /// <summary>Packs flex lines at the cross-axis start (GPUI content_start = align-content: flex-start).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentStart<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.FlexStart; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.End.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T JustifyEnd<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.End; return e; }
    /// <summary>Packs flex lines at the cross-axis end (GPUI content_end = align-content: flex-end).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentEnd<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.FlexEnd; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.Center.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T JustifyCenter<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.Center; return e; }
    /// <summary>Sets AlignContent to JustifyContent.Center.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentCenter<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.Center; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.SpaceBetween.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T JustifyBetween<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.SpaceBetween; return e; }
    /// <summary>Sets AlignContent to JustifyContent.SpaceBetween.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentBetween<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.SpaceBetween; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.SpaceAround.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T JustifyAround<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.SpaceAround; return e; }
    /// <summary>Sets AlignContent to JustifyContent.SpaceAround.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentAround<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.SpaceAround; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.SpaceEvenly.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T JustifyEvenly<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.SpaceEvenly; return e; }
    /// <summary>Sets AlignContent to JustifyContent.SpaceEvenly.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentEvenly<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.SpaceEvenly; return e; }
    /// <summary>Sets JustifyContent to JustifyContent.Stretch.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T JustifyStretch<T>(this T e) where T : IStyled { var s = e.Style; s.JustifyContent = Gpx.JustifyContent.Stretch; return e; }
    /// <summary>Sets AlignContent to JustifyContent.Stretch.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentStretch<T>(this T e) where T : IStyled { var s = e.Style; s.AlignContent = Gpx.JustifyContent.Stretch; return e; }
    /// <summary>Sets AspectRatio from ratio.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="ratio">Width divided by height, used when one of the two is auto.</param>
    public static T AspectRatio<T>(this T e, float ratio) where T : IStyled { var s = e.Style; s.AspectRatio = ratio; return e; }
    /// <summary>Sets AspectRatio to 1.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T AspectSquare<T>(this T e) where T : IStyled { var s = e.Style; s.AspectRatio = 1; return e; }
    /// <summary>Sets Position to Position.Relative.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Relative<T>(this T e) where T : IStyled { var s = e.Style; s.Position = Gpx.Position.Relative; return e; }
    /// <summary>Sets Position to Position.Absolute.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Absolute<T>(this T e) where T : IStyled { var s = e.Style; s.Position = Gpx.Position.Absolute; return e; }
    /// <summary>Reserves width for scrollbars on scrolling axes (GPUI: scrollbar_width): a vertical scroll container's
    /// content box loses width at the right edge, a horizontal one loses height at the bottom.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="width">The space reserved at the right or bottom edge of a scrolling axis.</param>
    public static T ScrollbarWidth<T>(this T e, Length width) where T : IStyled { var s = e.Style; s.ScrollbarWidth = width; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Hidden.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowHidden<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Scroll.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowScroll<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Scroll; s.OverflowY = Overflow.Scroll; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Visible.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowVisible<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Visible; s.OverflowY = Overflow.Visible; return e; }
    /// <summary>Sets OverflowX, OverflowY to Overflow.Clip.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowClip<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Clip; s.OverflowY = Overflow.Clip; return e; }
    /// <summary>Sets OverflowX to Overflow.Hidden.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowXHidden<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Hidden; return e; }
    /// <summary>Sets OverflowX to Overflow.Scroll.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowXScroll<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Scroll; return e; }
    /// <summary>Sets OverflowX to Overflow.Visible.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowXVisible<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Visible; return e; }
    /// <summary>Sets OverflowX to Overflow.Clip.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowXClip<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowX = Overflow.Clip; return e; }
    /// <summary>Sets OverflowY to Overflow.Hidden.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowYHidden<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Sets OverflowY to Overflow.Scroll.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowYScroll<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Scroll; return e; }
    /// <summary>Sets OverflowY to Overflow.Visible.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowYVisible<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Visible; return e; }
    /// <summary>Sets OverflowY to Overflow.Clip.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T OverflowYClip<T>(this T e) where T : IStyled { var s = e.Style; s.OverflowY = Overflow.Clip; return e; }
    /// <summary>Solid background color.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="c">The fill color.</param>
    public static T Bg<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.Background = Gpx.Background.Solid(c); return e; }
    /// <summary>Sets Background from b.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="b">The fill painted inside the border box: a solid color or a gradient.</param>
    public static T Bg<T>(this T e, Background b) where T : IStyled { var s = e.Style; s.Background = b; return e; }
    /// <summary>Sets BorderColor from c.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="c">The color of every border side; transparent paints no border.</param>
    public static T BorderColor<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.BorderColor = c; return e; }
    /// <summary>Debug builds: red outline around this element (GPUI: debug). No effect in Release builds.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Debug<T>(this T e) where T : IStyled { e.Style.Debug = true; return e; }
    /// <summary>Debug builds: red outline around this element and every element below it (GPUI: debug_below). No effect in Release builds.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T DebugBelow<T>(this T e) where T : IStyled { e.Style.DebugBelow = true; return e; }
    /// <summary>Sets BorderStyle to BorderStyle.Dashed.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T BorderDashed<T>(this T e) where T : IStyled { var s = e.Style; s.BorderStyle = Gpx.BorderStyle.Dashed; return e; }
    // The presets are shared read-only lists. A div whose shadows are the same list as another's can share its resolved Style
    // (Window.ResolveDivBaseStyle compares shadows by reference).
    static readonly IReadOnlyList<BoxShadow> NoShadows = [];
    static readonly IReadOnlyList<BoxShadow> ShadowsSm = [new(new Rgba(0,0,0,0.1f), new Point(0,1), 3), new(new Rgba(0,0,0,0.1f), new Point(0,1), 2, -1)];
    static readonly IReadOnlyList<BoxShadow> ShadowsMd = [new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -1), new(new Rgba(0,0,0,0.1f), new Point(0,2), 4, -2)];
    static readonly IReadOnlyList<BoxShadow> ShadowsLg = [new(new Rgba(0,0,0,0.1f), new Point(0,10), 15, -3), new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -4)];
    static readonly IReadOnlyList<BoxShadow> ShadowsXl = [new(new Rgba(0,0,0,0.1f), new Point(0,20), 25, -5), new(new Rgba(0,0,0,0.1f), new Point(0,8), 10, -6)];
    static readonly IReadOnlyList<BoxShadow> Shadows2xl = [new(new Rgba(0,0,0,0.25f), new Point(0,25), 50, -12)];
    /// <summary>Sets BoxShadows to a copy of shadows.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="shadows">The shadows; the array is copied, and none clears the element's shadows.</param>
    public static T Shadow<T>(this T e, params BoxShadow[] shadows) where T : IStyled { var s = e.Style; s.BoxShadows = shadows.Length == 0 ? NoShadows : [.. shadows]; return e; }
    /// <summary>Sets BoxShadows to an empty list (no shadow, overriding an inherited refinement).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ShadowNone<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = NoShadows; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,1), 3), new(new Rgba(0,0,0,0.1f), new Point(0,1), 2, -1)] (a shared read-only list).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ShadowSm<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = ShadowsSm; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -1), new(new Rgba(0,0,0,0.1f), new Point(0,2), 4, -2)] (a shared read-only list).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ShadowMd<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = ShadowsMd; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,10), 15, -3), new(new Rgba(0,0,0,0.1f), new Point(0,4), 6, -4)] (a shared read-only list).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ShadowLg<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = ShadowsLg; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.1f), new Point(0,20), 25, -5), new(new Rgba(0,0,0,0.1f), new Point(0,8), 10, -6)] (a shared read-only list).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ShadowXl<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = ShadowsXl; return e; }
    /// <summary>Sets BoxShadows to [new(new Rgba(0,0,0,0.25f), new Point(0,25), 50, -12)] (a shared read-only list).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Shadow2xl<T>(this T e) where T : IStyled { var s = e.Style; s.BoxShadows = Shadows2xl; return e; }
    /// <summary>Sets text Color from c.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="c">The text color.</param>
    public static T TextColor<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.Text.Color = c; return e; }
    /// <summary>Sets text BackgroundColor from c.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="c">The color painted behind the text.</param>
    public static T TextBg<T>(this T e, Rgba c) where T : IStyled { var s = e.Style; s.Text.BackgroundColor = c; return e; }
    /// <summary>Sets text FontSize from v.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="v">The font size; a number converts to logical pixels.</param>
    public static T TextSize<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.Text.FontSize = v; return e; }
    /// <summary>Sets text FontSize to 0.75rem (12px at a 16px rem).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextXs<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(0.75f); return e; }
    /// <summary>Sets text FontSize to 0.875rem (14px at a 16px rem).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextSm<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(0.875f); return e; }
    /// <summary>Sets text FontSize to 1rem (16px at a 16px rem).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextBase<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1f); return e; }
    /// <summary>Sets text FontSize to 1.125rem (18px at a 16px rem).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextLg<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.125f); return e; }
    /// <summary>Sets text FontSize to 1.25rem (20px at a 16px rem).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextXl<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.25f); return e; }
    /// <summary>Sets text FontSize to 1.5rem (24px at a 16px rem).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Text2xl<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.5f); return e; }
    /// <summary>Sets text FontSize to 1.875rem (30px at a 16px rem).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Text3xl<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontSize = Length.Rems(1.875f); return e; }
    /// <summary>Sets text FontWeight from w.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="w">The font weight.</param>
    public static T FontWeight<T>(this T e, FontWeight w) where T : IStyled { var s = e.Style; s.Text.FontWeight = w; return e; }
    /// <summary>Sets text FontWeight to FontWeight.Bold.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FontBold<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontWeight = Gpx.FontWeight.Bold; return e; }
    /// <summary>Sets text FontFamily from family.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="family">The font family name.</param>
    public static T FontFamily<T>(this T e, string family) where T : IStyled { var s = e.Style; s.Text.FontFamily = family; return e; }
    /// <summary>Sets text FontStyle to FontStyle.Italic.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Italic<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontStyle = Gpx.FontStyle.Italic; return e; }
    /// <summary>Sets text FontStyle to FontStyle.Normal.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T NotItalic<T>(this T e) where T : IStyled { var s = e.Style; s.Text.FontStyle = Gpx.FontStyle.Normal; return e; }
    /// <summary>Sets text Underline to new UnderlineStyle(1).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Underline<T>(this T e) where T : IStyled { var s = e.Style; s.Text.Underline = new UnderlineStyle(1); return e; }
    /// <summary>Sets text Underline from u.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="u">The underline thickness, color and shape.</param>
    public static T Underline<T>(this T e, UnderlineStyle u) where T : IStyled { var s = e.Style; s.Text.Underline = u; return e; }
    /// <summary>Sets text Strikethrough to new StrikethroughStyle(1).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T LineThrough<T>(this T e) where T : IStyled { var s = e.Style; s.Text.Strikethrough = new StrikethroughStyle(1); return e; }
    /// <summary>Sets text LineHeight from v.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="v">The line height; a number converts to logical pixels.</param>
    public static T LineHeight<T>(this T e, Length v) where T : IStyled { var s = e.Style; s.Text.LineHeight = v; return e; }
    /// <summary>Sets text TextAlign to TextAlign.Left.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextLeft<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextAlign = Gpx.TextAlign.Left; return e; }
    /// <summary>Sets text TextAlign to TextAlign.Center.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextCenter<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextAlign = Gpx.TextAlign.Center; return e; }
    /// <summary>Sets text TextAlign to TextAlign.Right.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextRight<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextAlign = Gpx.TextAlign.Right; return e; }
    /// <summary>Sets text WhiteSpace to WhiteSpace.Nowrap.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T WhitespaceNowrap<T>(this T e) where T : IStyled { var s = e.Style; s.Text.WhiteSpace = WhiteSpace.Nowrap; return e; }
    /// <summary>Sets text WhiteSpace to WhiteSpace.Normal.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T WhitespaceNormal<T>(this T e) where T : IStyled { var s = e.Style; s.Text.WhiteSpace = WhiteSpace.Normal; return e; }
    /// <summary>Sets text TextOverflow to TextOverflow.Truncate.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextEllipsis<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.Truncate; return e; }
    /// <summary>Cuts overflowing single-line text at the start: "…ong text" (GPUI text_ellipsis_start). Combine with WhitespaceNowrap + OverflowHidden.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextEllipsisStart<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.TruncateStart; return e; }
    /// <summary>Cuts overflowing single-line text in the middle: "long fi…name.rs" (GPUI text_ellipsis_middle).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextEllipsisMiddle<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.TruncateMiddle; return e; }
    /// <summary>Single line, clipped, with an ellipsis (GPUI: truncate()).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TruncateText<T>(this T e) where T : IStyled { var s = e.Style; s.Text.TextOverflow = Gpx.TextOverflow.Truncate; s.Text.WhiteSpace = WhiteSpace.Nowrap; s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Sets text LineClamp from lines and OverflowX, OverflowY to Overflow.Hidden.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="lines">The maximum number of lines shown.</param>
    public static T LineClamp<T>(this T e, int lines) where T : IStyled { var s = e.Style; s.Text.LineClamp = lines; s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden; return e; }
    /// <summary>Applies the fields set in r to the text style.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="r">The text fields to apply; only the fields set in it change, and the values are copied.</param>
    public static T TextStyle<T>(this T e, TextStyleRefinement r) where T : IStyled { var s = e.Style; s.Text.Refine(r); return e; }
    /// <summary>Sets Opacity from opacity.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="opacity">Multiplied into this element and its children: 0 is transparent, 1 opaque.</param>
    public static T Opacity<T>(this T e, float opacity) where T : IStyled { var s = e.Style; s.Opacity = opacity; return e; }
    /// <summary>Sets Cursor from c.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="c">The cursor shown while the pointer hovers the element.</param>
    public static T Cursor<T>(this T e, CursorStyle c) where T : IStyled { var s = e.Style; s.Cursor = c; return e; }
    /// <summary>Sets Cursor to CursorStyle.Arrow.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorDefault<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.Arrow; return e; }
    /// <summary>Sets Cursor to CursorStyle.PointingHand.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorPointer<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.PointingHand; return e; }
    /// <summary>Sets Cursor to CursorStyle.IBeam.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorText<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.IBeam; return e; }
    /// <summary>Sets Cursor to CursorStyle.OpenHand.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorGrab<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.OpenHand; return e; }
    /// <summary>Sets Cursor to CursorStyle.ClosedHand.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorGrabbing<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ClosedHand; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeLeftRight.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorEwResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeLeftRight; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUpDown.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorNsResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUpDown; return e; }
    /// <summary>Sets Cursor to CursorStyle.OperationNotAllowed.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorNotAllowed<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.OperationNotAllowed; return e; }
    /// <summary>Sets Cursor to CursorStyle.ContextualMenu (GPUI: cursor_context_menu).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorContextMenu<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ContextualMenu; return e; }
    /// <summary>Sets Cursor to CursorStyle.Crosshair (GPUI: cursor_crosshair).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorCrosshair<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.Crosshair; return e; }
    /// <summary>Sets Cursor to CursorStyle.IBeamCursorForVerticalLayout (GPUI: cursor_vertical_text).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorVerticalText<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.IBeamCursorForVerticalLayout; return e; }
    /// <summary>Sets Cursor to CursorStyle.DragLink (GPUI: cursor_alias).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorAlias<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.DragLink; return e; }
    /// <summary>Sets Cursor to CursorStyle.DragCopy (GPUI: cursor_copy).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorCopy<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.DragCopy; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUpRightDownLeft (GPUI: cursor_nesw_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorNeswResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUpRightDownLeft; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUpLeftDownRight (GPUI: cursor_nwse_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorNwseResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUpLeftDownRight; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeColumn (GPUI: cursor_col_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorColResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeColumn; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeRow (GPUI: cursor_row_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorRowResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeRow; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeUp (GPUI: cursor_n_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorNResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeUp; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeRight (GPUI: cursor_e_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorEResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeRight; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeDown (GPUI: cursor_s_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorSResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeDown; return e; }
    /// <summary>Sets Cursor to CursorStyle.ResizeLeft (GPUI: cursor_w_resize).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorWResize<T>(this T e) where T : IStyled { var s = e.Style; s.Cursor = CursorStyle.ResizeLeft; return e; }
    /// <summary>Sets ScrollbarHidden to true.</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ScrollbarHidden<T>(this T e) where T : IStyled { var s = e.Style; s.ScrollbarHidden = true; return e; }

    static readonly Rgba Black5 = new(0, 0, 0, 0.05f);
    static readonly IReadOnlyList<BoxShadow> Shadows2xs = [new BoxShadow(Black5, new Point(0, 1), 0)];
    static readonly IReadOnlyList<BoxShadow> ShadowsXs = [new BoxShadow(Black5, new Point(0, 1), 2)];

    /// <summary>Smallest drop shadow: 0×1px offset, no blur, black at 5% (upstream <c>shadow_2xs</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Shadow2xs<T>(this T e) where T : IStyled
    {
        e.Style.BoxShadows = Shadows2xs;
        return e;
    }

    /// <summary>Extra-small drop shadow: 0×1px offset, 2px blur, black at 5% (upstream <c>shadow_xs</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ShadowXs<T>(this T e) where T : IStyled
    {
        e.Style.BoxShadows = ShadowsXs;
        return e;
    }

    /// <summary>Sets how overflowing text is truncated (upstream <c>text_overflow</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="overflow">How text that doesn't fit is cut.</param>
    public static T TextOverflow<T>(this T e, TextOverflow overflow) where T : IStyled { e.Style.Text.TextOverflow = overflow; return e; }

    /// <summary>Sets the text alignment inside the element (upstream <c>text_align</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="align">The horizontal alignment of each text line.</param>
    public static T TextAlign<T>(this T e, TextAlign align) where T : IStyled { e.Style.Text.TextAlign = align; return e; }

    /// <summary>
    /// Clips overflow on both axes, disables wrapping and truncates with an ellipsis at the end
    /// (upstream <c>truncate</c> = <c>overflow_hidden().whitespace_nowrap().text_ellipsis()</c>).
    /// </summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T Truncate<T>(this T e) where T : IStyled
    {
        var s = e.Style;
        s.OverflowX = Overflow.Hidden; s.OverflowY = Overflow.Hidden;
        s.Text.WhiteSpace = WhiteSpace.Nowrap;
        s.Text.TextOverflow = Gpx.TextOverflow.Truncate;
        return e;
    }

    /// <summary>Sets flex-grow to 1 (upstream <c>flex_grow_1</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexGrow1<T>(this T e) where T : IStyled { e.Style.FlexGrow = 1; return e; }

    /// <summary>Sets flex-shrink to 1 (upstream <c>flex_shrink_1</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T FlexShrink1<T>(this T e) where T : IStyled { e.Style.FlexShrink = 1; return e; }

    /// <summary>Clears align-content in this refinement so the default applies (upstream <c>content_normal</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T ContentNormal<T>(this T e) where T : IStyled { e.Style.AlignContent = null; return e; }

    /// <summary>
    /// Clears the underline set on this element's text style (upstream <c>text_decoration_none</c>). Like upstream this
    /// unsets the refinement field; it does not force "no underline" over an underline inherited from an ancestor.
    /// </summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecorationNone<T>(this T e) where T : IStyled { e.Style.Text.Underline = null; return e; }

    // Upstream text_decoration_* helpers start from UnderlineStyle::default() (thickness 0, no color, straight) when no
    // underline is set yet, so e.g. text_decoration_color alone yields an invisible 0px underline. Mirrored exactly.
    static UnderlineStyle CurrentUnderline(StyleRefinement s) => s.Text.Underline ?? new UnderlineStyle(0, null, false);

    /// <summary>Sets the underline color, creating a default (0px) underline when none is set (upstream <c>text_decoration_color</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="color">The underline color.</param>
    public static T TextDecorationColor<T>(this T e, Rgba color) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Color = color }; return e; }
    /// <summary>Makes the underline a straight line (upstream <c>text_decoration_solid</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecorationSolid<T>(this T e) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Wavy = false }; return e; }
    /// <summary>Makes the underline wavy (upstream <c>text_decoration_wavy</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecorationWavy<T>(this T e) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Wavy = true }; return e; }
    /// <summary>Sets the underline thickness to 0px (upstream <c>text_decoration_0</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecoration0<T>(this T e) where T : IStyled => e.DecorationThickness(0);
    /// <summary>Sets the underline thickness to 1px (upstream <c>text_decoration_1</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecoration1<T>(this T e) where T : IStyled => e.DecorationThickness(1);
    /// <summary>Sets the underline thickness to 2px (upstream <c>text_decoration_2</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecoration2<T>(this T e) where T : IStyled => e.DecorationThickness(2);
    /// <summary>Sets the underline thickness to 4px (upstream <c>text_decoration_4</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecoration4<T>(this T e) where T : IStyled => e.DecorationThickness(4);
    /// <summary>Sets the underline thickness to 8px (upstream <c>text_decoration_8</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T TextDecoration8<T>(this T e) where T : IStyled => e.DecorationThickness(8);
    static T DecorationThickness<T>(this T e, float px) where T : IStyled { e.Style.Text.Underline = CurrentUnderline(e.Style) with { Thickness = px }; return e; }

    /// <summary>Sets family, weight, style, OpenType features and fallbacks from a font (upstream <c>font</c>).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="font">The font whose family, weight, style, features and fallbacks are copied.</param>
    public static T Font<T>(this T e, Font font) where T : IStyled
    {
        var t = e.Style.Text;
        t.FontFamily = font.Family; t.FontWeight = font.Weight; t.FontStyle = font.Style;
        t.FontFeatures = font.Features; t.FontFallbacks = font.Fallbacks;
        return e;
    }
    /// <summary>Sets the OpenType feature settings for this element's text (TextStyleRefinement.font_features).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="features">The OpenType feature settings.</param>
    public static T FontFeatures<T>(this T e, FontFeatures features) where T : IStyled { e.Style.Text.FontFeatures = features; return e; }
    /// <summary>Sets OpenType feature settings from tag/value pairs, e.g. ("calt", 0), ("tnum", 1).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="settings">OpenType feature tags with their values (0 turns a feature off, 1 on).</param>
    public static T FontFeatures<T>(this T e, params (string Tag, uint Value)[] settings) where T : IStyled => e.FontFeatures(new FontFeatures(settings));
    /// <summary>Sets the fallback families for this element's text (TextStyleRefinement.font_fallbacks).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    /// <param name="families">The fallback family names, in preference order.</param>
    public static T FontFallbacks<T>(this T e, params string[] families) where T : IStyled { e.Style.Text.FontFallbacks = new FontFallbacks(families); return e; }

    /// <summary>Cursor while hovering: <c>move</c>, which upstream maps to the closed hand (gpui_macros styles.rs cursor_move).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorMove<T>(this T e) where T : IStyled { e.Style.Cursor = CursorStyle.ClosedHand; return e; }
    /// <summary>Cursor while hovering: <c>no-drop</c>, which upstream maps to OperationNotAllowed (gpui_macros styles.rs cursor_no_drop).</summary>
    /// <include file='StyledExtensions.docs.xml' path='docs/setter/*'/>
    public static T CursorNoDrop<T>(this T e) where T : IStyled { e.Style.Cursor = CursorStyle.OperationNotAllowed; return e; }
}

/// <summary>Generic fluent helpers.</summary>
public static class FluentExtensions
{
    /// <summary>Applies f when condition is true (GPUI: FluentBuilder::when).</summary>
    /// <typeparam name="T">The element (or other builder) type.</typeparam>
    /// <param name="e">The value to build on.</param>
    /// <param name="condition">Whether to call <paramref name="f"/>.</param>
    /// <param name="f">Called with <paramref name="e"/> when <paramref name="condition"/> is true.</param>
    /// <returns>What <paramref name="f"/> returned, or <paramref name="e"/> when <paramref name="condition"/> is false.</returns>
    public static T When<T>(this T e, bool condition, Func<T, T> f) where T : class => condition ? f(e) : e;
    /// <summary>Applies f with the value when it is not null (GPUI: when_some).</summary>
    /// <typeparam name="T">The element (or other builder) type.</typeparam>
    /// <typeparam name="V">The optional value's type.</typeparam>
    /// <param name="e">The value to build on.</param>
    /// <param name="value">Passed to <paramref name="f"/> when not null.</param>
    /// <param name="f">Called with <paramref name="e"/> and <paramref name="value"/> when <paramref name="value"/> is not null.</param>
    /// <returns>What <paramref name="f"/> returned, or <paramref name="e"/> when <paramref name="value"/> is null.</returns>
    public static T WhenSome<T, V>(this T e, V? value, Func<T, V, T> f) where T : class where V : class => value is null ? e : f(e, value);
    /// <summary>Applies f with the value when it has one (GPUI: when_some, for value types).</summary>
    /// <typeparam name="T">The element (or other builder) type.</typeparam>
    /// <typeparam name="V">The optional value's type.</typeparam>
    /// <param name="e">The value to build on.</param>
    /// <param name="value">Its value is passed to <paramref name="f"/> when it has one.</param>
    /// <param name="f">Called with <paramref name="e"/> and the value when <paramref name="value"/> has one.</param>
    /// <param name="_">Unused; it only keeps this overload apart from the one for reference types.</param>
    /// <returns>What <paramref name="f"/> returned, or <paramref name="e"/> when <paramref name="value"/> is null.</returns>
    public static T WhenSome<T, V>(this T e, V? value, Func<T, V, T> f, int _ = 0) where T : class where V : struct => value is { } v ? f(e, v) : e;
    /// <summary>Passes the element through f (GPUI: map).</summary>
    /// <typeparam name="T">The element (or other builder) type.</typeparam>
    /// <typeparam name="R">The result type.</typeparam>
    /// <param name="e">The value passed to <paramref name="f"/>.</param>
    /// <param name="f">Called once with <paramref name="e"/>.</param>
    /// <returns>What <paramref name="f"/> returned.</returns>
    public static R Map<T, R>(this T e, Func<T, R> f) where T : class => f(e);
}
