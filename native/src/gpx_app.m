// NSApplication lifecycle, main-thread dispatch, menus, clipboard, cursors (agent A).
// Behavior mirrors gpui_macos/src/platform.rs (run loop ownership, quit via applicationShouldTerminate,
// reopen on Dock click, menu items dispatching actions); implementation is original.
#import "gpx_internal.h"
#import <AppKit/AppKit.h>
#include <pthread.h>

@interface GpxAppDelegate : NSObject <NSApplicationDelegate>
@end

static GpxAppDelegate* g_delegate;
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

void gpx_menu_begin(void) { @autoreleasepool { g_building = [[NSMenu alloc] initWithTitle:@"MainMenu"]; g_current = nil; }}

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
void gpx_menu_end(void) { if (g_building) NSApp.mainMenu = g_building; g_building = nil; g_current = nil; }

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

void gpx_cursor_set(int32_t style) {
    NSCursor* c;
    switch (style) {
        case 1: c = [NSCursor IBeamCursor]; break;
        case 2: c = [NSCursor pointingHandCursor]; break;
        case 3: c = [NSCursor closedHandCursor]; break;
        case 4: c = [NSCursor openHandCursor]; break;
        case 5: c = [NSCursor resizeLeftRightCursor]; break;
        case 6: c = [NSCursor resizeUpDownCursor]; break;
        case 7: c = [NSCursor operationNotAllowedCursor]; break;
        default: c = [NSCursor arrowCursor]; break;
    }
    [c set];
}
