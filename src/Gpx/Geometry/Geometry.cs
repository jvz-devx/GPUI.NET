// PHASE-1 CONTRACT (lead). After phase 1 owned by agent B. Additive changes allowed; note them in internal design notes
// Units: "logical pixels" (GPUI: Pixels) are plain floats. Scene primitives use device pixels (GPUI: ScaledPixels),
// i.e. logical * Window.ScaleFactor. Origin is top-left, y grows downward, everywhere.
using System.Runtime.InteropServices;

namespace Gpx;

/// <summary>A 2D point (logical or device pixels depending on context).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Point(float X, float Y)
{
    public static readonly Point Zero = new(0, 0);
    public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
    public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
    public static Point operator *(Point a, float s) => new(a.X * s, a.Y * s);
    public static Point operator -(Point a) => new(-a.X, -a.Y);
    public override string ToString() => $"({X}, {Y})";
}

/// <summary>A 2D size.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Size(float Width, float Height)
{
    public static readonly Size Zero = new(0, 0);
    public static Size operator *(Size a, float s) => new(a.Width * s, a.Height * s);
    public override string ToString() => $"{Width}x{Height}";
}

/// <summary>An axis-aligned rectangle: origin (top-left) plus size.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Bounds(Point Origin, Size Size)
{
    public Bounds(float x, float y, float width, float height) : this(new Point(x, y), new Size(width, height)) { }
    public float Left => Origin.X;
    public float Top => Origin.Y;
    public float Right => Origin.X + Size.Width;
    public float Bottom => Origin.Y + Size.Height;
    public float Width => Size.Width;
    public float Height => Size.Height;
    public Point Center => new(Origin.X + Size.Width / 2, Origin.Y + Size.Height / 2);
    public bool IsEmpty => Size.Width <= 0 || Size.Height <= 0;
    public bool Contains(Point p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
    public Bounds Intersect(Bounds o)
    {
        float l = MathF.Max(Left, o.Left), t = MathF.Max(Top, o.Top);
        float r = MathF.Min(Right, o.Right), b = MathF.Min(Bottom, o.Bottom);
        return new Bounds(l, t, MathF.Max(0, r - l), MathF.Max(0, b - t));
    }
    public bool Intersects(Bounds o) => Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom;
    public Bounds Offset(Point d) => new(Origin + d, Size);
    public Bounds Inset(Edges e) => new(Left + e.Left, Top + e.Top, MathF.Max(0, Width - e.Left - e.Right), MathF.Max(0, Height - e.Top - e.Bottom));
    public Bounds Scale(float s) => new(Origin * s, Size * s);
    public static Bounds FromCorners(Point topLeft, Point bottomRight) => new(topLeft, new Size(bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y));
    public override string ToString() => $"[{Left},{Top} {Width}x{Height}]";
}

/// <summary>Per-edge values (padding, margin, border widths).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Edges(float Top, float Right, float Bottom, float Left)
{
    public static Edges All(float v) => new(v, v, v, v);
    public static readonly Edges Zero = new(0, 0, 0, 0);
    public Edges Scale(float s) => new(Top * s, Right * s, Bottom * s, Left * s);
    public bool IsZero => Top == 0 && Right == 0 && Bottom == 0 && Left == 0;
}

/// <summary>Per-corner values (corner radii).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Corners(float TopLeft, float TopRight, float BottomRight, float BottomLeft)
{
    public static Corners All(float v) => new(v, v, v, v);
    public static readonly Corners Zero = new(0, 0, 0, 0);
    public Corners Scale(float s) => new(TopLeft * s, TopRight * s, BottomRight * s, BottomLeft * s);
}

/// <summary>Integer size in device pixels (atlas, textures, images).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct IntSize(int Width, int Height);

/// <summary>Integer rectangle in device pixels (atlas tiles, glyph raster bounds).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct IntBounds(int X, int Y, int Width, int Height)
{
    public IntSize Size => new(Width, Height);
}
