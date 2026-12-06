// App surfaces for DX13 (agent A, phase 2 by A2): the latest content per SurfaceId, as an MTLTexture (sampled by surface_fragment)
// and, for CPU uploads, a CPU copy (drawn by the CoreGraphics lane). Uploads always go into a fresh texture: frames still in flight keep
// the previous one alive (Metal retains resources referenced by a command buffer), so a producer never tears a frame being displayed.
// Phase 2: a native target is one renderer-owned texture that a GPU producer renders into on the renderer's MTLCommandQueue; Present
// (any thread) makes it the entry's content. Ordering comes from the single queue (work committed before Present runs before any
// frame committed after it); no MTLSharedEvent is used. Content of native targets is premultiplied.
#import "gpx_internal.h"

@implementation GpxNativeTarget
@end

@implementation GpxSurfaceEntry
- (void)dealloc { GPX_COUNT(surfaces_live, -1); }
@end

@implementation GpxSurfaceHost
- (GpxSurfaceEntry*)entry:(uint64_t)surfaceId { @synchronized(self) { return self.entries[@(surfaceId)]; } }
- (BOOL)content:(uint64_t)surfaceId texture:(id<MTLTexture>*)texture rgba:(NSData**)rgba width:(int32_t*)w height:(int32_t*)h premultiplied:(BOOL*)pm {
    @synchronized(self) {
        GpxSurfaceEntry* e = self.entries[@(surfaceId)];
        if (!e) return NO;
        if (texture) *texture = e.texture;
        if (rgba) *rgba = e.rgba;
        if (w) *w = e.width;
        if (h) *h = e.height;
        if (pm) *pm = e.premultiplied;
        return e.texture != nil || e.rgba != nil;
    }
}
@end

void* gpx_surface_host_create(void* gpu) { @autoreleasepool {
    GpxSurfaceHost* h = [GpxSurfaceHost new];
    h.gpu = (__bridge GpxGpu*)gpu;
    h.entries = [NSMutableDictionary dictionary];
    return (__bridge_retained void*)h;
}}

void gpx_surface_host_destroy(void* p) { @autoreleasepool {
    if (!p) return;
    GpxSurfaceHost* h = (__bridge_transfer GpxSurfaceHost*)p;
    @synchronized(h) {
        for (GpxSurfaceEntry* e in h.entries.allValues) e.nativeTarget.valid = NO;
        [h.entries removeAllObjects];
    }
}}

static GpxSurfaceEntry* entry_for(GpxSurfaceHost* host, uint64_t sid) {   // caller holds the host lock
    GpxSurfaceEntry* e = host.entries[@(sid)];
    if (!e) { e = [GpxSurfaceEntry new]; host.entries[@(sid)] = e; GPX_COUNT(surfaces_live, 1); }
    return e;
}

void gpx_surface_upload(void* p, uint64_t sid, uint64_t generation, int32_t w, int32_t h, const uint8_t* rgba) { @autoreleasepool {
    GpxSurfaceHost* host = (__bridge GpxSurfaceHost*)p;
    if (!host || w <= 0 || h <= 0 || !rgba) return;
    @synchronized(host) {
        GpxSurfaceEntry* e = host.entries[@(sid)];
        if (e && generation <= e.generation && (e.rgba || e.texture)) return;   // generations increase strictly (uploads and presents)
    }
    size_t bytes = (size_t)w * (size_t)h * 4;
    NSData* copy = [NSData dataWithBytes:rgba length:bytes];
    id<MTLTexture> t = nil;
    if (host.gpu) {
        MTLTextureDescriptor* d = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatRGBA8Unorm
            width:(NSUInteger)w height:(NSUInteger)h mipmapped:NO];
        d.usage = MTLTextureUsageShaderRead;
        d.storageMode = MTLStorageModeShared;
        t = [host.gpu.device newTextureWithDescriptor:d];
        [t replaceRegion:MTLRegionMake2D(0, 0, (NSUInteger)w, (NSUInteger)h) mipmapLevel:0 withBytes:rgba bytesPerRow:(NSUInteger)w * 4];
    }
    @synchronized(host) {
        GpxSurfaceEntry* e = entry_for(host, sid);
        if (generation <= e.generation && (e.rgba || e.texture)) return;   // a Present won the race
        e.rgba = copy; e.texture = t; e.premultiplied = NO;
        e.width = w; e.height = h; e.generation = generation;
    }
    GPX_COUNT(surface_uploads, 1);
}}

void gpx_surface_destroy(void* p, uint64_t sid) { @autoreleasepool {
    GpxSurfaceHost* host = (__bridge GpxSurfaceHost*)p;
    if (!host) return;
    @synchronized(host) {
        host.entries[@(sid)].nativeTarget.valid = NO;
        [host.entries removeObjectForKey:@(sid)];
    }
}}

int32_t gpx_surface_count(void* p) {
    GpxSurfaceHost* host = (__bridge GpxSurfaceHost*)p;
    if (!host) return 0;
    @synchronized(host) { return (int32_t)host.entries.count; }
}

void* gpx_surface_native_create(void* p, uint64_t sid, int32_t w, int32_t h) { @autoreleasepool {
    GpxSurfaceHost* host = (__bridge GpxSurfaceHost*)p;
    if (!host || !host.gpu || w <= 0 || h <= 0) return NULL;
    MTLTextureDescriptor* d = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatRGBA8Unorm
        width:(NSUInteger)w height:(NSUInteger)h mipmapped:NO];
    d.usage = MTLTextureUsageShaderRead | MTLTextureUsageRenderTarget | MTLTextureUsageShaderWrite;
    d.storageMode = MTLStorageModePrivate;
    id<MTLTexture> tex = [host.gpu.device newTextureWithDescriptor:d];
    if (!tex) return NULL;
    tex.label = [NSString stringWithFormat:@"gpx surface %llu native target", (unsigned long long)sid];
    GpxNativeTarget* t = [GpxNativeTarget new];
    t.texture = tex; t.device = host.gpu.device; t.queue = host.gpu.queue; t.host = host; t.surfaceId = sid; t.valid = YES;
    @synchronized(host) {
        GpxSurfaceEntry* e = entry_for(host, sid);
        e.nativeTarget.valid = NO;   // replaced
        e.nativeTarget = t;
    }
    GPX_COUNT(native_targets_created, 1);
    return (__bridge_retained void*)t;
}}

int32_t gpx_surface_native_present(void* tp, uint64_t generation) { @autoreleasepool {
    GpxNativeTarget* t = (__bridge GpxNativeTarget*)tp;
    if (!t || !t.valid) return 0;
    GpxSurfaceHost* host = t.host;
    if (!host) { t.valid = NO; return 0; }
    @synchronized(host) {
        GpxSurfaceEntry* e = host.entries[@(t.surfaceId)];
        if (!t.valid || !e || e.nativeTarget != t) return 0;
        if (generation <= e.generation && (e.rgba || e.texture)) return 0;
        e.texture = t.texture; e.rgba = nil; e.premultiplied = YES;
        e.width = (int32_t)t.texture.width; e.height = (int32_t)t.texture.height; e.generation = generation;
    }
    GPX_COUNT(native_presents, 1);
    return 1;
}}

int32_t gpx_surface_native_valid(void* tp) { GpxNativeTarget* t = (__bridge GpxNativeTarget*)tp; return t && t.valid && t.host ? 1 : 0; }
void gpx_surface_native_invalidate(void* tp) { GpxNativeTarget* t = (__bridge GpxNativeTarget*)tp; if (t) t.valid = NO; }
void gpx_surface_native_release(void* tp) { @autoreleasepool { if (tp) { GpxNativeTarget* t = (__bridge_transfer GpxNativeTarget*)tp; t.valid = NO; } } }
void gpx_surface_native_handles(void* tp, void** device, void** queue, void** texture) {
    GpxNativeTarget* t = (__bridge GpxNativeTarget*)tp;
    *device = t ? (__bridge void*)t.device : NULL;
    *queue = t ? (__bridge void*)t.queue : NULL;
    *texture = t ? (__bridge void*)t.texture : NULL;
}

// Test/diagnostic producer: clears the target's texture to a premultiplied colour with a render pass committed on the target's queue,
// the way a real GPU producer submits its frame. wait = 1 blocks until the GPU finished. Returns 0 when the target is gone.
int32_t gpx_surface_native_debug_clear(void* tp, float r, float g, float b, float a, int32_t wait) { @autoreleasepool {
    GpxNativeTarget* t = (__bridge GpxNativeTarget*)tp;
    if (!t || !t.texture || !t.queue) return 0;
    MTLRenderPassDescriptor* pass = [MTLRenderPassDescriptor renderPassDescriptor];
    pass.colorAttachments[0].texture = t.texture;
    pass.colorAttachments[0].loadAction = MTLLoadActionClear;
    pass.colorAttachments[0].storeAction = MTLStoreActionStore;
    pass.colorAttachments[0].clearColor = MTLClearColorMake(r, g, b, a);
    id<MTLCommandBuffer> cb = [t.queue commandBuffer];
    cb.label = @"gpx surface debug producer";
    [[cb renderCommandEncoderWithDescriptor:pass] endEncoding];
    [cb commit];
    if (wait) [cb waitUntilCompleted];
    return 1;
}}
