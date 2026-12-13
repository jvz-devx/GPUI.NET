// System services: appearance + change notification, keyboard layout, scrollbar style, open_url, reveal_path, open/save panels.
#import "gpx_internal.h"
#import <AppKit/AppKit.h>
#import <Carbon/Carbon.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

@interface GpxServicesObserver : NSObject
@end
static int32_t g_last_appearance = -1;
static int32_t g_last_scrollbar_settings = -1;
static void appearance_maybe_changed(void) {
    // effectiveAppearance is resolved lazily; read it on the main queue after the change settles, emit only real changes.
    dispatch_async(dispatch_get_main_queue(), ^{
        int32_t now = gpx_appearance_code(NSApp.effectiveAppearance);
        if (now == g_last_appearance) return;
        g_last_appearance = now;
        if (g_gpx_cb.app_event) g_gpx_cb.app_event(GPX_APP_EVENT_APPEARANCE);
    });
}
static int32_t scrollbar_settings_mask(void) {
    return (gpx_auto_hide_scrollbars() ? 1 : 0) | (gpx_scrollbar_jump_to_click() ? 2 : 0);
}
static void scrollbars_maybe_changed(void) {
    dispatch_async(dispatch_get_main_queue(), ^{
        int32_t now = scrollbar_settings_mask();
        if (now == g_last_scrollbar_settings) return;
        g_last_scrollbar_settings = now;
        if (g_gpx_cb.app_event) g_gpx_cb.app_event(GPX_APP_EVENT_SCROLLBARS);
    });
}
@implementation GpxServicesObserver
- (void)observeValueForKeyPath:(NSString*)k ofObject:(id)o change:(NSDictionary*)c context:(void*)ctx { appearance_maybe_changed(); }
- (void)themeChanged:(NSNotification*)n { appearance_maybe_changed(); }
- (void)keyboardChanged:(NSNotification*)n { if (g_gpx_cb.app_event) g_gpx_cb.app_event(GPX_APP_EVENT_KEYBOARD); }
- (void)scrollbarsChanged:(NSNotification*)n { scrollbars_maybe_changed(); }
// NSApplicationDidChangeScreenParametersNotification arrives for any screen setup change (monitor plugged, moved, new resolution or
// refresh rate). AppKit posts it synchronously, maybe mid-update, so the managed callback is queued with dispatch_async for a later turn.
- (void)screensChanged:(NSNotification*)n {
    dispatch_async(dispatch_get_main_queue(), ^{ if (g_gpx_cb.app_event) g_gpx_cb.app_event(GPX_APP_EVENT_DISPLAYS); });
}
@end

static GpxServicesObserver* g_observer;

void gpx_services_start(void) { @autoreleasepool {
    if (g_observer) return;
    g_observer = [GpxServicesObserver new];
    g_last_appearance = gpx_appearance_code(NSApp.effectiveAppearance);
    g_last_scrollbar_settings = scrollbar_settings_mask();
    [NSApp addObserver:g_observer forKeyPath:@"effectiveAppearance" options:0 context:NULL];
    [NSApp addObserver:g_observer forKeyPath:@"appearance" options:0 context:NULL];
    [NSDistributedNotificationCenter.defaultCenter addObserver:g_observer selector:@selector(themeChanged:)
        name:@"AppleInterfaceThemeChangedNotification" object:nil suspensionBehavior:NSNotificationSuspensionBehaviorDeliverImmediately];
    [NSDistributedNotificationCenter.defaultCenter addObserver:g_observer selector:@selector(keyboardChanged:)
        name:(__bridge NSString*)kTISNotifySelectedKeyboardInputSourceChanged object:nil
        suspensionBehavior:NSNotificationSuspensionBehaviorDeliverImmediately];
    [NSNotificationCenter.defaultCenter addObserver:g_observer selector:@selector(screensChanged:)
        name:NSApplicationDidChangeScreenParametersNotification object:nil];
    [NSNotificationCenter.defaultCenter addObserver:g_observer selector:@selector(scrollbarsChanged:)
        name:NSPreferredScrollerStyleDidChangeNotification object:nil];
    [NSNotificationCenter.defaultCenter addObserver:g_observer selector:@selector(scrollbarsChanged:)
        name:NSUserDefaultsDidChangeNotification object:nil];
    [NSDistributedNotificationCenter.defaultCenter addObserver:g_observer selector:@selector(scrollbarsChanged:)
        name:@"AppleNoRedisplayAppearancePreferenceChanged" object:nil
        suspensionBehavior:NSNotificationSuspensionBehaviorDeliverImmediately];
}}

// Tests: posts NSApplicationDidChangeScreenParametersNotification to this process's default center on the main thread, the same
// way AppKit does, so the real observer path runs without changing any display setting. Only in-process observers see it.
void gpx_debug_post_screen_parameters(void) { @autoreleasepool {
    void (^post)(void) = ^{ [NSNotificationCenter.defaultCenter postNotificationName:NSApplicationDidChangeScreenParametersNotification object:NSApp]; };
    if (NSThread.isMainThread) post(); else dispatch_sync(dispatch_get_main_queue(), post);
}}

int32_t gpx_appearance_code(NSAppearance* a) {
    NSAppearanceName n = [a bestMatchFromAppearancesWithNames:@[NSAppearanceNameAqua, NSAppearanceNameDarkAqua,
                                                                NSAppearanceNameVibrantLight, NSAppearanceNameVibrantDark]];
    if ([n isEqualToString:NSAppearanceNameDarkAqua]) return 2;
    if ([n isEqualToString:NSAppearanceNameVibrantLight]) return 1;
    if ([n isEqualToString:NSAppearanceNameVibrantDark]) return 3;
    return 0;
}
int32_t gpx_app_appearance(void) { @autoreleasepool { return gpx_appearance_code(NSApp.effectiveAppearance); } }
void gpx_app_set_appearance(int32_t a) { @autoreleasepool {
    NSApp.appearance = a < 0 ? nil : [NSAppearance appearanceNamed:(a == 2 || a == 3) ? NSAppearanceNameDarkAqua : NSAppearanceNameAqua];
    appearance_maybe_changed();   // KVO on effectiveAppearance is not guaranteed for app-level overrides
}}

static int32_t put_str(NSString* s, uint16_t* buf, int32_t cap) {
    if (!s) s = @"";
    NSUInteger n = MIN((NSUInteger)cap, s.length);
    if (buf && n) [s getCharacters:(unichar*)buf range:NSMakeRange(0, n)];
    return (int32_t)s.length;
}

int32_t gpx_keyboard_layout(uint16_t* id, int32_t id_cap, int32_t* id_len, uint16_t* name, int32_t name_cap, int32_t* name_len) { @autoreleasepool {
    TISInputSourceRef src = TISCopyCurrentKeyboardLayoutInputSource();
    if (!src) { *id_len = 0; *name_len = 0; return 0; }
    NSString* sid = (__bridge NSString*)TISGetInputSourceProperty(src, kTISPropertyInputSourceID);
    NSString* sname = (__bridge NSString*)TISGetInputSourceProperty(src, kTISPropertyLocalizedName);
    *id_len = put_str(sid, id, id_cap);
    *name_len = put_str(sname, name, name_cap);
    CFRelease(src);
    return 1;
}}

int32_t gpx_auto_hide_scrollbars(void) { @autoreleasepool { return NSScroller.preferredScrollerStyle == NSScrollerStyleOverlay ? 1 : 0; } }
int32_t gpx_scrollbar_jump_to_click(void) { @autoreleasepool { return [NSUserDefaults.standardUserDefaults boolForKey:@"AppleScrollerPagingBehavior"] ? 1 : 0; } }

static NSURL* parse_url(const uint16_t* u, int32_t len) {
    NSURL* url = [NSURL URLWithString:gpx_str(u, len)];
    return url && url.scheme.length ? url : nil;
}
int32_t gpx_url_check(const uint16_t* u, int32_t len) { @autoreleasepool { return parse_url(u, len) ? 1 : 0; } }
int32_t gpx_open_url(const uint16_t* u, int32_t len) { @autoreleasepool {
    NSURL* url = parse_url(u, len);
    return url && [NSWorkspace.sharedWorkspace openURL:url] ? 1 : 0;
}}
int32_t gpx_reveal_path(const uint16_t* p, int32_t len) { @autoreleasepool {
    NSString* path = gpx_str(p, len);
    if (![NSFileManager.defaultManager fileExistsAtPath:path]) return 0;
    [NSWorkspace.sharedWorkspace activateFileViewerSelectingURLs:@[[NSURL fileURLWithPath:path]]];
    return 1;
}}

void* gpx_prompt_create(const GpxPathPrompt* o, const uint16_t* prompt, int32_t plen, const uint16_t* dir, int32_t dlen,
                        const uint16_t* name, int32_t nlen) { @autoreleasepool {
    NSSavePanel* panel;
    if (o->save) {
        NSSavePanel* s = [NSSavePanel savePanel];
        s.canCreateDirectories = YES;
        if (nlen > 0) s.nameFieldStringValue = gpx_str(name, nlen);
        panel = s;
    } else {
        NSOpenPanel* op = [NSOpenPanel openPanel];
        op.canChooseFiles = o->files != 0;
        op.canChooseDirectories = o->directories != 0;
        op.allowsMultipleSelection = o->multiple != 0;
        op.resolvesAliases = YES;
        panel = op;
    }
    if (plen > 0) panel.prompt = gpx_str(prompt, plen);
    if (dlen > 0) panel.directoryURL = [NSURL fileURLWithPath:gpx_str(dir, dlen) isDirectory:YES];
    return (__bridge_retained void*)panel;
}}

int32_t gpx_prompt_describe(void* p, uint16_t* out, int32_t cap) { @autoreleasepool {
    NSSavePanel* panel = (__bridge NSSavePanel*)p;
    BOOL isOpen = [panel isKindOfClass:NSOpenPanel.class];
    NSOpenPanel* op = isOpen ? (NSOpenPanel*)panel : nil;
    NSString* s = [NSString stringWithFormat:@"files=%d;dirs=%d;multiple=%d;save=%d;dir=%@;name=%@;prompt=%@",
        isOpen ? op.canChooseFiles : 0, isOpen ? op.canChooseDirectories : 0, isOpen ? op.allowsMultipleSelection : 0, isOpen ? 0 : 1,
        panel.directoryURL.path ?: @"", panel.nameFieldStringValue ?: @"", panel.prompt ?: @""];
    return put_str(s, out, cap);
}}

void gpx_prompt_begin(void* p, void* ctx) { @autoreleasepool {
    NSSavePanel* panel = (__bridge_transfer NSSavePanel*)p;   // the completion block keeps it alive
    [panel beginWithCompletionHandler:^(NSModalResponse r) {
        NSMutableArray<NSString*>* paths = [NSMutableArray array];
        if (r == NSModalResponseOK) {
            if ([panel isKindOfClass:NSOpenPanel.class]) for (NSURL* u in ((NSOpenPanel*)panel).URLs) [paths addObject:u.path];
            else if (panel.URL) [paths addObject:panel.URL.path];
        }
        NSString* joined = [paths componentsJoinedByString:@"\n"];
        NSUInteger n = joined.length;
        unichar* buf = n ? malloc(n * sizeof(unichar)) : NULL;
        if (n) [joined getCharacters:buf range:NSMakeRange(0, n)];
        if (g_gpx_cb.prompt_done) g_gpx_cb.prompt_done(ctx, (const uint16_t*)buf, (int32_t)n, r == NSModalResponseOK ? 1 : 0);
        free(buf);
    }];
}}

void gpx_prompt_release(void* p) { if (p) CFRelease(p); }
