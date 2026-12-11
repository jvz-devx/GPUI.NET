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
 * Mesa's EGL and Vulkan Wayland WSI attach exactly once per presented frame.
 *
 * CMP_PRESENT_FEEDBACK=1 also asks the compositor when each attached frame reached the screen: before the wl_surface.commit
 * that follows an attach, the hook sends its own wp_presentation.feedback for that surface on a private event queue and logs
 * "<commit ns> wl_presented <surface> <msc> <presented ns>" when the compositor answers ("wl_discarded" when the frame never
 * showed). Presented times are on the compositor's presentation clock, CLOCK_MONOTONIC on Mutter and wlroots. The request is
 * the same for every app, so EGL (Avalonia) and Vulkan (Gpx) frames are timed alike. Answers are picked up at the next commit,
 * from events the app's own reads have queued. */
struct wl_proxy;
struct wl_display;
struct wl_event_queue;
struct wl_interface;
struct wl_message { const char *name; const char *signature; const struct wl_interface **types; };
struct wl_interface { const char *name; int version; int method_count; const struct wl_message *methods; int event_count;
    const struct wl_message *events; };
union wl_argument { int32_t i; uint32_t u; int32_t f; const char *s; void *o; uint32_t n; void *a; int32_t h; };

static struct wl_proxy *(*p_marshal)(struct wl_proxy *, uint32_t, const struct wl_interface *, uint32_t, uint32_t, union wl_argument *);
static const char *(*p_get_class)(struct wl_proxy *);
static uint32_t (*p_get_id)(struct wl_proxy *);
static uint32_t (*p_get_version)(struct wl_proxy *);
static struct wl_display *(*p_get_display)(struct wl_proxy *);
static struct wl_event_queue *(*p_create_queue)(struct wl_display *);
static void *(*p_create_wrapper)(void *);
static void (*p_set_queue)(struct wl_proxy *, struct wl_event_queue *);
static int (*p_add_listener)(struct wl_proxy *, void (**)(void), void *);
static void (*p_destroy)(struct wl_proxy *);
static int (*p_roundtrip_queue)(struct wl_display *, struct wl_event_queue *);
static int (*p_dispatch_queue_pending)(struct wl_display *, struct wl_event_queue *);

static const struct wl_interface *registry_iface;
static const struct wl_interface *feedback_types[2], *sync_output_types[1];
static const struct wl_message presentation_requests[] = { { "destroy", "", NULL }, { "feedback", "on", feedback_types } };
static const struct wl_message presentation_events[] = { { "clock_id", "u", NULL } };
static const struct wl_interface presentation_iface = { "wp_presentation", 1, 2, presentation_requests, 1, presentation_events };
static const struct wl_message feedback_events[] = { { "sync_output", "o", sync_output_types }, { "presented", "uuuuuuu", NULL },
    { "discarded", "", NULL } };
static const struct wl_interface feedback_iface = { "wp_presentation_feedback", 1, 0, NULL, 3, feedback_events };

static __thread int in_hook;
static pthread_mutex_t fb_lock = PTHREAD_MUTEX_INITIALIZER;
static int fb_state; /* 0 not tried, 1 ready, -1 unavailable */
static struct wl_display *fb_display;
static struct wl_event_queue *fb_queue;
static struct wl_proxy *fb_presentation;
static struct wl_proxy *attached_surface; /* the surface whose next commit gets a feedback request */

struct fb { long long commit_ns; uint32_t surface; };

static void note_presented(const char *variant, struct fb *f, unsigned long long msc, long long presented_ns)
{
    pthread_mutex_lock(&log_lock);
    if (log_fd >= 0) {
        char line[160];
        int n = snprintf(line, sizeof line, "%lld %s %u %llu %lld\n", f->commit_ns, variant, f->surface, msc, presented_ns);
        if (write(log_fd, line, (size_t)n) < 0) { /* best effort */ }
    }
    pthread_mutex_unlock(&log_lock);
}
static void fb_sync_output(void *data, struct wl_proxy *p, struct wl_proxy *output) { (void)data; (void)p; (void)output; }
static void fb_presented(void *data, struct wl_proxy *p, uint32_t sec_hi, uint32_t sec_lo, uint32_t nsec, uint32_t refresh,
    uint32_t seq_hi, uint32_t seq_lo, uint32_t flags)
{
    (void)refresh; (void)flags;
    struct fb *f = data;
    note_presented("wl_presented", f, ((unsigned long long)seq_hi << 32) | seq_lo,
        (long long)((((unsigned long long)sec_hi << 32) | sec_lo) * 1000000000ULL + nsec));
    p_destroy(p);
    free(f);
}
static void fb_discarded(void *data, struct wl_proxy *p)
{
    struct fb *f = data;
    note_presented("wl_discarded", f, 0, 0);
    p_destroy(p);
    free(f);
}
static void (*fb_listener[])(void) = { (void (*)(void))fb_sync_output, (void (*)(void))fb_presented, (void (*)(void))fb_discarded };

static void reg_global(void *data, struct wl_proxy *registry, uint32_t name, const char *iface, uint32_t version)
{
    (void)data; (void)version;
    if (strcmp(iface, "wp_presentation") != 0 || fb_presentation) return;
    union wl_argument a[4] = { { .u = name }, { .s = "wp_presentation" }, { .u = 1 }, { .o = NULL } };
    fb_presentation = p_marshal(registry, 0, &presentation_iface, 1, 0, a);
}
static void reg_global_remove(void *data, struct wl_proxy *registry, uint32_t name) { (void)data; (void)registry; (void)name; }
static void (*reg_listener[])(void) = { (void (*)(void))reg_global, (void (*)(void))reg_global_remove };

static void fb_init(struct wl_proxy *surface)
{
    fb_state = -1;
    fb_display = p_get_display(surface);
    fb_queue = p_create_queue(fb_display);
    struct wl_proxy *wrapper = fb_queue ? p_create_wrapper(fb_display) : NULL;
    if (!wrapper) return;
    p_set_queue(wrapper, fb_queue);
    union wl_argument a[1] = { { .o = NULL } };
    struct wl_proxy *registry = p_marshal(wrapper, 1, registry_iface, p_get_version(wrapper), 0, a);
    if (!registry) return;
    p_add_listener(registry, reg_listener, NULL);
    p_roundtrip_queue(fb_display, fb_queue);
    if (fb_presentation) fb_state = 1;
    else fprintf(stderr, "presenthook: the compositor has no wp_presentation; CMP_PRESENT_FEEDBACK ignored\n");
}

static void fb_request(struct wl_proxy *surface)
{
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    struct fb *f = malloc(sizeof *f);
    if (!f) return;
    f->commit_ns = (long long)ts.tv_sec * 1000000000LL + ts.tv_nsec;
    f->surface = p_get_id(surface);
    union wl_argument a[2] = { { .o = surface }, { .o = NULL } };
    struct wl_proxy *feedback = p_marshal(fb_presentation, 1, &feedback_iface, 1, 0, a);
    if (!feedback) { free(f); return; }
    p_add_listener(feedback, fb_listener, f);
}

struct wl_proxy *wl_proxy_marshal_array_flags(struct wl_proxy *proxy, uint32_t opcode, const struct wl_interface *interface,
    uint32_t version, uint32_t flags, union wl_argument *args)
{
    static int feedback;
    if (!p_marshal) {
        const char *so = "libwayland-client.so.0";
        p_get_class = find_in(so, "wl_proxy_get_class");
        p_get_id = find_in(so, "wl_proxy_get_id");
        p_get_version = find_in(so, "wl_proxy_get_version");
        p_get_display = find_in(so, "wl_proxy_get_display");
        p_create_queue = find_in(so, "wl_display_create_queue");
        p_create_wrapper = find_in(so, "wl_proxy_create_wrapper");
        p_set_queue = find_in(so, "wl_proxy_set_queue");
        p_add_listener = find_in(so, "wl_proxy_add_listener");
        p_destroy = find_in(so, "wl_proxy_destroy");
        p_roundtrip_queue = find_in(so, "wl_display_roundtrip_queue");
        p_dispatch_queue_pending = find_in(so, "wl_display_dispatch_queue_pending");
        registry_iface = find_in(so, "wl_registry_interface");
        feedback_types[0] = find_in(so, "wl_surface_interface");
        feedback_types[1] = &feedback_iface;
        sync_output_types[0] = find_in(so, "wl_output_interface");
        const char *e = getenv("CMP_PRESENT_FEEDBACK");
        feedback = e && strcmp(e, "1") == 0;
        p_marshal = find_in(so, "wl_proxy_marshal_array_flags");
    }
    if (in_hook || (opcode != 1 && opcode != 6) || strcmp(p_get_class(proxy), "wl_surface") != 0)
        return p_marshal(proxy, opcode, interface, version, flags, args);
    if (opcode == 1) {
        if (args && args[0].o) {
            note("wl_surface_attach", p_get_id(proxy), 0);
            if (feedback) { pthread_mutex_lock(&fb_lock); attached_surface = proxy; pthread_mutex_unlock(&fb_lock); }
        }
    } else if (feedback) {
        in_hook = 1;
        pthread_mutex_lock(&fb_lock);
        if (fb_state == 0) fb_init(proxy);
        if (fb_state == 1) {
            p_dispatch_queue_pending(fb_display, fb_queue);
            if (attached_surface == proxy) { fb_request(proxy); attached_surface = NULL; }
        }
        pthread_mutex_unlock(&fb_lock);
        in_hook = 0;
    }
    return p_marshal(proxy, opcode, interface, version, flags, args);
}

HOOK(xcb_present_pixmap, PIXMAP_PARAMS, PIXMAP_ARGS)
HOOK(xcb_present_pixmap_checked, PIXMAP_PARAMS, PIXMAP_ARGS)
HOOK(xcb_present_pixmap_synced, SYNCED_PARAMS, SYNCED_ARGS)
HOOK(xcb_present_pixmap_synced_checked, SYNCED_PARAMS, SYNCED_ARGS)
