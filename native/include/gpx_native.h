// gpx_native.h — the only C ABI between Gpx.Platform.Mac (C#) and the Objective-C shim (agent A).
// Rules: every exported symbol is gpx_*; plain C types only; UTF-16 strings are (const uint16_t*, int32_t len);
// callbacks into C# are plain function pointers ([UnmanagedCallersOnly] on the C# side); no exceptions cross the boundary.
// Struct layouts here are mirrored 1:1 in src/Gpx.Platform.Mac/Native/NativeTypes.cs (sizes are checked at startup).
#ifndef GPX_NATIVE_H
#define GPX_NATIVE_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif

#define GPX_ABI_VERSION 2

typedef struct { float x, y, w, h; } GpxRect;
typedef struct { int32_t x, y, w, h; } GpxIntRect;
typedef struct { int32_t start, end; } GpxRange;

// ---------------------------------------------------------------- events
enum {
    GPX_EV_KEY_DOWN = 1, GPX_EV_KEY_UP = 2, GPX_EV_FLAGS_CHANGED = 3,
    GPX_EV_MOUSE_DOWN = 4, GPX_EV_MOUSE_UP = 5, GPX_EV_MOUSE_MOVE = 6, GPX_EV_MOUSE_EXIT = 7, GPX_EV_SCROLL = 8,
    GPX_EV_PRESSURE = 9,     // dx = pressure 0..1, button = stage (0 zero, 1 normal, 2 force)
    GPX_EV_MAGNIFY = 10,     // dx = magnification delta, phase = GPX_PHASE_*
    GPX_EV_FILE_DROP = 11    // button = GPX_DROP_*; paths of an Entered event via gpx_window_drag_paths
};
enum { GPX_DROP_ENTERED = 0, GPX_DROP_PENDING = 1, GPX_DROP_SUBMIT = 2, GPX_DROP_EXITED = 3 };
enum { GPX_MOD_CTRL = 1, GPX_MOD_ALT = 2, GPX_MOD_SHIFT = 4, GPX_MOD_CMD = 8, GPX_MOD_FN = 16, GPX_MOD_CAPS = 32 };
enum { GPX_PHASE_STARTED = 0, GPX_PHASE_MOVED = 1, GPX_PHASE_ENDED = 2 };

typedef struct {
    int32_t type;            // GPX_EV_*
    uint32_t modifiers;      // GPX_MOD_*
    float x, y;              // logical px, window content coordinates, top-left origin
    int32_t button;          // 0 left, 1 right, 2 middle, 3 navigate; -1 none (pressed button for move/exit)
    int32_t click_count;
    int32_t first_mouse;
    float dx, dy;            // scroll deltas (pixels when precise, else lines); positive = content moves down/right
    int32_t precise;
    int32_t phase;           // GPX_PHASE_*
    uint16_t key_code;       // macOS virtual key code
    uint16_t is_repeat;
    int32_t chars_len;       // characters with modifiers applied (NSEvent.characters)
    int32_t chars_unmod_len; // characters with no modifiers (layout's base character)
    uint16_t chars[16];
    uint16_t chars_unmod[16];
} GpxEvent;

// ---------------------------------------------------------------- callbacks (set once, before anything else)
typedef struct {
    // application
    void (*app_did_finish_launching)(void);
    void (*app_will_terminate)(void);
    void (*app_reopen)(void);
    void (*app_menu_action)(int32_t tag);
    void (*dispatch)(void* ctx);                                   // gpx_dispatch_main / gpx_dispatch_after trampoline
    // window (ctx = the value given to gpx_window_create)
    int32_t (*win_event)(void* ctx, const GpxEvent* ev);         // 1 = handled
    void (*win_frame)(void* ctx, int32_t force);
    void (*win_resize)(void* ctx, float w, float h, float scale);
    void (*win_active)(void* ctx, int32_t active);
    int32_t (*win_should_close)(void* ctx);                       // 1 = allow
    void (*win_closed)(void* ctx);
    // NSTextInputClient bridge (all ranges UTF-16)
    int32_t (*ime_accepts)(void* ctx);
    int32_t (*ime_selected_range)(void* ctx, GpxRange* out, int32_t* reversed); // 0 = none
    int32_t (*ime_marked_range)(void* ctx, GpxRange* out);                      // 0 = none
    // returns 0 = none; *text is malloc'd by the callee and freed by the shim with free()
    int32_t (*ime_text_for_range)(void* ctx, GpxRange range, GpxRange* adjusted, uint16_t** text, int32_t* len);
    void (*ime_replace)(void* ctx, int32_t has_range, GpxRange range, const uint16_t* text, int32_t len);
    void (*ime_replace_and_mark)(void* ctx, int32_t has_range, GpxRange range, const uint16_t* text, int32_t len,
                                 int32_t has_sel, GpxRange sel);
    void (*ime_unmark)(void* ctx);
    int32_t (*ime_bounds_for_range)(void* ctx, GpxRange range, GpxRect* out);   // window logical px; 0 = none
    int32_t (*ime_char_index_for_point)(void* ctx, float x, float y);           // -1 = none
    void (*app_event)(int32_t kind);                                             // GPX_APP_EVENT_*
    void (*prompt_done)(void* ctx, const uint16_t* paths, int32_t len, int32_t ok);   // paths joined with '\n'; ok=0 cancelled
    void (*ax_activate)(void* ctx);                                              // an assistive client asked for the tree
    int32_t (*ax_action)(void* ctx, const uint16_t* node_id, int32_t len, int32_t action);   // GPX_AX_PRESS.. ; 1 = handled
    int32_t (*menu_validate)(int32_t tag);                                       // app menu item enabled? 1 = yes
    void (*win_moved)(void* ctx);                                                // windowDidMove: (origin changed)
    void (*alert_done)(void* ctx, int32_t index);                                // window.prompt sheet ended (A2); -1 = no button
    void (*win_visibility)(void* ctx, int32_t visible);                          // M2: occlusion visibility changed (1 visible)
    void (*win_tab_action)(void* ctx, int32_t action);                           // lane M: GPX_TAB_* after the system ran it
} GpxCallbacks;
// lane M: native tab actions (Window menu): same order as Gpx.SystemWindowTabAction.
enum { GPX_TAB_MOVE_TO_NEW_WINDOW = 0, GPX_TAB_MERGE_ALL = 1, GPX_TAB_SELECT_NEXT = 2, GPX_TAB_SELECT_PREVIOUS = 3, GPX_TAB_TOGGLE_BAR = 4 };

// ---------------------------------------------------------------- system services (PARITY 3.3)
#define GPX_APP_EVENT_APPEARANCE 1
#define GPX_APP_EVENT_KEYBOARD 2
#define GPX_APP_EVENT_DISPLAYS 3
// Appearance: 0 light (aqua), 1 vibrant light, 2 dark (darkAqua), 3 vibrant dark.
int32_t gpx_app_appearance(void);
void gpx_app_set_appearance(int32_t appearance);   // -1 = follow the system
int32_t gpx_window_appearance(void* window);
int32_t gpx_keyboard_layout(uint16_t* id, int32_t id_cap, int32_t* id_len, uint16_t* name, int32_t name_cap, int32_t* name_len);
int32_t gpx_auto_hide_scrollbars(void);
int32_t gpx_url_check(const uint16_t* url, int32_t len);     // 1 = parses as an absolute URL with a scheme
int32_t gpx_open_url(const uint16_t* url, int32_t len);
int32_t gpx_reveal_path(const uint16_t* path, int32_t len);  // 0 = path does not exist
// Lane M4 (tests): post NSApplicationDidChangeScreenParametersNotification in-process (main thread); app_event DISPLAYS follows on the
// next main-queue turn. Changes no display setting.
void gpx_debug_post_screen_parameters(void);
typedef struct GpxPathPrompt { int32_t files, directories, multiple, save; } GpxPathPrompt;
void* gpx_prompt_create(const GpxPathPrompt* o, const uint16_t* prompt, int32_t plen, const uint16_t* dir, int32_t dlen,
                        const uint16_t* name, int32_t nlen);   // retained NSOpenPanel/NSSavePanel, not shown
int32_t gpx_prompt_describe(void* panel, uint16_t* out, int32_t cap);   // "files=1;dirs=0;multiple=0;save=0;dir=…;name=…;prompt=…"
void gpx_prompt_begin(void* panel, void* ctx);    // shows the panel; prompt_done(ctx, …) later; releases the panel
void gpx_prompt_release(void* panel);             // for panels never shown

int32_t gpx_abi_version(void);
void gpx_set_callbacks(const GpxCallbacks* callbacks);
void gpx_free(void* p);

// ---------------------------------------------------------------- application
void gpx_app_init(int32_t activation_policy);   // 0 regular, 1 accessory, 2 prohibited (no Dock icon)
void gpx_app_run(void);                         // runs NSApp; returns after gpx_app_quit / Cmd-Q
void gpx_app_quit(void);
void gpx_app_activate(int32_t ignoring_other_apps);
void gpx_app_hide(void);
// Processes pending AppKit events for up to 'seconds' without [NSApp run] (tests). Returns events handled.
int32_t gpx_app_pump(double seconds);
int32_t gpx_is_main_thread(void);
void gpx_dispatch_main(void* ctx);
void gpx_dispatch_after(double seconds, void* ctx);

// menus: begin, then (menu, items...)*, end. key = key equivalent character(s) (lowercase), keymods = GPX_MOD_*.
enum {
    GPX_OS_NONE = 0, GPX_OS_QUIT, GPX_OS_HIDE, GPX_OS_HIDE_OTHERS, GPX_OS_SHOW_ALL, GPX_OS_ABOUT, GPX_OS_MINIMIZE,
    GPX_OS_ZOOM, GPX_OS_CLOSE, GPX_OS_UNDO, GPX_OS_REDO, GPX_OS_CUT, GPX_OS_COPY, GPX_OS_PASTE, GPX_OS_SELECT_ALL,
    GPX_OS_SERVICES, GPX_OS_FULLSCREEN
};
void gpx_menu_begin(void);
void gpx_menu_add_menu(const uint16_t* title, int32_t len);
void gpx_menu_add_item(const uint16_t* title, int32_t len, const uint16_t* key, int32_t key_len, uint32_t keymods,
                       int32_t tag, int32_t os_action);
void gpx_menu_add_separator(void);
void gpx_menu_end(void);
// GPX_NO_ACTIVATE=1 + GPX_BACKGROUND=0: windows are shown with orderFrontRegardless (on screen, app not activated, no focus change).
void gpx_app_set_front_regardless(int32_t on);
int32_t gpx_app_focus_state(uint16_t* out, int32_t cap);   // lane M: "app_active=;key=;main=;front_is_self=;policy=;activations=;dropped_requests=" (diagnostic)
void gpx_app_set_no_activate(int32_t on);                  // lane M: GPX_NO_ACTIVATE / Background: check in before the first window
int32_t gpx_app_activation_requests_dropped(void);         // lane M: implicit activation requests dropped in no-activation mode
int32_t gpx_app_activation_count(void);
// lane M: sends a native tab action (GPX_TAB_*) to the window through [NSApp sendAction:to:from:], the call a Window menu item makes
// once AppKit has picked its target. 1 = sent.
int32_t gpx_window_send_tab_action(void* window, int32_t action);                    // lane M: NSApplicationDidBecomeActiveNotification count since gpx_app_init
void gpx_menu_begin_dock(void);   // then gpx_menu_add_item/separator, gpx_menu_end → Dock menu (applicationDockMenu:)
int32_t gpx_menu_describe(int32_t dock, uint16_t* out, int32_t cap);   // after validation; one line per item
int32_t gpx_menu_perform(const uint16_t* path, int32_t len);           // "Menu/Item" or "dock:Item": 1 ok, -1 disabled, -2 not found

// clipboard (plain text). name: NULL/0 = general pasteboard, else a private named pasteboard (released by gpx_clipboard_release)
void gpx_clipboard_use_named(const uint16_t* name, int32_t len);
int32_t gpx_clipboard_read(uint16_t** text, int32_t* len);   // 0 = no text; *text malloc'd → gpx_free
void gpx_clipboard_write(const uint16_t* text, int32_t len);
void gpx_clipboard_release(void);
// pasteboards as items (lane M2, SS6; upstream gpui_macos pasteboard.rs). which: GPX_PB_CLIPBOARD = the pasteboard gpx_clipboard_* use
// (general, or the private named one); GPX_PB_FIND = the system Find pasteboard, or a private named one set with
// gpx_find_pasteboard_use_named (tests never touch the system one). Data is raw bytes per pasteboard type (UTI).
#define GPX_PB_CLIPBOARD 0
#define GPX_PB_FIND 1
void gpx_find_pasteboard_use_named(const uint16_t* name, int32_t len);   // NULL/0 = the system Find pasteboard
int32_t gpx_pasteboard_is_private(int32_t which);                         // 1 = a private named pasteboard is in use
int64_t gpx_pasteboard_change_count(int32_t which);
int32_t gpx_pasteboard_types(int32_t which, uint16_t** joined, int32_t* len);   // '\n'-separated types; malloc'd → gpx_free; 0 = none
int32_t gpx_pasteboard_data(int32_t which, const uint16_t* type, int32_t type_len, uint8_t** data, int32_t* len);   // 0 = type absent
int32_t gpx_pasteboard_paths(int32_t which, uint16_t** joined, int32_t* len);   // file paths ('\0'-separated); 0 = none
void gpx_pasteboard_clear(int32_t which);
int32_t gpx_pasteboard_set_data(int32_t which, const uint16_t* type, int32_t type_len, const uint8_t* data, int32_t len);   // adds a type
int32_t gpx_pasteboard_write_paths(int32_t which, const uint16_t* joined, int32_t len);   // tests: a Finder-style file copy ('\0'-separated)

// power and thermal state (lane M2; upstream gpui_apple process_info.rs). Changes arrive as app_event GPX_APP_EVENT_THERMAL / _POWER on
// the main queue (deferred: the notification may be posted on any thread).
#define GPX_APP_EVENT_THERMAL 4
#define GPX_APP_EVENT_POWER 5
int32_t gpx_thermal_state(void);        // NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical
int32_t gpx_low_power_mode(void);       // NSProcessInfo.lowPowerModeEnabled
// tests: move the observers to a private NSNotificationCenter (1) or back to the default center (0); post on the private center
// (which: GPX_APP_EVENT_THERMAL/_POWER; returns 0 unless the private center is in use); count notifications seen.
int32_t gpx_process_info_use_private_center(int32_t on);
int32_t gpx_process_info_post(int32_t which);
int32_t gpx_process_info_notifications(int32_t which);
int32_t gpx_text_resolve_ex(void* ts, const uint16_t* family, int32_t len, float weight, int32_t italic,
                            const uint16_t* features, int32_t flen, const uint16_t* fallbacks, int32_t fblen);   // style #12
void gpx_cursor_set(int32_t style);                           // Gpx.CursorStyle order

// ---------------------------------------------------------------- GPU (Metal) context, atlas, frames
enum { GPX_PRIM_SHADOW = 0, GPX_PRIM_QUAD = 1, GPX_PRIM_UNDERLINE = 2, GPX_PRIM_MONO = 3, GPX_PRIM_POLY = 4, GPX_PRIM_SURFACE = 5, GPX_PRIM_PATH = 6, GPX_PRIM_INSET_SHADOW = 7 };

typedef struct { int32_t kind, start, count; uint32_t tex_index, tex_kind; } GpxBatch;

// Primitive arrays are the C# Gpx.Shadow/Quad/Underline/MonochromeSprite/PolychromeSprite structs as-is.
typedef struct {
    int32_t width, height;    // device px
    float clear[4];           // straight alpha
    const void* shadows;   int32_t shadow_count;
    const void* quads;     int32_t quad_count;
    const void* underlines; int32_t underline_count;
    const void* monos;     int32_t mono_count;
    const void* polys;     int32_t poly_count;
    const GpxBatch* batches; int32_t batch_count;
    const void* surfaces;  int32_t surface_count;   // Gpx.SurfaceSprite (80 bytes)
    void* surface_host;                              // gpx_surface_host_create; NULL = surfaces are not drawn (counted)
    const void* paths;     int32_t path_count;       // Gpx.PathPrimitive (96 bytes), PARITY 2.13
    const void* path_vertices; int32_t path_vertex_count;   // Gpx.PathVertex (16 bytes: xy, st), triangles
    const void* inset_shadows; int32_t inset_shadow_count;  // Gpx.InsetShadow (104 bytes), style #7
} GpxFrame;

// App surfaces (DX13): a host keeps the latest upload per surface id (MTLTexture when a GPU is present + a CPU copy for CoreGraphics).
void* gpx_surface_host_create(void* gpu);   // gpu may be NULL (CoreGraphics only)
void gpx_surface_host_destroy(void* host);
void gpx_surface_upload(void* host, uint64_t id, uint64_t generation, int32_t w, int32_t h, const uint8_t* rgba_straight);
void gpx_surface_destroy(void* host, uint64_t id);
int32_t gpx_surface_count(void* host);
// DX13 phase 2 (A2): GPU producers. A native target is a renderer-owned MTLTexture (RGBA8Unorm, private, render target + shader
// read/write; premultiplied content) for one surface id. Producers render into it on the renderer's MTLCommandQueue (handles), then
// call present (any thread): from then on the surface samples the target (newest generation wins across uploads and presents).
// create replaces (invalidates) an earlier target for the id; gpx_surface_destroy / host destroy invalidate it. The returned handle is
// retained: release it with gpx_surface_native_release. present returns 0 when invalid or the generation is not newer.
void* gpx_surface_native_create(void* host, uint64_t id, int32_t w, int32_t h);   // NULL without a GPU or for size 0
int32_t gpx_surface_native_present(void* target, uint64_t generation);
int32_t gpx_surface_native_valid(void* target);
void gpx_surface_native_invalidate(void* target);
void gpx_surface_native_release(void* target);
void gpx_surface_native_handles(void* target, void** device, void** queue, void** texture);   // id<MTLDevice>, id<MTLCommandQueue>, id<MTLTexture>
int32_t gpx_surface_native_debug_clear(void* target, float r, float g, float b, float a, int32_t wait);   // test producer

typedef struct {
    double gpu_start, gpu_end;       // seconds (CFTimeInterval, host time) of the last completed command buffer
    double cpu_encode_ms;            // CPU time to encode the last frame
    uint64_t frames_presented;       // completed frames
    uint64_t frames_requested;       // display-link callbacks delivered
    int32_t drawable_w, drawable_h;
} GpxFrameStats;

void* gpx_gpu_create(void);                  // NULL if Metal is unavailable
void gpx_gpu_destroy(void* gpu);
int32_t gpx_gpu_device_name(void* gpu, uint16_t* buf, int32_t cap);
// atlas textures: kind 0 = R8 (monochrome), 1 = BGRA8 premultiplied (polychrome). Returns index within kind.
int32_t gpx_gpu_atlas_add_texture(void* gpu, int32_t kind, int32_t index, int32_t w, int32_t h);
void gpx_gpu_atlas_remove_texture(void* gpu, int32_t kind, int32_t index);
void gpx_gpu_atlas_upload(void* gpu, int32_t kind, int32_t index, int32_t x, int32_t y, int32_t w, int32_t h,
                          const uint8_t* pixels, int32_t bytes_per_row);
int32_t gpx_gpu_atlas_texture_count(void* gpu, int32_t kind);
// Offscreen: render into a new texture and read back straight-alpha RGBA8 (width*height*4). Returns 1 on success.
int32_t gpx_gpu_render_offscreen(void* gpu, const GpxFrame* frame, uint8_t* out_rgba, GpxFrameStats* stats);
// CoreGraphics CPU fallback replaying the same frame (atlas pixels are read from the gpu's atlas textures).
int32_t gpx_cg_render(void* gpu, const GpxFrame* frame, uint8_t* out_rgba);

// Images (PARITY 2.13): ImageIO decode (PNG, JPEG, GIF/APNG frames, HEIC, TIFF, BMP, WebP…), straight-alpha RGBA8 out.
void* gpx_image_open(const uint8_t* data, int32_t len, int32_t* frames);     // NULL = not an image
int32_t gpx_image_frame_info(void* src, int32_t index, int32_t* w, int32_t* h, double* delay_seconds);
int32_t gpx_image_frame_pixels(void* src, int32_t index, uint8_t* rgba, int32_t w, int32_t h);
void gpx_image_close(void* src);
int32_t gpx_svg_rasterize(const uint8_t* data, int32_t len, int32_t w, int32_t h, uint8_t* rgba);   // NSImage (SVG via _NSSVGImageRep)
// SVG through an affine transform (A2, PARITY 2.13 SVG transformations): m = {M11, M12, M21, M22, Dx, Dy} maps the unit box (u, v),
// v down, that gpx_svg_rasterize fills, to output pixels (x, y), y down: x = M11 u + M12 v + Dx, y = M21 u + M22 v + Dy.
// The vectors are drawn through that transform (no resampling). Output w x h straight RGBA.
int32_t gpx_svg_rasterize_transformed(const uint8_t* data, int32_t len, int32_t w, int32_t h, const float* m, uint8_t* rgba);
int32_t gpx_image_encode(const uint16_t* path, int32_t len, int32_t format, const uint8_t* rgba, int32_t count, int32_t w, int32_t h,
                         double delay);   // tests: 0 PNG, 1 JPEG, 2 GIF (count frames)
// Writes straight-alpha RGBA8 as a PNG via ImageIO (diagnostics/tests). Returns 1 on success.
int32_t gpx_write_png(const uint16_t* path, int32_t len, const uint8_t* rgba, int32_t w, int32_t h);

// ---------------------------------------------------------------- windows
typedef struct {
    float x, y, w, h; int32_t has_bounds;     // logical px, top-left origin of the main screen's visible frame
    float min_w, min_h;
    int32_t focus, show, resizable, movable, kind;   // kind 0 normal, 1 popup
    float bg[4];
    int32_t renderer;                          // 0 metal, 1 coregraphics, 2 external (another renderer drives the CAMetalLayer)
    int32_t background;                        // 1 = don't activate/key, order back (tests/smoke)
    int32_t appearance;                        // 0 opaque, 1 transparent, 2 blurred (PARITY 3.2)
    int32_t titlebar_transparent;              // 1 = full-size content under a transparent titlebar, title hidden
    int32_t has_traffic;                       // 1 = place the window buttons at (traffic_x, traffic_y), window px from top-left
    float traffic_x, traffic_y;
    int32_t use_p3;                            // M2: 1 = CAMetalLayer colorspace Display P3 (GPUI use_display_p3)
    int32_t app_owns_titlebar_drag;            // M5: 1 = the view reports itself as app-owned titlebar content (GPUI app_owns_titlebar_drag)
    void* sheet_parent;                        // M5: Dialog kind: this window (a gpx window) stands in for NSApp.mainWindow; NULL = NSApp.mainWindow
} GpxWindowOptions;

typedef struct {
    float width, height, scale;
    float mouse_x, mouse_y;
    uint32_t modifiers;
    int32_t active, visible;
} GpxWindowInfo;

void* gpx_window_create(void* gpu, void* ctx, const GpxWindowOptions* options, const uint16_t* title, int32_t len);
void gpx_window_destroy(void* window);
// The view's CAMetalLayer* (renderer 0 or 2), NULL for the CoreGraphics lane. Borrowed; valid until gpx_window_destroy.
void* gpx_window_metal_layer(void* window);
// Switches an external-mode window (renderer 2) back to the built-in Metal lane (e.g. the external renderer failed to start).
int32_t gpx_window_use_builtin_metal(void* window);        // closes (without callbacks) and releases every native object
void gpx_window_info(void* window, GpxWindowInfo* out);

// Window geometry/state (PARITY 2.1). Rects are logical px, top-left origin of the primary display, y down.
typedef struct GpxWindowState {
    GpxRect content;        // content area in screen coordinates
    GpxRect frame;          // whole window incl. titlebar
    uint32_t display_id;    // CGDirectDisplayID of the screen the window is mostly on (0 if none)
    int32_t fullscreen, minimized, zoomed, visible, can_fullscreen;
} GpxWindowState;
void gpx_window_state(void* window, GpxWindowState* out);
int32_t gpx_window_restore_content(void* window, GpxRect* out);   // A2: pre-zoom/fullscreen content rect; 0 = use the current content rect
void gpx_system_bell(void);                                       // NSBeep (IPlatformWindow.PlaySystemBell)
// window.prompt (PARITY 3.3.4, A2): NSAlert sheet. level 0 info, 1 warning, 2 critical. labels: all labels back to back, lens[i] UTF-16
// units each; kinds[i]: 0 ok, 1 cancel (gets Escape), 2 other. Returns a retained NSAlert.
void* gpx_alert_create(int32_t level, const uint16_t* msg, int32_t mlen, const uint16_t* detail, int32_t dlen,
                       const uint16_t* labels, const int32_t* lens, const int32_t* kinds, int32_t count);
int32_t gpx_alert_describe(void* alert, uint16_t* out, int32_t cap);   // "style=…;message=…;detail=…;buttons=A#0|B#1(esc);focus=…;sheet=1;parent=1"
int32_t gpx_alert_begin(void* window, void* alert, void* ctx);   // sheet on window; later alert_done(ctx, index or -1); 0 = not shown
int32_t gpx_alert_click(void* alert, int32_t index);   // test hook: performClick on button index while the sheet is up; 0 = not shown
int32_t gpx_alert_key(void* alert, uint16_t ch);       // test hook: key equivalent (27 = Escape) via performKeyEquivalent:; 1 = handled
void gpx_alert_abort(void* alert);                     // ends the sheet with alert_done(ctx, -1) (window closing, prompt replaced)
void gpx_alert_release(void* alert);
void gpx_window_toggle_fullscreen(void* window);
// Lane M5 (A6 toggle_simple_fullscreen). Rects in AppKit screen coordinates (bottom-left origin of the primary display).
typedef struct { double x, y, w, h; } GpxNSRect;
// The window's style mask, frame and its screen's frame. 0 = closed or not on a screen (nothing written).
int32_t gpx_window_style_frame(void* window, uint64_t* style_mask, GpxNSRect* frame, GpxNSRect* screen_frame);
// setStyleMask, then setFrame:display:YES, then brings the window back as upstream does (makeKeyAndOrderFront; in the no-activation
// modes: background windows stay where they are, GPX_NO_ACTIVATE windows orderFrontRegardless) and makes the view first responder.
void gpx_window_apply_style_frame(void* window, uint64_t style_mask, const GpxNSRect* frame);
uint64_t gpx_app_presentation_options(void);              // NSApp.presentationOptions
void gpx_app_set_presentation_options(uint64_t options);  // NSApp.presentationOptions = options
void gpx_window_set_content_origin(void* window, float x, float y);   // screen coords, top-left

// Displays (PARITY 2.1 / 3.3). Same coordinate space as GpxWindowState.
typedef struct GpxDisplay {
    uint32_t id;
    int32_t is_primary;
    GpxRect bounds, visible_bounds;   // visible = minus menu bar and Dock
    float scale, refresh_hz;
} GpxDisplay;
int32_t gpx_displays(GpxDisplay* out, int32_t max);
void gpx_window_set_title(void* window, const uint16_t* title, int32_t len);
void gpx_window_activate(void* window);
void gpx_window_minimize(void* window);
void gpx_window_zoom(void* window);
void gpx_window_set_minimizable(void* window, int32_t on);                                    // PARITY 2.1.6 (A2)
void gpx_window_set_tabbing_identifier(void* window, const uint16_t* id, int32_t len);       // + tabbingMode = preferred
void gpx_window_resize(void* window, float w, float h);
void gpx_window_close(void* window);
void gpx_window_request_frame(void* window);
// 0: rejected; 1: presented; 2: recorded for deferred presentation/capture.
int32_t gpx_window_draw(void* window, const GpxFrame* frame);
void gpx_window_set_ime_enabled(void* window, int32_t enabled);
void gpx_window_frame_stats(void* window, GpxFrameStats* out);
// Readback of presented frames: enable makes every following frame blit its drawable into a CPU-visible buffer.
void gpx_window_set_capture(void* window, int32_t enabled);
// Re-presents the last frame (same instance data) with capture on, waits, and copies it out (RGBA8 straight).
// Returns 1 on success; w/h receive the size. Call with out_rgba NULL to query the size.
int32_t gpx_window_capture(void* window, uint8_t* out_rgba, int32_t cap_bytes, int32_t* w, int32_t* h);

// Diagnostics: synthetic events go through the real AppKit path ([NSWindow sendEvent:] → NSView → interpretKeyEvents).
void gpx_window_post_key(void* window, int32_t down, uint16_t key_code, uint32_t mods, int32_t is_repeat,
                         const uint16_t* chars, int32_t chars_len, const uint16_t* unmod, int32_t unmod_len);
void gpx_window_post_mouse(void* window, int32_t type, int32_t button, float x, float y, uint32_t mods, int32_t click_count);
void gpx_window_post_scroll(void* window, float x, float y, float dx, float dy, int32_t precise, int32_t phase, uint32_t mods);
// NSTextInputClient entry points as an input method would call them.
void gpx_window_ime_insert_text(void* window, const uint16_t* text, int32_t len, int32_t has_range, GpxRange range);
void gpx_window_ime_set_marked_text(void* window, const uint16_t* text, int32_t len, GpxRange selected, int32_t has_range, GpxRange range);
void gpx_window_ime_unmark(void* window);
int32_t gpx_window_ime_first_rect(void* window, GpxRange range, GpxRect* out_screen);

// ---------------------------------------------------------------- CoreText text system
typedef struct {
    float units_per_em, ascent, descent, line_gap, underline_position, underline_thickness, cap_height, x_height;
} GpxFontMetrics;
typedef struct { int32_t length; int32_t font; } GpxFontRun;
typedef struct { int32_t font; uint32_t glyph; float size; float scale; int32_t subpixel_x, subpixel_y; int32_t emoji; } GpxGlyphParams;
typedef struct { uint32_t glyph; float x, y; int32_t index; int32_t is_emoji; } GpxLineGlyph;
typedef struct { int32_t font; int32_t glyph_start; int32_t glyph_count; } GpxLineRun;
typedef struct {
    float width, ascent, descent;
    int32_t run_count, glyph_count;
    GpxLineRun* runs; GpxLineGlyph* glyphs;
} GpxLine;

void* gpx_text_create(void);
void gpx_text_destroy(void* ts);
int32_t gpx_text_add_font(void* ts, const uint8_t* data, int32_t len);        // faces added
int32_t gpx_text_font_family_names(void* ts, uint16_t** out, int32_t* len);  // '\n'-separated, malloc'd → gpx_free
int32_t gpx_text_resolve(void* ts, const uint16_t* family, int32_t len, float weight, int32_t italic);
int32_t gpx_text_font_name(void* ts, int32_t font, uint16_t* buf, int32_t cap); // PostScript name
void gpx_text_metrics(void* ts, int32_t font, GpxFontMetrics* out);
float gpx_text_advance(void* ts, int32_t font, uint32_t glyph, float size);
int32_t gpx_text_glyph_for_char(void* ts, int32_t font, uint32_t code_point, uint32_t* out_glyph);
int32_t gpx_text_font_is_color(void* ts, int32_t font);
void gpx_text_raster_bounds(void* ts, const GpxGlyphParams* p, GpxIntRect* out);
int32_t gpx_text_rasterize(void* ts, const GpxGlyphParams* p, GpxIntRect bounds, uint8_t* out, int32_t out_len);
GpxLine* gpx_text_layout_line(void* ts, const uint16_t* text, int32_t len, float size, const GpxFontRun* runs, int32_t run_count);
void gpx_text_line_free(GpxLine* line);

// ---------------------------------------------------------------- diagnostics
typedef struct {
    // live native objects
    int64_t windows_live, views_live, metal_layers_live, gpu_contexts_live, text_systems_live, atlas_textures_live, fonts_cached;
    int64_t windows_created, windows_destroyed;
    // incremented inside the NSView/NSTextInputClient handlers (proves events travelled through AppKit)
    int64_t key_down, key_up, flags_changed, mouse_down, mouse_up, mouse_moved, mouse_dragged, mouse_exited, scroll_wheel;
    int64_t perform_key_equivalent, interpret_key_events, insert_text, set_marked_text, unmark_text;
    int64_t synthetic_posted, frames_presented, display_link_callbacks;
    int64_t surfaces_live, surface_uploads, surface_sprites_drawn, surface_sprites_skipped;   // DX13
    int64_t native_targets_created, native_presents;                                           // DX13 phase 2 (A2)
} GpxDebugCounters;
void gpx_debug_counters(GpxDebugCounters* out);

typedef struct {
    int32_t abi_version, has_metal, shaders_from_source, gpu_family_apple, gpu_family_mac;
    int32_t os_major, os_minor, os_patch;
    uint64_t recommended_max_working_set, metal_device_registry_id;
    int32_t low_power, unified_memory;
    int32_t display_count;
    float display_scale[8], display_refresh_hz[8], display_w[8], display_h[8];
    int32_t device_name_len;
    uint16_t device_name[128];
} GpxSystemInfo;
void gpx_system_info(void* gpu, GpxSystemInfo* out);

// Per-frame timings (ring of 256 per window). Returns entries completed since the last drain, oldest first.
typedef struct { uint64_t n; double cpu_ms; double gpu_ms; uint64_t commit_ns; uint64_t presented_ns; int32_t capture; int32_t pad; } GpxFrameTiming;
int32_t gpx_window_drain_timings(void* window, GpxFrameTiming* out, int32_t cap);

#ifdef __cplusplus
}
#endif

// ---------------------------------------------------------------- accessibility (PARITY 3.4)
// One node per element of the core's accessibility tree, parents before children. Strings live in one UTF-16 buffer:
// str_off/str_len index it (len -1 = none): 0 node id (stable across updates), 1 AX role, 2 AX subrole, 3 label, 4 help,
// 5 string value, 6 identifier, 7 placeholder. Bounds: window logical px, top-left origin.
// 8 key shortcuts as shown to users ("⇧⌘P"; AXKeyShortcutsValue), 9 menu command character ("P"; AXMenuItemCmdChar, single
// stroke only). Integers after the strings: -1 = not set (A2, K2-a11y-export-for-A: level, set position, grid counts/indices).
#define GPX_AX_STR_COUNT 10
typedef struct {
    int32_t parent, flags;
    int32_t secure_len;           // GPX_AX_SECURE: length of the hidden value in characters (graphemes); the value itself is never sent
    int32_t pad1;
    float x, y, w, h;
    double value, min, max;       // value used when GPX_AX_NUMERIC; min/max with GPX_AX_HAS_MIN/MAX
    int32_t str_off[GPX_AX_STR_COUNT], str_len[GPX_AX_STR_COUNT];
    int32_t level;                // 1-based tree/heading level → AXDisclosureLevel (0-based)
    int32_t pos_in_set, set_size; // 1-based position and set size → AXARIAPosInSet / AXARIASetSize (+ AXIndex on rows)
    int32_t row_index, col_index; // 0-based → AXIndex (rows), AXRowIndexRange / AXColumnIndexRange (cells), AXARIARowIndex/ColumnIndex (1-based)
    int32_t row_count, col_count; // → AXRowCount / AXColumnCount (+ AXARIARowCount / AXARIAColumnCount) on tables
    int32_t cmd_mods;             // AXMenuItemCmdModifiers (0 = ⌘ only; 1 shift, 2 option, 4 control, 8 no ⌘); -1 = none
} GpxAxNode;
#define GPX_AX_DISABLED     (1 << 0)
#define GPX_AX_HAS_SELECTED (1 << 1)
#define GPX_AX_SELECTED     (1 << 2)
#define GPX_AX_HAS_EXPANDED (1 << 3)
#define GPX_AX_EXPANDED     (1 << 4)
#define GPX_AX_NUMERIC      (1 << 5)
#define GPX_AX_HAS_MIN      (1 << 6)
#define GPX_AX_HAS_MAX      (1 << 7)
#define GPX_AX_SECURE       (1 << 8)   // M3: secure (password) field → AXSecureTextField; AXValue = secure_len bullets, never the text
#define GPX_AX_ACT_PRESS     (1 << 16)
#define GPX_AX_ACT_FOCUS     (1 << 17)
#define GPX_AX_ACT_INCREMENT (1 << 18)
#define GPX_AX_ACT_DECREMENT (1 << 19)
#define GPX_AX_ACT_EXPAND    (1 << 20)   // AXDisclosing / AXExpanded set to true
#define GPX_AX_ACT_COLLAPSE  (1 << 21)   // AXDisclosing / AXExpanded set to false
#define GPX_AX_ACT_SHOWMENU  (1 << 22)   // AXShowMenu (accessibilityPerformShowMenu)
// actions passed to ax_action (same order as Gpx AccessibilityAction)
#define GPX_AX_PRESS 0
#define GPX_AX_FOCUS 1
#define GPX_AX_INCREMENT 2
#define GPX_AX_DECREMENT 3
#define GPX_AX_EXPAND 5
#define GPX_AX_COLLAPSE 6
#define GPX_AX_SHOWMENU 7
void gpx_window_ax_update(void* win, const GpxAxNode* nodes, int32_t count, const uint16_t* strings, int32_t focused);
// In-process inspection through the NSAccessibility protocol (tests; no TCC): text dump of the view's subtree,
// perform an action on the element with this label (1 handled, 0 refused, -1 action not allowed, -2 no such element),
// hit test at a view point (writes the hit element's label, "<view>" for the view), element identity, notification counts.
int32_t gpx_window_ax_dump(void* win, uint16_t* out, int32_t cap);
int32_t gpx_window_ax_perform(void* win, const uint16_t* label, int32_t len, int32_t action);
int32_t gpx_window_ax_hit(void* win, float x, float y, uint16_t* out, int32_t cap);
uint64_t gpx_window_ax_element(void* win, const uint16_t* label, int32_t len);
void gpx_window_ax_stats(void* win, int32_t* out5);   // updates, layout, focus, value, destroyed notifications
int32_t gpx_cursor_describe(int32_t style, char* out, int32_t cap);   // "<mapping name>|is-arrow|not-arrow" (tests)
void gpx_window_show_character_palette(void* win);
// File drop + trackpad gestures (PARITY 2.9). The content view is an NSDraggingDestination for file URLs.
int32_t gpx_window_drag_paths(void* window, uint16_t* out, int32_t cap);
void gpx_window_set_origin(void* window, float x, float y);   // screen top-left coords, y down; triggers win_moved   // paths of the current drag, NUL-separated; returns UTF-16 length
// Tests: run the same handlers AppKit would call. File drop: phase GPX_DROP_*; for ENTERED the paths (NUL-separated) are written as
// file URLs to the named (private) pasteboard and read back through the drag pasteboard reader. Gesture: kind GPX_EV_PRESSURE
// (value = pressure, arg = stage) or GPX_EV_MAGNIFY (value = magnification, arg = NSEventPhase bits). Return the handled flag.
int32_t gpx_window_simulate_file_drop(void* window, int32_t phase, float x, float y, const uint16_t* paths, int32_t len,
                                      const uint16_t* pasteboard, int32_t pasteboard_len);
int32_t gpx_window_simulate_gesture(void* window, int32_t kind, float x, float y, float value, int32_t arg, uint32_t mods);
// window chrome (PARITY 3.2)
void gpx_window_set_background_appearance(void* win, int32_t appearance);   // 0 opaque, 1 transparent, 2 blurred
int32_t gpx_window_start_move(void* win);            // performWindowDragWithEvent: with the current mouse-down; 0 = no button down
void gpx_window_set_edited(void* win, int32_t edited);
int32_t gpx_window_chrome(void* win, uint16_t* out, int32_t cap);
// M2 window chrome (lead). Strings are UTF-16; getters return the length (copied when it fits cap).
int32_t gpx_window_get_title(void* window, uint16_t* out, int32_t cap);
void gpx_window_set_document_path(void* window, const uint16_t* path, int32_t len);   // len 0 = none
int32_t gpx_window_get_document_path(void* window, uint16_t* out, int32_t cap);
int32_t gpx_titlebar_double_click_action(uint16_t* out, int32_t cap);   // NSGlobalDomain AppleActionOnDoubleClick, read-only; "" = unset
void gpx_window_set_traffic_light_position(void* window, float x, float y);
void gpx_window_set_native_titlebar_visible(void* window, int32_t visible);
int32_t gpx_window_titlebar_container_hidden(void* window);   // 1 hidden, 0 shown, -1 no titlebar container
int32_t gpx_window_tabbed_windows(void* window, void** ctx_out, int32_t cap);   // -1 = not tabbed; else count (ctx of Gpx windows)
int32_t gpx_window_tab_bar_visible(void* window);
void gpx_window_merge_all_windows(void* window);        // async (main queue)
void gpx_window_move_tab_to_new_window(void* window);   // async (main queue)
void gpx_window_toggle_tab_overview(void* window);
void gpx_window_request_attention(void* window);        // informational Dock bounce when the window is not key
int32_t gpx_window_visibility(void* window);            // 1 = occlusion state visible
int32_t gpx_window_native_state(void* window, uint8_t* out, int32_t cap);   // -1 = none (fullscreen / failed)
int32_t gpx_window_restore_native_state(void* window, const uint8_t* data, int32_t len);   // 1 = restored   // "key=value;..." description of the AppKit state (tests)
// occlusion: out3 = {occlusion change events, forced redraws on becoming visible, visible now}
void gpx_window_occlusion_stats(void* win, int32_t* out3);
void gpx_window_post_occlusion_change(void* win);   // test helper

#endif
