/* Framework-neutral present probe for X11 clients (bench/compare, Linux only).
 *
 * LD_PRELOAD this into an app and set CMP_PRESENT_LOG=<file>. Every PresentPixmap request the process sends through libxcb
 * (Mesa's GLX/EGL DRI3 loader and Mesa's Vulkan X11 WSI both use xcb_present_pixmap*) appends one line
 * "<CLOCK_MONOTONIC ns> <variant> <window> <serial>". Avalonia (GLX) and Gpx (wgpu on Vulkan) present through these same calls on
 * XWayland, so the timestamps mean the same thing for both: the moment the client hands a finished frame to the X server.
 * It is not the on-screen time.
 *
 * Build: cc -O2 -shared -fPIC -o presenthook.so presenthook.c -I<libxcb dev include> -ldl
 */
#define _GNU_SOURCE
#include <dlfcn.h>
#include <fcntl.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>
#include <xcb/present.h>

static int log_fd = -2;
static pthread_mutex_t log_lock = PTHREAD_MUTEX_INITIALIZER;

static void note(const char *variant, xcb_window_t window, uint32_t serial)
{
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    pthread_mutex_lock(&log_lock);
    if (log_fd == -2) {
        const char *path = getenv("CMP_PRESENT_LOG");
        log_fd = path ? open(path, O_WRONLY | O_CREAT | O_APPEND | O_CLOEXEC, 0644) : -1;
    }
    if (log_fd >= 0) {
        char line[128];
        int n = snprintf(line, sizeof line, "%lld %s %u %u\n", (long long)ts.tv_sec * 1000000000LL + ts.tv_nsec, variant, window, serial);
        if (write(log_fd, line, (size_t)n) < 0) { /* best effort */ }
    }
    pthread_mutex_unlock(&log_lock);
}

/* Mesa's GL and Vulkan drivers are dlopen()ed with RTLD_LOCAL, so libxcb-present is not in the global scope that RTLD_NEXT
 * searches; fall back to the already loaded library itself. */
static void *find_in(const char *soname, const char *name)
{
    void *f = dlsym(RTLD_NEXT, name);
    if (f) return f;
    void *lib = dlopen(soname, RTLD_LAZY | RTLD_NOLOAD);
    if (!lib) lib = dlopen(soname, RTLD_LAZY);
    f = lib ? dlsym(lib, name) : NULL;
    if (!f) { fprintf(stderr, "presenthook: cannot resolve %s\n", name); abort(); }
    return f;
}
static void *find_real(const char *name) { return find_in("libxcb-present.so.0", name); }

#define PIXMAP_PARAMS xcb_connection_t *c, xcb_window_t window, xcb_pixmap_t pixmap, uint32_t serial, xcb_xfixes_region_t valid, \
    xcb_xfixes_region_t update, int16_t x_off, int16_t y_off, xcb_randr_crtc_t target_crtc, xcb_sync_fence_t wait_fence, \
    xcb_sync_fence_t idle_fence, uint32_t options, uint64_t target_msc, uint64_t divisor, uint64_t remainder, uint32_t notifies_len, \
    const xcb_present_notify_t *notifies
#define PIXMAP_ARGS c, window, pixmap, serial, valid, update, x_off, y_off, target_crtc, wait_fence, idle_fence, options, target_msc, \
    divisor, remainder, notifies_len, notifies
#define SYNCED_PARAMS xcb_connection_t *c, xcb_window_t window, xcb_pixmap_t pixmap, uint32_t serial, xcb_xfixes_region_t valid, \
    xcb_xfixes_region_t update, int16_t x_off, int16_t y_off, xcb_randr_crtc_t target_crtc, xcb_dri3_syncobj_t acquire_syncobj, \
    xcb_dri3_syncobj_t release_syncobj, uint64_t acquire_point, uint64_t release_point, uint32_t options, uint64_t target_msc, \
    uint64_t divisor, uint64_t remainder, uint32_t notifies_len, const xcb_present_notify_t *notifies
#define SYNCED_ARGS c, window, pixmap, serial, valid, update, x_off, y_off, target_crtc, acquire_syncobj, release_syncobj, \
    acquire_point, release_point, options, target_msc, divisor, remainder, notifies_len, notifies

#define HOOK(name, PARAMS, ARGS) \
    xcb_void_cookie_t name(PARAMS) \
    { \
        static xcb_void_cookie_t (*real)(PARAMS); \
        if (!real) real = (xcb_void_cookie_t (*)(PARAMS))find_real(#name); \
        note(#name, window, serial); \
        return real(ARGS); \
    }

/* Wayland: every request goes through wl_proxy_marshal_array_flags (wl_proxy_marshal_flags and the older marshal calls forward
 * to it through the PLT). A wl_surface.attach (opcode 1) of a non-null buffer is a buffer hand-off: logged as "wl_surface_attach".
 * Mesa's EGL and Vulkan Wayland WSI attach exactly once per presented frame. */
struct wl_proxy;
struct wl_interface;
union wl_argument { int32_t i; uint32_t u; int32_t f; const char *s; void *o; uint32_t n; void *a; int32_t h; };
struct wl_proxy *wl_proxy_marshal_array_flags(struct wl_proxy *proxy, uint32_t opcode, const struct wl_interface *interface,
    uint32_t version, uint32_t flags, union wl_argument *args)
{
    static struct wl_proxy *(*real)(struct wl_proxy *, uint32_t, const struct wl_interface *, uint32_t, uint32_t, union wl_argument *);
    static const char *(*get_class)(struct wl_proxy *);
    static uint32_t (*get_id)(struct wl_proxy *);
    if (!real) {
        real = find_in("libwayland-client.so.0", "wl_proxy_marshal_array_flags");
        get_class = find_in("libwayland-client.so.0", "wl_proxy_get_class");
        get_id = find_in("libwayland-client.so.0", "wl_proxy_get_id");
    }
    if (opcode == 1 && args && args[0].o && strcmp(get_class(proxy), "wl_surface") == 0) note("wl_surface_attach", get_id(proxy), 0);
    return real(proxy, opcode, interface, version, flags, args);
}

HOOK(xcb_present_pixmap, PIXMAP_PARAMS, PIXMAP_ARGS)
HOOK(xcb_present_pixmap_checked, PIXMAP_PARAMS, PIXMAP_ARGS)
HOOK(xcb_present_pixmap_synced, SYNCED_PARAMS, SYNCED_ARGS)
HOOK(xcb_present_pixmap_synced_checked, SYNCED_PARAMS, SYNCED_ARGS)
