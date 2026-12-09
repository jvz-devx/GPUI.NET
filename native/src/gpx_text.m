// CoreText text system: font resolution, metrics, shaping with fallback, glyph rasterization (agent A).
// Behavior modeled on gpui_macos's text system (font ids per actual post-fallback font, UTF-16 indices,
// color-glyph fonts reported as emoji); implementation is original.
#import "gpx_internal.h"
#import <CoreText/CoreText.h>
#import <AppKit/AppKit.h>
#include <math.h>

@interface GpxTextSystem : NSObject {
@public
    NSMutableArray* fonts;              // id → CTFontRef (bridged), reference size 12
    NSMutableDictionary<NSString*, NSNumber*>* byPostScript;
    NSMutableDictionary<NSString*, NSNumber*>* resolveCache;
    NSMutableDictionary<NSString*, id>* sizedCache;  // "id:size" → CTFont
    NSMutableArray* addedDescriptors;   // CTFontDescriptorRef from AddFonts (process-local; never registered globally)
}
@end
@implementation GpxTextSystem
@end

static CTFontRef font_at(GpxTextSystem* ts, int32_t fid) {
    if (fid < 0 || (NSUInteger)fid >= ts->fonts.count) fid = 0;
    return (__bridge CTFontRef)ts->fonts[(NSUInteger)fid];
}

// Returns the id for a font (by PostScript name), adding it when unseen. Caller holds the lock.
static int32_t font_id_for(GpxTextSystem* ts, CTFontRef font) {
    NSString* ps = (__bridge_transfer NSString*)CTFontCopyPostScriptName(font);
    if (!ps) ps = @"?";
    NSNumber* n = ts->byPostScript[ps];
    if (n) return n.intValue;
    CTFontRef base = CTFontCreateCopyWithAttributes(font, 12.0, NULL, NULL);
    [ts->fonts addObject:(__bridge_transfer id)base];
    int32_t fid = (int32_t)ts->fonts.count - 1;
    ts->byPostScript[ps] = @(fid);
    GPX_COUNT(fonts_cached, 1);
    return fid;
}

static CTFontRef sized_font(GpxTextSystem* ts, int32_t fid, CGFloat size) {
    NSString* key = [NSString stringWithFormat:@"%d:%.3f", fid, size];
    id f = ts->sizedCache[key];
    if (f) return (__bridge CTFontRef)f;
    CTFontRef sized = CTFontCreateCopyWithAttributes(font_at(ts, fid), size, NULL, NULL);
    if (ts->sizedCache.count > 512) [ts->sizedCache removeAllObjects];
    ts->sizedCache[key] = (__bridge_transfer id)sized;
    return sized;
}

void* gpx_text_create(void) { @autoreleasepool {
    GpxTextSystem* ts = [GpxTextSystem new];
    ts->fonts = [NSMutableArray array];
    ts->byPostScript = [NSMutableDictionary dictionary];
    ts->resolveCache = [NSMutableDictionary dictionary];
    ts->sizedCache = [NSMutableDictionary dictionary];
    ts->addedDescriptors = [NSMutableArray array];
    // Font 0 is always the system UI font (fallback for unknown ids).
    CTFontRef sys = CTFontCreateUIFontForLanguage(kCTFontUIFontSystem, 12.0, NULL);
    font_id_for(ts, sys);
    CFRelease(sys);
    GPX_COUNT(text_systems_live, 1);
    return (__bridge_retained void*)ts;
}}

void gpx_text_destroy(void* p) { @autoreleasepool {
    if (!p) return;
    GpxTextSystem* ts = (__bridge_transfer GpxTextSystem*)p;
    GPX_COUNT(fonts_cached, -(int64_t)ts->fonts.count);
    GPX_COUNT(text_systems_live, -1);
}}

int32_t gpx_text_add_font(void* p, const uint8_t* data, int32_t len) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    CFDataRef d = CFDataCreate(NULL, data, len);
    CFArrayRef descs = CTFontManagerCreateFontDescriptorsFromData(d);
    CFRelease(d);
    if (!descs) return 0;
    int32_t n = (int32_t)CFArrayGetCount(descs);
    @synchronized (ts) {
        for (CFIndex i = 0; i < n; i++) [ts->addedDescriptors addObject:(__bridge id)CFArrayGetValueAtIndex(descs, i)];
        [ts->resolveCache removeAllObjects];
    }
    CFRelease(descs);
    return n;
}}

static NSString* family_of(CTFontDescriptorRef d) {
    return (__bridge_transfer NSString*)CTFontDescriptorCopyAttribute(d, kCTFontFamilyNameAttribute);
}

int32_t gpx_text_font_family_names(void* p, uint16_t** out, int32_t* len) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    NSMutableOrderedSet* names = [NSMutableOrderedSet orderedSet];
    @synchronized (ts) {
        for (id d in ts->addedDescriptors) { NSString* f = family_of((__bridge CTFontDescriptorRef)d); if (f) [names addObject:f]; }
    }
    NSArray* sys = (__bridge_transfer NSArray*)CTFontManagerCopyAvailableFontFamilyNames();
    [names addObjectsFromArray:sys];
    NSString* joined = [names.array componentsJoinedByString:@"\n"];
    *len = (int32_t)joined.length;
    *out = malloc(sizeof(uint16_t) * (joined.length + 1));
    [joined getCharacters:(unichar*)*out range:NSMakeRange(0, joined.length)];
    return (int32_t)names.count;
}}

// CSS weight (100..900) → CoreText weight trait (-1..1), piecewise linear through AppKit's named weights.
static CGFloat ct_weight(float css) {
    static const float cssW[] = {100, 200, 300, 400, 500, 600, 700, 800, 900};
    static const float ctW[] = {-0.8f, -0.6f, -0.4f, 0.0f, 0.23f, 0.3f, 0.4f, 0.56f, 0.62f};
    if (css <= 100) return ctW[0];
    if (css >= 900) return ctW[8];
    for (int i = 0; i < 8; i++)
        if (css <= cssW[i + 1]) { float t = (css - cssW[i]) / 100.0f; return ctW[i] + (ctW[i + 1] - ctW[i]) * t; }
    return 0;
}

static CGFloat desc_weight(CTFontDescriptorRef d, BOOL* italic) {
    NSDictionary* traits = (__bridge_transfer NSDictionary*)CTFontDescriptorCopyAttribute(d, kCTFontTraitsAttribute);
    NSNumber* w = traits[(__bridge NSString*)kCTFontWeightTrait];
    NSNumber* sym = traits[(__bridge NSString*)kCTFontSymbolicTrait];
    NSNumber* slant = traits[(__bridge NSString*)kCTFontSlantTrait];
    *italic = ((sym.unsignedIntValue & kCTFontTraitItalic) != 0) || fabs(slant.doubleValue) > 0.01;
    return w ? w.doubleValue : 0;
}

static CTFontDescriptorRef best_match(NSArray* candidates, CGFloat weight, BOOL italic) {
    CTFontDescriptorRef best = NULL; double bestScore = 1e9;
    for (id c in candidates) {
        CTFontDescriptorRef d = (__bridge CTFontDescriptorRef)c;
        BOOL it = NO; CGFloat w = desc_weight(d, &it);
        double score = fabs(w - weight) + (it != italic ? 4.0 : 0.0);
        if (score < bestScore) { bestScore = score; best = d; }
    }
    return best;
}

static int32_t gpx_text_resolve(void* p, const uint16_t* family, int32_t len, float weight, int32_t italic) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    NSString* fam = gpx_str(family, len);
    if (weight <= 0) weight = 400;
    NSString* key = [NSString stringWithFormat:@"%@|%.0f|%d", fam, weight, italic];
    @synchronized (ts) {
        NSNumber* cached = ts->resolveCache[key];
        if (cached) return cached.intValue;
        CGFloat w = ct_weight(weight);
        CTFontRef font = NULL;
        BOOL system = fam.length == 0 || [fam isEqualToString:@".SystemUIFont"] || [fam isEqualToString:@"system-ui"] ||
                      [fam isEqualToString:@".AppleSystemUIFont"];
        if (!system) {
            // 1) fonts added through AddFonts, 2) installed families.
            NSMutableArray* cands = [NSMutableArray array];
            for (id d in ts->addedDescriptors) {
                NSString* f = family_of((__bridge CTFontDescriptorRef)d);
                if (f && [f caseInsensitiveCompare:fam] == NSOrderedSame) [cands addObject:d];
            }
            if (cands.count == 0) {
                NSDictionary* attrs = @{(__bridge NSString*)kCTFontFamilyNameAttribute: fam};
                CTFontDescriptorRef q = CTFontDescriptorCreateWithAttributes((__bridge CFDictionaryRef)attrs);
                NSSet* mandatory = [NSSet setWithObject:(__bridge NSString*)kCTFontFamilyNameAttribute];
                NSArray* found = (__bridge_transfer NSArray*)CTFontDescriptorCreateMatchingFontDescriptors(q, (__bridge CFSetRef)mandatory);
                CFRelease(q);
                for (id d in found) {
                    NSString* f = family_of((__bridge CTFontDescriptorRef)d);
                    if (f && [f caseInsensitiveCompare:fam] == NSOrderedSame) [cands addObject:d];
                }
            }
            CTFontDescriptorRef best = best_match(cands, w, italic != 0);
            if (best) font = CTFontCreateWithFontDescriptor(best, 12.0, NULL);
        }
        if (!font) {
            // System UI font (also the fallback for unknown families).
            NSFont* nf = [NSFont systemFontOfSize:12.0 weight:w];
            if (italic) {
                NSFontDescriptor* d = [nf.fontDescriptor fontDescriptorWithSymbolicTraits:NSFontDescriptorTraitItalic];
                NSFont* it = [NSFont fontWithDescriptor:d size:12.0];
                if (it) nf = it;
            }
            font = (CTFontRef)CFBridgingRetain(nf);
        }
        int32_t fid = font_id_for(ts, font);
        CFRelease(font);
        ts->resolveCache[key] = @(fid);
        return fid;
    }
}}

// Style #12: a resolved font plus OpenType feature settings and a fallback cascade (upstream gpui_macos text_system.rs applies
// features through kCTFontFeatureSettingsAttribute). Each distinct (font, features, fallbacks) gets its own FontId; the
// features and the cascade list live on the CTFont's descriptor, so shaping and glyph lookup pick them up.
// features: "tag=value;tag=value" (4-char OpenType tags), fallbacks: family names separated by '\n'.
int32_t gpx_text_resolve_ex(void* p, const uint16_t* family, int32_t len, float weight, int32_t italic,
                            const uint16_t* features, int32_t flen, const uint16_t* fallbacks, int32_t fblen) { @autoreleasepool {
    int32_t base = gpx_text_resolve(p, family, len, weight, italic);
    if (flen <= 0 && fblen <= 0) return base;
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    NSString* feat = gpx_str(features, flen), *fb = gpx_str(fallbacks, fblen);
    NSString* key = [NSString stringWithFormat:@"%d|f:%@|fb:%@", base, feat, fb];
    @synchronized (ts) {
        NSNumber* cached = ts->resolveCache[key];
        if (cached) return cached.intValue;
        NSMutableDictionary* attrs = [NSMutableDictionary dictionary];
        NSMutableArray* settings = [NSMutableArray array];
        for (NSString* part in [feat componentsSeparatedByString:@";"]) {
            NSArray* kv = [part componentsSeparatedByString:@"="];
            if (kv.count != 2 || [kv[0] length] != 4) continue;
            [settings addObject:@{(__bridge NSString*)kCTFontOpenTypeFeatureTag: kv[0],
                                  (__bridge NSString*)kCTFontOpenTypeFeatureValue: @([kv[1] longLongValue])}];
        }
        if (settings.count) attrs[(__bridge NSString*)kCTFontFeatureSettingsAttribute] = settings;
        NSMutableArray* cascade = [NSMutableArray array];
        for (NSString* f in [fb componentsSeparatedByString:@"\n"]) {
            if (!f.length) continue;
            CTFontDescriptorRef d = CTFontDescriptorCreateWithAttributes((__bridge CFDictionaryRef)@{(__bridge NSString*)kCTFontFamilyNameAttribute: f});
            [cascade addObject:(__bridge_transfer id)d];
        }
        if (cascade.count) attrs[(__bridge NSString*)kCTFontCascadeListAttribute] = cascade;
        int32_t fid = base;
        if (attrs.count) {
            CTFontDescriptorRef desc = CTFontDescriptorCreateWithAttributes((__bridge CFDictionaryRef)attrs);
            CTFontRef f = CTFontCreateCopyWithAttributes(font_at(ts, base), 12.0, NULL, desc);
            CFRelease(desc);
            [ts->fonts addObject:(__bridge_transfer id)f];   // never shared through byPostScript: same face, different settings
            fid = (int32_t)ts->fonts.count - 1;
            GPX_COUNT(fonts_cached, 1);
        }
        ts->resolveCache[key] = @(fid);
        return fid;
    }
}}

int32_t gpx_text_font_name(void* p, int32_t fid, uint16_t* buf, int32_t cap) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    NSString* ps;
    @synchronized (ts) { ps = (__bridge_transfer NSString*)CTFontCopyPostScriptName(font_at(ts, fid)); }
    int32_t n = (int32_t)MIN((NSUInteger)cap, ps.length);
    [ps getCharacters:(unichar*)buf range:NSMakeRange(0, (NSUInteger)n)];
    return n;
}}

void gpx_text_metrics(void* p, int32_t fid, GpxFontMetrics* out) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    CTFontRef f;
    @synchronized (ts) { f = font_at(ts, fid); CFRetain(f); }
    CGFloat upem = CTFontGetUnitsPerEm(f);
    CTFontRef u = CTFontCreateCopyWithAttributes(f, upem, NULL, NULL);   // at size == upem, point values are design units
    out->units_per_em = (float)upem;
    out->ascent = (float)CTFontGetAscent(u);
    out->descent = -(float)CTFontGetDescent(u);
    out->line_gap = (float)CTFontGetLeading(u);
    out->underline_position = (float)CTFontGetUnderlinePosition(u);
    out->underline_thickness = (float)CTFontGetUnderlineThickness(u);
    out->cap_height = (float)CTFontGetCapHeight(u);
    out->x_height = (float)CTFontGetXHeight(u);
    CFRelease(u); CFRelease(f);
}}

float gpx_text_advance(void* p, int32_t fid, uint32_t glyph, float size) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    CTFontRef f;
    @synchronized (ts) { f = sized_font(ts, fid, size); CFRetain(f); }
    CGGlyph g = (CGGlyph)glyph; CGSize adv;
    CTFontGetAdvancesForGlyphs(f, kCTFontOrientationHorizontal, &g, &adv, 1);
    CFRelease(f);
    return (float)adv.width;
}}

int32_t gpx_text_glyph_for_char(void* p, int32_t fid, uint32_t cp, uint32_t* out_glyph) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    CTFontRef f;
    @synchronized (ts) { f = font_at(ts, fid); CFRetain(f); }
    UniChar chars[2]; CGGlyph glyphs[2] = {0, 0}; CFIndex n;
    if (cp > 0xFFFF) { cp -= 0x10000; chars[0] = (UniChar)(0xD800 + (cp >> 10)); chars[1] = (UniChar)(0xDC00 + (cp & 0x3FF)); n = 2; }
    else { chars[0] = (UniChar)cp; n = 1; }
    bool ok = CTFontGetGlyphsForCharacters(f, chars, glyphs, n);
    CFRelease(f);
    if (!ok || glyphs[0] == 0) return 0;
    *out_glyph = glyphs[0];
    return 1;
}}

static BOOL is_color_font(CTFontRef f) { return (CTFontGetSymbolicTraits(f) & kCTFontTraitColorGlyphs) != 0; }

int32_t gpx_text_font_is_color(void* p, int32_t fid) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    @synchronized (ts) { return is_color_font(font_at(ts, fid)) ? 1 : 0; }
}}

// Raster bounds in device px, relative to the glyph origin, y down. 1px margin for antialiasing.
void gpx_text_raster_bounds(void* p, const GpxGlyphParams* gp, GpxIntRect* out) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    CTFontRef f;
    @synchronized (ts) { f = sized_font(ts, gp->font, gp->size * gp->scale); CFRetain(f); }
    CGGlyph g = (CGGlyph)gp->glyph;
    CGRect r = CTFontGetBoundingRectsForGlyphs(f, kCTFontOrientationHorizontal, &g, NULL, 1);
    CFRelease(f);
    if (CGRectIsEmpty(r) || CGRectIsNull(r)) { *out = (GpxIntRect){0, 0, 0, 0}; return; }
    double sx = gp->subpixel_x / 4.0, sy = gp->subpixel_y / 4.0;
    int32_t left = (int32_t)floor(r.origin.x + sx) - 1;
    int32_t right = (int32_t)ceil(r.origin.x + r.size.width + sx) + 1;
    int32_t top = (int32_t)floor(-(r.origin.y + r.size.height) + sy) - 1;   // y-down
    int32_t bottom = (int32_t)ceil(-r.origin.y + sy) + 1;
    *out = (GpxIntRect){left, top, right - left, bottom - top};
}}

int32_t gpx_text_rasterize(void* p, const GpxGlyphParams* gp, GpxIntRect b, uint8_t* out, int32_t out_len) { @autoreleasepool {
    GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
    if (b.w <= 0 || b.h <= 0) return 0;
    BOOL color = gp->emoji != 0;
    size_t bpp = color ? 4 : 1;
    if ((size_t)out_len < (size_t)b.w * (size_t)b.h * bpp) return 0;
    CTFontRef f;
    @synchronized (ts) { f = sized_font(ts, gp->font, gp->size * gp->scale); CFRetain(f); }
    CGContextRef ctx;
    CGColorSpaceRef cs = NULL;
    if (color) {
        cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        // premultiplied, little-endian 32-bit ARGB = BGRA bytes in memory
        ctx = CGBitmapContextCreate(out, (size_t)b.w, (size_t)b.h, 8, (size_t)b.w * 4, cs,
                                    kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little);
    } else {
        ctx = CGBitmapContextCreate(out, (size_t)b.w, (size_t)b.h, 8, (size_t)b.w, NULL, (CGBitmapInfo)kCGImageAlphaOnly);
    }
    if (!ctx) { if (cs) CGColorSpaceRelease(cs); CFRelease(f); return 0; }
    memset(out, 0, (size_t)b.w * (size_t)b.h * bpp);
    CGContextSetAllowsAntialiasing(ctx, true);
    CGContextSetShouldAntialias(ctx, true);
    CGContextSetAllowsFontSmoothing(ctx, false);
    CGContextSetShouldSmoothFonts(ctx, false);
    CGContextSetAllowsFontSubpixelPositioning(ctx, true);
    CGContextSetShouldSubpixelPositionFonts(ctx, true);
    CGContextSetAllowsFontSubpixelQuantization(ctx, false);
    CGContextSetShouldSubpixelQuantizeFonts(ctx, false);
    if (!color) CGContextSetGrayFillColor(ctx, 1, 1);
    double sx = gp->subpixel_x / 4.0, sy = gp->subpixel_y / 4.0;
    // Bitmap is y-up from its bottom edge; the glyph baseline sits (top + h) above it in y-down terms.
    CGPoint pos = CGPointMake(-b.x + sx, (double)(b.y + b.h) - sy);
    CGGlyph g = (CGGlyph)gp->glyph;
    CTFontDrawGlyphs(f, &g, &pos, 1, ctx);
    CGContextFlush(ctx);
    CGContextRelease(ctx);
    if (cs) CGColorSpaceRelease(cs);
    CFRelease(f);
    size_t n = (size_t)b.w * (size_t)b.h * bpp;
    for (size_t i = 0; i < n; i++) if (out[i]) return 1;
    return 0;
}}

GpxLine* gpx_text_layout_line(void* p, const uint16_t* text, int32_t len, float size, const GpxFontRun* runs, int32_t run_count) {
    @autoreleasepool {
        GpxTextSystem* ts = (__bridge GpxTextSystem*)p;
        GpxLine* line = calloc(1, sizeof(GpxLine));
        NSString* str = gpx_str(text, len);
        CFMutableAttributedStringRef as = CFAttributedStringCreateMutable(NULL, 0);
        CFAttributedStringReplaceString(as, CFRangeMake(0, 0), (__bridge CFStringRef)str);
        CFAttributedStringBeginEditing(as);
        int32_t pos = 0;
        @synchronized (ts) {
            for (int32_t i = 0; i < run_count && pos < len; i++) {
                int32_t l = MIN(runs[i].length, len - pos);
                if (l <= 0) continue;
                CTFontRef f = sized_font(ts, runs[i].font, size);
                CFAttributedStringSetAttribute(as, CFRangeMake(pos, l), kCTFontAttributeName, f);
                pos += l;
            }
            if (pos < len) {
                CTFontRef f = sized_font(ts, run_count > 0 ? runs[run_count - 1].font : 0, size);
                CFAttributedStringSetAttribute(as, CFRangeMake(pos, len - pos), kCTFontAttributeName, f);
            }
        }
        CFAttributedStringEndEditing(as);
        CTLineRef ctline = CTLineCreateWithAttributedString(as);
        CFRelease(as);
        CGFloat ascent = 0, descent = 0, leading = 0;
        double width = CTLineGetTypographicBounds(ctline, &ascent, &descent, &leading);
        line->width = (float)width; line->ascent = (float)ascent; line->descent = (float)descent;
        CFArrayRef ctruns = CTLineGetGlyphRuns(ctline);
        CFIndex nruns = CFArrayGetCount(ctruns);
        CFIndex total = 0;
        for (CFIndex i = 0; i < nruns; i++) total += CTRunGetGlyphCount((CTRunRef)CFArrayGetValueAtIndex(ctruns, i));
        line->runs = calloc((size_t)MAX(nruns, 1), sizeof(GpxLineRun));
        line->glyphs = calloc((size_t)MAX(total, 1), sizeof(GpxLineGlyph));
        int32_t gi = 0, ri = 0;
        for (CFIndex i = 0; i < nruns; i++) {
            CTRunRef run = (CTRunRef)CFArrayGetValueAtIndex(ctruns, i);
            CFIndex n = CTRunGetGlyphCount(run);
            if (n <= 0) continue;
            CTFontRef rf = (CTFontRef)CFDictionaryGetValue(CTRunGetAttributes(run), kCTFontAttributeName);
            int32_t fid; BOOL emoji;
            @synchronized (ts) { fid = rf ? font_id_for(ts, rf) : 0; emoji = rf ? is_color_font(rf) : NO; }
            CGGlyph* glyphs = malloc(sizeof(CGGlyph) * (size_t)n);
            CGPoint* positions = malloc(sizeof(CGPoint) * (size_t)n);
            CFIndex* indices = malloc(sizeof(CFIndex) * (size_t)n);
            CTRunGetGlyphs(run, CFRangeMake(0, 0), glyphs);
            CTRunGetPositions(run, CFRangeMake(0, 0), positions);
            CTRunGetStringIndices(run, CFRangeMake(0, 0), indices);
            line->runs[ri] = (GpxLineRun){fid, gi, (int32_t)n};
            for (CFIndex k = 0; k < n; k++) {
                CFIndex idx = indices[k];
                if (idx < 0) idx = 0; if (idx >= len) idx = len > 0 ? len - 1 : 0;
                // Cluster start = start of the composed character sequence (grapheme) containing this glyph's source index.
                NSUInteger cluster = len > 0 ? [str rangeOfComposedCharacterSequenceAtIndex:(NSUInteger)idx].location : 0;
                line->glyphs[gi++] = (GpxLineGlyph){glyphs[k], (float)positions[k].x, (float)-positions[k].y, (int32_t)cluster, emoji ? 1 : 0};
            }
            ri++;
            free(glyphs); free(positions); free(indices);
        }
        line->run_count = ri; line->glyph_count = gi;
        CFRelease(ctline);
        return line;
    }
}

void gpx_text_line_free(GpxLine* line) {
    if (!line) return;
    free(line->runs); free(line->glyphs); free(line);
}
