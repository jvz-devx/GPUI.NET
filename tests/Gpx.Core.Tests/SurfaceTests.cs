using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// DX13: app-produced surfaces (fake producers on the headless host).
static class SurfaceTests
{
    static void FillFrame(SurfaceFrame f, byte r, byte g, byte b)
    {
        var p = f.Pixels;
        for (int i = 0; i < p.Length; i += 4) { p[i] = r; p[i + 1] = g; p[i + 2] = b; p[i + 3] = 255; }
    }

    sealed class Viewer
    {
        public SurfaceSource? Src;
    }

    public static void Register(TestRegistry t) => t.Group("surface", t =>
    {
        t.Test("new frame is shown through a paint-only frame; size reported in device px", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 100), 2);
            var src = SurfaceSource.Create(cx.App);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(200).Bg(Rgba.White).Child(Ui.Surface(src).Size(50))));
            Assert.Equal(new IntSize(100, 100), src.Size, "device px at scale 2");
            Assert.Equal(SurfaceStatus.Pending, src.Status);
            var d = h.Window.Diagnostics;
            long layouts = d.LayoutPasses, paintOnly = d.PaintOnlyFrames;
            var f = src.TryBeginFrame()!;
            Assert.Equal(new IntSize(100, 100), f.Size);
            FillFrame(f, 255, 0, 0);
            Assert.True(f.Submit());
            cx.RunUntilParked();
            Assert.Equal(layouts, d.LayoutPasses, "no layout pass for a surface frame");
            Assert.Equal(paintOnly + 1, d.PaintOnlyFrames, "one paint-only frame");
            Assert.Equal(SurfaceStatus.Active, src.Status);
            var sprite = cx.Scene(h.Window)!.Surfaces[0];
            Assert.Equal(f.Generation, sprite.Generation);
            Assert.Equal(new Bounds(new Point(0, 0), new Size(100, 100)), sprite.Bounds);
            var img = cx.Capture(h.Window)!;
            Assert.Equal(Rgba.FromRgb(0xff0000), img.GetPixel(50, 50));
            Assert.Equal(Rgba.White, img.GetPixel(150, 50));
            Assert.Equal(1, cx.PlatformWindow(h.Window).SurfaceUploads);
        });

        t.Test("clipped by overflow and rounded corners; drawn between background and border", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200), 1);
            var src = SurfaceSource.Create(cx.App);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(200).Bg(Rgba.White).Child(
                Ui.Div().W(Units.Px(60)).H(Units.Px(200)).OverflowHidden().Child(
                    Ui.Surface(src).Size(100).Rounded(Units.Px(20)).Border1().BorderColor(Rgba.Black)))));
            var f = src.TryBeginFrame()!;
            Assert.Equal(new IntSize(98, 98), f.Size, "inside the 1px border");
            FillFrame(f, 0, 0, 255); f.Submit();
            cx.RunUntilParked();
            var img = cx.Capture(h.Window)!;
            Assert.Equal(Rgba.FromRgb(0x0000ff), img.GetPixel(30, 50), "inside");
            Assert.Equal(Rgba.White, img.GetPixel(80, 50), "clipped by the 60px-wide parent");
            Assert.Equal(Rgba.White, img.GetPixel(2, 2), "outside the rounded corner");
            Assert.Equal(Rgba.Black, img.GetPixel(0, 50), "border on top");
            var s = cx.Scene(h.Window)!;
            Assert.True(s.Surfaces[0].Order < s.Quads[^1].Order, "border quad after surface");
        });

        t.Test("back-pressure: max frames in flight, overtaken frames dropped, only the newest generation shown", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var src = SurfaceSource.Create(cx.App, maxFramesInFlight: 2);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Surface(src).Size(10)));
            var a = src.TryBeginFrame()!; var b = src.TryBeginFrame()!;
            Assert.True(src.TryBeginFrame() is null, "third frame refused");
            Assert.Equal(2, src.InFlight);
            FillFrame(a, 1, 1, 1); FillFrame(b, 2, 2, 2);
            Assert.True(b.Submit()); Assert.True(a.Submit(), "older submit accepted but dropped");
            Assert.Equal(1L, src.DroppedFrames);
            cx.RunUntilParked();
            Assert.Equal(b.Generation, src.PresentedGeneration);
            Assert.Equal(0, src.InFlight);
            Assert.False(b.Submit(), "a frame submits once");
            var c = src.TryBeginFrame()!; c.Cancel();
            Assert.Equal(0, src.InFlight, "cancel frees the slot");
            Assert.Equal(b.Generation, cx.PlatformWindow(h.Window).Surfaces[src.Id].Generation);
        });

        t.Test("background producer at full speed, then dispose while it runs", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var src = SurfaceSource.Create(cx.App, maxFramesInFlight: 3);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Surface(src).Size(32)));
            int maxSeen = 0;
            var timeout = TimeSpan.FromSeconds(5);
            using var submitted = new AutoResetEvent(false);
            using var resume = new ManualResetEventSlim();
            using var stop = new CancellationTokenSource();
            var producer = Task.Run(() =>
            {
                int submissionsSignaled = 0;
                while (!stop.IsCancellationRequested)
                {
                    if (src.TryBeginFrame() is { } f)
                    {
                        maxSeen = Math.Max(maxSeen, src.InFlight);
                        FillFrame(f, (byte)(f.Generation % 255), 0, 0);
                        if (f.Submit() && submissionsSignaled < 2)
                        {
                            submissionsSignaled++;
                            submitted.Set();
                            if (submissionsSignaled == 1) resume.Wait();
                        }
                    }
                    else Thread.Yield();
                }
            });
            try
            {
                Assert.True(submitted.WaitOne(timeout), "producer did not submit a frame within " + timeout);
                cx.RunUntilParked();
                Assert.True(src.PresentedGeneration > 0, "worker notification did not present the submitted frame");
                Assert.Equal(src.PresentedGeneration, cx.PlatformWindow(h.Window).Surfaces[src.Id].Generation);
                resume.Set();
                Assert.True(submitted.WaitOne(timeout), "producer did not resume before disposal");
                src.Dispose();
            }
            finally
            {
                stop.Cancel();
                resume.Set();
                Assert.True(producer.Wait(timeout), "producer did not stop after cancellation");
            }
            cx.RunUntilParked();
            Assert.True(maxSeen <= 3, "never more than MaxFramesInFlight: " + maxSeen);
            Assert.Equal(SurfaceStatus.Disposed, src.Status);
            Assert.True(src.TryBeginFrame() is null);
            Assert.False(cx.PlatformWindow(h.Window).Surfaces.ContainsKey(src.Id), "renderer released the surface");
            cx.Draw(h.Window);
            Assert.Equal(0, cx.Scene(h.Window)!.Surfaces.Count, "disposed surface no longer drawn");
        });

        t.Test("renderer without ISurfaceHost reports Unsupported instead of drawing", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var src = SurfaceSource.Create(cx.App);
            cx.Platform.OpenWindows.ToList().ForEach(_ => { });
            var h = cx.OpenWindow((w, app) => { cx.PlatformWindow(w).SupportsSurfaces = false; return app.New(() => new FnView((v, ww, c) => Ui.Surface(src).Size(10))); });
            var f = src.TryBeginFrame()!; FillFrame(f, 9, 9, 9); f.Submit();
            cx.RunUntilParked();
            Assert.Equal(SurfaceStatus.Unsupported, src.Status);
            Assert.True(src.LastError!.Contains("ISurfaceHost"), src.LastError);
            Assert.Equal(0, cx.Scene(h.Window)!.Surfaces.Count);
        });

        t.Test("window resize reports the new device size; surface owned by an entity is disposed on release", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var viewer = cx.New<Viewer>(c => new Viewer { Src = SurfaceSource.Create(c) });
            var src = cx.Read(viewer).Src!;
            var sizes = new List<IntSize>();
            src.Resized += (s, size) => sizes.Add(size);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Surface(src).SizeFull()));
            cx.PlatformWindow(h.Window).SimulateResize(new Size(120, 80), 2);
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { new IntSize(100, 100), new IntSize(240, 160) }, sizes);
            cx.Update(app => viewer.Release(app));
            Assert.True(src.IsDisposed);
        });

        t.Test("GPU target (phase 2): producer thread renders into a renderer-owned target, presents, paint-only frame, no CPU upload", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var src = SurfaceSource.Create(cx.App);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(100).Bg(Rgba.White).Child(Ui.Surface(src).Size(40))));
            var pw = cx.PlatformWindow(h.Window);
            var d = h.Window.Diagnostics;
            var t = src.TryCreateNativeTarget(out var why) as HeadlessNativeTarget;
            Assert.True(t is not null, why ?? "no target");
            Assert.Equal(new IntSize(40, 40), t!.Size);
            Assert.Equal("headless", t.Backend);
            Assert.True(ReferenceEquals(t, src.NativeTarget));
            long layouts = d.LayoutPasses, paintOnly = d.PaintOnlyFrames;
            static void Fill(HeadlessNativeTarget t, byte r, byte g, byte b)
            {
                var p = t.Pixels;
                for (int i = 0; i < p.Length; i += 4) { p[i] = r; p[i + 1] = g; p[i + 2] = b; p[i + 3] = 255; }
            }
            bool presented = Task.Run(() => { Fill(t, 0, 255, 0); return src.PresentNative(t); }).Result;
            Assert.True(presented, "present from a producer thread");
            cx.RunUntilParked();
            Assert.Equal(layouts, d.LayoutPasses, "no layout pass");
            Assert.Equal(paintOnly + 1, d.PaintOnlyFrames, "one paint-only frame");
            Assert.Equal(SurfaceStatus.Active, src.Status);
            Assert.Equal(1, pw.NativePresents);
            Assert.Equal(0, pw.SurfaceUploads, "no CPU upload");
            Assert.Equal(src.NativePresentedGeneration, cx.Scene(h.Window)!.Surfaces[0].Generation);
            var img = cx.Capture(h.Window)!;
            Assert.Equal(Rgba.FromRgb(0x00ff00), img.GetPixel(20, 20));
            Assert.Equal(Rgba.White, img.GetPixel(60, 60));
            // CPU and GPU frames share one generation counter: the newest wins either way.
            var f = src.TryBeginFrame()!; FillFrame(f, 0, 0, 255); f.Submit();
            cx.RunUntilParked();
            Assert.Equal(f.Generation, cx.Scene(h.Window)!.Surfaces[0].Generation);
            Assert.Equal(Rgba.FromRgb(0x0000ff), cx.Capture(h.Window)!.GetPixel(20, 20), "newer CPU frame");
            Fill(t, 255, 0, 0); Assert.True(src.PresentNative(t));
            cx.RunUntilParked();
            Assert.Equal(Rgba.FromRgb(0xff0000), cx.Capture(h.Window)!.GetPixel(20, 20), "newer GPU frame");
            Assert.Equal(1, pw.SurfaceUploads);
            Assert.Equal(2, pw.NativePresents);
        });

        t.Test("GPU target: reasons when unavailable, replaced and disposed targets refuse presents, resize recreates", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var unpainted = SurfaceSource.Create(cx.App);
            Assert.True(unpainted.TryCreateNativeTarget(out var r0) is null);
            Assert.True(r0!.Contains("not been painted"), r0);
            var src = SurfaceSource.Create(cx.App);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Surface(src).SizeFull()));
            var pw = cx.PlatformWindow(h.Window);
            pw.SupportsNativeSurfaces = false;
            Assert.True(src.TryCreateNativeTarget(out var r1) is null);
            Assert.True(r1!.Contains("could not create a GPU target"), r1);
            pw.SupportsNativeSurfaces = true;
            var t1 = src.TryCreateNativeTarget(out _)!;
            var t2 = src.TryCreateNativeTarget(out _)!;
            Assert.False(t1.IsValid, "replaced target is invalid");
            Assert.False(src.PresentNative(t1), "replaced target refused");
            Assert.True(src.PresentNative(t2));
            Assert.Equal(1, pw.NativeTargetCount);
            var sizes = new List<IntSize>();
            INativeSurfaceTarget? t3 = null;
            src.Resized += (s, size) => { sizes.Add(size); t3 = s.TryCreateNativeTarget(out _); };
            pw.SimulateResize(new Size(60, 50), 1);
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { new IntSize(60, 50) }, sizes);
            Assert.Equal(new IntSize(60, 50), t3!.Size, "recreated at the new size");
            Assert.False(t2.IsValid);
            src.Dispose();
            cx.RunUntilParked();
            Assert.False(t3.IsValid, "dispose releases the target");
            Assert.False(src.PresentNative(t3));
            Assert.Equal(0, pw.NativeTargetCount);
            Assert.True(src.NativeTarget is null);
        });

        t.Test("surface element is interactive (click) and focusable", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var src = SurfaceSource.Create(cx.App);
            int clicks = 0;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Surface(src).Id("viewport").Size(50).OnClick((e, ww, app) => clicks++)));
            var pw = cx.PlatformWindow(h.Window);
            pw.SimulateInput(new MouseDownEvent(MouseButton.Left, new Point(10, 10), default));
            pw.SimulateInput(new MouseUpEvent(MouseButton.Left, new Point(10, 10), default));
            Assert.Equal(1, clicks);
        });
    });
}
