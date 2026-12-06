// Minimal CPU rasterizer for headless readback: solid/gradient quads (rounded corners via coverage test, borders),
// monochrome sprites as tinted coverage, polychrome sprites copied, all clipped to their content mask. Drop shadows and
// underlines are drawn as plain rectangles; inset shadows as the element minus a linearly blurred hole. Backgrounds: solid,
// sRGB/Oklab gradients, slash pattern, checkerboard. Intended for coarse pixel assertions in tests, not visual fidelity.
namespace Gpx.Headless;

/// <summary>Rasterizes a scene on the CPU for screenshot tests (quads, borders, shadows, sprites, surfaces).</summary>
public static class SoftwareRaster
{
    /// <summary>A surface image uploaded through ISurfaceHost (straight RGBA8).</summary>
    public readonly record struct SurfaceImage(ulong Generation, IntSize Size, byte[] Pixels);

    /// <summary>Rasterizes the scene to an RGBA image.</summary>
    public static RgbaImage Render(Scene scene, HeadlessAtlas atlas) => Render(scene, atlas, null);

    /// <summary>Rasterizes the scene to an RGBA image, drawing surface sprites from the given images.</summary>
    public static RgbaImage Render(Scene scene, HeadlessAtlas atlas, IReadOnlyDictionary<SurfaceId, SurfaceImage>? surfaces)
    {
        int w = Math.Max(1, scene.ViewportSize.Width), h = Math.Max(1, scene.ViewportSize.Height);
        var px = new float[w * h * 4];
        var c = scene.ClearColor;
        for (int i = 0; i < w * h; i++) { px[i * 4] = c.R; px[i * 4 + 1] = c.G; px[i * 4 + 2] = c.B; px[i * 4 + 3] = c.A; }
        foreach (var batch in scene.Batches())
        {
            for (int k = batch.Start; k < batch.Start + batch.Count; k++)
            {
                switch (batch.Kind)
                {
                    case PrimitiveKind.Quad: DrawQuad(px, w, h, scene.Quads[k]); break;
                    case PrimitiveKind.Path: DrawPath(px, w, h, scene.Paths[k], scene.PathVertices); break;
                    case PrimitiveKind.Surface:
                    {
                        var s = scene.Surfaces[k];
                        if (surfaces is null || !surfaces.TryGetValue(s.SurfaceId, out var img)) break;
                        var b = s.Bounds;
                        Fill(px, w, h, b, s.ContentMask, (x, y) =>
                        {
                            float fx = x + 0.5f, fy = y + 0.5f;
                            if (!InsideRounded(b, s.CornerRadii, fx, fy)) return Rgba.Transparent;
                            // Nearest sample, image stretched to the bounds.
                            int sx = Math.Clamp((int)((fx - b.Left) / b.Width * img.Size.Width), 0, img.Size.Width - 1);
                            int sy = Math.Clamp((int)((fy - b.Top) / b.Height * img.Size.Height), 0, img.Size.Height - 1);
                            int i = (sy * img.Size.Width + sx) * 4;
                            return new Rgba(img.Pixels[i] / 255f, img.Pixels[i + 1] / 255f, img.Pixels[i + 2] / 255f, img.Pixels[i + 3] / 255f * s.Opacity);
                        });
                        break;
                    }
                    case PrimitiveKind.Shadow: { var s = scene.Shadows[k]; Fill(px, w, h, s.Bounds, s.ContentMask, (_, _) => s.Color with { A = s.Color.A * 0.5f }); break; }
                    case PrimitiveKind.InsetShadow:
                    {
                        // Inside the element's rounded rect, minus the hole; the hole edge ramps linearly over ±BlurRadius.
                        var s = scene.InsetShadows[k];
                        Fill(px, w, h, s.Bounds, s.ContentMask, (x, y) =>
                        {
                            float fx = x + 0.5f, fy = y + 0.5f;
                            if (!InsideRounded(s.Bounds, s.CornerRadii, fx, fy)) return Rgba.Transparent;
                            float d = RoundedDistance(s.HoleBounds, s.HoleCornerRadii, fx, fy);
                            float hole = s.BlurRadius <= 0 ? (d <= 0 ? 1 : 0) : Math.Clamp(0.5f - d / (2 * s.BlurRadius), 0, 1);
                            return s.Color with { A = s.Color.A * (1 - hole) };
                        });
                        break;
                    }
                    case PrimitiveKind.Underline: { var u = scene.Underlines[k]; Fill(px, w, h, u.Bounds, u.ContentMask, (_, _) => u.Color); break; }
                    case PrimitiveKind.MonochromeSprite:
                    {
                        var s = scene.MonochromeSprites[k];
                        var tp = atlas.TilePixels(s.Tile.TileId);
                        Fill(px, w, h, s.Bounds, s.ContentMask, (x, y) =>
                        {
                            if (tp is not { } t) return s.Color;
                            int tx = x - (int)s.Bounds.Left, ty = y - (int)s.Bounds.Top;
                            if (tx < 0 || ty < 0 || tx >= t.Size.Width || ty >= t.Size.Height) return Rgba.Transparent;
                            return s.Color with { A = s.Color.A * t.Pixels[ty * t.Size.Width + tx] / 255f };
                        });
                        break;
                    }
                    default:
                    {
                        var s = scene.PolychromeSprites[k];
                        var tp = atlas.TilePixels(s.Tile.TileId);
                        Fill(px, w, h, s.Bounds, s.ContentMask, (x, y) =>
                        {
                            if (tp is not { } t) return Rgba.Transparent;
                            float fx = x + 0.5f, fy = y + 0.5f;
                            if (!InsideRounded(s.Bounds, s.CornerRadii, fx, fy)) return Rgba.Transparent;
                            // Tile stretched to the bounds (images); 1:1 when the sizes match (emoji). Nearest sample.
                            int tx = (int)MathF.Floor((fx - s.Bounds.Left) / s.Bounds.Width * t.Size.Width);
                            int ty = (int)MathF.Floor((fy - s.Bounds.Top) / s.Bounds.Height * t.Size.Height);
                            if (tx < 0 || ty < 0 || tx >= t.Size.Width || ty >= t.Size.Height) return Rgba.Transparent;
                            int i = (ty * t.Size.Width + tx) * 4;
                            float a = t.Pixels[i + 3] / 255f;
                            if (a <= 0) return Rgba.Transparent;
                            float r = t.Pixels[i + 2] / 255f / a, g = t.Pixels[i + 1] / 255f / a, b = t.Pixels[i] / 255f / a;
                            if (s.Grayscale != 0) r = g = b = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                            return new Rgba(r, g, b, a * s.Opacity);
                        });
                        break;
                    }
                }
            }
        }
        var bytes = new byte[w * h * 4];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)Math.Clamp((int)MathF.Round(px[i] * 255), 0, 255);
        return new RgbaImage(w, h, bytes);
    }

    static void DrawQuad(float[] px, int w, int h, Quad q)
    {
        var b = q.Bounds; var bw = q.BorderWidths; var r = q.CornerRadii;
        Fill(px, w, h, b, q.ContentMask, (x, y) =>
        {
            float fx = x + 0.5f, fy = y + 0.5f;
            if (!InsideRounded(b, r, fx, fy)) return Rgba.Transparent;
            bool inBorder = fx < b.Left + bw.Left || fx >= b.Right - bw.Right || fy < b.Top + bw.Top || fy >= b.Bottom - bw.Bottom;
            if (inBorder && q.BorderColor.A > 0) return q.BorderColor;
            return Sample(q.Background, b, fx, fy);
        });
    }

    static Rgba Sample(Background bg, Bounds b, float fx, float fy)
    {
        switch (bg.Kind)
        {
            case BackgroundKind.Solid: return bg.Color0;
            case BackgroundKind.PatternSlash:
            {
                float hgt = bg.Stop0 + bg.Stop1;
                if (hgt <= 0) return Rgba.Transparent;
                float period = hgt * MathF.Sqrt(0.5f), threshold = period * (bg.Stop0 / hgt) / 2;
                float u = ((fx - b.Left) + (fy - b.Top)) * MathF.Sqrt(0.5f);
                float m = u % period; if (m < 0) m += period;
                return MathF.Min(m, period - m) <= threshold ? bg.Color0 : Rgba.Transparent;
            }
            case BackgroundKind.Checkerboard:
            {
                if (bg.Stop0 <= 0) return Rgba.Transparent;
                long ix = (long)MathF.Floor((fx - b.Left) / bg.Stop0), iy = (long)MathF.Floor((fy - b.Top) / bg.Stop0);
                return ((ix + iy) & 1) != 0 ? bg.Color0 : Rgba.Transparent;
            }
        }
        // Linear gradient: angle 0 = bottom→top, 90 = left→right.
        float rad = bg.Angle * MathF.PI / 180f;
        float dx = MathF.Sin(rad), dy = -MathF.Cos(rad);
        float half = (MathF.Abs(dx) * b.Width + MathF.Abs(dy) * b.Height) / 2;
        float t = half <= 0 ? 0 : Math.Clamp(((fx - b.Center.X) * dx + (fy - b.Center.Y) * dy) / (2 * half) + 0.5f, 0, 1);
        return bg.Kind == BackgroundKind.LinearGradientOklab ? LerpOklab(bg.Color0, bg.Color1, t) : Lerp(bg.Color0, bg.Color1, t);
    }

    // Oklab interpolation (Ottosson's published sRGB-linear ↔ Oklab transform); alpha interpolates linearly.
    static Rgba LerpOklab(Rgba a, Rgba b, float t)
    {
        var (l1, a1, b1) = ToOklab(a); var (l2, a2, b2) = ToOklab(b);
        return FromOklab(l1 + (l2 - l1) * t, a1 + (a2 - a1) * t, b1 + (b2 - b1) * t, a.A + (b.A - a.A) * t);
    }
    static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    static float ToGamma(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
    internal static (float L, float A, float B) ToOklab(Rgba c)
    {
        float r = ToLinear(c.R), g = ToLinear(c.G), bl = ToLinear(c.B);
        float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * bl);
        float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * bl);
        float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * bl);
        return (0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }
    internal static Rgba FromOklab(float L, float A, float B, float alpha)
    {
        float l = L + 0.3963377774f * A + 0.2158037573f * B, m = L - 0.1055613458f * A - 0.0638541728f * B, s = L - 0.0894841775f * A - 1.2914855480f * B;
        l = l * l * l; m = m * m * m; s = s * s * s;
        float r = 4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s;
        float g = -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s;
        float bl = -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s;
        return new Rgba(Math.Clamp(ToGamma(r), 0, 1), Math.Clamp(ToGamma(g), 0, 1), Math.Clamp(ToGamma(bl), 0, 1), alpha);
    }

    // Signed distance from (fx, fy) to a rounded rect (negative inside).
    static float RoundedDistance(Bounds b, Corners r, float fx, float fy)
    {
        float cx = b.Left + b.Width / 2, cy = b.Top + b.Height / 2;
        float rad = fx < cx ? (fy < cy ? r.TopLeft : r.BottomLeft) : (fy < cy ? r.TopRight : r.BottomRight);
        rad = MathF.Min(rad, MathF.Min(b.Width, b.Height) / 2);
        float qx = MathF.Abs(fx - cx) - (b.Width / 2 - rad), qy = MathF.Abs(fy - cy) - (b.Height / 2 - rad);
        float ox = MathF.Max(qx, 0), oy = MathF.Max(qy, 0);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0) - rad;
    }

    // Non-zero winding at pixel centers: each triangle containing the point adds its orientation sign, curve triangles only where
    // the interpolated Loop-Blinn coordinates satisfy s² − t ≤ 0. No antialiasing (tests assert interior/exterior pixels).
    static void DrawPath(float[] px, int w, int h, PathPrimitive p, PrimitiveList<PathVertex> verts)
    {
        var b = p.Bounds;
        Fill(px, w, h, b, p.ContentMask, (x, y) =>
        {
            float fx = x + 0.5f, fy = y + 0.5f;
            int winding = 0;
            for (int i = p.VertexStart; i < p.VertexStart + p.VertexCount; i += 3)
            {
                var a = verts[i]; var bb = verts[i + 1]; var c = verts[i + 2];
                float area = (bb.Xy.X - a.Xy.X) * (c.Xy.Y - a.Xy.Y) - (bb.Xy.Y - a.Xy.Y) * (c.Xy.X - a.Xy.X);
                if (area == 0) continue;
                float w0 = ((bb.Xy.X - fx) * (c.Xy.Y - fy) - (bb.Xy.Y - fy) * (c.Xy.X - fx)) / area;
                float w1 = ((c.Xy.X - fx) * (a.Xy.Y - fy) - (c.Xy.Y - fy) * (a.Xy.X - fx)) / area;
                float w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                float s = w0 * a.St.X + w1 * bb.St.X + w2 * c.St.X, t = w0 * a.St.Y + w1 * bb.St.Y + w2 * c.St.Y;
                if (s * s - t > 0) continue;
                winding += area > 0 ? 1 : -1;
            }
            return winding != 0 ? Sample(p.Color, b, fx, fy) : Rgba.Transparent;
        });
    }

    static bool InsideRounded(Bounds b, Corners r, float x, float y)
    {
        float rad; float cx, cy;
        if (x < b.Left + r.TopLeft && y < b.Top + r.TopLeft) { rad = r.TopLeft; cx = b.Left + rad; cy = b.Top + rad; }
        else if (x > b.Right - r.TopRight && y < b.Top + r.TopRight) { rad = r.TopRight; cx = b.Right - rad; cy = b.Top + rad; }
        else if (x > b.Right - r.BottomRight && y > b.Bottom - r.BottomRight) { rad = r.BottomRight; cx = b.Right - rad; cy = b.Bottom - rad; }
        else if (x < b.Left + r.BottomLeft && y > b.Bottom - r.BottomLeft) { rad = r.BottomLeft; cx = b.Left + rad; cy = b.Bottom - rad; }
        else return true;
        float ddx = x - cx, ddy = y - cy;
        return ddx * ddx + ddy * ddy <= rad * rad;
    }

    static Rgba Lerp(Rgba a, Rgba b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

    static void Fill(float[] px, int w, int h, Bounds b, Bounds mask, Func<int, int, Rgba> color)
    {
        var clip = b.Intersect(mask);
        int x0 = Math.Max(0, (int)MathF.Floor(clip.Left)), y0 = Math.Max(0, (int)MathF.Floor(clip.Top));
        int x1 = Math.Min(w, (int)MathF.Ceiling(clip.Right)), y1 = Math.Min(h, (int)MathF.Ceiling(clip.Bottom));
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var c = color(x, y);
                if (c.A <= 0) continue;
                int i = (y * w + x) * 4;
                float a = Math.Clamp(c.A, 0, 1), ia = 1 - a;
                px[i] = c.R * a + px[i] * ia; px[i + 1] = c.G * a + px[i + 1] * ia; px[i + 2] = c.B * a + px[i + 2] * ia;
                px[i + 3] = a + px[i + 3] * ia;
            }
    }
}
