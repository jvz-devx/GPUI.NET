// GPU scene primitives (GPUI: scene.rs Quad/Shadow/Underline/Sprites).
// All coordinates are DEVICE pixels (logical * scale), top-left origin. ContentMask is the clip rectangle: renderers
// must discard every fragment outside it. Colors are straight-alpha sRGB. Order is the global paint order.
// Struct layout is sequential/blittable so renderers may copy spans directly; GPU-side packing/alignment is the renderer's job.
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Gpx;

/// <summary>Kind of quad fill.</summary>
public enum BackgroundKind : uint
{
    /** <summary>One color.</summary> */ Solid = 0,
    /** <summary>Two-stop linear gradient, interpolated in (gamma-encoded) sRGB.</summary> */ LinearGradient = 1,
    /// <summary>Diagonal stripes (GPUI: pattern_slash) in Color0, transparent between them. Added 2026-12-06 (B, S #8, lead pre-approved).
    /// Stop0 = stripe width, Stop1 = gap (interval), both device px in scene primitives. Stripes are lines of constant x + y ("/" shaped in y-down space); width and gap are measured along the x axis:
    /// with u = ((x − left) + (y − top)) / √2 and period P = (Stop0 + Stop1) / √2, a pixel is painted where
    /// min(u mod P, P − u mod P) ≤ Stop0 / (2√2).</summary>
    PatternSlash = 2,
    /// <summary>Checkerboard (GPUI: checkerboard): cells of Stop0 device px from the primitive's top-left; cells with odd
    /// floor((x − left)/Stop0) + floor((y − top)/Stop0) are Color0, even ones transparent. Added 2026-12-06 (B, S #8).</summary>
    Checkerboard = 3,
    /// <summary>Two-stop linear gradient like LinearGradient, interpolated in Oklab (GPUI: ColorSpace::Oklab): convert both stop colors
    /// sRGB → linear → Oklab, interpolate, convert back. Added 2026-12-06 (B, S #8).</summary>
    LinearGradientOklab = 4,
}

/// <summary>Color space a gradient interpolates in (GPUI: ColorSpace).</summary>
public enum ColorSpace { /** <summary>Gamma-encoded sRGB (default).</summary> */ Srgb = 0, /** <summary>Oklab (perceptually even).</summary> */ Oklab = 1 }

/// <summary>Fill for quads: a solid color or a two-stop linear gradient (Angle in degrees, 0 = bottom-to-top, 90 = left-to-right).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Background(BackgroundKind Kind, float Angle, Rgba Color0, float Stop0, Rgba Color1, float Stop1)
{
    /// <summary>A solid color fill.</summary>
    public static Background Solid(Rgba c) => new(BackgroundKind.Solid, 0, c, 0, c, 1);
    /// <summary>A linear gradient from one color to another at the given angle (degrees).</summary>
    public static Background LinearGradient(float angle, Rgba from, Rgba to) => new(BackgroundKind.LinearGradient, angle, from, 0, to, 1);
    /// <summary>Diagonal stripes of color (GPUI: pattern_slash): width = stripe width, interval = gap, logical px in style/paint APIs
    /// (Window scales them to device px).</summary>
    public static Background PatternSlash(Rgba color, float width, float interval) => new(BackgroundKind.PatternSlash, 45, color, width, color, interval);
    /// <summary>Checkerboard of color and transparent cells of size logical px (GPUI: checkerboard).</summary>
    public static Background Checkerboard(Rgba color, float size) => new(BackgroundKind.Checkerboard, 0, color, size, color, 0);
    /// <summary>The gradient's interpolation color space (Srgb for non-gradients).</summary>
    public ColorSpace ColorSpace => Kind == BackgroundKind.LinearGradientOklab ? ColorSpace.Oklab : ColorSpace.Srgb;
    /// <summary>The same gradient interpolated in space (GPUI: Background::color_space); other kinds are returned unchanged.</summary>
    public Background WithColorSpace(ColorSpace space) => Kind switch
    {
        BackgroundKind.LinearGradient or BackgroundKind.LinearGradientOklab =>
            this with { Kind = space == ColorSpace.Oklab ? BackgroundKind.LinearGradientOklab : BackgroundKind.LinearGradient },
        _ => this,
    };
    /// <summary>True for a linear gradient in either color space.</summary>
    public bool IsGradient => Kind is BackgroundKind.LinearGradient or BackgroundKind.LinearGradientOklab;
    /// <summary>True for stripes or checkerboard.</summary>
    public bool IsPattern => Kind is BackgroundKind.PatternSlash or BackgroundKind.Checkerboard;
    /// <summary>True when nothing would be painted (transparent solid or pattern color, or both gradient stops transparent).</summary>
    public bool IsTransparent => IsGradient ? Color0.A <= 0 && Color1.A <= 0 : Color0.A <= 0;
    /// <summary>A solid fill of the color.</summary>
    public static implicit operator Background(Rgba c) => Solid(c);
}

/// <summary>Border line style.</summary>
public enum BorderStyle : uint { /** <summary>Continuous line.</summary> */ Solid = 0, /** <summary>Dashed line.</summary> */ Dashed = 1 }

/// <summary>Rounded rectangle with optional border (GPUI: Quad).</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct Quad
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>Solid or dashed border.</summary>
    public BorderStyle BorderStyle;
    /// <summary>Bounds in device pixels.</summary>
    public Bounds Bounds;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Fill.</summary>
    public Background Background;
    /// <summary>Border color.</summary>
    public Rgba BorderColor;
    /// <summary>Corner radii in device pixels.</summary>
    public Corners CornerRadii;
    /// <summary>Border widths in device pixels.</summary>
    public Edges BorderWidths;
}

/// <summary>Blurred rounded-rect drop shadow (GPUI: Shadow). Bounds is the shadow shape before blur.</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct Shadow
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>Blur radius in device pixels.</summary>
    public float BlurRadius;
    /// <summary>Bounds in device pixels.</summary>
    public Bounds Bounds;
    /// <summary>Corner radii in device pixels.</summary>
    public Corners CornerRadii;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Color (straight alpha).</summary>
    public Rgba Color;
}

/// <summary>
/// Inset box shadow (GPUI: Shadow with inset = true; S #7, appended 2026-12-06 by B, lead pre-approved). A separate primitive so the
/// 72-byte <see cref="Shadow"/> ABI that renderers upload stays unchanged. Painted after the element's background, inside its rounded
/// rect: alpha = Color.A × coverage(Bounds, CornerRadii) × (1 − blurredCoverage(HoleBounds, HoleCornerRadii, BlurRadius)). The hole
/// is the element bounds offset by the shadow offset and shrunk by the spread; its radii are the element radii minus the spread
/// (never below 0). A renderer that cannot draw it must skip and report it, never draw it as a drop shadow. All lengths device px.
/// </summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct InsetShadow
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>Blur radius of the hole's edge (device px; same meaning as Shadow.BlurRadius).</summary>
    public float BlurRadius;
    /// <summary>The element's bounds: the shadow never paints outside them.</summary>
    public Bounds Bounds;
    /// <summary>The element's corner radii.</summary>
    public Corners CornerRadii;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Color (straight alpha).</summary>
    public Rgba Color;
    /// <summary>The unshadowed hole (bounds + offset, shrunk by spread).</summary>
    public Bounds HoleBounds;
    /// <summary>Corner radii of the hole.</summary>
    public Corners HoleCornerRadii;
}

/// <summary>Text underline / strikethrough line (GPUI: Underline).</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct Underline
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>1 for a wavy line, 0 for straight.</summary>
    public uint Wavy;
    /// <summary>Bounds in device pixels.</summary>
    public Bounds Bounds;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Color (straight alpha).</summary>
    public Rgba Color;
    /// <summary>Line thickness in device pixels.</summary>
    public float Thickness;
    /// <summary>Unused (layout padding).</summary>
    public float Padding0;
}

/// <summary>Alpha-mask sprite tinted with Color, e.g. a text glyph (GPUI: MonochromeSprite).</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct MonochromeSprite
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>Unused (layout padding).</summary>
    public uint Padding0;
    /// <summary>Bounds in device pixels.</summary>
    public Bounds Bounds;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Color (straight alpha).</summary>
    public Rgba Color;
    /// <summary>Atlas tile to sample.</summary>
    public AtlasTile Tile;
}

/// <summary>Full-color sprite, e.g. an emoji glyph or image (GPUI: PolychromeSprite).</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct PolychromeSprite
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>1 to draw in grayscale.</summary>
    public uint Grayscale;
    /// <summary>Opacity multiplier (0–1).</summary>
    public float Opacity;
    /// <summary>Unused (layout padding).</summary>
    public float Padding0;
    /// <summary>Bounds in device pixels.</summary>
    public Bounds Bounds;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Corner radii in device pixels.</summary>
    public Corners CornerRadii;
    /// <summary>Atlas tile to sample.</summary>
    public AtlasTile Tile;
}

/// <summary>Kind of scene primitive.</summary>
[Experimental("GPXRENDER")]
public enum PrimitiveKind { /** <summary>Shadow.</summary> */ Shadow, /** <summary>Quad.</summary> */ Quad, /** <summary>Underline.</summary> */ Underline, /** <summary>Single-color sprite.</summary> */ MonochromeSprite, /** <summary>Full-color sprite.</summary> */ PolychromeSprite, /** <summary>Surface sprite.</summary> */ Surface, /** <summary>Filled path (triangles with curve coordinates).</summary> */ Path, /** <summary>Inset box shadow (S #7, appended 2026-12-06).</summary> */ InsetShadow }

/// <summary>Identifies an app-produced surface (DX13; see SurfaceSource in core and ISurfaceHost for renderers).</summary>
public readonly record struct SurfaceId(ulong Value);

/// <summary>
/// Draws the latest presented frame of a surface into Bounds (DX13). The renderer samples the image it received for
/// SurfaceId through <see cref="ISurfaceHost"/> (generation &lt;= Generation; never a newer one), scaled to Bounds, clipped
/// to ContentMask and CornerRadii, multiplied by Opacity. A renderer without ISurfaceHost must report surfaces as
/// unsupported (core does: SurfaceSource.Status) rather than draw something else.
/// </summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct SurfaceSprite
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>Unused (layout padding).</summary>
    public uint Padding0;
    /// <summary>Opacity multiplier (0–1).</summary>
    public float Opacity;
    /// <summary>Unused (layout padding).</summary>
    public float Padding1;
    /// <summary>Bounds in device pixels.</summary>
    public Bounds Bounds;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Corner radii in device pixels.</summary>
    public Corners CornerRadii;
    /// <summary>The surface to draw.</summary>
    public SurfaceId SurfaceId;
    /// <summary>Generation of the frame core handed to the host for this paint.</summary>
    public ulong Generation;
}

/// <summary>A run of same-kind primitives with consecutive paint order: [Start, Start+Count) in that kind's list.
/// For sprites all items in a batch share one atlas texture.</summary>
[Experimental("GPXRENDER")]
public readonly record struct PrimitiveBatch(PrimitiveKind Kind, int Start, int Count, AtlasTextureId TextureId);

/// <summary>
/// One vertex of a path triangle (PARITY 2.13; GPUI: PathVertex). Xy is in device pixels. St are Loop-Blinn coordinates: a fragment
/// of the triangle is inside when St.X² − St.Y ≤ 0, so solid triangles use (0, 1) on every vertex and a quadratic-curve triangle
/// (from, control, to) uses (0, 0), (0.5, 0), (1, 1).
/// </summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct PathVertex
{
    /// <summary>Position in device pixels.</summary>
    public Point Xy;
    /// <summary>Curve coordinates (see the type summary).</summary>
    public Point St;
    /// <summary>Creates a vertex.</summary>
    public PathVertex(Point xy, Point st) { Xy = xy; St = st; }
}

/// <summary>
/// A filled path (PARITY 2.13; GPUI: scene Path). Its triangles are Scene.PathVertices[VertexStart .. VertexStart+VertexCount).
/// Fill rule: non-zero winding. Each triangle adds +1 or −1 where it covers (sign = orientation of its vertices, after the curve
/// test), and a pixel is filled where the sum is not 0. Color is the fill, clipped to ContentMask. Bounds = the vertices'
/// bounding box (device px).
/// </summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public struct PathPrimitive
{
    /// <summary>Global paint order (assigned by Scene.Insert).</summary>
    public uint Order;
    /// <summary>Padding (keeps Bounds 8-byte aligned).</summary>
    public uint Pad;
    /// <summary>Bounding box of the vertices in device pixels (computed by Scene.Insert when empty).</summary>
    public Bounds Bounds;
    /// <summary>Clip rectangle in device pixels.</summary>
    public Bounds ContentMask;
    /// <summary>Fill (solid or gradient over Bounds).</summary>
    public Background Color;
    /// <summary>First vertex in Scene.PathVertices (set by Scene.Insert).</summary>
    public int VertexStart;
    /// <summary>Vertex count, a multiple of 3 (set by Scene.Insert).</summary>
    public int VertexCount;
}
