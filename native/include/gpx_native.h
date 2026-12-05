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

#define GPX_ABI_VERSION 1

typedef struct { float x, y, w, h; } GpxRect;
typedef struct { int32_t x, y, w, h; } GpxIntRect;
typedef struct { int32_t start, end; } GpxRange;

// ---------------------------------------------------------------- events
enum {
    GPX_EV_KEY_DOWN = 1, GPX_EV_KEY_UP = 2, GPX_EV_FLAGS_CHANGED = 3,
    GPX_EV_MOUSE_DOWN = 4, GPX_EV_MOUSE_UP = 5, GPX_EV_MOUSE_MOVE = 6, GPX_EV_MOUSE_EXIT = 7, GPX_EV_SCROLL = 8
};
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
} GpxCallbacks;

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

// clipboard (plain text). name: NULL/0 = general pasteboard, else a private named pasteboard (released by gpx_clipboard_release)
void gpx_clipboard_use_named(const uint16_t* name, int32_t len);
int32_t gpx_clipboard_read(uint16_t** text, int32_t* len);   // 0 = no text; *text malloc'd → gpx_free
void gpx_clipboard_write(const uint16_t* text, int32_t len);
void gpx_clipboard_release(void);
void gpx_cursor_set(int32_t style);                           // Gpx.CursorStyle order

// ---------------------------------------------------------------- GPU (Metal) context, atlas, frames
enum { GPX_PRIM_SHADOW = 0, GPX_PRIM_QUAD = 1, GPX_PRIM_UNDERLINE = 2, GPX_PRIM_MONO = 3, GPX_PRIM_POLY = 4, GPX_PRIM_SURFACE = 5 };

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
} GpxFrame;

// App surfaces (DX13): a host keeps the latest upload per surface id (MTLTexture when a GPU is present + a CPU copy for CoreGraphics).
void* gpx_surface_host_create(void* gpu);   // gpu may be NULL (CoreGraphics only)
void gpx_surface_host_destroy(void* host);
void gpx_surface_upload(void* host, uint64_t id, uint64_t generation, int32_t w, int32_t h, const uint8_t* rgba_straight);
void gpx_surface_destroy(void* host, uint64_t id);
int32_t gpx_surface_count(void* host);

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
int32_t gpx_gpu_atlas_add_texture(void* gpu, int32_t kind, int32_t w, int32_t h);
void gpx_gpu_atlas_upload(void* gpu, int32_t kind, int32_t index, int32_t x, int32_t y, int32_t w, int32_t h,
                          const uint8_t* pixels, int32_t bytes_per_row);
int32_t gpx_gpu_atlas_texture_count(void* gpu, int32_t kind);
// Offscreen: render into a new texture and read back straight-alpha RGBA8 (width*height*4). Returns 1 on success.
int32_t gpx_gpu_render_offscreen(void* gpu, const GpxFrame* frame, uint8_t* out_rgba, GpxFrameStats* stats);
// CoreGraphics CPU fallback replaying the same frame (atlas pixels are read from the gpu's atlas textures).
int32_t gpx_cg_render(void* gpu, const GpxFrame* frame, uint8_t* out_rgba);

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
void gpx_window_toggle_fullscreen(void* window);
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
void gpx_window_resize(void* window, float w, float h);
void gpx_window_close(void* window);
void gpx_window_request_frame(void* window);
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
#endif
