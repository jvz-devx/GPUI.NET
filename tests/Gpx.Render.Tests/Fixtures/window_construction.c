#include "gpx_native.h"

static GpxDebugCounters counters;

int32_t gpx_abi_version(void) { return GPX_ABI_VERSION; }
void gpx_set_callbacks(const GpxCallbacks* callbacks) {}
void gpx_app_init(int32_t activation_policy) {}
void gpx_app_set_front_regardless(int32_t on) {}
void gpx_app_set_no_activate(int32_t on) {}
void* gpx_gpu_create(void) { return 0; }

void* gpx_window_create(void* gpu, void* ctx, const GpxWindowOptions* options, const uint16_t* title, int32_t len) {
    counters.windows_created++;
    counters.windows_live++;
    return ctx;
}
void gpx_window_info(void* window, GpxWindowInfo* out) { *out = (GpxWindowInfo){.width = 32, .height = 32, .scale = 1}; }
void* gpx_window_metal_layer(void* window) { return window; }
void gpx_window_destroy(void* window) { counters.windows_destroyed++; counters.windows_live--; }
void gpx_debug_counters(GpxDebugCounters* out) { *out = counters; }
