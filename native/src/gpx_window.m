// NSWindow + layer-backed NSView (CAMetalLayer or CG layer), display-link frame requests, input events,
// NSTextInputClient bridge, synthetic event injection and frame capture (agent A).
// Behavior mirrors gpui_macos/src/window.rs (key order: keystroke dispatch first, then the input method; live-resize
// synchronous redraw; display link paused when idle); implementation is original.
#import "gpx_ax.h"
#import "gpx_internal.h"
#import <AppKit/AppKit.h>
#include <mach/mach_time.h>
#include <os/lock.h>

#define GPX_TIMING_RING 256

@class GpxView;

@interface GpxWindowObj : NSObject <NSWindowDelegate> {
@public
    void* ctx;
    BOOL ready, closed, imeEnabled, captureEnabled, inKeyDown, firstMouseNext;
    int32_t renderer;
    NSWindow* window;
    GpxView* view;
    CAMetalLayer* metalLayer;
    CALayer* cgLayer;
    id displayLink;
    GpxGpu* gpu;
    id<MTLBuffer> buffers[GPX_FRAMES_IN_FLIGHT];
    int slot, lastSlot;
    dispatch_semaphore_t inflight;
    NSMutableData* lastBatches;
    GpxSurfaceHost* lastSurfaces;   // surface textures of the last frame (capture re-encodes it)
    GpxAxTree* ax;                  // accessibility elements (created when an assistive client first asks)
    int32_t occlusionEvents, occlusionRedraws;
    int32_t appearance, hasTraffic; NSPoint trafficPos;   // window chrome (PARITY 3.2)
    NSColor* bgColor;
    NSVisualEffectView* effect;
    NSEvent* lastMouseDown;                                // for start_window_move
    NSArray<NSString*>* dragPaths;                         // file paths of the OS drag over the view (Entered..Submit/Exited)
    GpxFrameLayout lastLayout;
    float lastClear[4];
    BOOL hasLastFrame;
    uint8_t* cgPixels; size_t cgPixelsSize; int32_t cgW, cgH;
    GpxFrameStats stats;
    NSEvent* lastUnhandledKeyEquivalent;
    NSEvent* syntheticKey; NSString* syntheticUnmod;
    uint32_t modifiers;
    NSRect restoreContent; BOOL hasRestore;                // content rect before zoom / fullscreen (A2, IPlatformWindow.RestoreBounds)
    int32_t kind, lastVisible, background; BOOL titlebarHidden; NSString* docPath;   // M2 window chrome (lead)
    BOOL appOwnsTitlebarDrag;                              // M5: GPUI app_owns_titlebar_drag
    int32_t pressedButton;
    BOOL hadMetalLayer;
    os_unfair_lock timingLock;
    GpxFrameTiming timings[GPX_TIMING_RING];
    uint64_t timingWritten, timingRead;   // monotonically increasing slot counters
    uint64_t intervalNs;
}
- (void)sizeChanged;
- (void)onDisplayLink:(id)link;
@end

static uint32_t gpx_mods(NSEventModifierFlags f) {
    uint32_t m = 0;
    if (f & NSEventModifierFlagControl) m |= GPX_MOD_CTRL;
    if (f & NSEventModifierFlagOption) m |= GPX_MOD_ALT;
    if (f & NSEventModifierFlagShift) m |= GPX_MOD_SHIFT;
    if (f & NSEventModifierFlagCommand) m |= GPX_MOD_CMD;
    if (f & NSEventModifierFlagFunction) m |= GPX_MOD_FN;
    if (f & NSEventModifierFlagCapsLock) m |= GPX_MOD_CAPS;
    return m;
}
static NSEventModifierFlags ns_mods(uint32_t m) {
    NSEventModifierFlags f = 0;
    if (m & GPX_MOD_CTRL) f |= NSEventModifierFlagControl;
    if (m & GPX_MOD_ALT) f |= NSEventModifierFlagOption;
    if (m & GPX_MOD_SHIFT) f |= NSEventModifierFlagShift;
    if (m & GPX_MOD_CMD) f |= NSEventModifierFlagCommand;
    if (m & GPX_MOD_FN) f |= NSEventModifierFlagFunction;
    return f;
}

@interface GpxView : NSView <NSTextInputClient>
@property(nonatomic, weak) GpxWindowObj* owner;
@end

// ---- window chrome (PARITY 3.2). Behaviour follows gpui_macos window.rs (set_background_appearance, titlebar options,
// traffic light position, start_window_move, set_edited); implementation is original (public AppKit API only, no private blur calls).
static void position_traffic_lights(GpxWindowObj* w) {
    if (!w->hasTraffic || !w->window) return;
    NSButton* b[3] = { [w->window standardWindowButton:NSWindowCloseButton], [w->window standardWindowButton:NSWindowMiniaturizeButton],
                       [w->window standardWindowButton:NSWindowZoomButton] };
    if (!b[0] || !b[1]) return;
    NSView* bar = b[0].superview;
    CGFloat spacing = b[1].frame.origin.x - b[0].frame.origin.x;
    for (int i = 0; i < 3; i++) {
        if (!b[i]) continue;
        NSRect f = b[i].frame;
        CGFloat y = bar.isFlipped ? w->trafficPos.y : bar.frame.size.height - w->trafficPos.y - f.size.height;
        [b[i] setFrameOrigin:NSMakePoint(w->trafficPos.x + i * spacing, y)];
    }
}
static void apply_background(GpxWindowObj* w, int32_t a) {
    w->appearance = a;
    BOOL opaque = a == 0;
    w->window.opaque = opaque && w->bgColor.alphaComponent >= 1.0;
    w->window.backgroundColor = opaque ? w->bgColor : NSColor.clearColor;
    if (w->metalLayer) w->metalLayer.opaque = opaque && w->bgColor.alphaComponent >= 1.0;
    if (w->cgLayer) w->cgLayer.opaque = opaque && w->bgColor.alphaComponent >= 1.0;
    BOOL wantBlur = a == 2;
    if (wantBlur && !w->effect) {
        NSVisualEffectView* e = [[NSVisualEffectView alloc] initWithFrame:w->view.frame];
        e.blendingMode = NSVisualEffectBlendingModeBehindWindow;
        e.material = NSVisualEffectMaterialUnderWindowBackground;
        e.state = NSVisualEffectStateActive;
        BOOL wasFirst = w->window.firstResponder == w->view;
        w->window.contentView = e;            // the effect view sits behind; the Gpx view renders on top of it
        w->view.frame = e.bounds;
        w->view.autoresizingMask = NSViewWidthSizable | NSViewHeightSizable;
        [e addSubview:w->view];
        if (wasFirst) [w->window makeFirstResponder:w->view];
        w->effect = e;
    } else if (!wantBlur && w->effect) {
        BOOL wasFirst = w->window.firstResponder == w->view;
        [w->view removeFromSuperview];
        w->window.contentView = w->view;
        if (wasFirst) [w->window makeFirstResponder:w->view];
        w->effect = nil;
    }
}


static int32_t send_event(GpxWindowObj* w, GpxEvent* ev);
// ---- file drop + gestures (PARITY 2.9; upstream gpui_macos window.rs dragging_entered / pressure / magnify handlers)
static NSArray<NSString*>* file_paths_from_pasteboard(NSPasteboard* pb) {
    NSArray* urls = [pb readObjectsForClasses:@[NSURL.class] options:@{NSPasteboardURLReadingFileURLsOnlyKey: @YES}];
    NSMutableArray<NSString*>* paths = [NSMutableArray array];
    // NSURL.path comes back decomposed (NFD); hand over NFC like typed text (APFS and HFS+ look up either form).
    for (NSURL* u in urls) if (u.isFileURL && u.path) [paths addObject:u.path.precomposedStringWithCanonicalMapping];
    return paths;
}

static int32_t send_file_drop(GpxWindowObj* w, int32_t phase, NSPoint p, NSArray<NSString*>* paths) {
    if (phase == GPX_DROP_ENTERED) w->dragPaths = paths ?: @[];
    GpxEvent ev; memset(&ev, 0, sizeof(ev));
    ev.type = GPX_EV_FILE_DROP; ev.button = phase; ev.x = (float)p.x; ev.y = (float)p.y; ev.modifiers = w->modifiers;
    int32_t handled = send_event(w, &ev);
    if (phase == GPX_DROP_SUBMIT || phase == GPX_DROP_EXITED) w->dragPaths = nil;
    return handled;
}

static int32_t send_pressure(GpxWindowObj* w, NSPoint p, float pressure, NSInteger stage, uint32_t mods) {
    GpxEvent ev; memset(&ev, 0, sizeof(ev));
    ev.type = GPX_EV_PRESSURE; ev.x = (float)p.x; ev.y = (float)p.y; ev.dx = pressure;
    ev.button = (int32_t)MAX(0, MIN(2, stage)); ev.modifiers = mods;
    return send_event(w, &ev);
}

static int32_t send_magnify(GpxWindowObj* w, NSPoint p, float magnification, NSEventPhase ph, uint32_t mods) {
    GpxEvent ev; memset(&ev, 0, sizeof(ev));
    ev.type = GPX_EV_MAGNIFY; ev.x = (float)p.x; ev.y = (float)p.y; ev.dx = magnification; ev.modifiers = mods;
    ev.phase = (ph & NSEventPhaseBegan) ? GPX_PHASE_STARTED : (ph & (NSEventPhaseEnded | NSEventPhaseCancelled)) ? GPX_PHASE_ENDED : GPX_PHASE_MOVED;
    return send_event(w, &ev);
}

static NSPoint view_point(GpxWindowObj* w, NSEvent* e) {
    NSPoint loc = e.locationInWindow;
    if (e.window != w->window) loc = [w->window convertPointFromScreen:loc];   // e.g. CGEvent-built scroll events
    return [w->view convertPoint:loc fromView:nil];
}

static int32_t send_event(GpxWindowObj* w, GpxEvent* ev) {
    if (!w || !w->ready || w->closed || !g_gpx_cb.win_event) return 0;
    return g_gpx_cb.win_event(w->ctx, ev);
}

static void fill_mouse(GpxWindowObj* w, NSEvent* e, GpxEvent* ev, int32_t type, int32_t button) {
    memset(ev, 0, sizeof(*ev));
    NSPoint p = view_point(w, e);
    ev->type = type; ev->modifiers = gpx_mods(e.modifierFlags);
    ev->x = (float)p.x; ev->y = (float)p.y; ev->button = button;
    w->modifiers = ev->modifiers;
}

static int32_t ns_button(NSEvent* e) {
    switch (e.type) {
        case NSEventTypeLeftMouseDown: case NSEventTypeLeftMouseUp: case NSEventTypeLeftMouseDragged: return 0;
        case NSEventTypeRightMouseDown: case NSEventTypeRightMouseUp: case NSEventTypeRightMouseDragged: return 1;
        default: return e.buttonNumber == 2 ? 2 : 3;
    }
}

static void copy_chars(NSString* s, uint16_t* dst, int32_t* len) {
    NSUInteger n = MIN(s.length, (NSUInteger)16);
    if (n) [s getCharacters:(unichar*)dst range:NSMakeRange(0, n)];
    *len = (int32_t)n;
}

static void fill_key(GpxWindowObj* w, NSEvent* e, GpxEvent* ev, int32_t type) {
    memset(ev, 0, sizeof(*ev));
    ev->type = type;
    ev->modifiers = gpx_mods(e.modifierFlags);
    w->modifiers = ev->modifiers;
    ev->key_code = e.keyCode;
    ev->is_repeat = e.isARepeat ? 1 : 0;
    copy_chars(e.characters ?: @"", ev->chars, &ev->chars_len);
    NSString* unmod = nil;
    if (e == w->syntheticKey) unmod = w->syntheticUnmod;
    else if (@available(macOS 10.15, *)) unmod = [e charactersByApplyingModifiers:0];
    if (!unmod) unmod = e.charactersIgnoringModifiers;
    copy_chars(unmod ?: @"", ev->chars_unmod, &ev->chars_unmod_len);
    NSPoint p = [w->view convertPoint:[w->window mouseLocationOutsideOfEventStream] fromView:nil];
    ev->x = (float)p.x; ev->y = (float)p.y;
}

static BOOL ime_accepts(GpxWindowObj* w) {
    return w->imeEnabled && g_gpx_cb.ime_accepts && g_gpx_cb.ime_accepts(w->ctx);
}
static BOOL ime_composing(GpxWindowObj* w) {
    GpxRange r;
    return w->imeEnabled && g_gpx_cb.ime_marked_range && g_gpx_cb.ime_marked_range(w->ctx, &r) && r.end > r.start;
}

// Returns YES if the event was consumed.
static BOOL handle_key_down(GpxWindowObj* w, NSEvent* e, BOOL keyEquivalent) {
    if (!w->ready || w->closed) return NO;
    // While the input method is composing, it gets the key first (enter/arrows confirm or move in the candidate list).
    if (!keyEquivalent && ime_composing(w)) {
        w->inKeyDown = YES; GPX_COUNT(interpret_key_events, 1); [w->view interpretKeyEvents:@[e]]; w->inKeyDown = NO;
        return YES;
    }
    GpxEvent ev; fill_key(w, e, &ev, GPX_EV_KEY_DOWN);
    if (send_event(w, &ev)) return YES;
    if (keyEquivalent) return NO;
    if (ime_accepts(w)) {
        w->inKeyDown = YES; GPX_COUNT(interpret_key_events, 1); [w->view interpretKeyEvents:@[e]]; w->inKeyDown = NO;
        return YES;
    }
    return NO;
}

@implementation GpxView
- (void)dealloc { GPX_COUNT(views_live, -1); }
- (BOOL)isFlipped { return YES; }
// Accessibility (PARITY 3.4): the content view is an AXGroup whose children mirror the core's accessibility tree (gpx_ax.m).
// The first request turns tree collection on (ax_activate); the tree arrives with the next frame and posts LayoutChanged.
- (BOOL)isAccessibilityElement { return YES; }
- (NSAccessibilityRole)accessibilityRole { return NSAccessibilityGroupRole; }
- (NSArray*)accessibilityChildren {
    GpxWindowObj* w = self.owner;
    if (!w || w->closed) return @[];
    if (!w->ax) w->ax = [GpxAxTree new];
    if (!w->ax.active) {
        w->ax.active = YES;
        if (w->ready && g_gpx_cb.ax_activate) g_gpx_cb.ax_activate(w->ctx);
    }
    return w->ax.roots ?: @[];
}
- (id)accessibilityHitTest:(NSPoint)p {
    GpxWindowObj* w = self.owner;
    id hit = w && w->ax ? gpx_ax_hit_test(w->ax, p) : nil;
    return hit ?: self;
}
- (id)accessibilityFocusedUIElement {
    GpxWindowObj* w = self.owner;
    return w && w->ax.focused ? w->ax.focused : self;
}
- (BOOL)acceptsFirstResponder { return YES; }
- (BOOL)wantsUpdateLayer { return YES; }
- (BOOL)acceptsFirstMouse:(NSEvent*)e {
    GpxWindowObj* w = self.owner;
    if (w) w->firstMouseNext = !w->window.isKeyWindow;
    return YES;
}
// Lane M5 (A3, GPUI app_owns_titlebar_drag; behaviour from gpui_macos window.rs, implementation original): AppKit calls this
// private hook on views below the titlebar to learn which rectangle it should not treat as a window-move handle. When the option
// is on we return the view's bounds, so a mouse-down anywhere there goes straight to the app with no AppKit move and no wait for
// a second click; the app calls start_window_move to drag. When it is off we return NSZeroRect and AppKit drags as it normally does.
- (NSRect)_opaqueRectForWindowMoveWhenInTitlebar {
    GpxWindowObj* w = self.owner;
    return w && w->appOwnsTitlebarDrag ? self.bounds : NSZeroRect;
}
- (CALayer*)makeBackingLayer {
    GpxWindowObj* w = self.owner;
    if (w && (w->renderer == 0 || w->renderer == 2)) return w->metalLayer;
    return w ? w->cgLayer : [CALayer layer];
}
- (void)setFrameSize:(NSSize)s { [super setFrameSize:s]; [self.owner sizeChanged]; }
- (void)viewDidChangeBackingProperties { [super viewDidChangeBackingProperties]; [self.owner sizeChanged]; }
- (void)updateTrackingAreas {
    [super updateTrackingAreas];
    for (NSTrackingArea* a in self.trackingAreas.copy) [self removeTrackingArea:a];
    [self addTrackingArea:[[NSTrackingArea alloc] initWithRect:NSZeroRect
        options:NSTrackingMouseMoved | NSTrackingMouseEnteredAndExited | NSTrackingActiveAlways | NSTrackingInVisibleRect
        owner:self userInfo:nil]];
}

- (void)mouseDownCommon:(NSEvent*)e {
    GPX_COUNT(mouse_down, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    GpxEvent ev; fill_mouse(w, e, &ev, GPX_EV_MOUSE_DOWN, ns_button(e));
    ev.click_count = (int32_t)e.clickCount;
    ev.first_mouse = w->firstMouseNext ? 1 : 0; w->firstMouseNext = NO;
    w->pressedButton = ev.button;
    w->lastMouseDown = e;
    // Input methods want to see clicks (to commit composition) before the app handles them.
    if (w->imeEnabled && ime_composing(w)) [self.inputContext handleEvent:e];
    send_event(w, &ev);
}
- (void)mouseUpCommon:(NSEvent*)e {
    GPX_COUNT(mouse_up, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    GpxEvent ev; fill_mouse(w, e, &ev, GPX_EV_MOUSE_UP, ns_button(e));
    ev.click_count = (int32_t)e.clickCount;
    w->pressedButton = -1;
    w->lastMouseDown = nil;
    send_event(w, &ev);
}
- (void)mouseMoveCommon:(NSEvent*)e button:(int32_t)b {
    if (b < 0) GPX_COUNT(mouse_moved, 1); else GPX_COUNT(mouse_dragged, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    GpxEvent ev; fill_mouse(w, e, &ev, GPX_EV_MOUSE_MOVE, b);
    send_event(w, &ev);
}
- (void)mouseDown:(NSEvent*)e { [self mouseDownCommon:e]; }
- (void)rightMouseDown:(NSEvent*)e { [self mouseDownCommon:e]; }
- (void)otherMouseDown:(NSEvent*)e { [self mouseDownCommon:e]; }
- (void)mouseUp:(NSEvent*)e { [self mouseUpCommon:e]; }
- (void)rightMouseUp:(NSEvent*)e { [self mouseUpCommon:e]; }
- (void)otherMouseUp:(NSEvent*)e { [self mouseUpCommon:e]; }
- (void)mouseMoved:(NSEvent*)e { [self mouseMoveCommon:e button:-1]; }
- (void)mouseDragged:(NSEvent*)e { [self mouseMoveCommon:e button:0]; }
- (void)rightMouseDragged:(NSEvent*)e { [self mouseMoveCommon:e button:1]; }
- (void)otherMouseDragged:(NSEvent*)e { [self mouseMoveCommon:e button:ns_button(e)]; }
- (void)mouseExited:(NSEvent*)e {
    GPX_COUNT(mouse_exited, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    GpxEvent ev; fill_mouse(w, e, &ev, GPX_EV_MOUSE_EXIT, w->pressedButton);
    send_event(w, &ev);
}
- (void)pressureChangeWithEvent:(NSEvent*)e {
    GpxWindowObj* w = self.owner; if (!w) return;
    send_pressure(w, view_point(w, e), e.pressure, e.stage, gpx_mods(e.modifierFlags));
}
- (void)magnifyWithEvent:(NSEvent*)e {
    GpxWindowObj* w = self.owner; if (!w) return;
    send_magnify(w, view_point(w, e), (float)e.magnification, e.phase, gpx_mods(e.modifierFlags));
}
// NSDraggingDestination (file URLs only; registered at creation). Positions are view coordinates (flipped: top-left origin).
- (NSDragOperation)draggingEntered:(id<NSDraggingInfo>)info {
    GpxWindowObj* w = self.owner; if (!w) return NSDragOperationNone;
    NSArray* paths = file_paths_from_pasteboard(info.draggingPasteboard);
    if (paths.count == 0) return NSDragOperationNone;
    send_file_drop(w, GPX_DROP_ENTERED, [self convertPoint:info.draggingLocation fromView:nil], paths);
    return NSDragOperationCopy;
}
- (NSDragOperation)draggingUpdated:(id<NSDraggingInfo>)info {
    GpxWindowObj* w = self.owner; if (!w || !w->dragPaths) return NSDragOperationNone;
    send_file_drop(w, GPX_DROP_PENDING, [self convertPoint:info.draggingLocation fromView:nil], nil);
    return NSDragOperationCopy;
}
- (void)draggingExited:(id<NSDraggingInfo>)info {
    GpxWindowObj* w = self.owner; if (!w || !w->dragPaths) return;
    send_file_drop(w, GPX_DROP_EXITED, NSZeroPoint, nil);
}
- (BOOL)prepareForDragOperation:(id<NSDraggingInfo>)info { return self.owner && self.owner->dragPaths != nil; }
- (BOOL)performDragOperation:(id<NSDraggingInfo>)info {
    GpxWindowObj* w = self.owner; if (!w || !w->dragPaths) return NO;
    return send_file_drop(w, GPX_DROP_SUBMIT, [self convertPoint:info.draggingLocation fromView:nil], nil) != 0;
}
- (BOOL)wantsPeriodicDraggingUpdates { return NO; }
- (void)scrollWheel:(NSEvent*)e {
    GPX_COUNT(scroll_wheel, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    GpxEvent ev; fill_mouse(w, e, &ev, GPX_EV_SCROLL, -1);
    ev.precise = e.hasPreciseScrollingDeltas ? 1 : 0;
    ev.dx = (float)e.scrollingDeltaX; ev.dy = (float)e.scrollingDeltaY;
    NSEventPhase ph = e.phase != NSEventPhaseNone ? e.phase : e.momentumPhase;
    ev.phase = (ph & NSEventPhaseBegan) ? GPX_PHASE_STARTED
             : (ph & (NSEventPhaseEnded | NSEventPhaseCancelled)) ? GPX_PHASE_ENDED : GPX_PHASE_MOVED;
    send_event(w, &ev);
}
- (void)flagsChanged:(NSEvent*)e {
    GPX_COUNT(flags_changed, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    GpxEvent ev; memset(&ev, 0, sizeof(ev));
    ev.type = GPX_EV_FLAGS_CHANGED; ev.modifiers = gpx_mods(e.modifierFlags); ev.key_code = e.keyCode;
    w->modifiers = ev.modifiers;
    send_event(w, &ev);
}
- (BOOL)performKeyEquivalent:(NSEvent*)e {
    GPX_COUNT(perform_key_equivalent, 1);
    GpxWindowObj* w = self.owner;
    if (!w || e.type != NSEventTypeKeyDown || e.window != w->window) return NO;
    if (handle_key_down(w, e, YES)) return YES;
    w->lastUnhandledKeyEquivalent = e;   // the menu may claim it; otherwise keyDown: arrives with this same event
    return NO;
}
- (void)keyDown:(NSEvent*)e {
    GPX_COUNT(key_down, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    if (e == w->lastUnhandledKeyEquivalent) { w->lastUnhandledKeyEquivalent = nil; return; }  // already dispatched
    handle_key_down(w, e, NO);
}
- (void)keyUp:(NSEvent*)e {
    GPX_COUNT(key_up, 1);
    GpxWindowObj* w = self.owner; if (!w) return;
    GpxEvent ev; fill_key(w, e, &ev, GPX_EV_KEY_UP);
    send_event(w, &ev);
}

// Standard edit commands from the menu bar (when the keystroke was not already handled) are forwarded as the
// equivalent keystroke so the focused element's key bindings receive them.
- (void)forwardKey:(NSString*)ch mods:(NSEventModifierFlags)mods keyCode:(uint16_t)code {
    GpxWindowObj* w = self.owner; if (!w) return;
    NSEvent* cur = NSApp.currentEvent;
    if (cur && cur == w->lastUnhandledKeyEquivalent) { w->lastUnhandledKeyEquivalent = nil; return; }  // was dispatched, unhandled
    GpxEvent ev; memset(&ev, 0, sizeof(ev));
    ev.type = GPX_EV_KEY_DOWN; ev.modifiers = gpx_mods(mods); ev.key_code = code;
    copy_chars(ch, ev.chars, &ev.chars_len); copy_chars(ch, ev.chars_unmod, &ev.chars_unmod_len);
    send_event(w, &ev);
}
- (void)undo:(id)s { [self forwardKey:@"z" mods:NSEventModifierFlagCommand keyCode:6]; }
- (void)redo:(id)s { [self forwardKey:@"z" mods:NSEventModifierFlagCommand | NSEventModifierFlagShift keyCode:6]; }
- (void)cut:(id)s { [self forwardKey:@"x" mods:NSEventModifierFlagCommand keyCode:7]; }
- (void)copy:(id)s { [self forwardKey:@"c" mods:NSEventModifierFlagCommand keyCode:8]; }
- (void)paste:(id)s { [self forwardKey:@"v" mods:NSEventModifierFlagCommand keyCode:9]; }
- (void)selectAll:(id)s { [self forwardKey:@"a" mods:NSEventModifierFlagCommand keyCode:0]; }
- (BOOL)validateMenuItem:(NSMenuItem*)item { return YES; }

- (NSTextInputContext*)inputContext {
    GpxWindowObj* w = self.owner;
    return (w && w->imeEnabled) ? [super inputContext] : nil;
}

// ---- NSTextInputClient
- (BOOL)hasMarkedText { GpxWindowObj* w = self.owner; return w && ime_composing(w); }
- (NSRange)markedRange {
    GpxWindowObj* w = self.owner; GpxRange r;
    if (w && w->imeEnabled && g_gpx_cb.ime_marked_range && g_gpx_cb.ime_marked_range(w->ctx, &r))
        return NSMakeRange((NSUInteger)r.start, (NSUInteger)(r.end - r.start));
    return NSMakeRange(NSNotFound, 0);
}
- (NSRange)selectedRange {
    GpxWindowObj* w = self.owner; GpxRange r; int32_t rev = 0;
    if (w && w->imeEnabled && g_gpx_cb.ime_selected_range && g_gpx_cb.ime_selected_range(w->ctx, &r, &rev))
        return NSMakeRange((NSUInteger)r.start, (NSUInteger)(r.end - r.start));
    return NSMakeRange(NSNotFound, 0);
}
static NSString* plain(id s) { return [s isKindOfClass:[NSAttributedString class]] ? [(NSAttributedString*)s string] : (NSString*)s; }
- (void)setMarkedText:(id)string selectedRange:(NSRange)sel replacementRange:(NSRange)rep {
    GPX_COUNT(set_marked_text, 1);
    GpxWindowObj* w = self.owner; if (!w || !g_gpx_cb.ime_replace_and_mark) return;
    NSString* t = plain(string);
    unichar* buf = malloc(sizeof(unichar) * (t.length + 1));
    [t getCharacters:buf range:NSMakeRange(0, t.length)];
    GpxRange r = {(int32_t)rep.location, (int32_t)(rep.location + rep.length)};
    GpxRange s = {(int32_t)sel.location, (int32_t)(sel.location + sel.length)};
    g_gpx_cb.ime_replace_and_mark(w->ctx, rep.location != NSNotFound, r, buf, (int32_t)t.length, sel.location != NSNotFound, s);
    free(buf);
}
- (void)unmarkText { GPX_COUNT(unmark_text, 1); GpxWindowObj* w = self.owner; if (w && g_gpx_cb.ime_unmark) g_gpx_cb.ime_unmark(w->ctx); }
- (NSArray<NSAttributedStringKey>*)validAttributesForMarkedText { return @[]; }
- (NSAttributedString*)attributedSubstringForProposedRange:(NSRange)range actualRange:(NSRangePointer)actual {
    GpxWindowObj* w = self.owner; if (!w || !g_gpx_cb.ime_text_for_range) return nil;
    GpxRange r = {(int32_t)range.location, (int32_t)(range.location + range.length)}, adj = r;
    uint16_t* text = NULL; int32_t len = 0;
    if (!g_gpx_cb.ime_text_for_range(w->ctx, r, &adj, &text, &len)) return nil;
    NSString* s = gpx_str(text, len);
    free(text);
    if (actual) *actual = NSMakeRange((NSUInteger)adj.start, (NSUInteger)(adj.end - adj.start));
    return [[NSAttributedString alloc] initWithString:s];
}
- (void)insertText:(id)string replacementRange:(NSRange)rep {
    GPX_COUNT(insert_text, 1);
    GpxWindowObj* w = self.owner; if (!w || !g_gpx_cb.ime_replace) return;
    NSString* t = plain(string);
    unichar* buf = malloc(sizeof(unichar) * (t.length + 1));
    [t getCharacters:buf range:NSMakeRange(0, t.length)];
    GpxRange r = {(int32_t)rep.location, (int32_t)(rep.location + rep.length)};
    g_gpx_cb.ime_replace(w->ctx, rep.location != NSNotFound, r, buf, (int32_t)t.length);
    free(buf);
}
- (NSUInteger)characterIndexForPoint:(NSPoint)screen {
    GpxWindowObj* w = self.owner; if (!w || !g_gpx_cb.ime_char_index_for_point) return NSNotFound;
    NSPoint p = [self convertPoint:[w->window convertPointFromScreen:screen] fromView:nil];
    int32_t i = g_gpx_cb.ime_char_index_for_point(w->ctx, (float)p.x, (float)p.y);
    return i < 0 ? NSNotFound : (NSUInteger)i;
}
- (NSRect)firstRectForCharacterRange:(NSRange)range actualRange:(NSRangePointer)actual {
    GpxWindowObj* w = self.owner; GpxRect r;
    if (!w || !g_gpx_cb.ime_bounds_for_range) return NSZeroRect;
    GpxRange q = {(int32_t)range.location, (int32_t)(range.location + range.length)};
    if (!g_gpx_cb.ime_bounds_for_range(w->ctx, q, &r)) return NSZeroRect;
    NSRect inWindow = [self convertRect:NSMakeRect(r.x, r.y, r.w, r.h) toView:nil];
    return [w->window convertRectToScreen:inWindow];
}
- (void)doCommandBySelector:(SEL)sel { /* keystrokes were already offered to key bindings before the IME */ }
@end

// The display link retains its target; a weak proxy keeps that reference from extending the window object's life.
@interface GpxLinkProxy : NSObject
@property(nonatomic, weak) GpxWindowObj* owner;
@end

@implementation GpxWindowObj
- (void)dealloc {
    GPX_COUNT(windows_live, -1); GPX_COUNT(windows_destroyed, 1);
    if (hadMetalLayer) GPX_COUNT(metal_layers_live, -1);
}
- (void)sizeChanged {
    if (!view) return;
    position_traffic_lights(self);
    NSSize s = view.bounds.size;
    CGFloat scale = window.backingScaleFactor;
    if (metalLayer) {
        metalLayer.contentsScale = scale;
        metalLayer.drawableSize = CGSizeMake(MAX(1, s.width * scale), MAX(1, s.height * scale));
    }
    if (cgLayer) cgLayer.contentsScale = scale;
    if (!ready || closed) return;
    if (g_gpx_cb.win_resize) g_gpx_cb.win_resize(ctx, (float)s.width, (float)s.height, (float)scale);
    // Redraw synchronously at the new size so live resize never shows a stretched or stale frame.
    if (g_gpx_cb.win_frame) g_gpx_cb.win_frame(ctx, 1);
}
- (void)onDisplayLink:(id)link {
    [link setPaused:YES];
    GPX_COUNT(display_link_callbacks, 1);
    if (@available(macOS 14.0, *)) {
        CADisplayLink* l = link;
        double d = l.targetTimestamp - l.timestamp;
        if (d > 0) intervalNs = (uint64_t)(d * 1e9);
    }
    stats.frames_requested++;
    if (ready && !closed && g_gpx_cb.win_frame) g_gpx_cb.win_frame(ctx, 0);
}
- (BOOL)windowShouldClose:(NSWindow*)sender {
    if (!ready || !g_gpx_cb.win_should_close) return YES;
    return g_gpx_cb.win_should_close(ctx) != 0;
}
- (void)windowWillClose:(NSNotification*)n {
    if (closed) return;
    if (window.sheetParent) [window.sheetParent endSheet:window];   // Dialog kind shown as a sheet (M2)
    closed = YES;
    [displayLink invalidate]; displayLink = nil;
    if (ready && g_gpx_cb.win_closed) g_gpx_cb.win_closed(ctx);
}
// Uncovered windows repaint at once: renderers that skip frames while occluded (wgpu returns Occluded for the drawable) would
// otherwise keep a blank or stale window until something else requests a frame. Behaviour as in gpui_macos window.rs
// (window_did_change_occlusion_state); implementation is original.
- (void)windowDidChangeOcclusionState:(NSNotification*)n {
    if (!ready || closed) return;
    occlusionEvents++;
    if ((window.occlusionState & NSWindowOcclusionStateVisible) && g_gpx_cb.win_frame) { occlusionRedraws++; g_gpx_cb.win_frame(ctx, 1); }
    // M2 (lead): GPUI visibility / observe_window_visibility, reported on change only (upstream report_visibility).
    int32_t vis = (window.occlusionState & NSWindowOcclusionStateVisible) ? 1 : 0;
    if (vis != lastVisible) { lastVisible = vis; if (g_gpx_cb.win_visibility) g_gpx_cb.win_visibility(ctx, vis); }
}
// RestoreBounds (A2): remember the user frame before AppKit zooms or enters fullscreen (zoom: asks the delegate first).
- (BOOL)windowShouldZoom:(NSWindow*)win toFrame:(NSRect)newFrame {
    if (!win.isZoomed && !(win.styleMask & NSWindowStyleMaskFullScreen)) { restoreContent = [win contentRectForFrameRect:win.frame]; hasRestore = YES; }
    return YES;
}
- (void)windowWillEnterFullScreen:(NSNotification*)n {
    if (!window.isZoomed) { restoreContent = [window contentRectForFrameRect:window.frame]; hasRestore = YES; }   // zoomed: keep the pre-zoom frame
}
- (void)windowDidMove:(NSNotification*)n { if (ready && !closed && g_gpx_cb.win_moved) g_gpx_cb.win_moved(ctx); }
- (void)windowDidBecomeKey:(NSNotification*)n { if (ready && g_gpx_cb.win_active) g_gpx_cb.win_active(ctx, 1); }
- (void)windowDidResignKey:(NSNotification*)n { if (ready && g_gpx_cb.win_active) g_gpx_cb.win_active(ctx, 0); }
@end

@implementation GpxLinkProxy
- (void)onDisplayLink:(id)link {
    GpxWindowObj* w = self.owner;
    if (w) [w onDisplayLink:link]; else [link setPaused:YES];
}
@end

// ---- lane M: window classes. Upstream registers GPUIWindow (NSWindow) and GPUIPanel (NSPanel) subclasses that can always become key
// and main and that report the system's native tab actions (Window menu: Move Tab to New Window, Merge All Windows, Show Next/Previous
// Tab, Show/Hide Tab Bar) to the app. Same here; select next/previous also keep AppKit's own tab switch (upstream replaces it with
// its SystemWindowTabController, which Gpx does not have).
static void gpx_report_tab_action(NSWindow* win, int32_t action) {
    if (![win.delegate isKindOfClass:GpxWindowObj.class]) return;
    GpxWindowObj* w = (GpxWindowObj*)win.delegate;
    if (w->ready && !w->closed && g_gpx_cb.win_tab_action) g_gpx_cb.win_tab_action(w->ctx, action);
}
#define GPX_WINDOW_CLASS_BODY \
- (BOOL)canBecomeKeyWindow { return YES; } \
- (BOOL)canBecomeMainWindow { return YES; } \
- (void)moveTabToNewWindow:(id)sender { [super moveTabToNewWindow:sender]; gpx_report_tab_action(self, GPX_TAB_MOVE_TO_NEW_WINDOW); } \
- (void)mergeAllWindows:(id)sender { [super mergeAllWindows:sender]; gpx_report_tab_action(self, GPX_TAB_MERGE_ALL); } \
- (void)selectNextTab:(id)sender { [super selectNextTab:sender]; gpx_report_tab_action(self, GPX_TAB_SELECT_NEXT); } \
- (void)selectPreviousTab:(id)sender { [super selectPreviousTab:sender]; gpx_report_tab_action(self, GPX_TAB_SELECT_PREVIOUS); } \
- (void)toggleTabBar:(id)sender { \
    [super toggleTabBar:sender]; \
    if ([self.delegate isKindOfClass:GpxWindowObj.class]) position_traffic_lights((GpxWindowObj*)self.delegate); \
    gpx_report_tab_action(self, GPX_TAB_TOGGLE_BAR); \
}
@interface GpxNSWindow : NSWindow
@end
@implementation GpxNSWindow
GPX_WINDOW_CLASS_BODY
@end
@interface GpxNSPanel : NSPanel
@end
@implementation GpxNSPanel
GPX_WINDOW_CLASS_BODY
@end

int32_t gpx_window_send_tab_action(void* p, int32_t action) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return 0;
    SEL s = action == GPX_TAB_MOVE_TO_NEW_WINDOW ? @selector(moveTabToNewWindow:) : action == GPX_TAB_MERGE_ALL ? @selector(mergeAllWindows:)
          : action == GPX_TAB_SELECT_NEXT ? @selector(selectNextTab:) : action == GPX_TAB_SELECT_PREVIOUS ? @selector(selectPreviousTab:)
          : action == GPX_TAB_TOGGLE_BAR ? @selector(toggleTabBar:) : NULL;
    if (!s) return 0;
    return [NSApp sendAction:s to:w->window from:nil] ? 1 : 0;
}}

void* gpx_window_create(void* gpu, void* ctx, const GpxWindowOptions* o, const uint16_t* title, int32_t len) {
    gpx_app_ensure_launched();   // lane M: never finish launching with a window present (that activates the app)
    @autoreleasepool {
        GpxWindowObj* w = [GpxWindowObj new];
        GPX_COUNT(windows_live, 1); GPX_COUNT(windows_created, 1);
        w->timingLock = OS_UNFAIR_LOCK_INIT;
        w->ctx = ctx;
        w->gpu = (__bridge GpxGpu*)gpu;
        w->renderer = o->renderer == 2 ? 2 : (o->renderer == 0 && w->gpu) ? 0 : 1;
        w->pressedButton = -1;
        w->inflight = dispatch_semaphore_create(GPX_FRAMES_IN_FLIGHT);
        w->lastBatches = [NSMutableData data];
        if (w->renderer == 0 || w->renderer == 2) {
            CAMetalLayer* l = [CAMetalLayer layer];
            if (w->renderer == 0) l.device = w->gpu.device;   // external renderers set their own device
            l.pixelFormat = MTLPixelFormatBGRA8Unorm;
            l.framebufferOnly = YES;
            l.maximumDrawableCount = 3;
            l.opaque = o->bg[3] >= 1.0f;
            CGColorSpaceRef cs = CGColorSpaceCreateWithName(o->use_p3 ? kCGColorSpaceDisplayP3 : kCGColorSpaceSRGB);   // M2: use_display_p3
            l.colorspace = cs; CGColorSpaceRelease(cs);
            l.needsDisplayOnBoundsChange = YES;
            l.contentsGravity = kCAGravityTopLeft;
            l.presentsWithTransaction = NO;
            w->metalLayer = l;
            w->hadMetalLayer = YES;
            GPX_COUNT(metal_layers_live, 1);
        } else {
            w->cgLayer = [CALayer layer];
            w->cgLayer.contentsGravity = kCAGravityTopLeft;
        }
        NSRect screen = NSScreen.screens.count ? NSScreen.screens[0].frame : NSMakeRect(0, 0, 1440, 900);   // primary display: origin of Gpx screen coords
        NSRect content;
        if (o->has_bounds) content = NSMakeRect(o->x, NSMaxY(screen) - o->y - o->h, o->w, o->h);
        else content = NSMakeRect(0, 0, 1024, 700);
        NSWindowStyleMask style;
        // lane M: pop-ups are non-activating panels, as upstream (clicking one does not activate the app). Gpx keeps them borderless
        // (upstream: a titled full-size-content panel).
        if (o->kind == 1) style = NSWindowStyleMaskBorderless | NSWindowStyleMaskNonactivatingPanel;
        else {
            style = NSWindowStyleMaskTitled | NSWindowStyleMaskClosable;
            if (o->kind != 3) style |= NSWindowStyleMaskMiniaturizable;   // M2: dialogs have no minimize button
            if (o->resizable) style |= NSWindowStyleMaskResizable;
            if (o->titlebar_transparent) style |= NSWindowStyleMaskFullSizeContentView;
        }
        // lane M: PopUp, Floating and Dialog are panels (upstream GPUIPanel), Normal windows GpxNSWindow (upstream GPUIWindow).
        Class cls = o->kind == 1 || o->kind == 2 || o->kind == 3 ? GpxNSPanel.class : GpxNSWindow.class;
        NSWindow* win = [[cls alloc] initWithContentRect:content styleMask:style backing:NSBackingStoreBuffered defer:NO];
        win.releasedWhenClosed = NO;
        win.title = gpx_str(title, len);
        win.delegate = w;
        win.acceptsMouseMovedEvents = YES;
        win.movable = o->movable != 0;
        win.backgroundColor = [NSColor colorWithSRGBRed:o->bg[0] green:o->bg[1] blue:o->bg[2] alpha:o->bg[3]];
        win.restorable = NO;
        if (o->kind != 1 && o->kind != 3 && o->resizable) win.collectionBehavior |= NSWindowCollectionBehaviorFullScreenPrimary;
        w->kind = o->kind; w->lastVisible = -1; w->background = o->background;
        w->appOwnsTitlebarDrag = o->app_owns_titlebar_drag != 0;
        if (o->kind == 1) {
            win.level = NSPopUpMenuWindowLevel;
            // lane M, as upstream: utility animation, shown on every Space and next to fullscreen windows.
            win.animationBehavior = NSWindowAnimationBehaviorUtilityWindow;
            win.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorFullScreenAuxiliary;
        }
        if (o->kind == 2) win.level = NSFloatingWindowLevel;
        if (o->kind != 1 && o->titlebar_transparent) { win.titlebarAppearsTransparent = YES; win.titleVisibility = NSWindowTitleHidden; }
        w->bgColor = win.backgroundColor;
        w->hasTraffic = o->kind != 1 && o->has_traffic; w->trafficPos = NSMakePoint(o->traffic_x, o->traffic_y);
        if (o->min_w > 0 || o->min_h > 0) win.contentMinSize = NSMakeSize(o->min_w, o->min_h);
        w->window = win;
        GpxView* v = [[GpxView alloc] initWithFrame:NSMakeRect(0, 0, content.size.width, content.size.height)];
        GPX_COUNT(views_live, 1);
        v.owner = w;
        v.wantsLayer = YES;
        v.layerContentsRedrawPolicy = NSViewLayerContentsRedrawDuringViewResize;
        w->view = v;
        [v registerForDraggedTypes:@[NSPasteboardTypeFileURL]];
        win.contentView = v;
        [win makeFirstResponder:v];
        if (!o->has_bounds) [win center];
        if (o->appearance) apply_background(w, o->appearance);
        position_traffic_lights(w);
        if (@available(macOS 14.0, *)) {
            GpxLinkProxy* proxy = [GpxLinkProxy new]; proxy.owner = w;
            CADisplayLink* link = [v displayLinkWithTarget:proxy selector:@selector(onDisplayLink:)];
            link.paused = YES;
            [link addToRunLoop:NSRunLoop.mainRunLoop forMode:NSRunLoopCommonModes];
            w->displayLink = link;
        }
        [w sizeChanged];
        // M2: WindowKind.Dialog → a sheet on the app's main window (or that window's current sheet) when there is one (GPUI
        // WindowKind::Dialog); otherwise it opens as a normal titled window below. M5: as upstream, also when show is off (upstream
        // begins the sheet before it looks at show); o->sheet_parent (a gpx window) stands in for NSApp.mainWindow (tests: an app that
        // is never activated has no main window).
        NSWindow* sheetParent = nil;
        if (o->kind == 3) {
            NSWindow* main = o->sheet_parent ? ((__bridge GpxWindowObj*)o->sheet_parent)->window : NSApp.mainWindow;
            if (main && main != win) sheetParent = main.attachedSheet ?: main;
        }
        if (sheetParent) [sheetParent beginSheet:win completionHandler:nil];
        else if (o->show) {
            if (o->background) [win orderBack:nil];
            // An inactive Regular app's orderFront stays behind the active app's windows (occluded: wgpu never gets a drawable);
            // orderFrontRegardless shows it without activating the app or taking focus.
            else if (g_gpx_front_regardless) [win orderFrontRegardless];
            else if (o->focus) [win makeKeyAndOrderFront:nil];
            else [win orderFront:nil];
        }
        w->ready = YES;
        return (__bridge_retained void*)w;
    }
}

void gpx_window_destroy(void* p) {
    if (!p) return;
    @autoreleasepool {
        GpxWindowObj* w = (__bridge_transfer GpxWindowObj*)p;
        w->ready = NO;
        [w->displayLink invalidate]; w->displayLink = nil;
        // Wait for frames still on the GPU before the buffers go away.
        for (int i = 0; i < GPX_FRAMES_IN_FLIGHT; i++) dispatch_semaphore_wait(w->inflight, dispatch_time(DISPATCH_TIME_NOW, 1000000000LL));
        for (int i = 0; i < GPX_FRAMES_IN_FLIGHT; i++) dispatch_semaphore_signal(w->inflight);
        if (!w->closed) {
            w->closed = YES;
            NSWindow* parent = w->window.sheetParent;
            if (parent) [parent endSheet:w->window];
            [w->window orderOut:nil];
            [w->window close];
        }
        w->window.delegate = nil;
        w->view.owner = nil;
        w->window.contentView = nil;
        w->view = nil; w->window = nil; w->metalLayer = nil; w->cgLayer = nil;
        for (int i = 0; i < GPX_FRAMES_IN_FLIGHT; i++) w->buffers[i] = nil;
        free(w->cgPixels); w->cgPixels = NULL;
    }
}

void gpx_window_info(void* p, GpxWindowInfo* out) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    memset(out, 0, sizeof(*out));
    if (!w->view) return;
    NSSize s = w->view.bounds.size;
    out->width = (float)s.width; out->height = (float)s.height; out->scale = (float)w->window.backingScaleFactor;
    NSPoint m = [w->view convertPoint:[w->window mouseLocationOutsideOfEventStream] fromView:nil];
    out->mouse_x = (float)m.x; out->mouse_y = (float)m.y;
    out->modifiers = w->modifiers;
    out->active = w->window.isKeyWindow ? 1 : 0;
    out->visible = w->window.isVisible ? 1 : 0;
}}

void gpx_window_set_title(void* p, const uint16_t* t, int32_t len) { @autoreleasepool { GpxWindowObj* w = (__bridge GpxWindowObj*)p; w->window.title = gpx_str(t, len); position_traffic_lights(w); }}
void gpx_window_activate(void* p) { @autoreleasepool { GpxWindowObj* w = (__bridge GpxWindowObj*)p; [w->window makeKeyAndOrderFront:nil]; }}
void gpx_window_minimize(void* p) { @autoreleasepool { GpxWindowObj* w = (__bridge GpxWindowObj*)p; [w->window miniaturize:nil]; }}
void gpx_window_zoom(void* p) { @autoreleasepool { GpxWindowObj* w = (__bridge GpxWindowObj*)p; [w->window zoom:nil]; }}
// PARITY 2.1.6 (A2): is_minimizable and tabbing_identifier.
void gpx_window_set_minimizable(void* p, int32_t on) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !(w->window.styleMask & NSWindowStyleMaskTitled)) return;
    if (on) w->window.styleMask |= NSWindowStyleMaskMiniaturizable; else w->window.styleMask &= ~NSWindowStyleMaskMiniaturizable;
}}
void gpx_window_set_tabbing_identifier(void* p, const uint16_t* id, int32_t len) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    // len < 0 = none (M2: set_tabbing_identifier(None)). Upstream also flips the app-wide NSWindow.allowsAutomaticWindowTabbing.
    NSWindow.allowsAutomaticWindowTabbing = len >= 0;
    w->window.tabbingIdentifier = len >= 0 ? gpx_str(id, len) : @"";
    w->window.tabbingMode = len >= 0 ? NSWindowTabbingModePreferred : NSWindowTabbingModeAutomatic;   // same identifier → tabs of one window
}}
void gpx_window_resize(void* p, float wd, float ht) { @autoreleasepool { GpxWindowObj* w = (__bridge GpxWindowObj*)p; [w->window setContentSize:NSMakeSize(wd, ht)]; }}
void gpx_window_close(void* p) { @autoreleasepool { GpxWindowObj* w = (__bridge GpxWindowObj*)p; if (!w->closed) [w->window close]; }}
void gpx_window_request_frame(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (w->closed) return;
    if (w->displayLink) [w->displayLink setPaused:NO];
    else dispatch_async(dispatch_get_main_queue(), ^{ if (!w->closed && g_gpx_cb.win_frame) g_gpx_cb.win_frame(w->ctx, 0); });
}}
void gpx_window_set_ime_enabled(void* p, int32_t e) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    BOOL en = e != 0;
    if (en == w->imeEnabled) return;
    w->imeEnabled = en;
    if (!en) [[NSTextInputContext currentInputContext] discardMarkedText];
}}
void gpx_window_frame_stats(void* p, GpxFrameStats* out) { GpxWindowObj* w = (__bridge GpxWindowObj*)p; *out = w->stats; }
// Readback of presented frames: enable makes every following frame blit its drawable into a CPU-visible buffer.
static void gpx_window_set_capture(void* p, int32_t en) {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    w->captureEnabled = en != 0;
    if (w->metalLayer) w->metalLayer.framebufferOnly = !w->captureEnabled;
}

static uint64_t now_ticks(void) { return mach_absolute_time(); }
static double ticks_ms(uint64_t t) { mach_timebase_info_data_t tb; mach_timebase_info(&tb); return (double)t * tb.numer / tb.denom / 1e6; }

static atomic_int g_first_present_done;
void gpx_trace_first_present(uint64_t commitNs, uint64_t presentedNs, const char* renderer, int32_t w, int32_t h, float scale) {
    int expected = 0;
    if (!atomic_compare_exchange_strong(&g_first_present_done, &expected, 1)) return;
    if (presentedNs)
        fprintf(stderr, "GPX_FIRST_PRESENT {\"uptime_ns\":%llu,\"presented_ns\":%llu,\"renderer\":\"%s\",\"width\":%d,\"height\":%d,\"scale\":%.1f}\n",
                commitNs, presentedNs, renderer, w, h, scale);
    else
        fprintf(stderr, "GPX_FIRST_PRESENT {\"uptime_ns\":%llu,\"presented_ns\":null,\"renderer\":\"%s\",\"width\":%d,\"height\":%d,\"scale\":%.1f}\n",
                commitNs, renderer, w, h, scale);
    fflush(stderr);
}

int32_t gpx_window_drain_timings(void* p, GpxFrameTiming* out, int32_t cap) {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    int32_t n = 0;
    os_unfair_lock_lock(&w->timingLock);
    if (w->timingWritten - w->timingRead > GPX_TIMING_RING) w->timingRead = w->timingWritten - GPX_TIMING_RING;
    while (w->timingRead < w->timingWritten && n < cap) {
        GpxFrameTiming* t = &w->timings[w->timingRead % GPX_TIMING_RING];
        if (t->gpu_ms < 0) break;   // not completed yet
        out[n++] = *t;
        w->timingRead++;
    }
    os_unfair_lock_unlock(&w->timingLock);
    return n;
}

// Encodes buffers[slot] (already filled) with the saved batches into a fresh drawable and presents it.
// capture != NULL: blits the drawable into a CPU buffer and waits for completion.
static int32_t present_slot(GpxWindowObj* w, int slotIdx, id<MTLBuffer>* capture, int32_t* cw, int32_t* ch) {
    uint64_t t0 = now_ticks();
    id<CAMetalDrawable> drawable = [w->metalLayer nextDrawable];
    if (!drawable) return 0;
    id<MTLTexture> target = drawable.texture;
    int32_t width = (int32_t)target.width, height = (int32_t)target.height;
    id<MTLCommandBuffer> cb = [w->gpu.queue commandBuffer];
    GpxPathPass* paths = gpx_paths_prepass(w->gpu, cb, w->buffers[slotIdx], &w->lastLayout, width, height);
    id<MTLRenderCommandEncoder> enc = [cb renderCommandEncoderWithDescriptor:gpx_pass(target, w->lastClear)];
    gpx_encode_frame(w->gpu, enc, w->buffers[slotIdx], &w->lastLayout, (const GpxBatch*)w->lastBatches.bytes,
                     (int32_t)(w->lastBatches.length / sizeof(GpxBatch)), width, height, w->lastSurfaces, paths);
    [enc endEncoding];
    id<MTLBuffer> cap = nil;
    if (capture) {
        size_t stride = (size_t)width * 4;
        cap = [w->gpu.device newBufferWithLength:stride * (size_t)height options:MTLResourceStorageModeShared];
        id<MTLBlitCommandEncoder> blit = [cb blitCommandEncoder];
        [blit copyFromTexture:target sourceSlice:0 sourceLevel:0 sourceOrigin:MTLOriginMake(0, 0, 0)
                   sourceSize:MTLSizeMake((NSUInteger)width, (NSUInteger)height, 1) toBuffer:cap destinationOffset:0
       destinationBytesPerRow:stride destinationBytesPerImage:stride * (size_t)height];
        [blit endEncoding];
    }
    dispatch_semaphore_t sem = w->inflight;
    __unsafe_unretained GpxWindowObj* weakW = w;   // w outlives in-flight frames (destroy waits on the semaphore)
    double cpuMs = ticks_ms(now_ticks() - t0);
    const int isCapture = capture != NULL;
    uint64_t n = (uint64_t)GPX_COUNT(frames_presented, 0) + 1;   // provisional; final number assigned on completion
    uint64_t seq = w->timingWritten++;
    GpxFrameTiming* slotT = &w->timings[seq % GPX_TIMING_RING];
    os_unfair_lock_lock(&w->timingLock);
    *slotT = (GpxFrameTiming){0, cpuMs, -1.0, 0, 0, isCapture, 0};
    os_unfair_lock_unlock(&w->timingLock);
    uint64_t interval = w->intervalNs;
    int trace = gpx_trace_flags();
    uint64_t commitNs = gpx_uptime_ns();
    [cb addCompletedHandler:^(id<MTLCommandBuffer> done) {
        uint64_t frameNo = (uint64_t)GPX_COUNT(frames_presented, 1) + 1;
        double gpuMs = (done.GPUEndTime - done.GPUStartTime) * 1000.0;
        weakW->stats.gpu_start = done.GPUStartTime;
        weakW->stats.gpu_end = done.GPUEndTime;
        weakW->stats.frames_presented++;
        os_unfair_lock_lock(&weakW->timingLock);
        slotT->n = frameNo; slotT->gpu_ms = gpuMs; slotT->commit_ns = commitNs;
        os_unfair_lock_unlock(&weakW->timingLock);
        if (trace & GPX_TRACE_FRAMES) {
            if (interval) fprintf(stderr, "GPX_FRAME {\"n\":%llu,\"uptime_ns\":%llu,\"cpu_ms\":%.4f,\"gpu_ms\":%.4f,\"interval_ns\":%llu%s}\n",
                                  frameNo, commitNs, cpuMs, gpuMs, interval, isCapture ? ",\"capture\":true" : "");
            else fprintf(stderr, "GPX_FRAME {\"n\":%llu,\"uptime_ns\":%llu,\"cpu_ms\":%.4f,\"gpu_ms\":%.4f%s}\n",
                         frameNo, commitNs, cpuMs, gpuMs, isCapture ? ",\"capture\":true" : "");
            fflush(stderr);
        }
        dispatch_semaphore_signal(sem);
    }];
    (void)n;
    int32_t dw = width, dh = height; float scale = (float)w->window.backingScaleFactor;
    [drawable addPresentedHandler:^(id<MTLDrawable> d) {
        double pt = d.presentedTime;
        uint64_t pns = pt > 0 ? (uint64_t)(pt * 1e9) : 0;
        os_unfair_lock_lock(&weakW->timingLock);
        slotT->presented_ns = pns;
        uint64_t frameNo = slotT->n;
        os_unfair_lock_unlock(&weakW->timingLock);
        if (trace & GPX_TRACE_FRAMES) {
            fprintf(stderr, "GPX_PRESENTED {\"n\":%llu,\"presented_ns\":%s}\n", frameNo, pns ? [[NSString stringWithFormat:@"%llu", pns] UTF8String] : "null");
            fflush(stderr);
        }
        if (trace & GPX_TRACE_STARTUP) gpx_trace_first_present(commitNs, pns, "metal", dw, dh, scale);
    }];
    if (trace & GPX_TRACE_STARTUP) {
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 1000000000LL), dispatch_get_main_queue(), ^{
            gpx_trace_first_present(commitNs, 0, "metal", dw, dh, scale);
        });
    }
    BOOL sync = w->view.inLiveResize;
    w->metalLayer.presentsWithTransaction = sync;
    w->stats.cpu_encode_ms = cpuMs;
    w->stats.drawable_w = width; w->stats.drawable_h = height;
    if (sync) { [cb commit]; [cb waitUntilScheduled]; [drawable present]; }
    else { [cb presentDrawable:drawable]; [cb commit]; }
    if (capture) { [cb waitUntilCompleted]; *capture = cap; *cw = width; *ch = height; }
    return 1;
}

int32_t gpx_window_draw(void* p, const GpxFrame* f) {
    @autoreleasepool {
        GpxWindowObj* w = (__bridge GpxWindowObj*)p;
        if (!w || w->closed || !w->view) return 0;
        if (w->renderer == 1) {
            NSSize s = w->view.bounds.size; CGFloat sc = w->window.backingScaleFactor;
            GpxFrame fr = *f;
            fr.width = (int32_t)lround(s.width * sc); fr.height = (int32_t)lround(s.height * sc);
            size_t need = (size_t)fr.width * (size_t)fr.height * 4;
            if (need == 0) return 0;
            if (need > w->cgPixelsSize) { free(w->cgPixels); w->cgPixels = malloc(need); w->cgPixelsSize = need; }
            uint64_t t0 = now_ticks();
            gpx_cg_render_into(w->gpu, &fr, w->cgPixels, 0);
            w->cgW = fr.width; w->cgH = fr.height;
            CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
            CGDataProviderRef dp = CGDataProviderCreateWithData(NULL, w->cgPixels, need, NULL);
            CGImageRef img = CGImageCreate((size_t)fr.width, (size_t)fr.height, 8, 32, (size_t)fr.width * 4, cs,
                                           kCGImageAlphaPremultipliedLast | kCGBitmapByteOrder32Big, dp, NULL, false, kCGRenderingIntentDefault);
            // CGImage references the buffer; copy so the next frame can reuse cgPixels safely.
            CGImageRef copy = CGImageCreateCopy(img);
            [CATransaction begin]; [CATransaction setDisableActions:YES];
            w->cgLayer.contents = (__bridge id)copy;
            [CATransaction commit];
            CGImageRelease(copy); CGImageRelease(img); CGDataProviderRelease(dp); CGColorSpaceRelease(cs);
            w->stats.cpu_encode_ms = ticks_ms(now_ticks() - t0);
            w->stats.frames_presented++;
            w->stats.drawable_w = fr.width; w->stats.drawable_h = fr.height;
            uint64_t frameNo = (uint64_t)GPX_COUNT(frames_presented, 1) + 1;
            uint64_t now = gpx_uptime_ns();
            double cpuMs = w->stats.cpu_encode_ms;
            os_unfair_lock_lock(&w->timingLock);
            w->timings[w->timingWritten++ % GPX_TIMING_RING] = (GpxFrameTiming){frameNo, cpuMs, 0.0, now, 0, 0, 0};
            os_unfair_lock_unlock(&w->timingLock);
            int trace = gpx_trace_flags();
            if (trace & GPX_TRACE_FRAMES) { fprintf(stderr, "GPX_FRAME {\"n\":%llu,\"uptime_ns\":%llu,\"cpu_ms\":%.4f,\"gpu_ms\":null,\"renderer\":\"coregraphics\"}\n", frameNo, now, cpuMs); fflush(stderr); }
            if (trace & GPX_TRACE_STARTUP) gpx_trace_first_present(now, 0, "coregraphics", fr.width, fr.height, (float)sc);
            return 1;
        }
        if (w->renderer == 2) return 0;   // the external renderer presents
        CGSize ds = w->metalLayer.drawableSize;
        if (ds.width < 1 || ds.height < 1) return 0;
        dispatch_semaphore_wait(w->inflight, DISPATCH_TIME_FOREVER);
        int s = (w->slot + 1) % GPX_FRAMES_IN_FLIGHT;
        GpxFrameLayout layout = gpx_frame_layout(f);
        if (!w->buffers[s] || w->buffers[s].length < layout.total) {
            size_t cap = 64 * 1024; while (cap < layout.total) cap *= 2;
            w->buffers[s] = [w->gpu.device newBufferWithLength:cap options:MTLResourceStorageModeShared | MTLResourceCPUCacheModeWriteCombined];
        }
        gpx_frame_copy(f, &layout, (uint8_t*)w->buffers[s].contents);
        [w->lastBatches setLength:0];
        [w->lastBatches appendBytes:f->batches length:sizeof(GpxBatch) * (size_t)MAX(f->batch_count, 0)];
        w->lastLayout = layout;
        w->lastSurfaces = (__bridge GpxSurfaceHost*)f->surface_host;
        memcpy(w->lastClear, f->clear, sizeof(w->lastClear));
        w->slot = s; w->lastSlot = s; w->hasLastFrame = YES;
        if (!present_slot(w, s, NULL, NULL, NULL)) { dispatch_semaphore_signal(w->inflight); return 2; }
        return 1;
    }
}

int32_t gpx_window_capture(void* p, uint8_t* out, int32_t cap_bytes, int32_t* ow, int32_t* oh) {
    @autoreleasepool {
        GpxWindowObj* w = (__bridge GpxWindowObj*)p;
        if (!w || w->closed) return 0;
        if (w->renderer == 1) {
            if (!w->cgPixels) return 0;
            *ow = w->cgW; *oh = w->cgH;
            if (!out) return 1;
            if ((size_t)cap_bytes < (size_t)w->cgW * (size_t)w->cgH * 4) return 0;
            for (size_t i = 0; i < (size_t)w->cgW * (size_t)w->cgH; i++) {
                const uint8_t* s = w->cgPixels + i * 4; uint8_t* d = out + i * 4; uint8_t a = s[3];
                if (a == 0 || a == 255) { memcpy(d, s, 4); if (!a) d[0] = d[1] = d[2] = 0; continue; }
                for (int c = 0; c < 3; c++) d[c] = (uint8_t)MIN(255, (s[c] * 255 + a / 2) / a);
                d[3] = a;
            }
            return 1;
        }
        if (w->renderer == 2 || !w->hasLastFrame) return 0;
        if (!out) {
            CGSize ds = w->metalLayer.drawableSize;
            *ow = (int32_t)ds.width; *oh = (int32_t)ds.height;
            return 1;
        }
        if (!w->captureEnabled) gpx_window_set_capture(p, 1);
        dispatch_semaphore_wait(w->inflight, DISPATCH_TIME_FOREVER);
        id<MTLBuffer> buf = nil; int32_t cw = 0, ch = 0;
        if (!present_slot(w, w->lastSlot, &buf, &cw, &ch)) { dispatch_semaphore_signal(w->inflight); return 0; }
        *ow = cw; *oh = ch;
        if ((size_t)cap_bytes < (size_t)cw * (size_t)ch * 4) return 0;
        gpx_bgra_to_rgba_straight((const uint8_t*)buf.contents, (size_t)cw * 4, out, cw, ch);
        return 1;
    }
}

// ------------------------------------------------------------------------------------------------ synthetic input
void gpx_window_post_key(void* p, int32_t down, uint16_t code, uint32_t mods, int32_t rep,
                         const uint16_t* chars, int32_t clen, const uint16_t* unmod, int32_t ulen) {
    @autoreleasepool {
        GpxWindowObj* w = (__bridge GpxWindowObj*)p;
        if (!w || w->closed) return;
        NSString* c = gpx_str(chars, clen), *u = gpx_str(unmod, ulen);
        NSEvent* e = [NSEvent keyEventWithType:down ? NSEventTypeKeyDown : NSEventTypeKeyUp location:NSZeroPoint
                                 modifierFlags:ns_mods(mods) timestamp:NSProcessInfo.processInfo.systemUptime
                                  windowNumber:w->window.windowNumber context:nil characters:c
                   charactersIgnoringModifiers:u isARepeat:rep != 0 keyCode:code];
        GPX_COUNT(synthetic_posted, 1);
        w->syntheticKey = e; w->syntheticUnmod = u;
        [w->window sendEvent:e];
        w->syntheticKey = nil; w->syntheticUnmod = nil;
    }
}

void gpx_window_post_mouse(void* p, int32_t type, int32_t button, float x, float y, uint32_t mods, int32_t clicks) {
    @autoreleasepool {
        GpxWindowObj* w = (__bridge GpxWindowObj*)p;
        if (!w || w->closed) return;
        NSPoint inWin = [w->view convertPoint:NSMakePoint(x, y) toView:nil];
        NSEventType t;
        switch (type) {
            case GPX_EV_MOUSE_DOWN: t = button == 0 ? NSEventTypeLeftMouseDown : button == 1 ? NSEventTypeRightMouseDown : NSEventTypeOtherMouseDown; break;
            case GPX_EV_MOUSE_UP: t = button == 0 ? NSEventTypeLeftMouseUp : button == 1 ? NSEventTypeRightMouseUp : NSEventTypeOtherMouseUp; break;
            case GPX_EV_MOUSE_MOVE:
                t = button < 0 ? NSEventTypeMouseMoved : button == 0 ? NSEventTypeLeftMouseDragged
                  : button == 1 ? NSEventTypeRightMouseDragged : NSEventTypeOtherMouseDragged; break;
            case GPX_EV_MOUSE_EXIT: {
                NSEvent* e = [NSEvent enterExitEventWithType:NSEventTypeMouseExited location:inWin modifierFlags:ns_mods(mods)
                    timestamp:NSProcessInfo.processInfo.systemUptime windowNumber:w->window.windowNumber context:nil
                    eventNumber:0 trackingNumber:0 userData:NULL];
                GPX_COUNT(synthetic_posted, 1);
                [w->view mouseExited:e];   // tracking-area events are not routed through sendEvent:
                return;
            }
            default: return;
        }
        NSEvent* e = [NSEvent mouseEventWithType:t location:inWin modifierFlags:ns_mods(mods)
                                       timestamp:NSProcessInfo.processInfo.systemUptime windowNumber:w->window.windowNumber
                                         context:nil eventNumber:0 clickCount:clicks pressure:type == GPX_EV_MOUSE_DOWN ? 1.0f : 0.0f];
        GPX_COUNT(synthetic_posted, 1);
        if (t == NSEventTypeMouseMoved) [w->view mouseMoved:e];   // NSWindow only routes moves via tracking areas
        else [w->window sendEvent:e];
    }
}

void gpx_window_post_scroll(void* p, float x, float y, float dx, float dy, int32_t precise, int32_t phase, uint32_t mods) {
    @autoreleasepool {
        GpxWindowObj* w = (__bridge GpxWindowObj*)p;
        if (!w || w->closed) return;
        NSPoint inWin = [w->view convertPoint:NSMakePoint(x, y) toView:nil];
        NSPoint scr = [w->window convertPointToScreen:inWin];
        CGFloat primaryH = NSScreen.screens.count ? NSMaxY(NSScreen.screens[0].frame) : 0;
        CGEventRef ce = CGEventCreateScrollWheelEvent2(NULL, precise ? kCGScrollEventUnitPixel : kCGScrollEventUnitLine, 2,
                                                       (int32_t)lroundf(dy), (int32_t)lroundf(dx), 0);
        if (!ce) return;
        CGEventSetLocation(ce, CGPointMake(scr.x, primaryH - scr.y));
        CGEventSetFlags(ce, (CGEventFlags)ns_mods(mods));
        if (precise) {
            CGEventSetIntegerValueField(ce, kCGScrollWheelEventIsContinuous, 1);
            CGEventSetDoubleValueField(ce, kCGScrollWheelEventPointDeltaAxis1, dy);
            CGEventSetDoubleValueField(ce, kCGScrollWheelEventPointDeltaAxis2, dx);
            int64_t ph = phase == GPX_PHASE_STARTED ? 1 : phase == GPX_PHASE_ENDED ? 4 : 2;
            CGEventSetIntegerValueField(ce, kCGScrollWheelEventScrollPhase, ph);
        }
        NSEvent* e = [NSEvent eventWithCGEvent:ce];
        CFRelease(ce);
        GPX_COUNT(synthetic_posted, 1);
        [w->view scrollWheel:e];   // NSWindow routes scroll by hit-testing the real cursor position; deliver to our view
    }
}

void gpx_window_ime_insert_text(void* p, const uint16_t* t, int32_t len, int32_t has_range, GpxRange r) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p; if (!w || w->closed) return;
    NSRange rr = has_range ? NSMakeRange((NSUInteger)r.start, (NSUInteger)(r.end - r.start)) : NSMakeRange(NSNotFound, 0);
    [w->view insertText:gpx_str(t, len) replacementRange:rr];
}}
void gpx_window_ime_set_marked_text(void* p, const uint16_t* t, int32_t len, GpxRange sel, int32_t has_range, GpxRange r) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p; if (!w || w->closed) return;
    NSRange rr = has_range ? NSMakeRange((NSUInteger)r.start, (NSUInteger)(r.end - r.start)) : NSMakeRange(NSNotFound, 0);
    [w->view setMarkedText:gpx_str(t, len) selectedRange:NSMakeRange((NSUInteger)sel.start, (NSUInteger)(sel.end - sel.start)) replacementRange:rr];
}}
void gpx_window_ime_unmark(void* p) { @autoreleasepool { GpxWindowObj* w = (__bridge GpxWindowObj*)p; if (!w || w->closed) return; [w->view unmarkText]; }}
int32_t gpx_window_ime_first_rect(void* p, GpxRange r, GpxRect* out) {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return 0;
    NSRect rect = [w->view firstRectForCharacterRange:NSMakeRange((NSUInteger)r.start, (NSUInteger)(r.end - r.start)) actualRange:NULL];
    *out = (GpxRect){(float)rect.origin.x, (float)rect.origin.y, (float)rect.size.width, (float)rect.size.height};
    return NSIsEmptyRect(rect) && rect.origin.x == 0 && rect.origin.y == 0 ? 0 : 1;
}

void* gpx_window_metal_layer(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    return w && w->metalLayer ? (__bridge void*)w->metalLayer : NULL;
}}

int32_t gpx_window_use_builtin_metal(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || !w->metalLayer || !w->gpu) return 0;
    w->metalLayer.device = w->gpu.device;
    w->metalLayer.pixelFormat = MTLPixelFormatBGRA8Unorm;
    w->metalLayer.framebufferOnly = !w->captureEnabled;
    w->renderer = 0;
    [w sizeChanged];
    return 1;
}}


// ------------------------------------------------------------------------------------------------ geometry / displays (PARITY 2.1)
// Cocoa screen space has its origin at the bottom-left of the primary display (screens[0]) with y up; Gpx uses top-left, y down.
_Static_assert(sizeof(GpxWindowState) == 56, "GpxWindowState layout");
_Static_assert(sizeof(GpxDisplay) == 48, "GpxDisplay layout");
static CGFloat primary_height(void) { NSArray<NSScreen*>* s = NSScreen.screens; return s.count ? NSMaxY(s[0].frame) : 0; }
static GpxRect to_top_left(NSRect r) { return (GpxRect){(float)r.origin.x, (float)(primary_height() - NSMaxY(r)), (float)r.size.width, (float)r.size.height}; }
static uint32_t screen_id(NSScreen* s) { NSNumber* n = s.deviceDescription[@"NSScreenNumber"]; return n ? n.unsignedIntValue : 0; }

void gpx_window_state(void* p, GpxWindowState* out) { @autoreleasepool {
    memset(out, 0, sizeof(*out));
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || !w->window) return;
    NSWindow* win = w->window;
    out->frame = to_top_left(win.frame);
    out->content = to_top_left([win contentRectForFrameRect:win.frame]);
    out->display_id = win.screen ? screen_id(win.screen) : 0;
    out->fullscreen = (win.styleMask & NSWindowStyleMaskFullScreen) ? 1 : 0;
    out->minimized = win.isMiniaturized ? 1 : 0;
    out->zoomed = win.isZoomed ? 1 : 0;
    out->visible = win.isVisible ? 1 : 0;
    out->can_fullscreen = (win.collectionBehavior & NSWindowCollectionBehaviorFullScreenPrimary) ? 1 : 0;
}}
// Content rect the window returns to from zoom/fullscreen (screen top-left coords). 0 = not zoomed/fullscreen or not known: use the current one.
int32_t gpx_window_restore_content(void* p, GpxRect* out) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || !w->window || !w->hasRestore) return 0;
    NSWindow* win = w->window;
    if (!win.isZoomed && !(win.styleMask & NSWindowStyleMaskFullScreen)) return 0;
    *out = to_top_left(w->restoreContent);
    return 1;
}}
void gpx_system_bell(void) { @autoreleasepool { NSBeep(); }}
void gpx_window_toggle_fullscreen(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    [w->window toggleFullScreen:nil];
}}
// ---- lane M5: toggle_simple_fullscreen primitives (behaviour from gpui_macos window.rs; the plan and the app-wide presentation-option
// count live in MacWindow.SimpleFullscreen.cs).
static GpxNSRect gpx_ns_rect(NSRect r) { return (GpxNSRect){ r.origin.x, r.origin.y, r.size.width, r.size.height }; }
int32_t gpx_window_style_frame(void* p, uint64_t* mask, GpxNSRect* frame, GpxNSRect* screen) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !w->window.screen || !mask || !frame || !screen) return 0;
    *mask = (uint64_t)w->window.styleMask;
    *frame = gpx_ns_rect(w->window.frame);
    *screen = gpx_ns_rect(w->window.screen.frame);
    return 1;
}}
void gpx_window_apply_style_frame(void* p, uint64_t mask, const GpxNSRect* r) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !r) return;
    NSWindow* win = w->window;
    win.styleMask = (NSWindowStyleMask)mask;
    [win setFrame:NSMakeRect(r->x, r->y, r->w, r->h) display:YES];
    // Assigning styleMask can leave the window no longer key and our view no longer first responder, so both are set again here.
    // Background windows are not brought forward; with GPX_NO_ACTIVATE the window is ordered front without becoming key.
    if (!w->background) { if (g_gpx_front_regardless) [win orderFrontRegardless]; else [win makeKeyAndOrderFront:nil]; }
    [win makeFirstResponder:w->view];
    position_traffic_lights(w);
}}
uint64_t gpx_app_presentation_options(void) { @autoreleasepool { return (uint64_t)NSApp.presentationOptions; }}
void gpx_app_set_presentation_options(uint64_t options) { @autoreleasepool {
    @try { NSApp.presentationOptions = (NSApplicationPresentationOptions)options; }
    @catch (NSException* e) { NSLog(@"gpx: presentationOptions %llu rejected: %@", (unsigned long long)options, e.reason); }
}}
void gpx_window_set_content_origin(void* p, float x, float y) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    NSRect content = [w->window contentRectForFrameRect:w->window.frame];
    content.origin = NSMakePoint(x, primary_height() - y - content.size.height);
    [w->window setFrame:[w->window frameRectForContentRect:content] display:YES];
}}
int32_t gpx_displays(GpxDisplay* out, int32_t max) { @autoreleasepool {
    NSArray<NSScreen*>* screens = NSScreen.screens;
    int32_t n = 0;
    for (NSScreen* s in screens) {
        if (n >= max) break;
        GpxDisplay* d = &out[n];
        d->id = screen_id(s);
        d->is_primary = n == 0 ? 1 : 0;
        d->bounds = to_top_left(s.frame);
        d->visible_bounds = to_top_left(s.visibleFrame);
        d->scale = (float)s.backingScaleFactor;
        d->refresh_hz = (float)s.maximumFramesPerSecond;
        n++;
    }
    return n;
}}

int32_t gpx_window_appearance(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    return w && w->window ? gpx_appearance_code(w->window.effectiveAppearance) : gpx_app_appearance();
}}

// ---------------------------------------------------------------- accessibility (PARITY 3.4)
int32_t gpx_view_ax_action(NSView* v, NSString* nodeId, int32_t action) {
    if (![v isKindOfClass:GpxView.class]) return 0;
    GpxWindowObj* w = ((GpxView*)v).owner;
    if (!w || w->closed || !w->ready || !g_gpx_cb.ax_action || !nodeId) return 0;
    NSUInteger n = nodeId.length;
    unichar* buf = malloc(MAX(n, 1) * sizeof(unichar));
    [nodeId getCharacters:buf range:NSMakeRange(0, n)];
    int32_t r = g_gpx_cb.ax_action(w->ctx, (const uint16_t*)buf, (int32_t)n, action);
    free(buf);
    return r;
}
void gpx_window_ax_update(void* p, const GpxAxNode* nodes, int32_t count, const uint16_t* strings, int32_t focused) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !w->view) return;
    if (!w->ax) w->ax = [GpxAxTree new];
    gpx_ax_apply(w->ax, w->view, nodes, count, strings, focused);
}}
static int32_t put_utf16(NSString* s, uint16_t* out, int32_t cap) {
    if (!s) s = @"";
    NSUInteger n = MIN((NSUInteger)MAX(cap, 0), s.length);
    if (out && n) [s getCharacters:(unichar*)out range:NSMakeRange(0, n)];
    return (int32_t)s.length;
}
int32_t gpx_window_ax_dump(void* p, uint16_t* out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !w->view) return 0;
    return put_utf16(gpx_ax_dump(w->view), out, cap);
}}
int32_t gpx_window_ax_perform(void* p, const uint16_t* label, int32_t len, int32_t action) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !w->view) return -2;
    id e = gpx_ax_find_label(w->view, gpx_str(label, len));
    return e ? gpx_ax_perform(e, action) : -2;
}}
int32_t gpx_window_ax_hit(void* p, float x, float y, uint16_t* out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !w->view) return 0;
    NSPoint screen = [w->window convertPointToScreen:[w->view convertPoint:NSMakePoint(x, y) toView:nil]];
    id hit = [w->view accessibilityHitTest:screen];
    return put_utf16(hit == w->view ? @"<view>" : ([hit accessibilityLabel] ?: @"<unlabelled>"), out, cap);
}}
uint64_t gpx_window_ax_element(void* p, const uint16_t* label, int32_t len) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !w->view) return 0;
    return (uint64_t)(uintptr_t)(__bridge void*)gpx_ax_find_label(w->view, gpx_str(label, len));
}}
void gpx_window_ax_stats(void* p, int32_t* o) {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    GpxAxTree* t = w ? w->ax : nil;
    o[0] = t.updates; o[1] = t.layoutNotes; o[2] = t.focusNotes; o[3] = t.valueNotes; o[4] = t.destroyedNotes;
}
// Upstream: gpui_macos window.rs show_character_palette. The chosen character arrives through insertText: (NSTextInputClient).
// Moves the window's top-left to (x, y) in screen coordinates (top-left of the primary display, y down). windowDidMove: follows.
void gpx_window_set_origin(void* p, float x, float y) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    CGFloat primaryH = NSScreen.screens.count ? NSScreen.screens[0].frame.size.height : 0;
    [w->window setFrameTopLeftPoint:NSMakePoint(x, primaryH - y)];
}}

int32_t gpx_window_drag_paths(void* p, uint16_t* out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || !w->dragPaths) return 0;
    NSString* joined = [w->dragPaths componentsJoinedByString:[NSString stringWithFormat:@"%C", (unichar)0]];
    int32_t n = (int32_t)joined.length;
    if (out && cap >= n) [joined getCharacters:(unichar*)out range:NSMakeRange(0, (NSUInteger)n)];
    return n;
}}

int32_t gpx_window_simulate_file_drop(void* p, int32_t phase, float x, float y, const uint16_t* paths, int32_t len,
                                      const uint16_t* pasteboard, int32_t pasteboard_len) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return 0;
    NSArray<NSString*>* list = nil;
    if (phase == GPX_DROP_ENTERED) {
        if (pasteboard_len <= 0) return 0;   // never the general pasteboard
        NSPasteboard* pb = [NSPasteboard pasteboardWithName:gpx_str(pasteboard, pasteboard_len)];
        [pb clearContents];
        NSMutableArray* urls = [NSMutableArray array];
        for (NSString* s in [gpx_str(paths, len) componentsSeparatedByString:[NSString stringWithFormat:@"%C", (unichar)0]]) if (s.length) [urls addObject:[NSURL fileURLWithPath:s]];
        [pb writeObjects:urls];
        list = file_paths_from_pasteboard(pb);
        [pb releaseGlobally];
    }
    return send_file_drop(w, phase, NSMakePoint(x, y), list);
}}

int32_t gpx_window_simulate_gesture(void* p, int32_t kind, float x, float y, float value, int32_t arg, uint32_t mods) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return 0;
    if (kind == GPX_EV_PRESSURE) return send_pressure(w, NSMakePoint(x, y), value, arg, mods);
    if (kind == GPX_EV_MAGNIFY) return send_magnify(w, NSMakePoint(x, y), value, (NSEventPhase)arg, mods);
    return 0;
}}

void gpx_window_show_character_palette(void* p) { @autoreleasepool { [NSApp orderFrontCharacterPalette:nil]; } }
void gpx_window_occlusion_stats(void* p, int32_t* out3) {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    out3[0] = w ? w->occlusionEvents : 0; out3[1] = w ? w->occlusionRedraws : 0;
    out3[2] = w && !w->closed ? ((w->window.occlusionState & NSWindowOcclusionStateVisible) ? 1 : 0) : 0;
}
// Test helper: posts NSWindowDidChangeOcclusionStateNotification for this window (as the window server would).
void gpx_window_post_occlusion_change(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (w && !w->closed) [NSNotificationCenter.defaultCenter postNotificationName:NSWindowDidChangeOcclusionStateNotification object:w->window];
}}
// ---------------------------------------------------------------- window chrome (PARITY 3.2)
void gpx_window_set_background_appearance(void* p, int32_t a) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (w && !w->closed) apply_background(w, a < 0 || a > 2 ? 0 : a);
}}
int32_t gpx_window_start_move(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || w->pressedButton < 0 || !w->lastMouseDown) return 0;
    [w->window performWindowDragWithEvent:w->lastMouseDown];
    return 1;
}}
void gpx_window_set_edited(void* p, int32_t e) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (w && !w->closed) w->window.documentEdited = e != 0;
}}
int32_t gpx_window_chrome(void* p, uint16_t* out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return 0;
    NSWindow* win = w->window;
    NSButton* close = [win standardWindowButton:NSWindowCloseButton];
    NSString* closeAt = @"none";
    if (close && !close.hidden) {
        NSRect r = [close convertRect:close.bounds toView:nil];   // window base coords, bottom-left origin
        closeAt = [NSString stringWithFormat:@"%.0f,%.0f", r.origin.x, win.frame.size.height - NSMaxY(r)];
    }
    NSString* level = win.level == NSPopUpMenuWindowLevel ? @"popup" : win.level == NSFloatingWindowLevel ? @"floating"
                    : win.level == NSNormalWindowLevel ? @"normal" : [NSString stringWithFormat:@"%ld", (long)win.level];
    NSString* s = [NSString stringWithFormat:
        @"appearance=%d;opaque=%d;bg_alpha=%.2f;layer_opaque=%d;effect=%d;view_parent=%@;titled=%d;fullsize=%d;titlebar_transparent=%d;"
         "title_hidden=%d;close=%@;level=%@;edited=%d;movable=%d;first_responder_is_view=%d;miniaturizable=%d;minimize_button=%d;"
         "tabbing_id=%@;tabbing_mode=%ld;zoomed=%d",
        w->appearance, win.isOpaque, win.backgroundColor.alphaComponent, (w->metalLayer ?: w->cgLayer).isOpaque,
        w->effect != nil, NSStringFromClass(w->view.superview.class),
        (win.styleMask & NSWindowStyleMaskTitled) != 0, (win.styleMask & NSWindowStyleMaskFullSizeContentView) != 0,
        win.titlebarAppearsTransparent, win.titleVisibility == NSWindowTitleHidden, closeAt, level, win.isDocumentEdited, win.isMovable,
        win.firstResponder == w->view, (win.styleMask & NSWindowStyleMaskMiniaturizable) != 0,
        [win standardWindowButton:NSWindowMiniaturizeButton].isEnabled, win.tabbingIdentifier, (long)win.tabbingMode, win.isZoomed];
    // M2 (lead) keys.
    CAMetalLayer* ml = w->metalLayer;
    NSString* csName = ml && ml.colorspace ? (__bridge_transfer NSString*)CGColorSpaceCopyName(ml.colorspace) : @"none";
    s = [s stringByAppendingFormat:@";title=%@;represented=%@;titlebar_hidden=%d;colorspace=%@;tabbed=%lu;tab_bar=%d;sheet=%d;kind=%d;"
         "closable=%d;resizable=%d;fullscreen_primary=%d;traffic=%@",
        win.title, win.representedFilename.length ? win.representedFilename : @"", w->titlebarHidden, csName,
        (unsigned long)win.tabbedWindows.count, win.tabGroup.isTabBarVisible, win.isSheet, w->kind,
        (win.styleMask & NSWindowStyleMaskClosable) != 0, (win.styleMask & NSWindowStyleMaskResizable) != 0,
        (win.collectionBehavior & NSWindowCollectionBehaviorFullScreenPrimary) != 0,
        w->hasTraffic ? [NSString stringWithFormat:@"%.0f,%.0f", w->trafficPos.x, w->trafficPos.y] : @"default"];
    // lane M keys: window class, panel flags, collection/animation behavior, key/main eligibility, selected tab of the group.
    NSWindowCollectionBehavior cb = win.collectionBehavior;
    s = [s stringByAppendingFormat:@";class=%@;nonactivating=%d;hides_on_deactivate=%d;all_spaces=%d;fullscreen_aux=%d;animation=%ld;can_key=%d;"
         "can_main=%d;selected_tab=%d",
        [win isKindOfClass:NSPanel.class] ? @"panel" : @"window", (win.styleMask & NSWindowStyleMaskNonactivatingPanel) != 0,
        win.hidesOnDeactivate, (cb & NSWindowCollectionBehaviorCanJoinAllSpaces) != 0, (cb & NSWindowCollectionBehaviorFullScreenAuxiliary) != 0,
        (long)win.animationBehavior, win.canBecomeKeyWindow, win.canBecomeMainWindow,
        win.tabGroup ? (win.tabGroup.selectedWindow == win) : 1];
    // lane M2 keys (A3 WindowOptions audit): content min size, shown, key, background color (sRGB), content frame in Gpx screen coords.
    NSColor* bg = [win.backgroundColor colorUsingColorSpace:NSColorSpace.sRGBColorSpace];
    NSRect content = [win contentRectForFrameRect:win.frame];
    NSRect screen0 = NSScreen.screens.count ? NSScreen.screens[0].frame : NSZeroRect;
    s = [s stringByAppendingFormat:@";min=%.0fx%.0f;visible=%d;key=%d;bg=%.3f,%.3f,%.3f,%.3f;content=%.0f,%.0f,%.0fx%.0f;renderer=%d",
        win.contentMinSize.width, win.contentMinSize.height, win.isVisible, win.isKeyWindow,
        bg ? bg.redComponent : -1, bg ? bg.greenComponent : -1, bg ? bg.blueComponent : -1, bg ? bg.alphaComponent : -1,
        content.origin.x, NSMaxY(screen0) - NSMaxY(content), content.size.width, content.size.height, w->renderer];
    // lane M5 keys: app-owned titlebar drag and the rect the view reports to AppKit for it, whether AppKit's NSView has that hook,
    // sheet relations (titles), style mask.
    NSRect opaque = [w->view _opaqueRectForWindowMoveWhenInTitlebar];
    NSWindow* sp = win.sheetParent; NSWindow* att = win.attachedSheet;
    s = [s stringByAppendingFormat:@";app_owns_titlebar_drag=%d;titlebar_opaque_rect=%.0f,%.0f,%.0fx%.0f;appkit_titlebar_hook=%d;"
         "sheet_parent=%@;attached_sheet=%@;style_mask=%lu",
        w->appOwnsTitlebarDrag, opaque.origin.x, opaque.origin.y, opaque.size.width, opaque.size.height,
        [NSView instancesRespondToSelector:@selector(_opaqueRectForWindowMoveWhenInTitlebar)] ? 1 : 0,
        sp ? sp.title : @"-", att ? att.title : @"-", (unsigned long)win.styleMask];
    return put_utf16(s, out, cap);
}}


// ---------------------------------------------------------------- window.prompt (PARITY 3.3.4, A2)
// An NSAlert run as a sheet on the window. Behaviour follows gpui_macos window.rs fn prompt: alert style from the level, buttons in
// the order given, the Cancel button gets Escape, initial focus on the last non-cancel button after the first. Original code.
// The completion reports the answer's index (button tag - NSAlertFirstButtonReturn), or -1 when the sheet ends any other way.
void* gpx_alert_create(int32_t level, const uint16_t* msg, int32_t mlen, const uint16_t* detail, int32_t dlen,
                       const uint16_t* labels, const int32_t* lens, const int32_t* kinds, int32_t count) { @autoreleasepool {
    NSAlert* a = [[NSAlert alloc] init];
    a.alertStyle = level == 2 ? NSAlertStyleCritical : level == 1 ? NSAlertStyleWarning : NSAlertStyleInformational;
    a.messageText = gpx_str(msg, mlen);
    if (dlen > 0 && detail) a.informativeText = gpx_str(detail, dlen);
    int32_t focus = -1;
    for (int32_t i = count - 1; i > 0; i--) if (kinds[i] != 1) { focus = i; break; }
    NSButton* focusButton = nil;
    int32_t off = 0;
    for (int32_t i = 0; i < count; i++) {
        NSButton* b = [a addButtonWithTitle:gpx_str(labels + off, lens[i])];
        off += lens[i];
        b.tag = NSAlertFirstButtonReturn + i;
        if (kinds[i] == 1) b.keyEquivalent = @"\e";
        else if (i == focus) focusButton = b;
    }
    if (focusButton) a.window.initialFirstResponder = focusButton;
    return (__bridge_retained void*)a;
}}

int32_t gpx_alert_describe(void* p, uint16_t* out, int32_t cap) { @autoreleasepool {
    NSAlert* a = (__bridge NSAlert*)p;
    if (!a) return 0;
    NSMutableArray<NSString*>* buttons = [NSMutableArray array];
    for (NSButton* b in a.buttons)
        [buttons addObject:[NSString stringWithFormat:@"%@#%ld%@", b.title, (long)(b.tag - NSAlertFirstButtonReturn),
            [b.keyEquivalent isEqualToString:@"\e"] ? @"(esc)"
                : ([b.keyEquivalent isEqualToString:@"\r"] || (a.window.defaultButtonCell && b.cell == a.window.defaultButtonCell)) ? @"(return)" : @""]];
    NSWindow* sheet = a.window;
    NSView* focus = (NSView*)sheet.initialFirstResponder;
    NSString* focusTitle = [focus isKindOfClass:NSButton.class] ? ((NSButton*)focus).title : @"";
    NSString* s = [NSString stringWithFormat:@"style=%ld;message=%@;detail=%@;buttons=%@;focus=%@;sheet=%d;parent=%d",
        (long)a.alertStyle, a.messageText, a.informativeText ?: @"", [buttons componentsJoinedByString:@"|"], focusTitle,
        sheet.isSheet ? 1 : 0, sheet.sheetParent != nil ? 1 : 0];
    return put_utf16(s, out, cap);
}}

int32_t gpx_alert_begin(void* window, void* p, void* ctx) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)window;
    NSAlert* a = (__bridge NSAlert*)p;
    if (!w || w->closed || !w->window || !a) return 0;
    NSInteger n = (NSInteger)a.buttons.count;
    [a beginSheetModalForWindow:w->window completionHandler:^(NSModalResponse r) {
        NSInteger ix = r - NSAlertFirstButtonReturn;
        int32_t index = ix >= 0 && ix < n ? (int32_t)ix : -1;
        (void)a;   // the block keeps the alert alive until the sheet ends
        if (g_gpx_cb.alert_done) g_gpx_cb.alert_done(ctx, index);
    }];
    return 1;
}}

int32_t gpx_alert_click(void* p, int32_t index) { @autoreleasepool {
    NSAlert* a = (__bridge NSAlert*)p;
    if (!a || index < 0 || index >= (int32_t)a.buttons.count || !a.window.sheetParent) return 0;
    [a.buttons[(NSUInteger)index] performClick:nil];
    return 1;
}}

int32_t gpx_alert_key(void* p, uint16_t ch) { @autoreleasepool {
    NSAlert* a = (__bridge NSAlert*)p;
    if (!a || !a.window.sheetParent) return 0;
    NSString* c = [NSString stringWithCharacters:&ch length:1];
    NSEvent* e = [NSEvent keyEventWithType:NSEventTypeKeyDown location:NSZeroPoint modifierFlags:0 timestamp:0
                                windowNumber:a.window.windowNumber context:nil characters:c charactersIgnoringModifiers:c
                                   isARepeat:NO keyCode:ch == 27 ? 53 : ch == 13 ? 36 : 0];
    // Escape reaches the Cancel button this way. Return (the default button) is only handled by a key window, and a test sheet of an
    // inactive app is not key, so Return is not driven here.
    return [a.window performKeyEquivalent:e] ? 1 : 0;
}}

void gpx_alert_abort(void* p) { @autoreleasepool {
    NSAlert* a = (__bridge NSAlert*)p;
    NSWindow* parent = a.window.sheetParent;
    if (parent) [parent endSheet:a.window returnCode:NSModalResponseAbort];
}}

void gpx_alert_release(void* p) { if (p) CFRelease(p); }


// ---------------------------------------------------------------- M2 window chrome (lead, 2026-12-06)
// Behaviour follows gpui_macos window.rs @7c643f45 (get_title, set_document_path, titlebar_double_click, set_traffic_light_position,
// set_native_titlebar_visibility, tabbed_windows, tab_bar_visible, merge_all_windows, move_tab_to_new_window,
// toggle_window_tab_overview, request_attention, native_window_state, restore_native_window_state); implementation is original and uses
// public AppKit API only (upstream's private _zoomFill: and its unarchiver subclass are not used).
int32_t gpx_window_get_title(void* p, uint16_t* out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || !w->window) return 0;
    return put_utf16(w->window.title ?: @"", out, cap);
}}
void gpx_window_set_document_path(void* p, const uint16_t* path, int32_t len) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    w->window.representedFilename = len > 0 ? gpx_str(path, len) : @"";
    position_traffic_lights(w);   // AppKit re-lays the titlebar when the proxy icon changes (upstream moves the buttons again too)
}}
int32_t gpx_window_get_document_path(void* p, uint16_t* out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || !w->window) return 0;
    return put_utf16(w->window.representedFilename ?: @"", out, cap);
}}
// The user's titlebar double-click setting (System Settings > Desktop & Dock), read-only: NSGlobalDomain "AppleActionOnDoubleClick"
// ("Maximize", "Fill", "Minimize", "None"); "" when it was never set.
int32_t gpx_titlebar_double_click_action(uint16_t* out, int32_t cap) { @autoreleasepool {
    NSDictionary* d = [NSUserDefaults.standardUserDefaults persistentDomainForName:NSGlobalDomain];
    id v = d[@"AppleActionOnDoubleClick"];
    return put_utf16([v isKindOfClass:NSString.class] ? (NSString*)v : @"", out, cap);
}}
void gpx_window_set_traffic_light_position(void* p, float x, float y) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || w->kind == 1) return;
    w->hasTraffic = 1; w->trafficPos = NSMakePoint(x, y);
    position_traffic_lights(w);
}}
// The view that holds the titlebar (class NSTitlebarContainerView) is found from the close button, as upstream does; hiding it hides
// the title and the buttons together.
static NSView* titlebar_container(NSWindow* win) {
    NSView* v = [win standardWindowButton:NSWindowCloseButton];
    while (v && ![NSStringFromClass(v.class) isEqualToString:@"NSTitlebarContainerView"]) v = v.superview;
    return v;
}
void gpx_window_set_native_titlebar_visible(void* p, int32_t visible) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    w->titlebarHidden = visible == 0;
    titlebar_container(w->window).hidden = w->titlebarHidden;
}}
int32_t gpx_window_titlebar_container_hidden(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    NSView* c = w && w->window ? titlebar_container(w->window) : nil;
    return c ? (c.isHidden ? 1 : 0) : -1;
}}
// Tabs: ctx (the GCHandle the window was created with) of each Gpx window in this window's tab group, tab order. -1 = not tabbed (nil).
int32_t gpx_window_tabbed_windows(void* p, void** out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return -1;
    NSArray<NSWindow*>* tabs = w->window.tabbedWindows;
    if (!tabs) return -1;
    int32_t n = 0;
    for (NSWindow* t in tabs) {
        if (![t.delegate isKindOfClass:GpxWindowObj.class]) continue;
        if (out && n < cap) out[n] = ((GpxWindowObj*)t.delegate)->ctx;
        n++;
    }
    return n;
}}
int32_t gpx_window_tab_bar_visible(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    return w && !w->closed && w->window.tabGroup.isTabBarVisible ? 1 : 0;
}}
// Asynchronous like upstream (dispatched to the main queue), so the call is safe from inside an AppKit callback.
void gpx_window_merge_all_windows(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    NSWindow* win = w->window;
    dispatch_async(dispatch_get_main_queue(), ^{ [win mergeAllWindows:nil]; });
}}
void gpx_window_move_tab_to_new_window(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed) return;
    NSWindow* win = w->window;
    BOOL bg = w->background, regardless = g_gpx_front_regardless != 0;
    dispatch_async(dispatch_get_main_queue(), ^{
        [win moveTabToNewWindow:nil];
        // Upstream makes the moved window key and orders it front. Gpx keeps its no-activation modes: background windows stay where
        // they are, GPX_NO_ACTIVATE windows are ordered front without taking focus.
        if (bg) return;
        if (regardless) [win orderFrontRegardless]; else [win makeKeyAndOrderFront:nil];
    });
}}
void gpx_window_toggle_tab_overview(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (w && !w->closed) [w->window toggleTabOverview:nil];
}}
void gpx_window_request_attention(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || w->window.isKeyWindow) return;   // upstream: nothing when the window is active
    [NSApp requestUserAttention:NSInformationalRequest];
}}
// Focus diagnostics (lane M): app activation and the key/main windows as AppKit reports them, for tests that must tell what an
// inactive (GPX_NO_ACTIVATE) app is and is not given. Read-only.
int32_t gpx_app_focus_state(uint16_t* out, int32_t cap) { @autoreleasepool {
    NSWindow* key = NSApp.keyWindow; NSWindow* main = NSApp.mainWindow;
    NSRunningApplication* front = NSWorkspace.sharedWorkspace.frontmostApplication;
    NSString* s = [NSString stringWithFormat:@"app_active=%d;key=%@;main=%@;front_is_self=%d;policy=%ld;activations=%d;dropped_requests=%d",
        NSApp.isActive ? 1 : 0, key ? key.title : @"-", main ? main.title : @"-",
        front.processIdentifier == NSProcessInfo.processInfo.processIdentifier ? 1 : 0, (long)NSApp.activationPolicy,
        gpx_app_activation_count(), gpx_app_activation_requests_dropped()];
    return put_utf16(s, out, cap);
}}
int32_t gpx_window_visibility(void* p) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    return w && !w->closed && (w->window.occlusionState & NSWindowOcclusionStateVisible) ? 1 : 0;
}}
// Archiver delegate (public NSKeyedArchiverDelegate API): drops the objects that don't adopt NSSecureCoding (the window and its views),
// so encoding succeeds and still holds the frame, as upstream's delegate does.
@interface GpxStateArchiverDelegate : NSObject <NSKeyedArchiverDelegate>
@end
@implementation GpxStateArchiverDelegate
- (id)archiver:(NSKeyedArchiver*)archiver willEncodeObject:(id)object {
    return [object isKindOfClass:NSView.class] || [object isKindOfClass:NSWindow.class] ? nil : object;
}
@end
// Restorable state (keyed archive of -[NSWindow encodeRestorableStateWithCoder:]). Returns the byte count (copied when it fits cap),
// -1 when the window is fullscreen or encoding failed.
int32_t gpx_window_native_state(void* p, uint8_t* out, int32_t cap) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || (w->window.styleMask & NSWindowStyleMaskFullScreen)) return -1;
    NSKeyedArchiver* a = [[NSKeyedArchiver alloc] initRequiringSecureCoding:YES];
    GpxStateArchiverDelegate* del = [GpxStateArchiverDelegate new];
    a.delegate = del;
    @try { [w->window encodeRestorableStateWithCoder:a]; [a finishEncoding]; }
    @catch (NSException* e) { a.delegate = nil; return -1; }
    a.delegate = nil;
    NSData* d = a.encodedData;
    if (!d || d.length > INT32_MAX) return -1;
    if (out && (NSUInteger)cap >= d.length) memcpy(out, d.bytes, d.length);
    return (int32_t)d.length;
}}
int32_t gpx_window_restore_native_state(void* p, const uint8_t* data, int32_t len) { @autoreleasepool {
    GpxWindowObj* w = (__bridge GpxWindowObj*)p;
    if (!w || w->closed || !data || len <= 0) return 0;
    NSError* err = nil;
    NSKeyedUnarchiver* u = [[NSKeyedUnarchiver alloc] initForReadingFromData:[NSData dataWithBytes:data length:(NSUInteger)len] error:&err];
    if (!u) return 0;
    @try { [w->window restoreStateWithCoder:u]; }
    @catch (NSException* e) { return 0; }
    return u.error ? 0 : 1;
}}
