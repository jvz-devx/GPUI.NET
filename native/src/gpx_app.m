// NSApplication lifecycle, main-thread dispatch, menus, clipboard, cursors.
#import "gpx_internal.h"
#import <AppKit/AppKit.h>
#include <pthread.h>
#import <objc/runtime.h>

@interface GpxAppDelegate : NSObject <NSApplicationDelegate>
@end

static GpxAppDelegate* g_delegate;
// No-activation modes. A process the frontmost app launches is "launching" to the window server until it first asks AppKit for an
// event; a window ordered in before that activates the process and makes the window key, even with orderBack: and the Accessory
// policy (results/M/probe6). So in GPX_NO_ACTIVATE / Background mode Gpx finishes launching and checks in with one non-dequeuing
// event peek before it creates its first window. Activations are counted so tests can check the mode.
static BOOL g_launch_started, g_checked_in, g_explicit_activation;
static int32_t g_no_activate;
static _Atomic int32_t g_activations, g_activation_requests_dropped;
void gpx_app_set_no_activate(int32_t on) { g_no_activate = on; }
int32_t gpx_app_activation_requests_dropped(void) { return atomic_load(&g_activation_requests_dropped); }

// AppKit asks for activation on its own, e.g. -[NSAlert beginSheetModalForWindow:completionHandler:] calls
// -[NSApplication activateIgnoringOtherApps:] for every sheet (results/M/prompt-swizzle), and the window server may honour such a
// request later (seen when the sheet's window closed). In the no-activation modes those implicit requests are dropped and counted;
// gpx_app_activate (an explicit app request) still goes through. This subclass only adds that gate.
@interface GpxApplication : NSApplication
@end
@implementation GpxApplication
static BOOL gpx_drop_activation(void) {
    if (!g_no_activate || g_explicit_activation) return NO;
    atomic_fetch_add(&g_activation_requests_dropped, 1);
    return YES;
}
- (void)activateIgnoringOtherApps:(BOOL)flag { if (!gpx_drop_activation()) [super activateIgnoringOtherApps:flag]; }
- (void)activate API_AVAILABLE(macos(14.0)) { if (!gpx_drop_activation()) [super activate]; }
@end
void gpx_app_ensure_launched(void) {
    if (!g_launch_started) { g_launch_started = YES; [NSApp finishLaunching]; }
    if (g_no_activate && !g_checked_in) {
        g_checked_in = YES;
        (void)[NSApp nextEventMatchingMask:NSEventMaskAny untilDate:NSDate.distantPast inMode:NSDefaultRunLoopMode dequeue:NO];
    }
}
int32_t gpx_app_activation_count(void) { return atomic_load(&g_activations); }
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
- (void)applicationWillFinishLaunching:(NSNotification*)n { g_launch_started = YES; }   // -[NSApp run] or gpx_app_ensure_launched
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
        [GpxApplication sharedApplication];
        // NSApp created earlier by other code as a plain NSApplication: give it the gate (the subclass adds no state).
        if (object_getClass(NSApp) == NSApplication.class) object_setClass(NSApp, GpxApplication.class);
        NSApplicationActivationPolicy p = policy == 1 ? NSApplicationActivationPolicyAccessory
                                        : policy == 2 ? NSApplicationActivationPolicyProhibited
                                                      : NSApplicationActivationPolicyRegular;
        [NSApp setActivationPolicy:p];
        if (!g_delegate) {
            g_delegate = [GpxAppDelegate new]; [NSApp setDelegate:g_delegate];
            [NSNotificationCenter.defaultCenter addObserverForName:NSApplicationDidBecomeActiveNotification object:NSApp queue:nil
                usingBlock:^(NSNotification* note) {
                    (void)note;
                    int32_t n = atomic_fetch_add(&g_activations, 1) + 1;
                    if (g_no_activate) fprintf(stderr, "[gpx] warning: the app became active in no-activation mode (GPX_NO_ACTIVATE/Background; activation %d)\n", n);
                }];
        }
        gpx_services_start();
        gpx_process_info_start();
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
    g_explicit_activation = YES;
    if (@available(macOS 14.0, *)) { (void)ignoring; [NSApp activate]; }
    else [NSApp activateIgnoringOtherApps:ignoring != 0];
    g_explicit_activation = NO;
}}
void gpx_app_hide(void) { [NSApp hide:nil]; }

int32_t gpx_app_pump(double seconds) {
    int32_t n = 0;
    @autoreleasepool {
        gpx_app_ensure_launched();
        g_checked_in = YES;   // the nextEventMatchingMask: below checks in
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

// The dispatcher's alarm. A process running as a darwin background process (PRIO_DARWIN_BG: `taskpolicy -b`, GitHub's macOS runners)
// has its default timers coalesced: System.Threading.Timer, dispatch_after and run-loop waits of 20 ms fired 77-100 ms late, so
// throttled frames and DispatchAfter work ran at a third of the asked rate. DISPATCH_TIMER_STRICT timers stay on time there (0.03 ms).
void* gpx_timer_create(void (*fire)(void*), void (*cancelled)(void*), void* ctx) {
    dispatch_source_t s = dispatch_source_create(DISPATCH_SOURCE_TYPE_TIMER, 0, DISPATCH_TIMER_STRICT,
                                                 dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0));
    if (!s) return NULL;
    dispatch_set_context(s, ctx);
    dispatch_source_set_event_handler_f(s, fire);
    dispatch_source_set_cancel_handler_f(s, cancelled);
    dispatch_source_set_timer(s, DISPATCH_TIME_FOREVER, DISPATCH_TIME_FOREVER, 0);
    dispatch_activate(s);
    return (__bridge_retained void*)s;
}
void gpx_timer_set(void* timer, int64_t delay_ns, int64_t period_ns) {
    dispatch_source_t s = (__bridge dispatch_source_t)timer;
    dispatch_time_t start = delay_ns < 0 ? DISPATCH_TIME_FOREVER : dispatch_time(DISPATCH_TIME_NOW, delay_ns);
    dispatch_source_set_timer(s, start, period_ns <= 0 ? DISPATCH_TIME_FOREVER : (uint64_t)period_ns, 0);
}
// Releases the caller's reference; GCD keeps the source alive until the cancel handler has run.
void gpx_timer_destroy(void* timer) { dispatch_source_cancel((__bridge_transfer dispatch_source_t)timer); }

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

void gpx_clipboard_release(void) { @autoreleasepool {
    if (g_named) { [g_named releaseGlobally]; g_named = nil; }
    gpx_find_pasteboard_use_named(NULL, 0);
}}

// ---- pasteboards as typed items. The item logic (paths, then text + metadata, then images; metadata hash check) is in
// MacPasteboard.cs; these are thin, type-level accessors. Never the system Find pasteboard while a private one is set.
static NSPasteboard* g_find_named;
static NSString* nul_separator(void) { static const unichar z = 0; return [NSString stringWithCharacters:&z length:1]; }
void gpx_find_pasteboard_use_named(const uint16_t* name, int32_t len) { @autoreleasepool {
    if (g_find_named) { [g_find_named releaseGlobally]; g_find_named = nil; }
    if (name && len > 0) g_find_named = [NSPasteboard pasteboardWithName:gpx_str(name, len)];
}}
static NSPasteboard* pb_for(int32_t which) {
    if (which == GPX_PB_FIND) return g_find_named ? g_find_named : [NSPasteboard pasteboardWithName:NSPasteboardNameFind];
    return pasteboard();
}
int32_t gpx_pasteboard_is_private(int32_t which) { return (which == GPX_PB_FIND ? g_find_named : g_named) ? 1 : 0; }
int64_t gpx_pasteboard_change_count(int32_t which) { @autoreleasepool { return (int64_t)pb_for(which).changeCount; } }
static int32_t take_utf16(NSString* s, uint16_t** out, int32_t* len) {
    *len = (int32_t)s.length;
    *out = malloc(sizeof(uint16_t) * (s.length + 1));
    if (s.length) [s getCharacters:(unichar*)*out range:NSMakeRange(0, s.length)];
    return 1;
}
int32_t gpx_pasteboard_types(int32_t which, uint16_t** joined, int32_t* len) { @autoreleasepool {
    NSArray<NSPasteboardType>* types = pb_for(which).types;
    *joined = NULL; *len = 0;
    if (!types.count) return 0;
    return take_utf16([types componentsJoinedByString:@"\n"], joined, len);
}}
int32_t gpx_pasteboard_data(int32_t which, const uint16_t* type, int32_t type_len, uint8_t** data, int32_t* len) { @autoreleasepool {
    NSPasteboard* pb = pb_for(which);
    NSString* t = gpx_str(type, type_len);
    *data = NULL; *len = 0;
    if (![pb.types containsObject:t]) return 0;
    NSData* d = [pb dataForType:t];
    if (!d) return 0;
    *len = (int32_t)d.length;
    *data = malloc(d.length ? d.length : 1);
    if (d.length) memcpy(*data, d.bytes, d.length);
    return 1;
}}
// File paths: the legacy filenames property list first (what upstream reads; Finder still writes it), else file URLs.
static NSString* const kGpxFilenamesType = @"NSFilenamesPboardType";   // = NSFilenamesPboardType, without the deprecation warning
int32_t gpx_pasteboard_paths(int32_t which, uint16_t** joined, int32_t* len) { @autoreleasepool {
    NSPasteboard* pb = pb_for(which);
    NSMutableArray<NSString*>* paths = [NSMutableArray array];
    id list = [pb.types containsObject:kGpxFilenamesType] ? [pb propertyListForType:kGpxFilenamesType] : nil;
    if ([list isKindOfClass:NSArray.class]) for (id p in (NSArray*)list) if ([p isKindOfClass:NSString.class] && [p length]) [paths addObject:p];
    if (!paths.count) {
        NSArray* urls = [pb readObjectsForClasses:@[NSURL.class] options:@{NSPasteboardURLReadingFileURLsOnlyKey: @YES}];
        for (NSURL* u in urls) if (u.path.length) [paths addObject:u.path];
    }
    *joined = NULL; *len = 0;
    if (!paths.count) return 0;
    return take_utf16([paths componentsJoinedByString:nul_separator()], joined, len);
}}
void gpx_pasteboard_clear(int32_t which) { @autoreleasepool { [pb_for(which) clearContents]; }}
int32_t gpx_pasteboard_set_data(int32_t which, const uint16_t* type, int32_t type_len, const uint8_t* data, int32_t len) { @autoreleasepool {
    NSData* d = [NSData dataWithBytes:data length:(NSUInteger)MAX(len, 0)];
    return [pb_for(which) setData:d forType:gpx_str(type, type_len)] ? 1 : 0;
}}
int32_t gpx_pasteboard_write_paths(int32_t which, const uint16_t* joined, int32_t len) { @autoreleasepool {
    NSPasteboard* pb = pb_for(which);
    NSArray<NSString*>* paths = [gpx_str(joined, len) componentsSeparatedByString:nul_separator()];
    NSMutableArray* urls = [NSMutableArray array];
    for (NSString* p in paths) [urls addObject:[NSURL fileURLWithPath:p]];
    [pb clearContents];
    BOOL ok = [pb writeObjects:urls];
    ok = [pb setPropertyList:paths forType:kGpxFilenamesType] && ok;
    ok = [pb setString:[paths componentsJoinedByString:@"\n"] forType:NSPasteboardTypeString] && ok;
    return ok ? 1 : 0;
}}

// ---- power and thermal state (upstream gpui_apple process_info.rs). Observers live on the default notification center, or a
// private one in tests; a notification (any thread) is forwarded to managed code on the main queue, never synchronously.
static NSNotificationCenter* g_pi_center;
static id g_pi_thermal_observer, g_pi_power_observer;
static _Atomic int32_t g_pi_thermal_seen, g_pi_power_seen;
int32_t gpx_thermal_state(void) { @autoreleasepool {
    switch (NSProcessInfo.processInfo.thermalState) {
        case NSProcessInfoThermalStateFair: return 1;
        case NSProcessInfoThermalStateSerious: return 2;
        case NSProcessInfoThermalStateCritical: return 3;
        default: return 0;
    }
}}
int32_t gpx_low_power_mode(void) { @autoreleasepool { return NSProcessInfo.processInfo.isLowPowerModeEnabled ? 1 : 0; } }
static void pi_unobserve(void) {
    if (g_pi_center && g_pi_thermal_observer) [g_pi_center removeObserver:g_pi_thermal_observer];
    if (g_pi_center && g_pi_power_observer) [g_pi_center removeObserver:g_pi_power_observer];
    g_pi_thermal_observer = nil; g_pi_power_observer = nil;
}
static void pi_observe(NSNotificationCenter* center) {
    pi_unobserve();
    g_pi_center = center;
    (void)gpx_thermal_state();   // Foundation: read thermalState before registering for its change notification
    g_pi_thermal_observer = [center addObserverForName:NSProcessInfoThermalStateDidChangeNotification object:NSProcessInfo.processInfo
        queue:nil usingBlock:^(NSNotification* n) {
            (void)n; atomic_fetch_add(&g_pi_thermal_seen, 1);
            dispatch_async(dispatch_get_main_queue(), ^{ if (g_gpx_cb.app_event) g_gpx_cb.app_event(GPX_APP_EVENT_THERMAL); });
        }];
    g_pi_power_observer = [center addObserverForName:NSProcessInfoPowerStateDidChangeNotification object:NSProcessInfo.processInfo
        queue:nil usingBlock:^(NSNotification* n) {
            (void)n; atomic_fetch_add(&g_pi_power_seen, 1);
            dispatch_async(dispatch_get_main_queue(), ^{ if (g_gpx_cb.app_event) g_gpx_cb.app_event(GPX_APP_EVENT_POWER); });
        }];
}
void gpx_process_info_start(void) { @autoreleasepool { if (!g_pi_center) pi_observe(NSNotificationCenter.defaultCenter); }}
static BOOL g_pi_private;
int32_t gpx_process_info_use_private_center(int32_t on) { @autoreleasepool {
    g_pi_private = on != 0;
    pi_observe(on ? [NSNotificationCenter new] : NSNotificationCenter.defaultCenter);
    return 1;
}}
int32_t gpx_process_info_post(int32_t which) { @autoreleasepool {
    if (!g_pi_private || !g_pi_center) return 0;   // never post on the default center
    NSNotificationName name = which == GPX_APP_EVENT_THERMAL ? NSProcessInfoThermalStateDidChangeNotification
                            : which == GPX_APP_EVENT_POWER ? NSProcessInfoPowerStateDidChangeNotification : nil;
    if (!name) return 0;
    [g_pi_center postNotificationName:name object:NSProcessInfo.processInfo];
    return 1;
}}
int32_t gpx_process_info_notifications(int32_t which) {
    return which == GPX_APP_EVENT_THERMAL ? atomic_load(&g_pi_thermal_seen) : which == GPX_APP_EVENT_POWER ? atomic_load(&g_pi_power_seen) : 0;
}

// CursorStyle (Gpx.Platform.Input.cs order) → NSCursor, public API only: the diagonal resize cursors and column/row dividers use the
// macOS 15 frame/column/row resize cursors; before macOS 15 the diagonals fall back to the arrow (upstream uses private selectors).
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
