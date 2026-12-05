// PHASE-1 CONTRACT (lead). GPU scene primitives (GPUI: scene.rs Quad/Shadow/Underline/Sprites).
// Producer: core Window paint APIs (agent B). Consumers: Metal renderer + CoreGraphics fallback (agent A).
// All coordinates are DEVICE pixels (logical * scale), top-left origin. ContentMask is the clip rectangle: renderers
// must discard every fragment outside it. Colors are straight-alpha sRGB. Order is the global paint order.
// Struct layout is sequential/blittable so renderers may copy spans directly; GPU-side packing/alignment is the renderer's job.
using System.Runtime.InteropServices;

namespace Gpx;

public enum BackgroundKind : uint { Solid = 0, LinearGradient = 1 }

/// <summary>Fill for quads: a solid color or a two-stop linear gradient (Angle in degrees, 0 = bottom-to-top, 90 = left-to-right).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Background(BackgroundKind Kind, float Angle, Rgba Color0, float Stop0, Rgba Color1, float Stop1)
{
    public static Background Solid(Rgba c) => new(BackgroundKind.Solid, 0, c, 0, c, 1);
    public static Background LinearGradient(float angle, Rgba from, Rgba to) => new(BackgroundKind.LinearGradient, angle, from, 0, to, 1);
    public bool IsTransparent => Kind == BackgroundKind.Solid && Color0.A <= 0;
    public static implicit operator Background(Rgba c) => Solid(c);
}

public enum BorderStyle : uint { Solid = 0, Dashed = 1 }

/// <summary>Rounded rectangle with optional border (GPUI: Quad).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Quad
{
    public uint Order;
    public BorderStyle BorderStyle;
    public Bounds Bounds;
    public Bounds ContentMask;
    public Background Background;
    public Rgba BorderColor;
    public Corners CornerRadii;
    public Edges BorderWidths;
}

/// <summary>Blurred rounded-rect drop shadow (GPUI: Shadow). Bounds is the shadow shape before blur.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Shadow
{
    public uint Order;
    public float BlurRadius;
    public Bounds Bounds;
    public Corners CornerRadii;
    public Bounds ContentMask;
    public Rgba Color;
}

/// <summary>Text underline / strikethrough line (GPUI: Underline).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Underline
{
    public uint Order;
    public uint Wavy;
    public Bounds Bounds;
    public Bounds ContentMask;
    public Rgba Color;
    public float Thickness;
    public float Padding0;
}

/// <summary>Alpha-mask sprite tinted with Color, e.g. a text glyph (GPUI: MonochromeSprite).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct MonochromeSprite
{
    public uint Order;
    public uint Padding0;
    public Bounds Bounds;
    public Bounds ContentMask;
    public Rgba Color;
    public AtlasTile Tile;
}

/// <summary>Full-color sprite, e.g. an emoji glyph or image (GPUI: PolychromeSprite).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct PolychromeSprite
{
    public uint Order;
    public uint Grayscale;
    public float Opacity;
    public float Padding0;
    public Bounds Bounds;
    public Bounds ContentMask;
    public Corners CornerRadii;
    public AtlasTile Tile;
}

public enum PrimitiveKind { Shadow, Quad, Underline, MonochromeSprite, PolychromeSprite, Surface }

/// <summary>Identifies an app-produced surface (DX13; see SurfaceSource in core and ISurfaceHost for renderers).</summary>
public readonly record struct SurfaceId(ulong Value);

/// <summary>
/// Draws the latest presented frame of a surface into Bounds (DX13). The renderer samples the image it received for
/// SurfaceId through <see cref="ISurfaceHost"/> (generation &lt;= Generation; never a newer one), scaled to Bounds, clipped
/// to ContentMask and CornerRadii, multiplied by Opacity. A renderer without ISurfaceHost must report surfaces as
/// unsupported (core does: SurfaceSource.Status) rather than draw something else.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct SurfaceSprite
{
    public uint Order;
    public uint Padding0;
    public float Opacity;
    public float Padding1;
    public Bounds Bounds;
    public Bounds ContentMask;
    public Corners CornerRadii;
    public SurfaceId SurfaceId;
    /// <summary>Generation of the frame core handed to the host for this paint.</summary>
    public ulong Generation;
}

/// <summary>A run of same-kind primitives with consecutive paint order: [Start, Start+Count) in that kind's list.
/// For sprites all items in a batch share one atlas texture.</summary>
public readonly record struct PrimitiveBatch(PrimitiveKind Kind, int Start, int Count, AtlasTextureId TextureId);
