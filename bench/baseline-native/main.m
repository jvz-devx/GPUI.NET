// Benchmark baseline (agent E): the smallest AppKit + Metal app we can write, with no .NET. It opens one window with a
// CAMetalLayer, clears it once and prints GPX_FIRST_PRESENT in the same format the Gpx Mac platform uses, so the startup
// and idle numbers of Gpx apps can be read against an "AppKit + Metal floor" measured on the same machine and run.
// Written from scratch for this project (MIT, see LICENSE). Env: GPX_NO_ACTIVATE=1 -> never activates / steals focus.
#import <AppKit/AppKit.h>
#import <Metal/Metal.h>
#import <QuartzCore/CAMetalLayer.h>
#include <stdio.h>
#include <stdlib.h>
#include <time.h>

@interface GpxBaselineDelegate : NSObject <NSApplicationDelegate>
@property(strong) NSWindow *window;
@property(strong) id<MTLDevice> device;
@property(strong) id<MTLCommandQueue> queue;
@property(strong) CAMetalLayer *metalLayer;
@property(assign) uint64_t commitNs;
@property(assign) BOOL reported;
@end

@implementation GpxBaselineDelegate
- (void)applicationDidFinishLaunching:(NSNotification *)note {
    NSWindowStyleMask style = NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskResizable | NSWindowStyleMaskMiniaturizable;
    self.window = [[NSWindow alloc] initWithContentRect:NSMakeRect(120, 120, 800, 600) styleMask:style backing:NSBackingStoreBuffered defer:NO];
    self.window.title = @"Gpx Metal baseline";
    self.window.releasedWhenClosed = NO;
    self.device = MTLCreateSystemDefaultDevice();
    self.queue = [self.device newCommandQueue];
    NSView *view = self.window.contentView;
    CGFloat scale = self.window.backingScaleFactor;
    self.metalLayer = [CAMetalLayer layer];
    self.metalLayer.device = self.device;
    self.metalLayer.pixelFormat = MTLPixelFormatBGRA8Unorm;
    self.metalLayer.contentsScale = scale;
    self.metalLayer.drawableSize = CGSizeMake(view.bounds.size.width * scale, view.bounds.size.height * scale);
    view.layer = self.metalLayer;
    view.wantsLayer = YES;
    if (getenv("GPX_NO_ACTIVATE") == NULL) {
        [NSApp activateIgnoringOtherApps:YES];
        [self.window makeKeyAndOrderFront:nil];
    } else {
        [self.window orderFront:nil];
    }
    dispatch_async(dispatch_get_main_queue(), ^{ [self drawOnce]; });
}

- (void)report:(double)presentedSeconds {
    if (self.reported) return;
    self.reported = YES;
    CGSize s = self.metalLayer.drawableSize;
    if (presentedSeconds > 0)
        fprintf(stderr, "GPX_FIRST_PRESENT {\"uptime_ns\":%llu,\"presented_ns\":%llu,\"renderer\":\"metal\",\"width\":%d,\"height\":%d,\"scale\":%.1f}\n",
                (unsigned long long)self.commitNs, (unsigned long long)(presentedSeconds * 1e9), (int)s.width, (int)s.height, self.metalLayer.contentsScale);
    else
        fprintf(stderr, "GPX_FIRST_PRESENT {\"uptime_ns\":%llu,\"presented_ns\":null,\"renderer\":\"metal\",\"width\":%d,\"height\":%d,\"scale\":%.1f}\n",
                (unsigned long long)self.commitNs, (int)s.width, (int)s.height, self.metalLayer.contentsScale);
    fflush(stderr);
}

- (void)drawOnce {
    id<CAMetalDrawable> drawable = [self.metalLayer nextDrawable];
    if (drawable == nil) { fprintf(stderr, "baseline: no drawable\n"); return; }
    MTLRenderPassDescriptor *pass = [MTLRenderPassDescriptor renderPassDescriptor];
    pass.colorAttachments[0].texture = drawable.texture;
    pass.colorAttachments[0].loadAction = MTLLoadActionClear;
    pass.colorAttachments[0].storeAction = MTLStoreActionStore;
    pass.colorAttachments[0].clearColor = MTLClearColorMake(0.12, 0.12, 0.18, 1.0);
    id<MTLCommandBuffer> cb = [self.queue commandBuffer];
    [[cb renderCommandEncoderWithDescriptor:pass] endEncoding];
    __weak GpxBaselineDelegate *weakSelf = self;
    [drawable addPresentedHandler:^(id<MTLDrawable> d) {
        double t = d.presentedTime;
        dispatch_async(dispatch_get_main_queue(), ^{ [weakSelf report:t]; });
    }];
    [cb presentDrawable:drawable];
    [cb commit];
    self.commitNs = clock_gettime_nsec_np(CLOCK_UPTIME_RAW);
    // If the window is occluded the presented handler may never run: report without presented_ns after 1 s.
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, NSEC_PER_SEC), dispatch_get_main_queue(), ^{ [weakSelf report:0]; });
}

- (BOOL)applicationShouldTerminateAfterLastWindowClosed:(NSApplication *)app { return YES; }
@end

int main(int argc, const char **argv) {
    @autoreleasepool {
        NSApplication *app = [NSApplication sharedApplication];
        [app setActivationPolicy:NSApplicationActivationPolicyRegular];
        GpxBaselineDelegate *d = [GpxBaselineDelegate new];
        app.delegate = d;
        [app run];
    }
    return 0;
}
