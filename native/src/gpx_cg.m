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
        CGFloat comps[8] = {q->bg.c0.r, q->bg.c0.g, q->bg.c0.b, q->bg.c0.a, q->bg.c1.r, q->bg.c1.g, q->bg.c1.b, q->bg.c1.a};
        CGFloat locs[2] = {q->bg.stop0, q->bg.stop1};
        CGGradientRef g = CGGradientCreateWithColorComponents(cs, comps, locs, 2);
        double a = q->bg.angle * M_PI / 180.0;
        double dx = sin(a), dy = -cos(a);
        double span = fabs(outer.size.width * dx) + fabs(outer.size.height * dy);
        CGPoint c = CGPointMake(CGRectGetMidX(outer), CGRectGetMidY(outer));
        CGPoint s = CGPointMake(c.x - dx * span / 2, c.y - dy * span / 2), e = CGPointMake(c.x + dx * span / 2, c.y + dy * span / 2);
        CGContextDrawLinearGradient(ctx, g, s, e, kCGGradientDrawsBeforeStartLocation | kCGGradientDrawsAfterEndLocation);
        CGGradientRelease(g);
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
    GpxSurfaceEntry* e = [host entry:s->surface_id];
    if (!e.rgba) { GPX_COUNT(surface_sprites_skipped, 1); return; }
    CGDataProviderRef dp = CGDataProviderCreateWithCFData((__bridge CFDataRef)e.rgba);
    CGImageRef img = CGImageCreate((size_t)e.width, (size_t)e.height, 8, 32, (size_t)e.width * 4, cs,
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
