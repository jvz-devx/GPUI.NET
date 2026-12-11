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
/// <param name="Color">The shadow color.</param>
/// <param name="Offset">How far the shadow is moved from the element, in logical px.</param>
/// <param name="BlurRadius">The blur radius in logical px.</param>
/// <param name="SpreadRadius">How far the shadow rectangle grows on each side (negative shrinks it), in logical px. For an inset shadow it
/// shrinks the inner rectangle instead.</param>
/// <param name="Inset">True to draw the shadow inside the element, after its background.</param>
public readonly record struct BoxShadow(Rgba Color, Point Offset, float BlurRadius, float SpreadRadius = 0, bool Inset = false)
{
    /// <summary>The same shadow drawn inside the element, after its background (GPUI: BoxShadow::inset).</summary>
    public BoxShadow AsInset() => this with { Inset = true };
}

/// <summary>
/// Fully resolved style of an element (GPUI: Style). Defaults mirror GPUI: display block, flex row/no-wrap,
/// grow 0, shrink 1, sizes auto, no padding/margin/border.
/// </summary>
public sealed partial class Style
{
    // The field list is generated from tools/stylegen/style-fields.tsv (StyleFields.g.cs).

    /// <summary>Text style refinement inherited by descendants (GPUI: Style.text).</summary>
    public TextStyleRefinement Text { get; set; } = new();

    /// <summary>Applies the set fields of r on top of this style.</summary>
    public Style Refine(StyleRefinement r)
    {
        r.ApplyTo(this);
        return this;
    }

    static readonly Style BaseDefaults = new();

    // Runs for every div whose base style is checked (Window.ResolveDivBaseStyle). The defaults are passed in once: Native AOT
    // checks the static base on every BaseDefaults access otherwise.
    internal bool MatchesBase(StyleRefinement refinement) => refinement.ResolvesTo(this, BaseDefaults);

    /// <summary>A deep copy (shadow list and text style copied).</summary>
    public Style Clone()
    {
        var s = (Style)MemberwiseClone();
        s.Text = Text.Clone();
        if (BoxShadows is not null) s.BoxShadows = [.. BoxShadows];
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
public sealed partial class StyleRefinement : IStyled
{
    // The properties, the presence mask behind them and the per-field loops are generated from tools/stylegen/style-fields.tsv
    // (StyleFields.g.cs). Writing null to a property clears its bit.

    TextStyleRefinement? _text;

    /// <summary>Text style refinements inherited by descendants. Created on first access, so a refinement without text settings
    /// allocates none.</summary>
    public TextStyleRefinement Text { get => _text ??= new(); set => _text = value; }

    // Internal readers use this so that reading does not allocate the text refinement.
    internal TextStyleRefinement? TextOrNull => _text;

    StyleRefinement IStyled.Style => this;

    // Hashes field bits only, never a struct's GetHashCode: under Dynamic PGO, HashCode.Combine over the nullable structs boxed
    // Background, Length and FlexDirection values in some JIT processes (112 B per div on a full frame). Unset hashes as 0,
    // floats hash with float.GetHashCode (equal for -0 and +0).
    internal int BaseStyleBucket()
    {
        var m = _set;
        uint h = (m & WidthBit) != 0 ? Hash(_width) : 0;
        h = Mix(h, (m & HeightBit) != 0 ? Hash(_height) : 0);
        h = Mix(h, (m & BackgroundBit) != 0 ? Hash(_background) : 0);
        h = Mix(h, (m & BorderColorBit) != 0 ? Hash(_borderColor) : 0);
        h = Mix(h, (m & PaddingTopBit) != 0 ? Hash(_paddingTop) : 0);
        h = Mix(h, (m & FlexDirectionBit) != 0 ? (uint)_flexDirection + 1 : 0);
        h = Mix(h, BoxShadows is { } shadows ? Hash(shadows) : 0);
        h = Mix(h, _text?.FontSize is { } size ? Hash(size) : 0);
        h = Mix(h, _text?.Color is { } color ? Hash(color) : 0);
        h ^= h >> 15;   // xxHash32's avalanche. A plain xor-rotate-multiply put 3% of 30,000 rows with n/255 colors in shared buckets.
        h *= 2246822519u;
        h ^= h >> 13;
        h *= 3266489917u;
        return (int)(h ^ h >> 16);
    }

    // One xxHash32 round.
    static uint Mix(uint h, uint v) => System.Numerics.BitOperations.RotateLeft(h + v * 2246822519u, 13) * 2654435761u;
    static uint Hash(float f) => (uint)f.GetHashCode();
    static uint Hash(Length l) => Mix(Hash(l.Value), (uint)l.Kind + 1);
    static uint Hash(Rgba c) => Mix(Mix(Mix(Hash(c.R), Hash(c.G)), Hash(c.B)), Hash(c.A));
    // Shadows match by reference, but hash by count and first layer, so a shadowed div, a plain div and a div with other
    // shadows that share the other fields don't take turns evicting each other's style from one bucket.
    static uint Hash(IReadOnlyList<BoxShadow> shadows)
    {
        if (shadows.Count == 0) return 1;
        var s = shadows[0];
        return Mix(Mix(Mix(Mix((uint)shadows.Count + 1, Hash(s.Offset.X)), Hash(s.Offset.Y)), Hash(s.BlurRadius)), Hash(s.SpreadRadius));
    }
    static uint Hash(Background b) =>
        Mix(Mix(Mix(Mix(Mix((uint)b.Kind + 1, Hash(b.Angle)), Hash(b.Color0)), Hash(b.Stop0)), Hash(b.Color1)), Hash(b.Stop1));

    /// <summary>Merges r into this refinement (r wins where set).</summary>
    public StyleRefinement Refine(StyleRefinement r)
    {
        CopySetFields(r);
        if (r._text is { IsEmpty: false } text) Text.Refine(text);
        return this;
    }

    /// <summary>A copy of this refinement.</summary>
    public StyleRefinement Clone()
    {
        var c = (StyleRefinement)MemberwiseClone();
        c._rare = _rare?.Clone();
        c._text = _text is { IsEmpty: false } text ? text.Clone() : null;
        return c;
    }

    /// <summary>The default style with this refinement applied.</summary>
    public Style ToStyle() => new Style().Refine(this);
}
