// App surfaces for DX13 (agent A): the latest CPU upload per SurfaceId, as an MTLTexture (sampled by surface_fragment) and a
// CPU copy (drawn by the CoreGraphics lane). Uploads always go into a fresh texture: frames still in flight keep the previous
// one alive (Metal retains resources referenced by a command buffer), so a producer never tears a frame being displayed.
#import "gpx_internal.h"

@implementation GpxSurfaceEntry
- (void)dealloc { GPX_COUNT(surfaces_live, -1); }
@end

@implementation GpxSurfaceHost
- (GpxSurfaceEntry*)entry:(uint64_t)surfaceId { return self.entries[@(surfaceId)]; }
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
    [h.entries removeAllObjects];
}}

void gpx_surface_upload(void* p, uint64_t sid, uint64_t generation, int32_t w, int32_t h, const uint8_t* rgba) { @autoreleasepool {
    GpxSurfaceHost* host = (__bridge GpxSurfaceHost*)p;
    if (!host || w <= 0 || h <= 0 || !rgba) return;
    GpxSurfaceEntry* e = host.entries[@(sid)];
    if (!e) { e = [GpxSurfaceEntry new]; host.entries[@(sid)] = e; GPX_COUNT(surfaces_live, 1); }
    if (generation <= e.generation && e.rgba) return;   // generations increase strictly; ignore stale uploads
    size_t bytes = (size_t)w * (size_t)h * 4;
    e.rgba = [NSData dataWithBytes:rgba length:bytes];
    e.width = w; e.height = h; e.generation = generation;
    if (host.gpu) {
        MTLTextureDescriptor* d = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatRGBA8Unorm
            width:(NSUInteger)w height:(NSUInteger)h mipmapped:NO];
        d.usage = MTLTextureUsageShaderRead;
        d.storageMode = MTLStorageModeShared;
        id<MTLTexture> t = [host.gpu.device newTextureWithDescriptor:d];
        [t replaceRegion:MTLRegionMake2D(0, 0, (NSUInteger)w, (NSUInteger)h) mipmapLevel:0 withBytes:rgba bytesPerRow:(NSUInteger)w * 4];
        e.texture = t;
    }
    GPX_COUNT(surface_uploads, 1);
}}

void gpx_surface_destroy(void* p, uint64_t sid) { @autoreleasepool {
    GpxSurfaceHost* host = (__bridge GpxSurfaceHost*)p;
    if (host) [host.entries removeObjectForKey:@(sid)];
}}

int32_t gpx_surface_count(void* p) { GpxSurfaceHost* host = (__bridge GpxSurfaceHost*)p; return host ? (int32_t)host.entries.count : 0; }
