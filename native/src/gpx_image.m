// Image decode (ImageIO), SVG rasterization (NSImage) and image encoding for tests (PARITY 2.13, agent A).
// Upstream decodes with the `image` crate and renders SVG with resvg (crates/gpui/src/svg_renderer.rs, elements/img.rs); here the
// platform does both with system frameworks. Implementation is original. All pixels are straight-alpha RGBA8, rows top-down.
#import "gpx_internal.h"
#import <AppKit/AppKit.h>
#import <ImageIO/ImageIO.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

void* gpx_image_open(const uint8_t* data, int32_t len, int32_t* frames) { @autoreleasepool {
    *frames = 0;
    CFDataRef d = CFDataCreate(NULL, data, len);
    CGImageSourceRef src = d ? CGImageSourceCreateWithData(d, NULL) : NULL;
    if (d) CFRelease(d);
    if (!src) return NULL;
    size_t n = CGImageSourceGetCount(src);
    if (n == 0 || CGImageSourceGetStatus(src) != kCGImageStatusComplete) { CFRelease(src); return NULL; }
    *frames = (int32_t)n;
    return (void*)src;
}}

static double frame_delay(CGImageSourceRef src, size_t i) {
    CFDictionaryRef props = CGImageSourceCopyPropertiesAtIndex(src, i, NULL);
    if (!props) return 0;
    double delay = 0;
    const CFStringRef dicts[2] = { kCGImagePropertyGIFDictionary, kCGImagePropertyPNGDictionary };
    const CFStringRef unclamped[2] = { kCGImagePropertyGIFUnclampedDelayTime, kCGImagePropertyAPNGUnclampedDelayTime };
    const CFStringRef clamped[2] = { kCGImagePropertyGIFDelayTime, kCGImagePropertyAPNGDelayTime };
    for (int k = 0; k < 2 && delay <= 0; k++) {
        CFDictionaryRef sub = CFDictionaryGetValue(props, dicts[k]);
        if (!sub) continue;
        CFNumberRef v = CFDictionaryGetValue(sub, unclamped[k]);
        if (!v || (CFNumberGetValue(v, kCFNumberDoubleType, &delay), delay <= 0)) {
            v = CFDictionaryGetValue(sub, clamped[k]);
            if (v) CFNumberGetValue(v, kCFNumberDoubleType, &delay);
        }
    }
    CFRelease(props);
    return delay;
}

int32_t gpx_image_frame_info(void* p, int32_t i, int32_t* w, int32_t* h, double* delay) { @autoreleasepool {
    CGImageSourceRef src = (CGImageSourceRef)p;
    CGImageRef img = CGImageSourceCreateImageAtIndex(src, (size_t)i, NULL);
    if (!img) return 0;
    *w = (int32_t)CGImageGetWidth(img); *h = (int32_t)CGImageGetHeight(img);
    *delay = frame_delay(src, (size_t)i);
    CGImageRelease(img);
    return 1;
}}

// Draws into a premultiplied RGBA bitmap, then un-premultiplies in place.
static void unpremultiply(uint8_t* px, size_t n) {
    for (size_t i = 0; i < n; i++, px += 4) {
        uint8_t a = px[3];
        if (a == 0) { px[0] = px[1] = px[2] = 0; continue; }
        if (a == 255) continue;
        for (int c = 0; c < 3; c++) { int v = (px[c] * 255 + a / 2) / a; px[c] = (uint8_t)(v > 255 ? 255 : v); }
    }
}
static CGContextRef rgba_context(uint8_t* rgba, int32_t w, int32_t h) {
    CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef ctx = CGBitmapContextCreate(rgba, (size_t)w, (size_t)h, 8, (size_t)w * 4, cs,
                                             (CGBitmapInfo)kCGImageAlphaPremultipliedLast | kCGBitmapByteOrder32Big);
    CGColorSpaceRelease(cs);
    return ctx;
}

int32_t gpx_image_frame_pixels(void* p, int32_t i, uint8_t* rgba, int32_t w, int32_t h) { @autoreleasepool {
    CGImageRef img = CGImageSourceCreateImageAtIndex((CGImageSourceRef)p, (size_t)i, NULL);
    if (!img) return 0;
    memset(rgba, 0, (size_t)w * h * 4);
    CGContextRef ctx = rgba_context(rgba, w, h);
    if (!ctx) { CGImageRelease(img); return 0; }
    CGContextSetBlendMode(ctx, kCGBlendModeCopy);
    CGContextDrawImage(ctx, CGRectMake(0, 0, w, h), img);
    CGContextRelease(ctx); CGImageRelease(img);
    unpremultiply(rgba, (size_t)w * h);
    return 1;
}}

void gpx_image_close(void* p) { if (p) CFRelease((CGImageSourceRef)p); }

// SVG (or any image NSImage reads) rasterized to w x h. NSImage reads SVG through _NSSVGImageRep on current macOS.
int32_t gpx_svg_rasterize(const uint8_t* data, int32_t len, int32_t w, int32_t h, uint8_t* rgba) { @autoreleasepool {
    NSImage* img = [[NSImage alloc] initWithData:[NSData dataWithBytes:data length:(NSUInteger)len]];
    if (!img || img.representations.count == 0 || w <= 0 || h <= 0) return 0;
    memset(rgba, 0, (size_t)w * h * 4);
    CGContextRef ctx = rgba_context(rgba, w, h);
    if (!ctx) return 0;
    NSGraphicsContext* g = [NSGraphicsContext graphicsContextWithCGContext:ctx flipped:NO];
    [NSGraphicsContext saveGraphicsState];
    NSGraphicsContext.currentContext = g;
    [img drawInRect:NSMakeRect(0, 0, w, h) fromRect:NSZeroRect operation:NSCompositingOperationSourceOver fraction:1.0];
    [NSGraphicsContext restoreGraphicsState];
    CGContextRelease(ctx);
    unpremultiply(rgba, (size_t)w * h);
    return 1;
}}

// SVG drawn through an affine transform (A2). The bitmap context is y-up and NSImage draws unflipped (image top at the rect's top),
// so a point (p, q) of the drawing rect maps to unit (u, v) = (p / sx, 1 - q / sy). With the output y flipped (Y = H - y) the CTM is
//   X = M11 u + M12 v + Dx,  Y = H - (M21 u + M22 v + Dy)
// i.e. a = M11/sx, b = -M21/sx, c = -M12/sy, d = M22/sy, tx = M12 + Dx, ty = H - M22 - Dy. The rect is (0,0,sx,sy) with sx, sy the
// lengths the unit axes map to, so the image is asked for its output-sized rendering (not a 1x1 one).
// Drawn at ss x ss supersampling (4 when the buffer stays under 16 Mpx, else 2 or 1) and box-filtered down in premultiplied space:
// coverage is then close to exact, and the seam CoreGraphics antialiasing leaves between abutting shapes (each edge antialiased on
// its own) shrinks to a fraction of a pixel instead of a visible line in the alpha mask.
static void draw_svg_transformed(NSImage* img, uint8_t* rgba, int32_t w, int32_t h, const double m[6]) {
    double m11 = m[0], m12 = m[1], m21 = m[2], m22 = m[3], dx = m[4], dy = m[5];
    double sx = fmax(1.0, sqrt(m11 * m11 + m21 * m21)), sy = fmax(1.0, sqrt(m12 * m12 + m22 * m22));
    CGContextRef ctx = rgba_context(rgba, w, h);
    if (!ctx) return;
    CGContextConcatCTM(ctx, CGAffineTransformMake(m11 / sx, -m21 / sx, -m12 / sy, m22 / sy, m12 + dx, (double)h - m22 - dy));
    CGContextSetInterpolationQuality(ctx, kCGInterpolationHigh);
    NSGraphicsContext* g = [NSGraphicsContext graphicsContextWithCGContext:ctx flipped:NO];
    [NSGraphicsContext saveGraphicsState];
    NSGraphicsContext.currentContext = g;
    [img drawInRect:NSMakeRect(0, 0, sx, sy) fromRect:NSZeroRect operation:NSCompositingOperationSourceOver fraction:1.0 respectFlipped:NO hints:nil];
    [NSGraphicsContext restoreGraphicsState];
    CGContextRelease(ctx);
}

int32_t gpx_svg_rasterize_transformed(const uint8_t* data, int32_t len, int32_t w, int32_t h, const float* m, uint8_t* rgba) { @autoreleasepool {
    NSImage* img = [[NSImage alloc] initWithData:[NSData dataWithBytes:data length:(NSUInteger)len]];
    if (!img || img.representations.count == 0 || w <= 0 || h <= 0 || !m) return 0;
    memset(rgba, 0, (size_t)w * h * 4);
    if (fabs((double)m[0] * m[3] - (double)m[1] * m[2]) < 1e-12) return 1;   // degenerate: nothing visible
    int32_t ss = (int64_t)w * h * 16 <= 16 * 1024 * 1024 ? 4 : (int64_t)w * h * 4 <= 16 * 1024 * 1024 ? 2 : 1;
    if (ss == 1) {
        double mm[6] = { m[0], m[1], m[2], m[3], m[4], m[5] };
        draw_svg_transformed(img, rgba, w, h, mm);
        unpremultiply(rgba, (size_t)w * h);
        return 1;
    }
    int32_t W = w * ss, Hh = h * ss;
    uint8_t* big = calloc((size_t)W * Hh * 4, 1);
    if (!big) return 0;
    double mm[6] = { m[0] * ss, m[1] * ss, m[2] * ss, m[3] * ss, m[4] * ss, m[5] * ss };   // the same transform, then scale by ss
    draw_svg_transformed(img, big, W, Hh, mm);
    int32_t n = ss * ss;
    for (int32_t y = 0; y < h; y++)
        for (int32_t x = 0; x < w; x++) {
            uint32_t acc[4] = {0, 0, 0, 0};
            for (int32_t j = 0; j < ss; j++) {
                const uint8_t* row = big + ((size_t)(y * ss + j) * W + (size_t)x * ss) * 4;
                for (int32_t i = 0; i < ss; i++) for (int c = 0; c < 4; c++) acc[c] += row[i * 4 + c];
            }
            uint8_t* o = rgba + ((size_t)y * w + x) * 4;
            for (int c = 0; c < 4; c++) o[c] = (uint8_t)((acc[c] + (uint32_t)n / 2) / (uint32_t)n);
        }
    free(big);
    unpremultiply(rgba, (size_t)w * h);
    return 1;
}}

// Test/diagnostic encoder: frames of straight RGBA (count * w*h*4 bytes) → PNG (0), JPEG (1) or GIF (2) file; delay per frame (GIF).
int32_t gpx_image_encode(const uint16_t* path, int32_t len, int32_t format, const uint8_t* rgba, int32_t count, int32_t w, int32_t h,
                         double delay) { @autoreleasepool {
    UTType* type = format == 1 ? UTTypeJPEG : format == 2 ? UTTypeGIF : UTTypePNG;
    NSURL* url = [NSURL fileURLWithPath:gpx_str(path, len)];
    CGImageDestinationRef dst = CGImageDestinationCreateWithURL((__bridge CFURLRef)url, (__bridge CFStringRef)type.identifier, (size_t)count, NULL);
    if (!dst) return 0;
    CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    NSDictionary* frameProps = format == 2 ? @{ (__bridge NSString*)kCGImagePropertyGIFDictionary:
                                                  @{ (__bridge NSString*)kCGImagePropertyGIFDelayTime: @(delay) } } : nil;
    if (format == 1) frameProps = @{ (__bridge NSString*)kCGImageDestinationLossyCompressionQuality: @1.0 };
    for (int32_t f = 0; f < count; f++) {
        CFDataRef data = CFDataCreate(NULL, rgba + (size_t)f * w * h * 4, (CFIndex)w * h * 4);
        CGDataProviderRef dp = CGDataProviderCreateWithCFData(data);
        CGImageRef img = CGImageCreate((size_t)w, (size_t)h, 8, 32, (size_t)w * 4, cs,
                                       (CGBitmapInfo)kCGImageAlphaLast | kCGBitmapByteOrder32Big, dp, NULL, false, kCGRenderingIntentDefault);
        if (img) CGImageDestinationAddImage(dst, img, (__bridge CFDictionaryRef)frameProps);
        CGImageRelease(img); CGDataProviderRelease(dp); CFRelease(data);
    }
    int32_t ok = CGImageDestinationFinalize(dst) ? 1 : 0;
    CFRelease(dst); CGColorSpaceRelease(cs);
    return ok;
}}
