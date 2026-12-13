using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gpx.Platform.Windows.Rendering;
using static Gpx.TestShared.H;

namespace Gpx.Wgpu.Tests;

/// <summary>
/// Lane WG1: configure/reconfigure never reaches wgpu-native in a state where it would abort. Portable: a fake surface (FakeSurface)
/// applies wgpu-core's configure rules and records every call that would have panicked; an injected precondition plays the platform
/// (Windows: desktop/session checks). Every test ends with FakeSurface.AssertClean.
/// </summary>
static partial class SurfaceGateTests
{
    [LibraryImport(Gpx.Renderer.Wgpu.Native.Wgpu.Lib, EntryPoint = "wgpuQueueSubmitForIndex")]
    private static partial ulong SubmitMarker(nint queue, nuint count, nint commands);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RetryPresent")]
    static extern void RetryPresent(WgpuRenderer renderer);

    static WgpuRenderer Fake(FakeSurface s, int w = 64, int h = 48) => WgpuRenderer.CreateWithBackend(s, new IntSize(w, h), 1);

    static void DrawRed(WgpuRenderer r) => r.Draw(NewScene(r.Size.Width, r.Size.Height, Red));

    public static void Register(TestRegistry t) => t.Group("gate", t =>
    {
        void Surface(string name, string scenario, Action<FakeSurface, WgpuRenderer> check, bool drainErrors = false) =>
            t.Test(name, () =>
            {
                var surface = new FakeSurface();
                using var renderer = Fake(surface);
                check(surface, renderer);
                surface.AssertClean(scenario);
                if (drainErrors) Assert.Equal(0, WgpuContext.DrainErrors().Length);
            });

        Surface("fake surface: lazy configure on first draw, presents, resize reconfigures before the next acquire", "lazy configure", (s, r) =>
        {
            Assert.Equal(0, s.Configures, "nothing configured before the first frame");
            DrawRed(r);
            Assert.Equal(1, s.Configures); Assert.Equal(1L, r.ConfigureCount); Assert.Equal(1L, r.PresentedFrames);
            Assert.Equal((64u, 48u), (s.LastConfig.Width, s.LastConfig.Height));
            var img = r.Capture() ?? throw new AssertionException("capture");
            Assert.Equal("swapchain", r.LastCaptureSource);
            Color(img, 10, 10, 255, 0, 0, what: "fake swapchain frame");
            r.Resize(new IntSize(80, 60), 1);
            Assert.Equal(1, s.Configures, "resize defers the configure to the next acquire");
            DrawRed(r);
            Assert.Equal(2, s.Configures);
            Assert.Equal((80u, 60u), (s.LastConfig.Width, s.LastConfig.Height));
            r.Resize(new IntSize(80, 60), 1);
            DrawRed(r);
            Assert.Equal(2, s.Configures, "same size: no reconfigure");
            Assert.Null(r.PresentBlockedReason);
        }, drainErrors: true);

        t.Test("composition resize keeps one-to-one pixels, reuses capacity and recovers after a block", () =>
        {
            var surface = new FakeSurface();
            using var renderer = WgpuRenderer.CreateWithBackend(surface, new IntSize(160, 100), 1, composition: true);
            renderer.ReadBackPresentedFrames = true;
            renderer.PartialRedraw = true;
            void Check(int width, int height, Rgba marker)
            {
                renderer.Resize(new IntSize(width, height), 1);
                var scene = NewScene(width, height, Rgba.White);
                scene.Insert(Quad(new Bounds(width - 6, height - 5, 6, 5), marker));
                renderer.Draw(scene);
                var frame = Assert.NotNull(renderer.LastPresentedImage);
                Assert.Equal((width, height), (frame.Width, frame.Height));
                Assert.Equal(marker, frame.GetPixel(width - 1, height - 1));
                Assert.Equal(Rgba.White, frame.GetPixel(width - 7, height - 1));
                Assert.Equal(Rgba.White, frame.GetPixel(width - 1, height - 6));
            }
            Check(160, 100, Red);
            Check(161, 101, Red);
            int afterGrowth = surface.Configures;
            Assert.True(surface.LastConfig.Width > 161 && surface.LastConfig.Height > 101);
            for (int i = 0; i < 12; i++) Check(162 + i, 102 + i, Red);
            Check(173, 113, Rgba.Black);
            Check(173, 113, Red);
            Assert.True(renderer.PartialFrames > 0, "exercise the retained blit as well as direct rendering");
            Assert.Equal(afterGrowth, surface.Configures);
            Assert.Equal(0L, renderer.SyncResizePresents);
            renderer.PresentPrecondition = () => "desktop unavailable";
            DrawRed(renderer);
            renderer.PresentPrecondition = null;
            Check(170, 110, Red);
            Assert.Equal(afterGrowth + 1, surface.Configures, "recovery must configure even when the frame fits");
            Check(1024, 600, Red);
            Check(160, 100, Red);
            Assert.True(surface.LastConfig.Width < 1024 && surface.LastConfig.Height < 600, "return unused storage");
            surface.AssertClean("composition resize");
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        // R16-RESIZE: a surface the platform can crop (Wayland wp_viewport) keeps an oversized swapchain through a live resize, like
        // DirectComposition, and reports the client and buffer sizes before each present that changed them.
        t.Test("cropping surface: a live resize inside the rounded buffer keeps the swapchain and crops it to the client", () =>
        {
            var surface = new FakeSurface();
            using var renderer = Fake(surface, 160, 100);
            var crops = new List<(IntSize Client, IntSize Buffer)>();
            ((ISurfaceCrop)renderer).EnableCrop((client, buffer) => crops.Add((client, buffer)));
            renderer.ReadBackPresentedFrames = true;
            void Check(int width, int height)
            {
                renderer.Resize(new IntSize(width, height), 1);
                var scene = NewScene(width, height, Rgba.White);
                scene.Insert(Quad(new Bounds(width - 6, height - 5, 6, 5), Red));
                renderer.Draw(scene);
                var frame = Assert.NotNull(renderer.LastPresentedImage);
                Assert.Equal((width, height), (frame.Width, frame.Height));
                Assert.Equal(Red, frame.GetPixel(width - 1, height - 1));
                Assert.Equal(Rgba.White, frame.GetPixel(width - 7, height - 1));
                var buffer = new IntSize((int)surface.LastConfig.Width, (int)surface.LastConfig.Height);
                Assert.Equal((new IntSize(width, height), buffer), crops[^1], "the crop names this frame's client and buffer sizes");
            }
            Check(160, 100);
            Assert.Equal((160u, 100u), (surface.LastConfig.Width, surface.LastConfig.Height), "the first frame allocates the exact size");
            Check(161, 101);
            int afterGrowth = surface.Configures;
            Assert.True(surface.LastConfig.Width > 161 && surface.LastConfig.Height > 101, "a resize rounds the buffer up");
            for (int i = 0; i < 12; i++) Check(162 + i, 102 + i);
            Assert.Equal(afterGrowth, surface.Configures, "a resize inside the rounded buffer must not reconfigure the swapchain");
            Assert.Equal(0L, renderer.SyncResizePresents);
            int calls = crops.Count;
            Check(173, 113);
            Assert.Equal(calls, crops.Count, "an unchanged size does not crop again");
            surface.AssertClean("cropping resize");
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        Surface("failing precondition: frames skipped, surface never configured or acquired; recovery configures at the latest size and presents", "precondition", (s, r) =>
        {
            string? block = "desktop gone (test)";
            IPresentGatedRenderer gated = r;
            gated.PresentPrecondition = () => block;
            for (int i = 0; i < 3; i++) DrawRed(r);
            Assert.Equal(0, s.Configures); Assert.Equal(0, s.Acquires);
            Assert.Equal(3L, r.BlockedFrames); Assert.Equal(0L, r.PresentedFrames);
            Assert.Equal("desktop gone (test)", gated.PresentBlockedReason);
            var img = r.Capture() ?? throw new AssertionException("capture while blocked");
            Assert.Equal("rerender", r.LastCaptureSource, "capture re-renders offscreen while blocked");
            Color(img, 5, 5, 255, 0, 0, what: "blocked frame still captured");
            r.Resize(new IntSize(100, 70), 1);
            DrawRed(r);
            Assert.Equal(0, s.Configures, "resize while blocked does not configure");
            block = null;
            DrawRed(r);
            Assert.Equal(1, s.Configures); Assert.Equal((100u, 70u), (s.LastConfig.Width, s.LastConfig.Height));
            Assert.Equal(1L, r.PresentedFrames); Assert.Equal(1L, r.Recoveries);
            Assert.Null(gated.PresentBlockedReason);
        });

        Surface("skipped draws submit staged writes and retry presents the latest frame", "skipped draws", (s, r) =>
        {
            r.FallbackAfter = null;
            r.ReadBackPresentedFrames = true;
            var id = new SurfaceId(71);
            Scene Frame(Rgba color)
            {
                var scene = NewScene(64, 48);
                for (int i = 0; i < 128; i++)
                    scene.Insert(Quad(new Bounds(i % 16 * 4, i / 16 * 4, 4, 4), color));
                scene.Insert(new SurfaceSprite { SurfaceId = id, Bounds = new Bounds(0, 32, 16, 16), ContentMask = Everything, Opacity = 1 });
                return scene;
            }
            var red = Frame(Red);
            var blue = Frame(Blue);
            const int skips = 4096;
            r.PresentPrecondition = () => "closed for test";
            var queue = r.Context.Queue;
            ulong start = SubmitMarker(queue, 0, 0);
            for (int i = 0; i < skips; i++)
            {
                if (i == skips / 2) r.PresentPrecondition = null;
                if (i >= skips / 2) s.NextStatuses.Enqueue(WGPUSurfaceGetCurrentTextureStatus.Occluded);
                bool even = (i & 1) == 0;
                r.UploadSurface(id, (ulong)i + 1, new IntSize(1, 1), even ? [255, 0, 0, 255] : [0, 255, 0, 255]);
                r.Draw(even ? red : blue);
            }
            // Count real submissions between two native markers, before any capture or retry can flush the writes.
            // The shared queue may also receive submissions from another renderer's timing worker.
            ulong submissions = SubmitMarker(queue, 0, 0) - start - 1;
            Assert.True(submissions >= skips, $"only {submissions} submissions for {skips} skipped draws");
            // Either queue state is valid, but the native boolean must not include stale register bits.
            unsafe
            {
                uint empty = Gpx.Renderer.Wgpu.Native.Wgpu.wgpuDevicePoll(r.Context.Device, 0, null);
                Assert.True(empty is 0 or 1, $"invalid wgpuDevicePoll result: 0x{empty:X8}");
            }
            Assert.Equal((long)skips, r.SkippedFrames);
            Assert.Equal(skips / 2L, r.BlockedFrames);
            Assert.Equal(skips / 2, s.Acquires);
            Assert.Equal(0, s.Presents);
            Assert.False(r.LastDrawPresented);

            s.NextStatuses.Enqueue(WGPUSurfaceGetCurrentTextureStatus.Occluded);
            var capture = r.Capture() ?? throw new AssertionException("capture while occluded");
            Assert.Equal("rerender", r.LastCaptureSource);
            Color(capture, 6, 6, 0, 0, 255, what: "latest instances");
            Color(capture, 6, 38, 0, 255, 0, what: "latest pre-draw surface upload");
            Assert.True(r.HasPendingPresent);
            RetryPresent(r);
            Assert.False(r.HasPendingPresent);
            Assert.Equal(1L, r.DeferredPresents);
            Assert.Equal(1, s.Presents);
            var presented = r.LastPresentedImage ?? throw new AssertionException("deferred present");
            Assert.Equal(0, Diff(capture, presented, 0).Max);
        }, drainErrors: true);

        Surface("block while running: the surface is reconfigured from scratch when the precondition clears", "block while running", (s, r) =>
        {
            string? block = null;
            r.PresentPrecondition = () => block;
            DrawRed(r); DrawRed(r);
            Assert.Equal(1, s.Configures); Assert.Equal(2L, r.PresentedFrames);
            block = "session disconnected (test)";
            int acquires = s.Acquires;
            DrawRed(r); DrawRed(r);
            Assert.Equal(acquires, s.Acquires, "no acquire while blocked");
            block = null;
            DrawRed(r);
            Assert.Equal(2, s.Configures, "recovery reconfigures even at the same size");
            Assert.Equal(3L, r.PresentedFrames);
        });

        Surface("Outdated and Lost reconfigure through the gate; a precondition that closes during recovery skips the frame", "outdated/lost", (s, r) =>
        {
            int calls = 0; int blockOnCall = -1;
            r.PresentPrecondition = () => ++calls == blockOnCall ? "closed during recovery (test)" : null;
            DrawRed(r);
            s.NextStatuses.Enqueue(WGPUSurfaceGetCurrentTextureStatus.Outdated);
            DrawRed(r);
            Assert.Equal(2, s.Configures); Assert.Equal(2L, r.PresentedFrames); Assert.Equal(1L, r.SurfaceOutdatedRecoveries);
            s.NextStatuses.Enqueue(WGPUSurfaceGetCurrentTextureStatus.Lost);
            blockOnCall = calls + 2;   // the check before the reconfigure says no
            DrawRed(r);
            Assert.Equal(2, s.Configures, "no reconfigure while the precondition says no");
            Assert.Equal(2L, r.PresentedFrames); Assert.Equal(1L, r.SurfaceLostRecoveries);
            DrawRed(r);
            Assert.Equal(3, s.Configures); Assert.Equal(3L, r.PresentedFrames);
            s.NextStatuses.Enqueue(WGPUSurfaceGetCurrentTextureStatus.Lost);
            s.NextStatuses.Enqueue(WGPUSurfaceGetCurrentTextureStatus.Lost);
            DrawRed(r);
            Assert.Equal("surface lost/outdated after reconfigure", r.LastSkipReason);
            DrawRed(r);
            Assert.Equal(4L, r.PresentedFrames);
        });

        Surface("capabilities: a changed format list re-chooses the format; missing caps, usage or alpha modes block instead of configuring", "capabilities", (s, r) =>
        {
            DrawRed(r);
            Assert.Equal("BGRA8Unorm", r.TargetFormat);
            s.Caps = s.Caps! with { Formats = [WGPUTextureFormat.RGBA8Unorm] };
            r.Resize(new IntSize(70, 50), 1);
            DrawRed(r);
            Assert.Equal(1L, r.CapsReselections);
            Assert.Equal(WGPUTextureFormat.RGBA8Unorm, s.LastConfig.Format);
            Assert.Equal("RGBA8Unorm", r.TargetFormat);
            var img = r.Capture() ?? throw new AssertionException("capture");
            Color(img, 10, 10, 255, 0, 0, what: "after the format change");
            s.Caps = null;
            r.Resize(new IntSize(72, 50), 1);
            DrawRed(r);
            Assert.True(r.PresentBlockedReason?.Contains("capabilities unavailable") == true, r.PresentBlockedReason ?? "not blocked");
            s.Caps = FakeSurface.DefaultCaps with { Usages = Usage.TextureCopySrc };
            DrawRed(r);
            Assert.True(r.PresentBlockedReason?.Contains("usage") == true, r.PresentBlockedReason ?? "not blocked");
            s.Caps = FakeSurface.DefaultCaps with { AlphaModes = [] };
            DrawRed(r);
            Assert.True(r.PresentBlockedReason?.Contains("alpha mode Auto") == true, "Auto alpha without Opaque/Inherit would hit wgpu-core's unreachable!: " + r.PresentBlockedReason);
            s.Caps = FakeSurface.DefaultCaps with { PresentModes = [WGPUPresentMode.Mailbox] };
            DrawRed(r);
            Assert.Null(r.PresentBlockedReason, "present mode re-chosen from the list");
            s.Caps = FakeSurface.DefaultCaps;
            DrawRed(r);
            Assert.Null(r.PresentBlockedReason);
            Assert.Equal("BGRA8Unorm", r.TargetFormat);
        });

        Surface("fallback event: once after FallbackAfter while blocked, never when it recovers in time, again after a new long block", "fallback", (s, r) =>
        {
            var reasons = new List<string>();
            IPresentGatedRenderer gated = r;
            gated.FallbackRequested += reasons.Add;
            r.FallbackAfter = TimeSpan.FromMilliseconds(80);
            string? block = "blocked (test)";
            r.PresentPrecondition = () => block;
            DrawRed(r);
            Assert.Equal(0, reasons.Count, "not before the threshold");
            block = null; DrawRed(r);
            block = "blocked again (test)"; DrawRed(r);
            Thread.Sleep(40); DrawRed(r);
            Assert.Equal(0, reasons.Count, "the earlier block ended, so its time does not count");
            Thread.Sleep(60); DrawRed(r); DrawRed(r); DrawRed(r);
            Assert.Equal(1, reasons.Count, "raised once"); Assert.Equal("blocked again (test)", reasons[0]);
            block = null; DrawRed(r);
            block = "third block (test)"; DrawRed(r); Thread.Sleep(100); DrawRed(r);
            Assert.Equal(2, reasons.Count); Assert.Equal(2L, r.FallbackRequests);
            r.FallbackAfter = null;
            block = null; DrawRed(r);
            block = "no fallback (test)"; DrawRed(r); Thread.Sleep(100); DrawRed(r);
            Assert.Equal(2, reasons.Count, "FallbackAfter = null never raises for a blocked period");
        });

        Surface("a precondition that throws blocks the frame (it never configures)", "throwing precondition", (s, r) =>
        {
            r.PresentPrecondition = () => throw new InvalidOperationException("boom");
            DrawRed(r);
            Assert.Equal(0, s.Configures);
            Assert.True(r.PresentBlockedReason?.Contains("InvalidOperationException: boom") == true, r.PresentBlockedReason ?? "not blocked");
        });

        t.Test("hal configure failure is what the precondition must predict: without it the fake records the abort", () =>
        {
            // Documents the residual risk: a configure that wgpu-core accepts but the driver refuses cannot be detected from the
            // renderer. The fake records the would-be abort; the platform precondition is the only protection (Windows: PresentGate).
            var s = new FakeSurface { HalConfigureWorks = false };
            using (var r = Fake(s)) DrawRed(r);
            Assert.True(s.Violations.Count >= 1 && s.Violations[0].Contains("hal configure failed"), "the unprotected configure would have aborted: " + string.Join(" | ", s.Violations));
            var s2 = new FakeSurface { HalConfigureWorks = false };
            using (var r2 = Fake(s2))
            {
                r2.PresentPrecondition = () => s2.HalConfigureWorks ? null : "swap chain unavailable (test)";
                DrawRed(r2); DrawRed(r2);
                s2.HalConfigureWorks = true;
                DrawRed(r2);
                Assert.Equal(1L, r2.PresentedFrames);
            }
            s2.AssertClean("protected by the precondition");
        });

        t.Test("device lost: blocked, fallback requested at once, no surface call; dispose does not poll the lost device", () =>
        {
            ResetWgpu();
            Assert.Equal(0, WgpuContext.References);
            var s = new FakeSurface();
            var r = Fake(s);
            Assert.Equal(1, WgpuContext.References);
            DrawRed(r);
            var reasons = new List<string>();
            r.FallbackRequested += reasons.Add;
            r.FallbackAfter = TimeSpan.FromHours(1);
            r.Context.SimulateDeviceLost();
            int configures = s.Configures, acquires = s.Acquires;
            r.Resize(new IntSize(90, 40), 1);
            DrawRed(r); DrawRed(r);
            Assert.Equal(1, reasons.Count, "requested once, without waiting for FallbackAfter");
            Assert.Equal(WgpuRenderer.DeviceLostReason, reasons[0]);
            Assert.Equal((configures, acquires), (s.Configures, s.Acquires), "no surface call after the loss");
            r.Dispose();
            Assert.True(s.Disposed);
            Assert.Equal(0, WgpuContext.References);
            s.AssertClean("device lost");
        });

        t.Test("Windows present gate (portable facts): disconnect blocks the renderer, recovery waits for the DXGI probe, then reconfigures", () =>
        {
            var facts = new WindowsPresentFacts(true, true, 0, null);
            string? probe = null; long now = 0;
            var gate = new WindowsPresentGate(() => facts, () => probe, () => now);
            var s = new FakeSurface();
            using var r = Fake(s);
            r.PresentPrecondition = gate.Check;
            DrawRed(r);
            Assert.Equal(1L, r.PresentedFrames);
            facts = facts with { SessionConnectState = 4 };   // WTSDisconnected
            s.HalConfigureWorks = false;                      // what DXGI does in a disconnected session
            r.Resize(new IntSize(66, 44), 1);
            DrawRed(r);
            Assert.True(r.PresentBlockedReason?.Contains("WTSDisconnected") == true, r.PresentBlockedReason ?? "not blocked");
            facts = facts with { SessionConnectState = 0 };
            probe = "DXGI still cannot create a swap chain (test)";
            DrawRed(r);
            Assert.Equal(1L, gate.ProbeRuns);
            Assert.Equal(probe, r.PresentBlockedReason);
            now += 500; DrawRed(r);
            Assert.Equal(1L, gate.ProbeRuns, "probe rate-limited to once per second");
            probe = null; s.HalConfigureWorks = true;
            now += 600; DrawRed(r);
            Assert.Equal(2L, gate.ProbeRuns);
            Assert.Null(r.PresentBlockedReason);
            Assert.Equal(2L, r.PresentedFrames);
            Assert.Equal((66u, 44u), (s.LastConfig.Width, s.LastConfig.Height));
            Assert.Equal(1L, gate.Reopens);
            s.AssertClean("windows gate");
        });

    });

    public static void RegisterManaged(TestRegistry t) => t.Group("gate", t =>
    {
        t.Test("Windows present gate decision table", () =>
        {
            var ok = new WindowsPresentFacts(true, true, 0, null);
            Assert.Null(WindowsPresentGate.Decide(ok));
            foreach (var st in new[] { 0, 1, 2, 3 }) Assert.Null(WindowsPresentGate.Decide(ok with { SessionConnectState = st }), "state " + st);
            Assert.Null(WindowsPresentGate.Decide(ok with { SessionConnectState = null }), "unknown state passes");
            for (int st = 4; st <= 9; st++)
                Assert.True(WindowsPresentGate.Decide(ok with { SessionConnectState = st })?.Contains(WindowsPresentGate.ConnectStateName(st)) == true, "state " + st);
            Assert.True(WindowsPresentGate.Decide(ok with { WindowStationVisible = false })?.Contains("0x887A0022") == true);
            Assert.True(WindowsPresentGate.Decide(ok with { WindowAlive = false })?.Contains("no longer exists") == true);
            Assert.Equal("forced", WindowsPresentGate.Decide(ok with { ForcedBlock = "forced", WindowAlive = false }));
            Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, "1");
            try { Assert.True(WindowsPresentGate.ForcedBlockFromEnvironment()?.Contains(WindowsPresentGate.ForceBlockVariable) == true); }
            finally { Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null); }
            Assert.Null(WindowsPresentGate.ForcedBlockFromEnvironment());
        });
    });
}
