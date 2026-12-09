// Internal declarations shared by the shim's Objective-C files (not part of the C ABI).
#pragma once
#import <Foundation/Foundation.h>
#import <Metal/Metal.h>
#import <QuartzCore/QuartzCore.h>
#include "gpx_native.h"

#include <stdatomic.h>
#include <time.h>
extern GpxCallbacks g_gpx_cb;
void gpx_app_ensure_launched(void);   // finishLaunching once, before the first window (gpx_app.m)

// Same layout as GpxDebugCounters, atomic.
typedef struct {
    _Atomic int64_t windows_live, views_live, metal_layers_live, gpu_contexts_live, text_systems_live, atlas_textures_live, fonts_cached;
    _Atomic int64_t windows_created, windows_destroyed;
    _Atomic int64_t key_down, key_up, flags_changed, mouse_down, mouse_up, mouse_moved, mouse_dragged, mouse_exited, scroll_wheel;
    _Atomic int64_t perform_key_equivalent, interpret_key_events, insert_text, set_marked_text, unmark_text;
    _Atomic int64_t synthetic_posted, frames_presented, display_link_callbacks;
    _Atomic int64_t surfaces_live, surface_uploads, surface_sprites_drawn, surface_sprites_skipped;
    _Atomic int64_t native_targets_created, native_presents;
} GpxDebugCountersAtomic;
extern GpxDebugCountersAtomic g_gpx_counters;
#define GPX_COUNT(field, delta) atomic_fetch_add(&g_gpx_counters.field, (delta))
_Static_assert(sizeof(GpxDebugCountersAtomic) == sizeof(GpxDebugCounters), "counter layout");

enum { GPX_TRACE_FRAMES = 1, GPX_TRACE_STARTUP = 2 };
int gpx_trace_flags(void);
uint64_t gpx_uptime_ns(void);
void gpx_trace_first_present(uint64_t commitNs, uint64_t presentedNs, const char* renderer, int32_t w, int32_t h, float scale);

#define GPX_FRAMES_IN_FLIGHT 3

// Packed sizes of the C# primitive structs (checked against sizeof on the C# side too).
#define GPX_SIZEOF_SHADOW 72
#define GPX_SIZEOF_QUAD 136
#define GPX_SIZEOF_UNDERLINE 64
#define GPX_SIZEOF_MONO 88
#define GPX_SIZEOF_POLY 96
#define GPX_SIZEOF_SURFACE 80
#define GPX_SIZEOF_PATH 96
#define GPX_SIZEOF_PATH_VERTEX 16
#define GPX_SIZEOF_INSET_SHADOW 104
#define GPX_PRIM_KINDS 8

static inline size_t gpx_prim_stride(int kind) {
    switch (kind) {
        case GPX_PRIM_SHADOW: return GPX_SIZEOF_SHADOW;
        case GPX_PRIM_QUAD: return GPX_SIZEOF_QUAD;
        case GPX_PRIM_UNDERLINE: return GPX_SIZEOF_UNDERLINE;
        case GPX_PRIM_MONO: return GPX_SIZEOF_MONO;
        case GPX_PRIM_SURFACE: return GPX_SIZEOF_SURFACE;
        case GPX_PRIM_PATH: return GPX_SIZEOF_PATH;
        case GPX_PRIM_INSET_SHADOW: return GPX_SIZEOF_INSET_SHADOW;
        default: return GPX_SIZEOF_POLY;
    }
}

// Mirrors of the primitive structs for CPU-side (CoreGraphics) replay.
typedef struct { float x, y, w, h; } GBounds;
typedef struct { float r, g, b, a; } GColor;
typedef struct { float tl, tr, br, bl; } GCorners;
typedef struct { float top, right, bottom, left; } GEdges;
typedef struct { uint32_t kind; float angle; GColor c0; float stop0; GColor c1; float stop1; } GBackground;
typedef struct { uint32_t order, border_style; GBounds bounds, mask; GBackground bg; GColor border_color; GCorners radii; GEdges border; } GQuad;
typedef struct { uint32_t order; float blur; GBounds bounds; GCorners radii; GBounds mask; GColor color; } GShadow;
typedef struct { uint32_t order, wavy; GBounds bounds, mask; GColor color; float thickness, pad; } GUnderline;
typedef struct { uint32_t tex_index, tex_kind, tile_id; int32_t padding; int32_t x, y, w, h; } GTile;
typedef struct { uint32_t order, pad; GBounds bounds, mask; GColor color; GTile tile; } GMono;
typedef struct { uint32_t order, grayscale; float opacity, pad; GBounds bounds, mask; GCorners radii; GTile tile; } GPoly;
typedef struct { uint32_t order, pad; GBounds bounds, mask; GBackground bg; int32_t vstart, vcount; } GPath;
typedef struct { float x, y, s, t; } GPathVertex;
typedef struct { uint32_t order; float blur; GBounds bounds; GCorners radii; GBounds mask; GColor color; GBounds hole; GCorners hole_radii; } GInsetShadow;

_Static_assert(sizeof(GpxEvent) == 120, "event size");
_Static_assert(sizeof(GQuad) == GPX_SIZEOF_QUAD, "quad size");
_Static_assert(sizeof(GShadow) == GPX_SIZEOF_SHADOW, "shadow size");
_Static_assert(sizeof(GUnderline) == GPX_SIZEOF_UNDERLINE, "underline size");
_Static_assert(sizeof(GMono) == GPX_SIZEOF_MONO, "mono size");
_Static_assert(sizeof(GPoly) == GPX_SIZEOF_POLY, "poly size");
_Static_assert(sizeof(GPath) == GPX_SIZEOF_PATH, "path size");
_Static_assert(sizeof(GPathVertex) == GPX_SIZEOF_PATH_VERTEX, "path vertex size");
_Static_assert(sizeof(GInsetShadow) == GPX_SIZEOF_INSET_SHADOW, "inset shadow size");

@interface GpxGpu : NSObject
@property(nonatomic, strong) id<MTLDevice> device;
@property(nonatomic, strong) id<MTLCommandQueue> queue;
@property(nonatomic, strong) NSArray<id<MTLRenderPipelineState>>* pipelines;   // indexed by GPX_PRIM_*
@property(nonatomic, strong) id<MTLRenderPipelineState> pathRaster;             // R16Float 4x MSAA winding accumulation
@property(nonatomic, strong) NSMutableArray* monoTextures;
@property(nonatomic, strong) NSMutableArray* polyTextures;
@property(nonatomic, assign) BOOL libraryFromSource;
- (id<MTLTexture>)atlasTexture:(uint32_t)kind index:(uint32_t)index;
@end

// Instance-data layout of one frame inside an MTLBuffer.
typedef struct { size_t offsets[GPX_PRIM_KINDS]; int32_t counts[GPX_PRIM_KINDS]; size_t vertex_offset; int32_t vertex_count; size_t total; } GpxFrameLayout;
GpxFrameLayout gpx_frame_layout(const GpxFrame* f);
void gpx_frame_copy(const GpxFrame* f, const GpxFrameLayout* layout, uint8_t* dst);
@class GpxSurfaceHost;
// Paths (PARITY 2.13): a pre-pass on the same command buffer accumulates each path's winding into its own region of a 4x MSAA
// R16Float texture; gpx_encode_frame then composites one quad per path at its paint order. nil when the frame has no paths.
@interface GpxPathPass : NSObject
@property(nonatomic, strong) id<MTLTexture> coverage;
@property(nonatomic, strong) id<MTLBuffer> instances;   // GPathInst per path index
@property(nonatomic, assign) int32_t drawn, skipped;
@end
GpxPathPass* gpx_paths_prepass(GpxGpu* gpu, id<MTLCommandBuffer> cb, id<MTLBuffer> buf, const GpxFrameLayout* layout, int32_t width, int32_t height);
void gpx_encode_frame(GpxGpu* gpu, id<MTLRenderCommandEncoder> enc, id<MTLBuffer> buf, const GpxFrameLayout* layout,
                      const GpxBatch* batches, int32_t batch_count, int32_t width, int32_t height, GpxSurfaceHost* surfaces,
                      GpxPathPass* paths);

// gpx_surface.m — latest upload per surface id.
// DX13 phase 2 (A2): a renderer-owned texture a GPU producer renders into; Present (any thread) makes it the entry's content.
@class GpxSurfaceHost;
@interface GpxNativeTarget : NSObject
@property(atomic, strong) id<MTLTexture> texture;      // RGBA8Unorm, premultiplied content, private storage
@property(atomic, strong) id<MTLDevice> device;
@property(atomic, strong) id<MTLCommandQueue> queue;   // the renderer's queue: producers commit here (ordering = queue order)
@property(atomic, weak) GpxSurfaceHost* host;
@property(atomic, assign) BOOL valid;
@property(atomic, assign) uint64_t surfaceId;
@end
// Entries are shared with producer threads (Present): every access to entries and to an entry's content goes through
// @synchronized(host) (see gpx_surface.m); content properties are atomic.
@interface GpxSurfaceEntry : NSObject
@property(atomic, strong) id<MTLTexture> texture;   // nil without a GPU
@property(atomic, strong) NSData* rgba;             // straight RGBA8, rows top-down (CPU uploads only)
@property(atomic, assign) int32_t width, height;
@property(atomic, assign) uint64_t generation;
@property(atomic, assign) BOOL premultiplied;       // YES when the content came from a native target
@property(atomic, strong) GpxNativeTarget* nativeTarget;
@end
@interface GpxSurfaceHost : NSObject
@property(nonatomic, strong) GpxGpu* gpu;
@property(nonatomic, strong) NSMutableDictionary<NSNumber*, GpxSurfaceEntry*>* entries;
- (GpxSurfaceEntry*)entry:(uint64_t)surfaceId;
// Snapshot for drawing: texture, CPU pixels and premultiplied flag of the newest content, read together under the host lock.
- (BOOL)content:(uint64_t)surfaceId texture:(id<MTLTexture>*)texture rgba:(NSData**)rgba width:(int32_t*)w height:(int32_t*)h premultiplied:(BOOL*)pm;
@end
MTLRenderPassDescriptor* gpx_pass(id<MTLTexture> target, const float clear[4]);
void gpx_bgra_to_rgba_straight(const uint8_t* src, size_t src_stride, uint8_t* dst, int32_t w, int32_t h);
int32_t gpx_cg_render_into(GpxGpu* gpu, const GpxFrame* frame, uint8_t* out_rgba_premul_or_straight, int32_t straight);
int32_t gpx_gpu_atlas_texture_count(void* gpu, int32_t kind);   // live atlas textures of a kind (gpx_metal.m)
NSString* gpx_str(const uint16_t* s, int32_t len);

// gpx_services.m
void gpx_services_start(void);
// gpx_app.m (lane M2)
void gpx_process_info_start(void);
#ifdef __OBJC__
@class NSAppearance;
int32_t gpx_appearance_code(NSAppearance* appearance);
#endif
extern int32_t g_gpx_front_regardless;   // gpx_app.m
