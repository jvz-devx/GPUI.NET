// Units: "logical pixels" (GPUI: Pixels) are plain floats. Scene primitives use device pixels (GPUI: ScaledPixels),
// i.e. logical * Window.ScaleFactor. Origin is top-left, y grows downward, everywhere.
// The small operators below run per element per frame. Native AOT's default inlining budget keeps many of them as calls
// (the JIT inlines them with Dynamic PGO), so the hot ones are marked AggressiveInlining.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Gpx;

/// <summary>A 2D point (logical or device pixels depending on context).</summary>
/// <param name="X">Horizontal coordinate; grows to the right.</param>
/// <param name="Y">Vertical coordinate; grows downward.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Point(float X, float Y)
{
    /// <summary>The origin (0, 0).</summary>
    public static readonly Point Zero = new(0, 0);
    /// <summary>Adds two points component-wise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
    /// <summary>Subtracts two points component-wise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
    /// <summary>Scales both coordinates.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static Point operator *(Point a, float s) => new(a.X * s, a.Y * s);
    /// <summary>Negates both coordinates.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static Point operator -(Point a) => new(-a.X, -a.Y);
    /// <inheritdoc/>
    public override string ToString() => $"({X}, {Y})";
}

/// <summary>A 2D size.</summary>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Size(float Width, float Height)
{
    /// <summary>A zero size.</summary>
    public static readonly Size Zero = new(0, 0);
    /// <summary>Scales both dimensions.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static Size operator *(Size a, float s) => new(a.Width * s, a.Height * s);
    /// <inheritdoc/>
    public override string ToString() => $"{Width}x{Height}";
}

/// <summary>An axis-aligned rectangle: origin (top-left) plus size.</summary>
/// <param name="Origin">The top-left corner.</param>
/// <param name="Size">The width and height.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Bounds(Point Origin, Size Size)
{
    /// <summary>Creates bounds from an origin (x, y) and a size.</summary>
    /// <param name="x">X of the left edge.</param>
    /// <param name="y">Y of the top edge.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public Bounds(float x, float y, float width, float height) : this(new Point(x, y), new Size(width, height)) { }
    /// <summary>X of the left edge.</summary>
    public float Left => Origin.X;
    /// <summary>Y of the top edge.</summary>
    public float Top => Origin.Y;
    /// <summary>X of the right edge (exclusive).</summary>
    public float Right { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Origin.X + Size.Width; }
    /// <summary>Y of the bottom edge (exclusive).</summary>
    public float Bottom { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Origin.Y + Size.Height; }
    /// <summary>Width.</summary>
    public float Width => Size.Width;
    /// <summary>Height.</summary>
    public float Height => Size.Height;
    /// <summary>Center point.</summary>
    public Point Center => new(Origin.X + Size.Width / 2, Origin.Y + Size.Height / 2);
    /// <summary>True when width or height is zero or negative.</summary>
    public bool IsEmpty => Size.Width <= 0 || Size.Height <= 0;
    /// <summary>True when the point lies inside (left/top inclusive, right/bottom exclusive).</summary>
    /// <param name="p">The point, in the same coordinate space as these bounds.</param>
    /// <returns>True when <paramref name="p"/> is inside.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public bool Contains(Point p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
    /// <summary>The overlapping area of two bounds (empty when they do not overlap).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public Bounds Intersect(Bounds o)
    {
        float l = MathF.Max(Left, o.Left), t = MathF.Max(Top, o.Top);
        float r = MathF.Min(Right, o.Right), b = MathF.Min(Bottom, o.Bottom);
        return new Bounds(l, t, MathF.Max(0, r - l), MathF.Max(0, b - t));
    }
    /// <summary>True when the two bounds overlap.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public bool Intersects(Bounds o) => Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom;
    /// <summary>These bounds moved by the given delta.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public Bounds Offset(Point d) => new(Origin + d, Size);
    /// <summary>These bounds shrunk by the given edge widths (never negative).</summary>
    /// <param name="e">The amount to move each edge inward.</param>
    /// <returns>New bounds; width and height are clamped at 0.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public Bounds Inset(Edges e) => new(Left + e.Left, Top + e.Top, MathF.Max(0, Width - e.Left - e.Right), MathF.Max(0, Height - e.Top - e.Bottom));
    /// <summary>Scales origin and size (e.g. logical to device pixels).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public Bounds Scale(float s) => new(Origin * s, Size * s);
    /// <summary>Bounds spanning two corner points.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public static Bounds FromCorners(Point topLeft, Point bottomRight) => new(topLeft, new Size(bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y));
    /// <inheritdoc/>
    public override string ToString() => $"[{Left},{Top} {Width}x{Height}]";
}

/// <summary>Per-edge values (padding, margin, border widths).</summary>
/// <param name="Top">The top edge value.</param>
/// <param name="Right">The right edge value.</param>
/// <param name="Bottom">The bottom edge value.</param>
/// <param name="Left">The left edge value.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Edges(float Top, float Right, float Bottom, float Left)
{
    /// <summary>The same value on all four edges.</summary>
    public static Edges All(float v) => new(v, v, v, v);
    /// <summary>All edges zero.</summary>
    public static readonly Edges Zero = new(0, 0, 0, 0);
    /// <summary>Scales all edges.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public Edges Scale(float s) => new(Top * s, Right * s, Bottom * s, Left * s);
    /// <summary>True when all edges are zero.</summary>
    public bool IsZero { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Top == 0 && Right == 0 && Bottom == 0 && Left == 0; }
}

/// <summary>Per-corner values (corner radii).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Corners(float TopLeft, float TopRight, float BottomRight, float BottomLeft)
{
    /// <summary>The same radius on all four corners.</summary>
    /// <param name="v">The radius for every corner.</param>
    /// <returns>Corners with all four radii set to <paramref name="v"/>.</returns>
    public static Corners All(float v) => new(v, v, v, v);
    /// <summary>All corners zero.</summary>
    public static readonly Corners Zero = new(0, 0, 0, 0);
    /// <summary>Scales all radii.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public Corners Scale(float s) => new(TopLeft * s, TopRight * s, BottomRight * s, BottomLeft * s);
}

/// <summary>Integer size in device pixels (atlas, textures, images).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct IntSize(int Width, int Height);

/// <summary>Integer rectangle in device pixels (atlas tiles, glyph raster bounds).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct IntBounds(int X, int Y, int Width, int Height)
{
    /// <summary>The size part.</summary>
    public IntSize Size => new(Width, Height);
}
