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
