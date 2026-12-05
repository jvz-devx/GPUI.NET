// Diagnostics: live-object/input counters, system info, trace lines (agent A).
#import "gpx_internal.h"
#import <AppKit/AppKit.h>

GpxDebugCountersAtomic g_gpx_counters;

void gpx_debug_counters(GpxDebugCounters* out) {
    int64_t* dst = (int64_t*)out;
    _Atomic int64_t* src = (_Atomic int64_t*)&g_gpx_counters;
    size_t n = sizeof(GpxDebugCounters) / sizeof(int64_t);
    for (size_t i = 0; i < n; i++) dst[i] = atomic_load(&src[i]);
}

void gpx_system_info(void* gpu, GpxSystemInfo* out) {
    @autoreleasepool {
        memset(out, 0, sizeof(*out));
        out->abi_version = GPX_ABI_VERSION;
        NSOperatingSystemVersion v = NSProcessInfo.processInfo.operatingSystemVersion;
        out->os_major = (int32_t)v.majorVersion; out->os_minor = (int32_t)v.minorVersion; out->os_patch = (int32_t)v.patchVersion;
        GpxGpu* g = (__bridge GpxGpu*)gpu;
        id<MTLDevice> d = g ? g.device : MTLCreateSystemDefaultDevice();
        if (d) {
            out->has_metal = 1;
            out->shaders_from_source = g ? (g.libraryFromSource ? 1 : 0) : -1;
            for (int f = 12; f >= 1; f--) {
                MTLGPUFamily fam = (MTLGPUFamily)(MTLGPUFamilyApple1 + (f - 1));
                if ([d supportsFamily:fam]) { out->gpu_family_apple = f; break; }
            }
            if ([d supportsFamily:MTLGPUFamilyMac2]) out->gpu_family_mac = 2;
            out->recommended_max_working_set = d.recommendedMaxWorkingSetSize;
            out->metal_device_registry_id = d.registryID;
            out->low_power = d.isLowPower ? 1 : 0;
            out->unified_memory = d.hasUnifiedMemory ? 1 : 0;
            NSString* name = d.name;
            NSUInteger n = MIN(name.length, (NSUInteger)128);
            [name getCharacters:(unichar*)out->device_name range:NSMakeRange(0, n)];
            out->device_name_len = (int32_t)n;
        }
        NSArray<NSScreen*>* screens = NSScreen.screens;
        out->display_count = (int32_t)screens.count;
        for (NSUInteger i = 0; i < MIN(screens.count, (NSUInteger)8); i++) {
            NSScreen* s = screens[i];
            out->display_scale[i] = (float)s.backingScaleFactor;
            out->display_w[i] = (float)s.frame.size.width; out->display_h[i] = (float)s.frame.size.height;
            out->display_refresh_hz[i] = s.maximumFramesPerSecond > 0 ? (float)s.maximumFramesPerSecond : 0;
        }
    }
}

int gpx_trace_flags(void) {
    static int flags = -1;
    if (flags < 0) {
        const char* f = getenv("GPX_TRACE_FRAMES");
        const char* s = getenv("GPX_TRACE_STARTUP");
        flags = ((f && strcmp(f, "1") == 0) ? GPX_TRACE_FRAMES : 0) | ((s && strcmp(s, "1") == 0) ? GPX_TRACE_STARTUP : 0);
    }
    return flags;
}

uint64_t gpx_uptime_ns(void) { return clock_gettime_nsec_np(CLOCK_UPTIME_RAW); }
