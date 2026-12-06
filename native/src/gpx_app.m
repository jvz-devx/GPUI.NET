// NSApplication lifecycle, main-thread dispatch, menus, clipboard, cursors (agent A).
// Behavior mirrors gpui_macos/src/platform.rs (run loop ownership, quit via applicationShouldTerminate,
// reopen on Dock click, menu items dispatching actions); implementation is original.
#import "gpx_internal.h"
#import <AppKit/AppKit.h>
#include <pthread.h>

@interface GpxAppDelegate : NSObject <NSApplicationDelegate>
@end

static GpxAppDelegate* g_delegate;
int32_t g_gpx_front_regardless;   // visible-but-not-activated mode (GPX_NO_ACTIVATE=1 + GPX_BACKGROUND=0)
void gpx_app_set_front_regardless(int32_t on) { g_gpx_front_regardless = on; }
static BOOL g_quitting;

static void gpx_stop_run_loop(void) {
    [NSApp stop:nil];
    // stop: takes effect after the next event; post a dummy one so Run returns now.
    NSEvent* e = [NSEvent otherEventWithType:NSEventTypeApplicationDefined location:NSZeroPoint modifierFlags:0
                                   timestamp:0 windowNumber:0 context:nil subtype:0 data1:0 data2:0];
    [NSApp postEvent:e atStart:NO];
}

@implementation GpxAppDelegate
- (void)applicationDidFinishLaunching:(NSNotification*)n {
    if (g_gpx_cb.app_did_finish_launching) g_gpx_cb.app_did_finish_launching();
}
- (NSApplicationTerminateReply)applicationShouldTerminate:(NSApplication*)sender {
    // Cmd-Q / Quit menu: let managed code run its quit handlers, then return from gpx_app_run instead of exit().
    gpx_app_quit();
    return NSTerminateCancel;
}
- (BOOL)applicationShouldHandleReopen:(NSApplication*)sender hasVisibleWindows:(BOOL)flag {
    if (!flag && g_gpx_cb.app_reopen) g_gpx_cb.app_reopen();
    return YES;
}
- (BOOL)applicationSupportsSecureRestorableState:(NSApplication*)app { return YES; }
- (void)gpxMenuItem:(NSMenuItem*)item {
    if (g_gpx_cb.app_menu_action) g_gpx_cb.app_menu_action((int32_t)item.tag);
}
// Enabled state of app-action items (upstream: validate_app_menu_command → on_validate_app_menu_command). OS items keep AppKit's
// own validation through the responder chain.
- (BOOL)validateMenuItem:(NSMenuItem*)item {
    if (item.action == @selector(gpxMenuItem:) && g_gpx_cb.menu_validate) return g_gpx_cb.menu_validate((int32_t)item.tag) != 0;
    return YES;
}
@end

void gpx_app_init(int32_t policy) {
    @autoreleasepool {
        [NSApplication sharedApplication];
        NSApplicationActivationPolicy p = policy == 1 ? NSApplicationActivationPolicyAccessory
                                        : policy == 2 ? NSApplicationActivationPolicyProhibited
                                                      : NSApplicationActivationPolicyRegular;
        [NSApp setActivationPolicy:p];
        if (!g_delegate) { g_delegate = [GpxAppDelegate new]; [NSApp setDelegate:g_delegate]; }
        gpx_services_start();
    }
}

void gpx_app_run(void) {
    g_quitting = NO;
    @autoreleasepool { [NSApp run]; }
}

void gpx_app_quit(void) { @autoreleasepool {
    if (g_quitting) return;
    g_quitting = YES;
    if (g_gpx_cb.app_will_terminate) g_gpx_cb.app_will_terminate();
    gpx_stop_run_loop();
}}

void gpx_app_activate(int32_t ignoring) { @autoreleasepool {
    if (@available(macOS 14.0, *)) { (void)ignoring; [NSApp activate]; }
    else [NSApp activateIgnoringOtherApps:ignoring != 0];
}}
void gpx_app_hide(void) { [NSApp hide:nil]; }

int32_t gpx_app_pump(double seconds) {
    int32_t n = 0;
    @autoreleasepool {
        static BOOL launched;
        if (!launched) { launched = YES; [NSApp finishLaunching]; }
        NSDate* until = [NSDate dateWithTimeIntervalSinceNow:seconds];
        while (true) {
            @autoreleasepool {   // one pool per event, like -[NSApplication run]
                NSEvent* e = [NSApp nextEventMatchingMask:NSEventMaskAny untilDate:until inMode:NSDefaultRunLoopMode dequeue:YES];
                if (!e) break;
                [NSApp sendEvent:e];
                n++;
            }
        }
        // Also drain the main dispatch queue / run loop sources (display links, dispatch_async).
        [[NSRunLoop currentRunLoop] runMode:NSDefaultRunLoopMode beforeDate:[NSDate dateWithTimeIntervalSinceNow:0.001]];
    }
    return n;
}

int32_t gpx_is_main_thread(void) { return pthread_main_np() ? 1 : 0; }

static void dispatch_tramp(void* ctx) { if (g_gpx_cb.dispatch) g_gpx_cb.dispatch(ctx); }
void gpx_dispatch_main(void* ctx) { dispatch_async_f(dispatch_get_main_queue(), ctx, dispatch_tramp); }
void gpx_dispatch_after(double seconds, void* ctx) {
    dispatch_after_f(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(seconds * 1e9)), dispatch_get_main_queue(), ctx, dispatch_tramp);
}

// ------------------------------------------------------------------------------------------------ menus
static NSMenu* g_building;
static NSMenu* g_current;
static NSMenu* g_dock;          // Dock icon menu (upstream: set_dock_menu)
static BOOL g_building_dock;

@implementation GpxAppDelegate (Dock)
- (NSMenu*)applicationDockMenu:(NSApplication*)sender { return g_dock; }
@end

void gpx_menu_begin(void) { @autoreleasepool { g_building = [[NSMenu alloc] initWithTitle:@"MainMenu"]; g_current = nil; g_building_dock = NO; }}
// Dock menu: items are added straight to it (no submenus), then gpx_menu_end installs it.
void gpx_menu_begin_dock(void) { @autoreleasepool {
    g_building = [[NSMenu alloc] initWithTitle:@"Dock"]; g_current = g_building; g_building_dock = YES;
}}

void gpx_menu_add_menu(const uint16_t* title, int32_t len) {
    NSString* t = gpx_str(title, len);
    NSMenuItem* holder = [[NSMenuItem alloc] initWithTitle:t action:nil keyEquivalent:@""];
    g_current = [[NSMenu alloc] initWithTitle:t];
    holder.submenu = g_current;
    [g_building addItem:holder];
    if ([t isEqualToString:@"Window"]) NSApp.windowsMenu = g_current;
}

static SEL os_selector(int32_t os) {
    switch (os) {
        case GPX_OS_QUIT: return @selector(terminate:);
        case GPX_OS_HIDE: return @selector(hide:);
        case GPX_OS_HIDE_OTHERS: return @selector(hideOtherApplications:);
        case GPX_OS_SHOW_ALL: return @selector(unhideAllApplications:);
        case GPX_OS_ABOUT: return @selector(orderFrontStandardAboutPanel:);
        case GPX_OS_MINIMIZE: return @selector(performMiniaturize:);
        case GPX_OS_ZOOM: return @selector(performZoom:);
        case GPX_OS_CLOSE: return @selector(performClose:);
        case GPX_OS_UNDO: return @selector(undo:);
        case GPX_OS_REDO: return @selector(redo:);
        case GPX_OS_CUT: return @selector(cut:);
        case GPX_OS_COPY: return @selector(copy:);
        case GPX_OS_PASTE: return @selector(paste:);
        case GPX_OS_SELECT_ALL: return @selector(selectAll:);
        case GPX_OS_FULLSCREEN: return @selector(toggleFullScreen:);
        default: return NULL;
    }
}

void gpx_menu_add_item(const uint16_t* title, int32_t len, const uint16_t* key, int32_t key_len, uint32_t mods,
                       int32_t tag, int32_t os) { @autoreleasepool {
    if (!g_current) return;
    NSString* t = gpx_str(title, len);
    if (os == GPX_OS_SERVICES) {
        NSMenuItem* item = [[NSMenuItem alloc] initWithTitle:t action:nil keyEquivalent:@""];
        NSMenu* services = [[NSMenu alloc] initWithTitle:t];
        item.submenu = services;
        NSApp.servicesMenu = services;
        [g_current addItem:item];
        return;
    }
    SEL sel = os ? os_selector(os) : @selector(gpxMenuItem:);
    NSMenuItem* item = [[NSMenuItem alloc] initWithTitle:t action:sel keyEquivalent:gpx_str(key, key_len)];
    NSEventModifierFlags m = 0;
    if (mods & GPX_MOD_CTRL) m |= NSEventModifierFlagControl;
    if (mods & GPX_MOD_ALT) m |= NSEventModifierFlagOption;
    if (mods & GPX_MOD_SHIFT) m |= NSEventModifierFlagShift;
    if (mods & GPX_MOD_CMD) m |= NSEventModifierFlagCommand;
    if (mods & GPX_MOD_FN) m |= NSEventModifierFlagFunction;
    item.keyEquivalentModifierMask = m;
    item.tag = tag;
    if (!os) item.target = g_delegate;   // app actions; OS actions travel the responder chain (target nil)
    [g_current addItem:item];
}}

void gpx_menu_add_separator(void) { @autoreleasepool { if (g_current) [g_current addItem:[NSMenuItem separatorItem]]; }}
void gpx_menu_end(void) { @autoreleasepool {
    if (g_building_dock) g_dock = g_building.numberOfItems ? g_building : nil;
    else if (g_building) NSApp.mainMenu = g_building;
    g_building = nil; g_current = nil; g_building_dock = NO;
}}

// ---- in-process menu inspection (tests): describe and invoke items the way AppKit does, no clicks, no permissions.
static NSString* mods_text(NSEventModifierFlags m) {
    NSMutableArray* a = [NSMutableArray array];
    if (m & NSEventModifierFlagControl) [a addObject:@"ctrl"];
    if (m & NSEventModifierFlagOption) [a addObject:@"alt"];
    if (m & NSEventModifierFlagShift) [a addObject:@"shift"];
    if (m & NSEventModifierFlagCommand) [a addObject:@"cmd"];
    if (m & NSEventModifierFlagFunction) [a addObject:@"fn"];
    return [a componentsJoinedByString:@","];
}
static void describe_items(NSMenu* menu, NSMutableString* s, int depth) {
    [menu update];   // runs validateMenuItem: like AppKit before showing a menu
    for (NSMenuItem* it in menu.itemArray) {
        if (it.isSeparatorItem) { [s appendFormat:@"%*s---\n", depth * 2, ""]; continue; }
        if (it.submenu) { [s appendFormat:@"%*s%@ submenu\n", depth * 2, "", it.title]; describe_items(it.submenu, s, depth + 1); continue; }
        NSString* act = it.action == @selector(gpxMenuItem:) ? [NSString stringWithFormat:@"app:%ld", (long)it.tag]
                      : it.action ? [@"os:" stringByAppendingString:NSStringFromSelector(it.action)] : @"none";
        [s appendFormat:@"%*s%@ key=%@ mods=%@ enabled=%d action=%@\n", depth * 2, "", it.title, it.keyEquivalent, mods_text(it.keyEquivalentModifierMask),
            it.isEnabled, act];
        if (it.submenu) describe_items(it.submenu, s, depth + 1);
    }
}
static NSMenu* dock_menu(void) {
    id<NSApplicationDelegate> d = NSApp.delegate;
    return [d respondsToSelector:@selector(applicationDockMenu:)] ? [d applicationDockMenu:NSApp] : nil;
}
int32_t gpx_menu_describe(int32_t dock, uint16_t* out, int32_t cap) { @autoreleasepool {
    NSMutableString* s = [NSMutableString string];
    NSMenu* m = dock ? dock_menu() : NSApp.mainMenu;
    if (m) describe_items(m, s, 0);
    NSUInteger n = MIN((NSUInteger)MAX(cap, 0), s.length);
    if (out && n) [s getCharacters:(unichar*)out range:NSMakeRange(0, n)];
    return (int32_t)s.length;
}}
// path: "Menu/Item" in the main menu, or "dock:Item". 1 performed, -1 disabled after validation, -2 not found.
int32_t gpx_menu_perform(const uint16_t* path, int32_t len) { @autoreleasepool {
    NSString* p = gpx_str(path, len);
    NSMenu* menu; NSString* title;
    if ([p hasPrefix:@"dock:"]) { menu = dock_menu(); title = [p substringFromIndex:5]; }
    else {
        NSRange slash = [p rangeOfString:@"/"];
        if (slash.location == NSNotFound) return -2;
        menu = [NSApp.mainMenu itemWithTitle:[p substringToIndex:slash.location]].submenu;
        title = [p substringFromIndex:slash.location + 1];
    }
    NSInteger i = menu ? [menu indexOfItemWithTitle:title] : -1;
    if (i < 0) return -2;
    [menu update];
    if (![menu itemAtIndex:i].isEnabled) return -1;
    [menu performActionForItemAtIndex:i];
    return 1;
}}

// ------------------------------------------------------------------------------------------------ clipboard
static NSPasteboard* g_named;
static NSPasteboard* pasteboard(void) { return g_named ? g_named : [NSPasteboard generalPasteboard]; }

void gpx_clipboard_use_named(const uint16_t* name, int32_t len) {
    if (g_named) { [g_named releaseGlobally]; g_named = nil; }
    if (name && len > 0) g_named = [NSPasteboard pasteboardWithName:gpx_str(name, len)];
}

int32_t gpx_clipboard_read(uint16_t** text, int32_t* len) {
    @autoreleasepool {
        NSString* s = [pasteboard() stringForType:NSPasteboardTypeString];
        if (!s) { *text = NULL; *len = 0; return 0; }
        *len = (int32_t)s.length;
        *text = malloc(sizeof(uint16_t) * (s.length + 1));
        [s getCharacters:(unichar*)*text range:NSMakeRange(0, s.length)];
        return 1;
    }
}

void gpx_clipboard_write(const uint16_t* text, int32_t len) {
    @autoreleasepool {
        NSPasteboard* pb = pasteboard();
        [pb clearContents];
        [pb setString:gpx_str(text, len) forType:NSPasteboardTypeString];
    }
}

void gpx_clipboard_release(void) { @autoreleasepool { if (g_named) { [g_named releaseGlobally]; g_named = nil; } }}

// CursorStyle (Gpx.Platform.Input.cs order) → NSCursor; upstream gpui_macos platform.rs set_cursor_style. Public API only: the
// diagonal resize cursors and the column/row dividers use the macOS 15 frame/column/row resize cursors; before macOS 15 the
// diagonals fall back to the arrow (upstream uses private selectors there; Gpx does not).
static NSCursor* cursor_for(int32_t style, const char** name) {
    #define C(n, expr) do { *name = n; return (expr); } while (0)
    switch (style) {
        case 1: C("IBeam", [NSCursor IBeamCursor]);
        case 2: C("pointingHand", [NSCursor pointingHandCursor]);
        case 3: C("closedHand", [NSCursor closedHandCursor]);
        case 4: C("openHand", [NSCursor openHandCursor]);
        case 5: C("resizeLeftRight", [NSCursor resizeLeftRightCursor]);
        case 6: C("resizeUpDown", [NSCursor resizeUpDownCursor]);
        case 7: C("operationNotAllowed", [NSCursor operationNotAllowedCursor]);
        case 8: C("crosshair", [NSCursor crosshairCursor]);
        case 9: C("resizeLeft", [NSCursor resizeLeftCursor]);
        case 10: C("resizeRight", [NSCursor resizeRightCursor]);
        case 11: C("resizeUp", [NSCursor resizeUpCursor]);
        case 12: C("resizeDown", [NSCursor resizeDownCursor]);
        case 13:
            if (@available(macOS 15.0, *)) C("frameResize:topLeft", [NSCursor frameResizeCursorFromPosition:NSCursorFrameResizePositionTopLeft inDirections:NSCursorFrameResizeDirectionsAll]);
            C("arrow (fallback: no public diagonal cursor before macOS 15)", [NSCursor arrowCursor]);
        case 14:
            if (@available(macOS 15.0, *)) C("frameResize:topRight", [NSCursor frameResizeCursorFromPosition:NSCursorFrameResizePositionTopRight inDirections:NSCursorFrameResizeDirectionsAll]);
            C("arrow (fallback: no public diagonal cursor before macOS 15)", [NSCursor arrowCursor]);
        case 15:
            if (@available(macOS 15.0, *)) C("columnResize", [NSCursor columnResizeCursor]);
            C("resizeLeftRight", [NSCursor resizeLeftRightCursor]);
        case 16:
            if (@available(macOS 15.0, *)) C("rowResize", [NSCursor rowResizeCursor]);
            C("resizeUpDown", [NSCursor resizeUpDownCursor]);
        case 17: C("IBeamCursorForVerticalLayout", [NSCursor IBeamCursorForVerticalLayout]);
        case 18: C("dragLink", [NSCursor dragLinkCursor]);
        case 19: C("dragCopy", [NSCursor dragCopyCursor]);
        case 20: C("contextualMenu", [NSCursor contextualMenuCursor]);
        case 0: C("arrow", [NSCursor arrowCursor]);
        default: C("arrow (fallback: unknown style)", [NSCursor arrowCursor]);
    }
    #undef C
}

void gpx_cursor_set(int32_t style) { @autoreleasepool { const char* n; [cursor_for(style, &n) set]; } }

int32_t gpx_cursor_describe(int32_t style, char* out, int32_t cap) { @autoreleasepool {
    const char* n; NSCursor* c = cursor_for(style, &n);
    int len = snprintf(out, cap > 0 ? (size_t)cap : 0, "%s|%s", n, c == [NSCursor arrowCursor] ? "is-arrow" : "not-arrow");
    return len;
}}
