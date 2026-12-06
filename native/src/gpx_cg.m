// CoreGraphics CPU fallback renderer (agent A). Replays the same GpxFrame as the Metal renderer for bring-up and
// as a reference in tests. CPU rasterization only; NOT the GPU path. Known differences vs Metal: dashed borders are
// drawn solid, shadows use CG's own blur kernel, gradients interpolate in CG's (unpremultiplied) space.
#import "gpx_internal.h"
#import <CoreGraphics/CoreGraphics.h>
#include <math.h>

static void add_rounded_rect(CGMutablePathRef path, CGRect r, GCorners c) {
    CGFloat maxr = MIN(r.size.width, r.size.height) / 2;
    CGFloat tl = MIN(c.tl, maxr), tr = MIN(c.tr, maxr), br = MIN(c.br, maxr), bl = MIN(c.bl, maxr);
    CGFloat x0 = CGRectGetMinX(r), x1 = CGRectGetMaxX(r), y0 = CGRectGetMinY(r), y1 = CGRectGetMaxY(r);
    CGPathMoveToPoint(path, NULL, x0 + tl, y0);
    CGPathAddLineToPoint(path, NULL, x1 - tr, y0);
    if (tr > 0) CGPathAddArcToPoint(path, NULL, x1, y0, x1, y0 + tr, tr); else CGPathAddLineToPoint(path, NULL, x1, y0);
    CGPathAddLineToPoint(path, NULL, x1, y1 - br);
    if (br > 0) CGPathAddArcToPoint(path, NULL, x1, y1, x1 - br, y1, br); else CGPathAddLineToPoint(path, NULL, x1, y1);
    CGPathAddLineToPoint(path, NULL, x0 + bl, y1);
    if (bl > 0) CGPathAddArcToPoint(path, NULL, x0, y1, x0, y1 - bl, bl); else CGPathAddLineToPoint(path, NULL, x0, y1);
    CGPathAddLineToPoint(path, NULL, x0, y0 + tl);
    if (tl > 0) CGPathAddArcToPoint(path, NULL, x0, y0, x0 + tl, y0, tl); else CGPathAddLineToPoint(path, NULL, x0, y0);
    CGPathCloseSubpath(path);
}

static CGRect R(GBounds b) { return CGRectMake(b.x, b.y, b.w, b.h); }
static CGColorSpaceRef srgb(void) {
    static CGColorSpaceRef cs;
    if (!cs) cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    return cs;
}
// Colors are sRGB: never use the DeviceRGB convenience setters (they would be color-converted).
static CGColorRef make_color(GColor c) { CGFloat v[4] = {c.r, c.g, c.b, c.a}; return CGColorCreate(srgb(), v); }
static void set_fill(CGContextRef ctx, GColor c) { CGColorRef col = make_color(c); CGContextSetFillColorWithColor(ctx, col); CGColorRelease(col); }
static void set_stroke(CGContextRef ctx, GColor c) { CGColorRef col = make_color(c); CGContextSetStrokeColorWithColor(ctx, col); CGColorRelease(col); }

static void clip_mask(CGContextRef ctx, GBounds m) { CGContextClipToRect(ctx, R(m)); }

// Background fill of `area` (device px) inside the current clip. Solid and sRGB gradients use CG; the slash pattern, the checkerboard and
// Oklab gradients (style #8) are evaluated per pixel centre on the CPU with the same formulas as background_at in gpx.metal.
static float srgb_lin(float c) { return c <= 0.04045f ? c / 12.92f : powf((c + 0.055f) / 1.055f, 2.4f); }
static float srgb_gam(float c) { c = fminf(fmaxf(c, 0), 1); return c <= 0.0031308f ? c * 12.92f : 1.055f * powf(c, 1 / 2.4f) - 0.055f; }
static void oklab_of(GColor c, float o[3]) {
    float r = srgb_lin(c.r), g = srgb_lin(c.g), b = srgb_lin(c.b);
    float l = cbrtf(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
    float m = cbrtf(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
    float s = cbrtf(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
    o[0] = 0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s;
    o[1] = 1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s;
    o[2] = 0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s;
}
static void oklab_to_srgb(const float lab[3], float out[3]) {
    float l = lab[0] + 0.3963377774f * lab[1] + 0.2158037573f * lab[2];
    float m = lab[0] - 0.1055613458f * lab[1] - 0.0638541728f * lab[2];
    float s = lab[0] - 0.0894841775f * lab[1] - 1.2914855480f * lab[2];
    l = l * l * l; m = m * m * m; s = s * s * s;
    out[0] = srgb_gam(4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s);
    out[1] = srgb_gam(-1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s);
    out[2] = srgb_gam(-0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s);
}
static void cpu_background(GBackground bg, CGRect bounds, double px, double py, float out[4]) {   // premultiplied
    double rx = px - bounds.origin.x, ry = py - bounds.origin.y;
    float a = 0, rgb[3] = {0, 0, 0};
    if (bg.kind == 2) {
        float sum = bg.stop0 + bg.stop1;
        if (sum > 0) {
            double period = sum * M_SQRT1_2, half_w = period * (bg.stop0 / sum) * 0.5, u = (rx + ry) * M_SQRT1_2;
            double m = u - period * floor(u / period), d = fmin(m, period - m);
            double cov = fmin(fmax(half_w + 0.5 - d, 0), 1);
            a = bg.c0.a * (float)cov; rgb[0] = bg.c0.r; rgb[1] = bg.c0.g; rgb[2] = bg.c0.b;
        }
    } else if (bg.kind == 3) {
        if (bg.stop0 > 0 && (((long)floor(rx / bg.stop0) + (long)floor(ry / bg.stop0)) & 1)) { a = bg.c0.a; rgb[0] = bg.c0.r; rgb[1] = bg.c0.g; rgb[2] = bg.c0.b; }
    } else {
        double ang = bg.angle * M_PI / 180.0, dx = sin(ang), dy = -cos(ang);
        double span = fabs(bounds.size.width * dx) + fabs(bounds.size.height * dy);
        double t = ((px - CGRectGetMidX(bounds)) * dx + (py - CGRectGetMidY(bounds)) * dy) / fmax(span, 1e-4) + 0.5;
        t = fmin(fmax((t - bg.stop0) / fmax(bg.stop1 - bg.stop0, 1e-5), 0), 1);
        float l0[3], l1[3], lab[3];
        oklab_of(bg.c0, l0); oklab_of(bg.c1, l1);
        for (int i = 0; i < 3; i++) lab[i] = l0[i] + (l1[i] - l0[i]) * (float)t;
        oklab_to_srgb(lab, rgb);
        a = bg.c0.a + (bg.c1.a - bg.c0.a) * (float)t;
    }
    out[0] = rgb[0] * a; out[1] = rgb[1] * a; out[2] = rgb[2] * a; out[3] = a;
}

static void fill_background(CGContextRef ctx, CGColorSpaceRef cs, GBackground bg, CGRect bounds, CGRect area) {
    if (bg.kind == 0) { set_fill(ctx, bg.c0); CGContextFillRect(ctx, area); return; }
    if (bg.kind >= 2 && bg.kind <= 4) {
        CGRect a = CGRectIntegral(CGRectIntersection(area, CGRectInset(bounds, -1, -1)));
        if (CGRectIsEmpty(a) || CGRectIsNull(a)) return;
        size_t w = (size_t)a.size.width, h = (size_t)a.size.height;
        uint8_t* px = malloc(w * h * 4);
        for (size_t y = 0; y < h; y++)
            for (size_t x = 0; x < w; x++) {
                float c[4]; cpu_background(bg, bounds, a.origin.x + x + 0.5, a.origin.y + y + 0.5, c);
                uint8_t* d = px + ((h - 1 - y) * w + x) * 4;   // rows bottom-up: the context CTM is flipped (y down)
                for (int i = 0; i < 4; i++) d[i] = (uint8_t)lroundf(fminf(fmaxf(c[i], 0), 1) * 255);
            }
        CGDataProviderRef dp = CGDataProviderCreateWithData(NULL, px, w * h * 4, NULL);
        CGImageRef img = CGImageCreate(w, h, 8, 32, w * 4, cs, kCGImageAlphaPremultipliedLast | kCGBitmapByteOrder32Big, dp, NULL, false, kCGRenderingIntentDefault);
        CGContextSaveGState(ctx);
        CGContextClipToRect(ctx, area);
        CGContextSetInterpolationQuality(ctx, kCGInterpolationNone);
        CGContextDrawImage(ctx, a, img);
        CGContextRestoreGState(ctx);
        CGImageRelease(img); CGDataProviderRelease(dp); free(px);
        return;
    }
    CGFloat comps[8] = {bg.c0.r, bg.c0.g, bg.c0.b, bg.c0.a, bg.c1.r, bg.c1.g, bg.c1.b, bg.c1.a};
    CGFloat locs[2] = {bg.stop0, bg.stop1};
    CGGradientRef g = CGGradientCreateWithColorComponents(cs, comps, locs, 2);
    double a = bg.angle * M_PI / 180.0, dx = sin(a), dy = -cos(a);
    double span = fabs(bounds.size.width * dx) + fabs(bounds.size.height * dy);
    CGPoint c = CGPointMake(CGRectGetMidX(bounds), CGRectGetMidY(bounds));
    CGPoint s = CGPointMake(c.x - dx * span / 2, c.y - dy * span / 2), e = CGPointMake(c.x + dx * span / 2, c.y + dy * span / 2);
    CGContextSaveGState(ctx);
    CGContextClipToRect(ctx, area);
    CGContextDrawLinearGradient(ctx, g, s, e, kCGGradientDrawsBeforeStartLocation | kCGGradientDrawsAfterEndLocation);
    CGContextRestoreGState(ctx);
    CGGradientRelease(g);
}

static void draw_quad(CGContextRef ctx, CGColorSpaceRef cs, const GQuad* q) {
    CGContextSaveGState(ctx);
    clip_mask(ctx, q->mask);
    CGRect outer = R(q->bounds);
    CGMutablePathRef op = CGPathCreateMutable();
    add_rounded_rect(op, outer, q->radii);
    if (q->bg.kind == 0) {
        if (q->bg.c0.a > 0) { set_fill(ctx, q->bg.c0); CGContextAddPath(ctx, op); CGContextFillPath(ctx); }
    } else {
        CGContextSaveGState(ctx);
        CGContextAddPath(ctx, op); CGContextClip(ctx);
        fill_background(ctx, cs, q->bg, outer, outer);
        CGContextRestoreGState(ctx);
    }
    GEdges b = q->border;
    if ((b.top > 0 || b.right > 0 || b.bottom > 0 || b.left > 0) && q->border_color.a > 0) {
        CGMutablePathRef ring = CGPathCreateMutable();
        add_rounded_rect(ring, outer, q->radii);
        CGRect inner = CGRectMake(outer.origin.x + b.left, outer.origin.y + b.top,
                                  outer.size.width - b.left - b.right, outer.size.height - b.top - b.bottom);
        if (inner.size.width > 0 && inner.size.height > 0) {
            GCorners ir = {fmaxf(0, q->radii.tl - fmaxf(b.left, b.top)), fmaxf(0, q->radii.tr - fmaxf(b.right, b.top)),
                           fmaxf(0, q->radii.br - fmaxf(b.right, b.bottom)), fmaxf(0, q->radii.bl - fmaxf(b.left, b.bottom))};
            add_rounded_rect(ring, inner, ir);
        }
        set_fill(ctx, q->border_color);
        CGContextAddPath(ctx, ring);
        CGContextEOFillPath(ctx);
        CGPathRelease(ring);
    }
    CGPathRelease(op);
    CGContextRestoreGState(ctx);
}

static void draw_shadow(CGContextRef ctx, CGColorSpaceRef cs, const GShadow* s) {
    CGContextSaveGState(ctx);
    clip_mask(ctx, s->mask);
    // Draw the shape far to the right and let CG's shadow (offset back) land at the real position.
    const CGFloat off = 100000;
    CGMutablePathRef p = CGPathCreateMutable();
    add_rounded_rect(p, CGRectOffset(R(s->bounds), off, 0), s->radii);
    CGFloat comps[4] = {s->color.r, s->color.g, s->color.b, s->color.a};
    CGColorRef col = CGColorCreate(cs, comps);
    CGContextSetShadowWithColor(ctx, CGSizeMake(-off, 0), s->blur, col);
    set_fill(ctx, (GColor){0, 0, 0, 1});
    CGContextAddPath(ctx, p);
    CGContextFillPath(ctx);
    CGColorRelease(col);
    CGPathRelease(p);
    CGContextRestoreGState(ctx);
}

// Inset shadow (style #7): clip to the element's rounded rect, then fill "everything but the hole" (even-odd frame). With blur, the
// frame is drawn far away and CG's shadow (same convention as draw_shadow) lands at the real position, blurring the hole's edge.
static void draw_inset_shadow(CGContextRef ctx, CGColorSpaceRef cs, const GInsetShadow* s) {
    CGRect el = R(s->bounds);
    if (CGRectIsEmpty(el)) return;
    CGContextSaveGState(ctx);
    clip_mask(ctx, s->mask);
    CGMutablePathRef clip = CGPathCreateMutable();
    add_rounded_rect(clip, el, s->radii);
    CGContextAddPath(ctx, clip); CGContextClip(ctx);
    CGPathRelease(clip);
    CGFloat pad = 3 * fmaxf(s->blur, 0) + 2;
    CGRect frame = CGRectInset(CGRectUnion(el, s->hole.w > 0 && s->hole.h > 0 ? R(s->hole) : el), -pad, -pad);
    const CGFloat off = s->blur > 0 ? 100000 : 0;
    CGMutablePathRef p = CGPathCreateMutable();
    CGPathAddRect(p, NULL, CGRectOffset(frame, off, 0));
    if (s->hole.w > 0 && s->hole.h > 0) add_rounded_rect(p, CGRectOffset(R(s->hole), off, 0), s->hole_radii);
    if (s->blur > 0) {
        CGFloat comps[4] = {s->color.r, s->color.g, s->color.b, s->color.a};
        CGColorRef col = CGColorCreate(cs, comps);
        CGContextSetShadowWithColor(ctx, CGSizeMake(-off, 0), s->blur, col);
        CGColorRelease(col);
        set_fill(ctx, (GColor){0, 0, 0, 1});
    } else set_fill(ctx, s->color);
    CGContextAddPath(ctx, p);
    CGContextEOFillPath(ctx);
    CGPathRelease(p);
    CGContextRestoreGState(ctx);
}

static void draw_underline(CGContextRef ctx, const GUnderline* u) {
    CGContextSaveGState(ctx);
    clip_mask(ctx, u->mask);
    if (!u->wavy) {
        set_fill(ctx, u->color);
        CGContextFillRect(ctx, R(u->bounds));
    } else {
        float t = fmaxf(u->thickness, 1);
        float amp = fmaxf(u->bounds.h * 0.5f - t * 0.5f, 0);
        float k = (float)M_PI / fmaxf(u->bounds.h, 2);
        float cy = u->bounds.y + u->bounds.h * 0.5f;
        set_stroke(ctx, u->color);
        CGContextSetLineWidth(ctx, t);
        CGContextMoveToPoint(ctx, u->bounds.x, cy);
        for (float x = 0; x <= u->bounds.w; x += 0.5f) CGContextAddLineToPoint(ctx, u->bounds.x + x, cy + amp * sinf(x * k));
        CGContextStrokePath(ctx);
    }
    CGContextRestoreGState(ctx);
}

// Draws img into rect r of a y-down context (images are y-up).
static void with_flipped_rect(CGContextRef ctx, CGRect r) {
    CGContextTranslateCTM(ctx, r.origin.x, r.origin.y + r.size.height);
    CGContextScaleCTM(ctx, 1, -1);
}

// Paths (PARITY 2.13): CPU winding accumulation at the same four sample positions Metal uses for 4x MSAA, then the fraction of
// samples with non-zero winding becomes an 8-bit mask that clips the Background fill. Orientation sign and the Loop-Blinn
// curve test follow the same convention as the Metal path_raster shader (see gpx.metal).
static const double kPathSamples[4][2] = {{0.375, 0.125}, {0.875, 0.375}, {0.125, 0.625}, {0.625, 0.875}};

static void draw_path(CGContextRef ctx, CGColorSpaceRef cs, const GPath* p, const GPathVertex* verts, int32_t vertex_count,
                      int32_t width, int32_t height) {
    if (!verts || p->vcount < 3 || p->vstart < 0 || (int64_t)p->vstart + p->vcount > vertex_count) return;
    float fx0 = fmaxf(fmaxf(p->bounds.x, p->mask.x), 0), fy0 = fmaxf(fmaxf(p->bounds.y, p->mask.y), 0);
    float fx1 = fminf(fminf(p->bounds.x + p->bounds.w, p->mask.x + p->mask.w), (float)width);
    float fy1 = fminf(fminf(p->bounds.y + p->bounds.h, p->mask.y + p->mask.h), (float)height);
    int32_t x0 = (int32_t)floorf(fx0), y0 = (int32_t)floorf(fy0), x1 = (int32_t)ceilf(fx1), y1 = (int32_t)ceilf(fy1);
    int32_t rw = x1 - x0, rh = y1 - y0;
    if (rw <= 0 || rh <= 0) return;
    int16_t* wind = calloc((size_t)rw * (size_t)rh * 4, sizeof(int16_t));
    for (int32_t i = p->vstart; i + 2 < p->vstart + p->vcount; i += 3) {
        GPathVertex a = verts[i], b = verts[i + 1], c = verts[i + 2];
        double area = (double)(b.x - a.x) * (c.y - a.y) - (double)(b.y - a.y) * (c.x - a.x);
        if (area == 0) continue;
        int16_t sign = area > 0 ? 1 : -1;
        int32_t tx0 = MAX(x0, (int32_t)floorf(fminf(a.x, fminf(b.x, c.x)))), tx1 = MIN(x1, (int32_t)ceilf(fmaxf(a.x, fmaxf(b.x, c.x))));
        int32_t ty0 = MAX(y0, (int32_t)floorf(fminf(a.y, fminf(b.y, c.y)))), ty1 = MIN(y1, (int32_t)ceilf(fmaxf(a.y, fmaxf(b.y, c.y))));
        for (int32_t py = ty0; py < ty1; py++)
            for (int32_t px = tx0; px < tx1; px++)
                for (int s = 0; s < 4; s++) {
                    double sx = px + kPathSamples[s][0], sy = py + kPathSamples[s][1];
                    double w0 = ((b.x - sx) * (c.y - sy) - (b.y - sy) * (c.x - sx)) / area;
                    double w1 = ((c.x - sx) * (a.y - sy) - (c.y - sy) * (a.x - sx)) / area;
                    double w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    double ss = w0 * a.s + w1 * b.s + w2 * c.s, tt = w0 * a.t + w1 * b.t + w2 * c.t;
                    if (ss * ss - tt > 0) continue;
                    wind[((size_t)(py - y0) * (size_t)rw + (size_t)(px - x0)) * 4 + (size_t)s] += sign;
                }
    }
    // Mask rows bottom-up: the context's CTM is flipped (y down), and CG maps an image's first row to the rect's max y.
    uint8_t* mask = malloc((size_t)rw * (size_t)rh);
    for (int32_t r = 0; r < rh; r++)
        for (int32_t col = 0; col < rw; col++) {
            const int16_t* w4 = wind + ((size_t)r * (size_t)rw + (size_t)col) * 4;
            int n = (w4[0] != 0) + (w4[1] != 0) + (w4[2] != 0) + (w4[3] != 0);
            mask[(size_t)(rh - 1 - r) * (size_t)rw + (size_t)col] = (uint8_t)((n * 255 + 2) / 4);
        }
    free(wind);
    CGColorSpaceRef gray = CGColorSpaceCreateDeviceGray();
    CGDataProviderRef dp = CGDataProviderCreateWithData(NULL, mask, (size_t)rw * (size_t)rh, NULL);
    CGImageRef img = CGImageCreate((size_t)rw, (size_t)rh, 8, 8, (size_t)rw, gray, (CGBitmapInfo)kCGImageAlphaNone, dp, NULL, false, kCGRenderingIntentDefault);
    CGContextSaveGState(ctx);
    clip_mask(ctx, p->mask);
    CGRect area = CGRectMake(x0, y0, rw, rh);
    CGContextClipToMask(ctx, area, img);
    fill_background(ctx, cs, p->bg, R(p->bounds), area);
    CGContextRestoreGState(ctx);
    CGImageRelease(img); CGDataProviderRelease(dp); CGColorSpaceRelease(gray);
    free(mask);
}

static void draw_mono(CGContextRef ctx, GpxGpu* gpu, const GMono* m) {
    id<MTLTexture> t = [gpu atlasTexture:0 index:m->tile.tex_index];
    if (!t || m->tile.w <= 0 || m->tile.h <= 0) return;
    size_t w = (size_t)m->tile.w, h = (size_t)m->tile.h;
    uint8_t* px = malloc(w * h);
    [t getBytes:px bytesPerRow:w fromRegion:MTLRegionMake2D((NSUInteger)m->tile.x, (NSUInteger)m->tile.y, w, h) mipmapLevel:0];
    CGColorSpaceRef gray = CGColorSpaceCreateDeviceGray();
    CGDataProviderRef dp = CGDataProviderCreateWithData(NULL, px, w * h, NULL);
    CGImageRef img = CGImageCreate(w, h, 8, 8, w, gray, (CGBitmapInfo)kCGImageAlphaNone, dp, NULL, false, kCGRenderingIntentDefault);
    CGContextSaveGState(ctx);
    clip_mask(ctx, m->mask);
    CGRect r = R(m->bounds);
    with_flipped_rect(ctx, r);
    CGContextClipToMask(ctx, CGRectMake(0, 0, r.size.width, r.size.height), img);
    set_fill(ctx, m->color);
    CGContextFillRect(ctx, CGRectMake(0, 0, r.size.width, r.size.height));
    CGContextRestoreGState(ctx);
    CGImageRelease(img); CGDataProviderRelease(dp); CGColorSpaceRelease(gray);
    free(px);
}

static void draw_poly(CGContextRef ctx, CGColorSpaceRef cs, GpxGpu* gpu, const GPoly* s) {
    id<MTLTexture> t = [gpu atlasTexture:1 index:s->tile.tex_index];
    if (!t || s->tile.w <= 0 || s->tile.h <= 0) return;
    size_t w = (size_t)s->tile.w, h = (size_t)s->tile.h;
    uint8_t* px = malloc(w * h * 4);
    [t getBytes:px bytesPerRow:w * 4 fromRegion:MTLRegionMake2D((NSUInteger)s->tile.x, (NSUInteger)s->tile.y, w, h) mipmapLevel:0];
    if (s->grayscale) {
        for (size_t i = 0; i < w * h; i++) {
            uint8_t* p = px + i * 4;   // BGRA premultiplied
            float l = 0.0722f * p[0] + 0.7152f * p[1] + 0.2126f * p[2];
            uint8_t v = (uint8_t)fminf(255, l + 0.5f);
            p[0] = p[1] = p[2] = v;
        }
    }
    CGDataProviderRef dp = CGDataProviderCreateWithData(NULL, px, w * h * 4, NULL);
    CGImageRef img = CGImageCreate(w, h, 8, 32, w * 4, cs, kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little,
                                   dp, NULL, false, kCGRenderingIntentDefault);
    CGContextSaveGState(ctx);
    clip_mask(ctx, s->mask);
    CGRect r = R(s->bounds);
    CGMutablePathRef p = CGPathCreateMutable();
    add_rounded_rect(p, r, s->radii);
    CGContextAddPath(ctx, p); CGContextClip(ctx);
    CGContextSetAlpha(ctx, s->opacity);
    with_flipped_rect(ctx, r);
    CGContextDrawImage(ctx, CGRectMake(0, 0, r.size.width, r.size.height), img);
    CGContextRestoreGState(ctx);
    CGPathRelease(p); CGImageRelease(img); CGDataProviderRelease(dp);
    free(px);
}

// DX13 surface: the host's CPU copy (straight RGBA) stretched to bounds, clipped like a polychrome sprite.
typedef struct { uint32_t order, pad0; float opacity, pad1; GBounds bounds, mask; GCorners radii; uint64_t surface_id, generation; } GSurfaceSprite;
_Static_assert(sizeof(GSurfaceSprite) == GPX_SIZEOF_SURFACE, "SurfaceSprite layout");
static void draw_surface(CGContextRef ctx, CGColorSpaceRef cs, GpxSurfaceHost* host, const GSurfaceSprite* s) {
    // CPU content only: a GPU producer's texture (DX13 phase 2) is not read back here; that sprite is skipped and counted.
    NSData* rgba = nil; int32_t ew = 0, eh = 0;
    if (![host content:s->surface_id texture:NULL rgba:&rgba width:&ew height:&eh premultiplied:NULL] || !rgba) { GPX_COUNT(surface_sprites_skipped, 1); return; }
    CGDataProviderRef dp = CGDataProviderCreateWithCFData((__bridge CFDataRef)rgba);
    CGImageRef img = CGImageCreate((size_t)ew, (size_t)eh, 8, 32, (size_t)ew * 4, cs,
                                   kCGImageAlphaLast | kCGBitmapByteOrder32Big, dp, NULL, true, kCGRenderingIntentDefault);
    CGContextSaveGState(ctx);
    clip_mask(ctx, s->mask);
    CGRect r = R(s->bounds);
    CGMutablePathRef p = CGPathCreateMutable();
    add_rounded_rect(p, r, s->radii);
    CGContextAddPath(ctx, p); CGContextClip(ctx);
    CGContextSetAlpha(ctx, s->opacity);
    CGContextSetInterpolationQuality(ctx, kCGInterpolationMedium);
    with_flipped_rect(ctx, r);
    CGContextDrawImage(ctx, CGRectMake(0, 0, r.size.width, r.size.height), img);
    CGContextRestoreGState(ctx);
    CGPathRelease(p); CGImageRelease(img); CGDataProviderRelease(dp);
    GPX_COUNT(surface_sprites_drawn, 1);
}

int32_t gpx_cg_render_into(GpxGpu* gpu, const GpxFrame* f, uint8_t* out, int32_t straight) { @autoreleasepool {
    if (f->width <= 0 || f->height <= 0) return 0;
    size_t w = (size_t)f->width, h = (size_t)f->height;
    CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    uint8_t* buf = straight ? malloc(w * h * 4) : out;
    CGContextRef ctx = CGBitmapContextCreate(buf, w, h, 8, w * 4, cs, kCGImageAlphaPremultipliedLast | kCGBitmapByteOrder32Big);
    if (!ctx) { CGColorSpaceRelease(cs); if (straight) free(buf); return 0; }
    CGContextClearRect(ctx, CGRectMake(0, 0, w, h));
    CGContextTranslateCTM(ctx, 0, (CGFloat)h);
    CGContextScaleCTM(ctx, 1, -1);    // y-down, top-left origin like the scene
    set_fill(ctx, (GColor){f->clear[0], f->clear[1], f->clear[2], f->clear[3]});
    CGContextFillRect(ctx, CGRectMake(0, 0, w, h));
    for (int32_t i = 0; i < f->batch_count; i++) {
        const GpxBatch* b = &f->batches[i];
        for (int32_t k = 0; k < b->count; k++) {
            int32_t idx = b->start + k;
            switch (b->kind) {
                case GPX_PRIM_SHADOW: draw_shadow(ctx, cs, &((const GShadow*)f->shadows)[idx]); break;
                case GPX_PRIM_QUAD: draw_quad(ctx, cs, &((const GQuad*)f->quads)[idx]); break;
                case GPX_PRIM_UNDERLINE: draw_underline(ctx, &((const GUnderline*)f->underlines)[idx]); break;
                case GPX_PRIM_MONO: if (gpu) draw_mono(ctx, gpu, &((const GMono*)f->monos)[idx]); break;
                case GPX_PRIM_POLY: if (gpu) draw_poly(ctx, cs, gpu, &((const GPoly*)f->polys)[idx]); break;
                case GPX_PRIM_SURFACE: draw_surface(ctx, cs, (__bridge GpxSurfaceHost*)f->surface_host, &((const GSurfaceSprite*)f->surfaces)[idx]); break;
                case GPX_PRIM_INSET_SHADOW:
                    if (f->inset_shadows && idx < f->inset_shadow_count) draw_inset_shadow(ctx, cs, &((const GInsetShadow*)f->inset_shadows)[idx]);
                    break;
                case GPX_PRIM_PATH:
                    if (f->paths && idx < f->path_count)
                        draw_path(ctx, cs, &((const GPath*)f->paths)[idx], (const GPathVertex*)f->path_vertices, f->path_vertex_count, f->width, f->height);
                    break;
            }
        }
    }
    CGContextFlush(ctx);
    CGContextRelease(ctx);
    CGColorSpaceRelease(cs);
    if (straight) {
        for (size_t i = 0; i < w * h; i++) {
            uint8_t* s = buf + i * 4; uint8_t* d = out + i * 4;
            uint8_t a = s[3];
            if (a == 0) { d[0] = d[1] = d[2] = d[3] = 0; continue; }
            if (a == 255) { memcpy(d, s, 4); continue; }
            for (int c = 0; c < 3; c++) d[c] = (uint8_t)MIN(255, (s[c] * 255 + a / 2) / a);
            d[3] = a;
        }
        free(buf);
    }
    return 1;
}}
