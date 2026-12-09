// Metal GPU context: device, pipelines, atlas textures, frame encoding, offscreen render + readback (agent A).
#import "gpx_internal.h"
#include <mach/mach_time.h>
#include <os/lock.h>
#import <ImageIO/ImageIO.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

extern const unsigned char gpx_metallib_data[];
extern const unsigned char gpx_metallib_end[];
extern const char gpx_metal_source[];

GpxCallbacks g_gpx_cb;

int32_t gpx_abi_version(void) { return GPX_ABI_VERSION; }
void gpx_set_callbacks(const GpxCallbacks* callbacks) { if (callbacks) g_gpx_cb = *callbacks; }
void gpx_free(void* p) { free(p); }

NSString* gpx_str(const uint16_t* s, int32_t len) {
    if (!s || len <= 0) return @"";
    return [[NSString alloc] initWithCharacters:(const unichar*)s length:(NSUInteger)len];
}

typedef struct { float viewport[2]; float atlas_size[2]; } GpxUniforms;

// Path pre-pass scratch kept across frames (gpx_paths_prepass): a frame's instance buffer and 4x MSAA coverage texture go back to a
// free list when its command buffer completes, and later frames take the smallest free one that fits instead of allocating.
// Bounded: per list at most kPathPoolKeep entries and kPathPoolBytes, entries unused for kPathPoolIdle pre-pass calls are released,
// and gpx_gpu_destroy releases the rest.
static const NSUInteger kPathPoolKeep = 2 * GPX_FRAMES_IN_FLIGHT;   // two windows drawing paths, each with every frame in flight
static const NSUInteger kPathPoolBytes = 128u << 20;
static const uint64_t kPathPoolIdle = 240;
static const NSUInteger kPathSamples = 4;                           // pathRaster's rasterSampleCount

// One pooled resource (id<MTLBuffer> or id<MTLTexture>) and the pre-pass call that last returned it.
@interface GpxPathScratch : NSObject
@property(nonatomic, strong) id resource;
@property(nonatomic, assign) uint64_t freedAt;
@end
@implementation GpxPathScratch
@end

@interface GpxGpu ()
- (void)tickPathPool;
- (GpxPathScratch*)takePathInstances:(NSUInteger)length;
- (GpxPathScratch*)takePathCoverageWidth:(NSUInteger)width height:(NSUInteger)height;
- (void)recyclePathInstances:(GpxPathScratch*)instances coverage:(GpxPathScratch*)coverage;
- (void)closePathPool;
@end

@implementation GpxGpu {
    os_unfair_lock _pathPoolLock;                         // guards the fields below; held only for list updates
    NSMutableArray<GpxPathScratch*>* _freePathInstances;  // oldest-freed first; none is referenced by a pending command buffer
    NSMutableArray<GpxPathScratch*>* _freePathCoverage;
    uint64_t _pathPoolTick;                               // pre-pass calls so far (frames with and without paths)
    BOOL _pathPoolClosed;                                 // gpx_gpu_destroy ran: scratch returned later is released
}

- (instancetype)init {
    if ((self = [super init])) {
        _pathPoolLock = OS_UNFAIR_LOCK_INIT;
        _freePathInstances = [NSMutableArray array];
        _freePathCoverage = [NSMutableArray array];
    }
    return self;
}

- (id<MTLTexture>)atlasTexture:(uint32_t)kind index:(uint32_t)index {
    @synchronized (self) {
        NSMutableArray* arr = kind == 0 ? self.monoTextures : self.polyTextures;
        id texture = index < arr.count ? arr[index] : nil;
        return texture == NSNull.null ? nil : texture;
    }
}

static NSUInteger scratch_bytes(GpxPathScratch* s) { return ((id<MTLResource>)s.resource).allocatedSize; }

// Caller holds _pathPoolLock.
static void drop_idle(NSMutableArray<GpxPathScratch*>* list, uint64_t now) {
    for (NSUInteger i = list.count; i > 0; i--)
        if (now - list[i - 1].freedAt > kPathPoolIdle) [list removeObjectAtIndex:i - 1];
}

// Caller holds _pathPoolLock. Keeps s as the newest entry, then drops the longest-free ones past the count or byte budget.
static void keep_scratch(NSMutableArray<GpxPathScratch*>* list, GpxPathScratch* s, uint64_t now) {
    if (!s) return;
    NSUInteger bytes = scratch_bytes(s);
    if (bytes > kPathPoolBytes) return;
    s.freedAt = now;
    [list addObject:s];
    for (GpxPathScratch* e in list) if (e != s) bytes += scratch_bytes(e);
    while (list.count > kPathPoolKeep || bytes > kPathPoolBytes) {
        bytes -= scratch_bytes(list[0]);
        [list removeObjectAtIndex:0];
    }
}

- (void)tickPathPool {
    os_unfair_lock_lock(&_pathPoolLock);
    uint64_t now = ++_pathPoolTick;
    drop_idle(_freePathInstances, now);
    drop_idle(_freePathCoverage, now);
    os_unfair_lock_unlock(&_pathPoolLock);
}

// The smallest free buffer of at least length bytes, else a new one (power-of-two size, so a growing path count reallocates rarely).
- (GpxPathScratch*)takePathInstances:(NSUInteger)length {
    GpxPathScratch* best = nil;
    os_unfair_lock_lock(&_pathPoolLock);
    for (GpxPathScratch* s in _freePathInstances) {
        NSUInteger have = ((id<MTLBuffer>)s.resource).length;
        if (have >= length && (!best || have < ((id<MTLBuffer>)best.resource).length)) best = s;
    }
    if (best) [_freePathInstances removeObjectIdenticalTo:best];
    os_unfair_lock_unlock(&_pathPoolLock);
    if (best) return best;
    NSUInteger size = 4096;
    while (size < length) size <<= 1;
    id<MTLBuffer> buffer = [self.device newBufferWithLength:size options:MTLResourceStorageModeShared];
    if (!buffer) return nil;
    GpxPathScratch* made = [GpxPathScratch new];
    made.resource = buffer;
    return made;
}

// The smallest free coverage texture covering width x height, else a new one: that width, the height rounded up to 64 rows.
- (GpxPathScratch*)takePathCoverageWidth:(NSUInteger)width height:(NSUInteger)height {
    GpxPathScratch* best = nil;
    NSUInteger bestArea = 0;
    os_unfair_lock_lock(&_pathPoolLock);
    for (GpxPathScratch* s in _freePathCoverage) {
        id<MTLTexture> t = s.resource;
        if (t.sampleCount != kPathSamples || t.width < width || t.height < height) continue;
        NSUInteger area = t.width * t.height;
        if (!best || area < bestArea) { best = s; bestArea = area; }
    }
    if (best) [_freePathCoverage removeObjectIdenticalTo:best];
    os_unfair_lock_unlock(&_pathPoolLock);
    if (best) return best;
    MTLTextureDescriptor* d = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatR16Float
        width:width height:MIN((height + 63) & ~(NSUInteger)63, (NSUInteger)16384) mipmapped:NO];
    d.textureType = MTLTextureType2DMultisample;
    d.sampleCount = kPathSamples;
    d.usage = MTLTextureUsageRenderTarget | MTLTextureUsageShaderRead;
    d.storageMode = MTLStorageModePrivate;
    id<MTLTexture> texture = [self.device newTextureWithDescriptor:d];
    if (!texture) return nil;
    GpxPathScratch* made = [GpxPathScratch new];
    made.resource = texture;
    return made;
}

// Command buffer completion: the GPU no longer reads them.
- (void)recyclePathInstances:(GpxPathScratch*)instances coverage:(GpxPathScratch*)coverage {
    os_unfair_lock_lock(&_pathPoolLock);
    if (!_pathPoolClosed) {
        keep_scratch(_freePathInstances, instances, _pathPoolTick);
        keep_scratch(_freePathCoverage, coverage, _pathPoolTick);
    }
    os_unfair_lock_unlock(&_pathPoolLock);
}

// gpx_gpu_destroy: releases the free scratch now (a GpxSurfaceHost may keep this object alive) and every later return.
- (void)closePathPool {
    os_unfair_lock_lock(&_pathPoolLock);
    _pathPoolClosed = YES;
    [_freePathInstances removeAllObjects];
    [_freePathCoverage removeAllObjects];
    os_unfair_lock_unlock(&_pathPoolLock);
}
@end

static id<MTLLibrary> load_library(id<MTLDevice> device, BOOL* fromSource) {
    NSError* err = nil;
    size_t size = (size_t)(gpx_metallib_end - gpx_metallib_data);
    if (size > 0) {
        dispatch_data_t data = dispatch_data_create(gpx_metallib_data, size, NULL, DISPATCH_DATA_DESTRUCTOR_DEFAULT);
        id<MTLLibrary> lib = [device newLibraryWithData:data error:&err];
        if (lib) { *fromSource = NO; return lib; }
        NSLog(@"gpx: embedded metallib failed (%@); compiling shader source at runtime", err);
    }
    // Fallback only: compile the embedded shader source.
    NSString* src = [NSString stringWithUTF8String:gpx_metal_source];
    id<MTLLibrary> lib = [device newLibraryWithSource:src options:nil error:&err];
    if (!lib) NSLog(@"gpx: runtime shader compile failed: %@", err);
    *fromSource = YES;
    return lib;
}

void* gpx_gpu_create(void) {
    @autoreleasepool {
        id<MTLDevice> device = MTLCreateSystemDefaultDevice();
        if (!device) return NULL;
        GpxGpu* gpu = [GpxGpu new];
        gpu.device = device;
        gpu.queue = [device newCommandQueue];
        BOOL fromSource = NO;
        id<MTLLibrary> lib = load_library(device, &fromSource);
        if (!lib) return NULL;
        gpu.libraryFromSource = fromSource;
        NSString* names[GPX_PRIM_KINDS][2] = {
            {@"shadow_vertex", @"shadow_fragment"}, {@"quad_vertex", @"quad_fragment"},
            {@"underline_vertex", @"underline_fragment"}, {@"mono_vertex", @"mono_fragment"},
            {@"poly_vertex", @"poly_fragment"}, {@"surface_vertex", @"surface_fragment"}, {@"path_vertex", @"path_fragment"},
            {@"inset_shadow_vertex", @"inset_shadow_fragment"}};
        NSMutableArray* pipes = [NSMutableArray array];
        for (int i = 0; i < GPX_PRIM_KINDS; i++) {
            MTLRenderPipelineDescriptor* d = [MTLRenderPipelineDescriptor new];
            d.vertexFunction = [lib newFunctionWithName:names[i][0]];
            d.fragmentFunction = [lib newFunctionWithName:names[i][1]];
            MTLRenderPipelineColorAttachmentDescriptor* c = d.colorAttachments[0];
            c.pixelFormat = MTLPixelFormatBGRA8Unorm;
            c.blendingEnabled = YES;
            c.rgbBlendOperation = MTLBlendOperationAdd;
            c.alphaBlendOperation = MTLBlendOperationAdd;
            c.sourceRGBBlendFactor = MTLBlendFactorOne;
            c.sourceAlphaBlendFactor = MTLBlendFactorOne;
            c.destinationRGBBlendFactor = MTLBlendFactorOneMinusSourceAlpha;
            c.destinationAlphaBlendFactor = MTLBlendFactorOneMinusSourceAlpha;
            NSError* err = nil;
            id<MTLRenderPipelineState> ps = [device newRenderPipelineStateWithDescriptor:d error:&err];
            if (!ps) { NSLog(@"gpx: pipeline %@ failed: %@", names[i][0], err); return NULL; }
            [pipes addObject:ps];
        }
        gpu.pipelines = pipes;
        {
            // Winding accumulation: additive, no culling, 4 samples per pixel (curve edges are tested per sample).
            MTLRenderPipelineDescriptor* d = [MTLRenderPipelineDescriptor new];
            d.vertexFunction = [lib newFunctionWithName:@"path_raster_vertex"];
            d.fragmentFunction = [lib newFunctionWithName:@"path_raster_fragment"];
            d.rasterSampleCount = 4;
            MTLRenderPipelineColorAttachmentDescriptor* c = d.colorAttachments[0];
            c.pixelFormat = MTLPixelFormatR16Float;
            c.blendingEnabled = YES;
            c.rgbBlendOperation = MTLBlendOperationAdd; c.alphaBlendOperation = MTLBlendOperationAdd;
            c.sourceRGBBlendFactor = MTLBlendFactorOne; c.sourceAlphaBlendFactor = MTLBlendFactorOne;
            c.destinationRGBBlendFactor = MTLBlendFactorOne; c.destinationAlphaBlendFactor = MTLBlendFactorOne;
            NSError* err = nil;
            gpu.pathRaster = [device newRenderPipelineStateWithDescriptor:d error:&err];
            if (!gpu.pathRaster) { NSLog(@"gpx: path raster pipeline failed: %@", err); return NULL; }
        }
        gpu.monoTextures = [NSMutableArray array];
        gpu.polyTextures = [NSMutableArray array];
        GPX_COUNT(gpu_contexts_live, 1);
        return (__bridge_retained void*)gpu;
    }
}

void gpx_gpu_destroy(void* gpu) { @autoreleasepool {
    if (!gpu) return;
    GpxGpu* g = (__bridge_transfer GpxGpu*)gpu;
    void* handle = (__bridge void*)g;
    [g closePathPool];   // path pre-pass scratch: released now, and by in-flight frames as they complete
    GPX_COUNT(atlas_textures_live, -(int64_t)(gpx_gpu_atlas_texture_count(handle, 0) + gpx_gpu_atlas_texture_count(handle, 1)));
    GPX_COUNT(gpu_contexts_live, -1);
}}

int32_t gpx_gpu_device_name(void* gpu, uint16_t* buf, int32_t cap) { @autoreleasepool {
    GpxGpu* g = (__bridge GpxGpu*)gpu;
    NSString* name = [NSString stringWithFormat:@"%@%@", g.device.name, g.libraryFromSource ? @" (runtime-compiled shaders)" : @""];
    int32_t n = (int32_t)MIN((NSUInteger)cap, name.length);
    [name getCharacters:(unichar*)buf range:NSMakeRange(0, (NSUInteger)n)];
    return n;
}}

int32_t gpx_gpu_atlas_add_texture(void* gpu, int32_t kind, int32_t index, int32_t w, int32_t h) {
    @autoreleasepool {
        GpxGpu* g = (__bridge GpxGpu*)gpu;
        MTLTextureDescriptor* d = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:
            kind == 0 ? MTLPixelFormatR8Unorm : MTLPixelFormatBGRA8Unorm width:(NSUInteger)w height:(NSUInteger)h mipmapped:NO];
        d.usage = MTLTextureUsageShaderRead;
        d.storageMode = MTLStorageModeShared;   // Apple silicon: unified memory; also lets the CG fallback read tiles
        id<MTLTexture> t = [g.device newTextureWithDescriptor:d];
        if (!t) return -1;
        // Zero-initialize so unused texels sample as transparent.
        size_t bpp = kind == 0 ? 1 : 4;
        void* zeros = calloc((size_t)w * (size_t)h, bpp);
        [t replaceRegion:MTLRegionMake2D(0, 0, (NSUInteger)w, (NSUInteger)h) mipmapLevel:0 withBytes:zeros bytesPerRow:(NSUInteger)w * bpp];
        free(zeros);
        @synchronized (g) {
            NSMutableArray* arr = kind == 0 ? g.monoTextures : g.polyTextures;
            if (index < 0 || (NSUInteger)index > arr.count) return -1;
            if ((NSUInteger)index == arr.count) [arr addObject:t];
            else if (arr[index] == NSNull.null) arr[index] = t;
            else return -1;
            GPX_COUNT(atlas_textures_live, 1);
            return index;
        }
    }
}

void gpx_gpu_atlas_remove_texture(void* gpu, int32_t kind, int32_t index) { @autoreleasepool {
    GpxGpu* g = (__bridge GpxGpu*)gpu;
    @synchronized (g) {
        NSMutableArray* arr = kind == 0 ? g.monoTextures : g.polyTextures;
        if (index < 0 || (NSUInteger)index >= arr.count || arr[index] == NSNull.null) return;
        arr[index] = NSNull.null;
        while (arr.lastObject == NSNull.null) [arr removeLastObject];
        GPX_COUNT(atlas_textures_live, -1);
    }
}}

void gpx_gpu_atlas_upload(void* gpu, int32_t kind, int32_t index, int32_t x, int32_t y, int32_t w, int32_t h,
                          const uint8_t* pixels, int32_t bytes_per_row) { @autoreleasepool {
    GpxGpu* g = (__bridge GpxGpu*)gpu;
    id<MTLTexture> t = [g atlasTexture:(uint32_t)kind index:(uint32_t)index];
    if (!t || w <= 0 || h <= 0) return;
    [t replaceRegion:MTLRegionMake2D((NSUInteger)x, (NSUInteger)y, (NSUInteger)w, (NSUInteger)h) mipmapLevel:0
           withBytes:pixels bytesPerRow:(NSUInteger)bytes_per_row];
}}

int32_t gpx_gpu_atlas_texture_count(void* gpu, int32_t kind) {
    GpxGpu* g = (__bridge GpxGpu*)gpu;
    @synchronized (g) {
        int32_t count = 0;
        for (id texture in (kind == 0 ? g.monoTextures : g.polyTextures)) if (texture != NSNull.null) count++;
        return count;
    }
}

GpxFrameLayout gpx_frame_layout(const GpxFrame* f) {
    GpxFrameLayout l = {0};
    int32_t counts[GPX_PRIM_KINDS] = {f->shadow_count, f->quad_count, f->underline_count, f->mono_count, f->poly_count, f->surface_count,
                                      f->paths ? f->path_count : 0, f->inset_shadows ? f->inset_shadow_count : 0};
    size_t off = 0;
    for (int k = 0; k < GPX_PRIM_KINDS; k++) {
        l.offsets[k] = off;
        l.counts[k] = MAX(counts[k], 0);
        off += (size_t)l.counts[k] * gpx_prim_stride(k);
        off = (off + 255) & ~(size_t)255;
    }
    l.vertex_offset = off;
    l.vertex_count = f->path_vertices && l.counts[GPX_PRIM_PATH] > 0 ? MAX(f->path_vertex_count, 0) : 0;
    off += (size_t)l.vertex_count * GPX_SIZEOF_PATH_VERTEX;
    off = (off + 255) & ~(size_t)255;
    l.total = off > 0 ? off : 256;
    return l;
}

void gpx_frame_copy(const GpxFrame* f, const GpxFrameLayout* l, uint8_t* dst) {
    const void* src[GPX_PRIM_KINDS] = {f->shadows, f->quads, f->underlines, f->monos, f->polys, f->surfaces, f->paths, f->inset_shadows};
    for (int k = 0; k < GPX_PRIM_KINDS; k++)
        if (l->counts[k] > 0 && src[k]) memcpy(dst + l->offsets[k], src[k], (size_t)l->counts[k] * gpx_prim_stride(k));
    if (l->vertex_count > 0) memcpy(dst + l->vertex_offset, f->path_vertices, (size_t)l->vertex_count * GPX_SIZEOF_PATH_VERTEX);
}

MTLRenderPassDescriptor* gpx_pass(id<MTLTexture> target, const float clear[4]) {
    MTLRenderPassDescriptor* pass = [MTLRenderPassDescriptor renderPassDescriptor];
    pass.colorAttachments[0].texture = target;
    pass.colorAttachments[0].loadAction = MTLLoadActionClear;
    pass.colorAttachments[0].storeAction = MTLStoreActionStore;
    double a = clear[3];
    pass.colorAttachments[0].clearColor = MTLClearColorMake(clear[0] * a, clear[1] * a, clear[2] * a, a);
    return pass;
}

// ------------------------------------------------------------------------------------------------ paths (PARITY 2.13)
// GPUI reference: crates/gpui/src/platform/mac/metal_renderer.rs (paths rasterized to an intermediate texture, then drawn
// as sprites at their paint order). This is an independent design: winding numbers instead of colors, one shelf-packed
// region per path so overlapping paths never mix, and the non-zero rule applied per sample in the composite shader.
typedef struct { float dst[4]; float atlas[2]; float pad[2]; GBounds bounds, mask; GBackground bg; } GPathInst;
_Static_assert(sizeof(GPathInst) == 112, "path instance size");
typedef struct { float off[2]; float size[2]; uint32_t base, pad[3]; } GPathRasterUniforms;

@implementation GpxPathPass
@end

GpxPathPass* gpx_paths_prepass(GpxGpu* gpu, id<MTLCommandBuffer> cb, id<MTLBuffer> buf, const GpxFrameLayout* l, int32_t width, int32_t height) {
    [gpu tickPathPool];
    int32_t n = l->counts[GPX_PRIM_PATH];
    if (n <= 0 || !gpu.pathRaster) return nil;
    const GPath* paths = (const GPath*)((const uint8_t*)buf.contents + l->offsets[GPX_PRIM_PATH]);
    GpxPathScratch* instances = [gpu takePathInstances:(NSUInteger)n * sizeof(GPathInst)];
    if (!instances) return nil;
    GpxPathPass* pass = [GpxPathPass new];
    pass.instances = instances.resource;
    GPathInst* inst = (GPathInst*)pass.instances.contents;
    memset(inst, 0, (size_t)n * sizeof(GPathInst));   // reused memory: skipped and clipped paths must read as empty (dst.z == 0)
    const int32_t maxDim = 16384;
    int32_t atlasW = MIN(MAX(width, 1), maxDim), x = 0, y = 0, shelf = 0;
    for (int32_t i = 0; i < n; i++) {
        GPath p = paths[i];   // one copy: buf may be write-combined memory
        if (p.vcount < 3 || p.vstart < 0 || (int64_t)p.vstart + p.vcount > l->vertex_count) { pass.skipped++; continue; }
        float x0 = fmaxf(fmaxf(p.bounds.x, p.mask.x), 0), y0 = fmaxf(fmaxf(p.bounds.y, p.mask.y), 0);
        float x1 = fminf(fminf(p.bounds.x + p.bounds.w, p.mask.x + p.mask.w), (float)width);
        float y1 = fminf(fminf(p.bounds.y + p.bounds.h, p.mask.y + p.mask.h), (float)height);
        int32_t ix0 = (int32_t)floorf(x0), iy0 = (int32_t)floorf(y0), ix1 = (int32_t)ceilf(x1), iy1 = (int32_t)ceilf(y1);
        int32_t rw = ix1 - ix0, rh = iy1 - iy0;
        if (rw <= 0 || rh <= 0) continue;                     // fully clipped: nothing to draw
        if (x + rw > atlasW) { y += shelf; x = 0; shelf = 0; }
        if (rw > atlasW || y + rh > maxDim) { pass.skipped++; continue; }
        inst[i] = (GPathInst){{(float)ix0, (float)iy0, (float)rw, (float)rh}, {(float)x, (float)y}, {0, 0}, p.bounds, p.mask, p.bg};
        x += rw; shelf = MAX(shelf, rh);
    }
    int32_t atlasH = y + shelf;
    GpxPathScratch* coverage = atlasH > 0 ? [gpu takePathCoverageWidth:(NSUInteger)atlasW height:(NSUInteger)atlasH] : nil;
    // Both go back to the pool when the GPU is done with this frame. Weak: a destroyed context does not wait for in-flight
    // frames; their scratch is then released with this block.
    __weak GpxGpu* owner = gpu;
    [cb addCompletedHandler:^(id<MTLCommandBuffer> done) { [owner recyclePathInstances:instances coverage:coverage]; }];
    if (atlasH <= 0 || !coverage) return pass;   // no coverage: gpx_encode_frame skips the path batches
    pass.coverage = coverage.resource;
    MTLRenderPassDescriptor* rp = [MTLRenderPassDescriptor renderPassDescriptor];
    rp.colorAttachments[0].texture = pass.coverage;
    // A reused texture can be larger than this frame's regions: limit the pass (clear, raster, store) to them.
    rp.renderTargetWidth = (NSUInteger)atlasW;
    rp.renderTargetHeight = (NSUInteger)atlasH;
    rp.colorAttachments[0].loadAction = MTLLoadActionClear;
    rp.colorAttachments[0].storeAction = MTLStoreActionStore;
    rp.colorAttachments[0].clearColor = MTLClearColorMake(0, 0, 0, 0);
    id<MTLRenderCommandEncoder> enc = [cb renderCommandEncoderWithDescriptor:rp];
    enc.label = @"gpx paths";
    [enc setRenderPipelineState:gpu.pathRaster];
    [enc setViewport:(MTLViewport){0, 0, (double)atlasW, (double)atlasH, 0, 1}];
    [enc setVertexBuffer:buf offset:l->vertex_offset atIndex:0];
    for (int32_t i = 0; i < n; i++) {
        const GPathInst* pi = &inst[i];
        if (pi->dst[2] <= 0) continue;
        GPath p = paths[i];
        GPathRasterUniforms u = {{pi->atlas[0] - pi->dst[0], pi->atlas[1] - pi->dst[1]}, {(float)atlasW, (float)atlasH}, (uint32_t)p.vstart, {0, 0, 0}};
        [enc setScissorRect:(MTLScissorRect){(NSUInteger)pi->atlas[0], (NSUInteger)pi->atlas[1], (NSUInteger)pi->dst[2], (NSUInteger)pi->dst[3]}];
        [enc setVertexBytes:&u length:sizeof(u) atIndex:1];
        [enc drawPrimitives:MTLPrimitiveTypeTriangle vertexStart:(NSUInteger)p.vstart vertexCount:(NSUInteger)(p.vcount - p.vcount % 3)];
        pass.drawn++;
    }
    [enc endEncoding];
    return pass;
}

void gpx_encode_frame(GpxGpu* gpu, id<MTLRenderCommandEncoder> enc, id<MTLBuffer> buf, const GpxFrameLayout* layout,
                      const GpxBatch* batches, int32_t batch_count, int32_t width, int32_t height, GpxSurfaceHost* surfaces,
                      GpxPathPass* paths) {
    GpxUniforms u = {{(float)width, (float)height}, {1, 1}};
    [enc setViewport:(MTLViewport){0, 0, (double)width, (double)height, 0, 1}];
    int lastKind = -1;
    for (int32_t i = 0; i < batch_count; i++) {
        const GpxBatch* b = &batches[i];
        if (b->count <= 0 || b->kind < 0 || b->kind >= GPX_PRIM_KINDS) continue;
        if (b->kind == GPX_PRIM_SURFACE) {
            // One draw per sprite: each samples its own surface texture.
            const uint8_t* base = (const uint8_t*)buf.contents + layout->offsets[GPX_PRIM_SURFACE];
            for (int32_t j = 0; j < b->count; j++) {
                size_t off = layout->offsets[GPX_PRIM_SURFACE] + (size_t)(b->start + j) * GPX_SIZEOF_SURFACE;
                uint64_t sid; memcpy(&sid, base + (size_t)(b->start + j) * GPX_SIZEOF_SURFACE + 64, 8);
                id<MTLTexture> stex = nil; BOOL premul = NO;
                if (![surfaces content:sid texture:&stex rgba:NULL width:NULL height:NULL premultiplied:&premul] || !stex) {
                    GPX_COUNT(surface_sprites_skipped, 1); continue;
                }
                uint32_t premulFlag = premul ? 1u : 0u;
                if (lastKind != GPX_PRIM_SURFACE) { [enc setRenderPipelineState:gpu.pipelines[GPX_PRIM_SURFACE]]; lastKind = GPX_PRIM_SURFACE; }
                [enc setVertexBuffer:buf offset:off atIndex:0];
                [enc setFragmentBuffer:buf offset:off atIndex:0];
                [enc setFragmentTexture:stex atIndex:0];
                [enc setFragmentBytes:&premulFlag length:sizeof(premulFlag) atIndex:1];
                [enc setVertexBytes:&u length:sizeof(u) atIndex:1];
                [enc drawPrimitives:MTLPrimitiveTypeTriangleStrip vertexStart:0 vertexCount:4 instanceCount:1];
                GPX_COUNT(surface_sprites_drawn, 1);
            }
            continue;
        }
        if (b->kind == GPX_PRIM_PATH) {
            if (!paths.coverage || b->start < 0 || b->start + b->count > layout->counts[GPX_PRIM_PATH]) continue;
            if (lastKind != GPX_PRIM_PATH) { [enc setRenderPipelineState:gpu.pipelines[GPX_PRIM_PATH]]; lastKind = GPX_PRIM_PATH; }
            size_t off = (size_t)b->start * sizeof(GPathInst);
            [enc setVertexBuffer:paths.instances offset:off atIndex:0];
            [enc setFragmentBuffer:paths.instances offset:off atIndex:0];
            [enc setFragmentTexture:paths.coverage atIndex:0];
            [enc setVertexBytes:&u length:sizeof(u) atIndex:1];
            [enc drawPrimitives:MTLPrimitiveTypeTriangleStrip vertexStart:0 vertexCount:4 instanceCount:(NSUInteger)b->count];
            continue;
        }
        if (b->kind != lastKind) { [enc setRenderPipelineState:gpu.pipelines[(NSUInteger)b->kind]]; lastKind = b->kind; }
        size_t off = layout->offsets[b->kind] + (size_t)b->start * gpx_prim_stride(b->kind);
        [enc setVertexBuffer:buf offset:off atIndex:0];
        [enc setFragmentBuffer:buf offset:off atIndex:0];
        if (b->kind == GPX_PRIM_MONO || b->kind == GPX_PRIM_POLY) {
            id<MTLTexture> t = [gpu atlasTexture:b->tex_kind index:b->tex_index];
            if (!t) continue;
            u.atlas_size[0] = (float)t.width; u.atlas_size[1] = (float)t.height;
            [enc setFragmentTexture:t atIndex:0];
        }
        [enc setVertexBytes:&u length:sizeof(u) atIndex:1];
        [enc drawPrimitives:MTLPrimitiveTypeTriangleStrip vertexStart:0 vertexCount:4 instanceCount:(NSUInteger)b->count];
    }
}

void gpx_bgra_to_rgba_straight(const uint8_t* src, size_t src_stride, uint8_t* dst, int32_t w, int32_t h) {
    for (int32_t y = 0; y < h; y++) {
        const uint8_t* s = src + (size_t)y * src_stride;
        uint8_t* d = dst + (size_t)y * (size_t)w * 4;
        for (int32_t x = 0; x < w; x++, s += 4, d += 4) {
            uint8_t b = s[0], g = s[1], r = s[2], a = s[3];
            if (a == 0) { d[0] = d[1] = d[2] = d[3] = 0; continue; }
            if (a == 255) { d[0] = r; d[1] = g; d[2] = b; d[3] = 255; continue; }
            d[0] = (uint8_t)MIN(255, (r * 255 + a / 2) / a);
            d[1] = (uint8_t)MIN(255, (g * 255 + a / 2) / a);
            d[2] = (uint8_t)MIN(255, (b * 255 + a / 2) / a);
            d[3] = a;
        }
    }
}

int32_t gpx_gpu_render_offscreen(void* gpu, const GpxFrame* frame, uint8_t* out_rgba, GpxFrameStats* stats) {
    @autoreleasepool {
        GpxGpu* g = (__bridge GpxGpu*)gpu;
        if (!g || frame->width <= 0 || frame->height <= 0) return 0;
        uint64_t t0 = mach_absolute_time();
        MTLTextureDescriptor* d = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatBGRA8Unorm
            width:(NSUInteger)frame->width height:(NSUInteger)frame->height mipmapped:NO];
        d.usage = MTLTextureUsageRenderTarget;
        d.storageMode = MTLStorageModePrivate;
        id<MTLTexture> target = [g.device newTextureWithDescriptor:d];
        GpxFrameLayout layout = gpx_frame_layout(frame);
        id<MTLBuffer> buf = [g.device newBufferWithLength:layout.total options:MTLResourceStorageModeShared];
        gpx_frame_copy(frame, &layout, (uint8_t*)buf.contents);
        size_t stride = (size_t)frame->width * 4;
        id<MTLBuffer> readback = [g.device newBufferWithLength:stride * (size_t)frame->height options:MTLResourceStorageModeShared];
        id<MTLCommandBuffer> cb = [g.queue commandBuffer];
        GpxPathPass* paths = gpx_paths_prepass(g, cb, buf, &layout, frame->width, frame->height);
        id<MTLRenderCommandEncoder> enc = [cb renderCommandEncoderWithDescriptor:gpx_pass(target, frame->clear)];
        gpx_encode_frame(g, enc, buf, &layout, frame->batches, frame->batch_count, frame->width, frame->height,
                         (__bridge GpxSurfaceHost*)frame->surface_host, paths);
        [enc endEncoding];
        id<MTLBlitCommandEncoder> blit = [cb blitCommandEncoder];
        [blit copyFromTexture:target sourceSlice:0 sourceLevel:0 sourceOrigin:MTLOriginMake(0, 0, 0)
                   sourceSize:MTLSizeMake((NSUInteger)frame->width, (NSUInteger)frame->height, 1)
                     toBuffer:readback destinationOffset:0 destinationBytesPerRow:stride destinationBytesPerImage:stride * (size_t)frame->height];
        [blit endEncoding];
        uint64_t t1 = mach_absolute_time();
        [cb commit];
        [cb waitUntilCompleted];
        if (cb.status != MTLCommandBufferStatusCompleted) { NSLog(@"gpx: offscreen command buffer failed: %@", cb.error); return 0; }
        if (out_rgba) gpx_bgra_to_rgba_straight((const uint8_t*)readback.contents, stride, out_rgba, frame->width, frame->height);
        if (stats) {
            mach_timebase_info_data_t tb; mach_timebase_info(&tb);
            stats->gpu_start = cb.GPUStartTime; stats->gpu_end = cb.GPUEndTime;
            stats->cpu_encode_ms = (double)(t1 - t0) * tb.numer / tb.denom / 1e6;
            stats->frames_presented = 1; stats->frames_requested = 0;
            stats->drawable_w = frame->width; stats->drawable_h = frame->height;
        }
        return 1;
    }
}

int32_t gpx_cg_render(void* gpu, const GpxFrame* frame, uint8_t* out_rgba) {
    @autoreleasepool { return gpx_cg_render_into((__bridge GpxGpu*)gpu, frame, out_rgba, 1); }
}

int32_t gpx_write_png(const uint16_t* path, int32_t len, const uint8_t* rgba, int32_t w, int32_t h) {
    @autoreleasepool {
        NSURL* url = [NSURL fileURLWithPath:gpx_str(path, len)];
        CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CFDataRef data = CFDataCreate(NULL, rgba, (CFIndex)w * h * 4);
        CGDataProviderRef dp = CGDataProviderCreateWithCFData(data);
        CGImageRef img = CGImageCreate((size_t)w, (size_t)h, 8, 32, (size_t)w * 4, cs,
                                       (CGBitmapInfo)kCGImageAlphaLast | kCGBitmapByteOrder32Big, dp, NULL, false, kCGRenderingIntentDefault);
        CGImageDestinationRef dst = CGImageDestinationCreateWithURL((__bridge CFURLRef)url, (__bridge CFStringRef)UTTypePNG.identifier, 1, NULL);
        int32_t ok = 0;
        if (dst && img) { CGImageDestinationAddImage(dst, img, NULL); ok = CGImageDestinationFinalize(dst) ? 1 : 0; }
        if (dst) CFRelease(dst);
        CGImageRelease(img); CGDataProviderRelease(dp); CFRelease(data); CGColorSpaceRelease(cs);
        return ok;
    }
}
