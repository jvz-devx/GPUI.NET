using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class SurfaceLifecycleTests
{
    public static void Register(TestRegistry tests) => tests.Group("surface lifecycle", group =>
    {
        group.Test("first resize throw aborts a pending attachment", () => AbortPending(afterUpload: false));
        group.Test("paint throw after upload destroys a pending attachment", () => AbortPending(afterUpload: true));
        group.Test("close during first resize releases the pending native target", CloseDuringResize);
        group.Test("dispose during resize leaves Disposed final", DisposeDuringResize);
        group.Test("native producer reacquires a target after same-size host recovery", NativeRecovery);
    });

    static void AbortPending(bool afterUpload)
    {
        using var cx = TestAppContext.New();
        using var source = SurfaceSource.Create(cx.App);
        var failure = new InvalidOperationException("paint failed");
        INativeSurfaceTarget? target = null;
        bool paint = false;
        var window = cx.OpenWindow(() => new FnView((_, _, _) => paint ? Ui.Div().Flex().FlexCol()
            .Child(Ui.Surface(source).Size(16)).Child(Ui.Canvas(static (_, _, _) => false, (_, _, _, _) => throw failure)) : Ui.Div())).Window;
        var platform = cx.PlatformWindow(window);
        source.Resized += (surface, size) =>
        {
            target = surface.TryCreateNativeTarget(out _)!;
            Assert.True(target.IsValid);
            if (!afterUpload) throw failure;
            var frame = surface.TryBeginFrame()!;
            frame.Pixels.Fill(42);
            Assert.True(frame.Submit());
        };
        paint = true;
        Assert.True(ReferenceEquals(failure, Assert.Throws<InvalidOperationException>(() => window.Draw())));
        Assert.Equal(afterUpload ? 1 : 0, platform.SurfaceUploads);
        Assert.Equal(0, platform.Surfaces.Count);
        Assert.Equal(0, platform.NativeTargetCount);
        Assert.False(target!.IsValid);
        Assert.True(source.NativeTarget is null);
        paint = false;
        window.Draw();
        cx.RunUntilParked();
        var frames = window.FrameCount;
        Assert.True(source.TryBeginFrame()!.Submit());
        cx.RunUntilParked();
        Assert.Equal(frames, window.FrameCount);
        window.Close();
        Assert.Equal(0, platform.Surfaces.Count);
    }

    static void CloseDuringResize()
    {
        using var cx = TestAppContext.New();
        using var source = SurfaceSource.Create(cx.App);
        INativeSurfaceTarget? target = null;
        var handle = cx.App.OpenWindow(new WindowOptions(), (_, app) => app.New(() => new FnView((_, _, _) => Ui.Surface(source).Size(16))));
        var window = handle.Window;
        source.Resized += (surface, size) => { target = surface.TryCreateNativeTarget(out _); window.Close(); };
        cx.RunUntilParked();
        Assert.True(window.IsClosed);
        Assert.True(target is { IsValid: false });
        Assert.True(source.NativeTarget is null);
        Assert.Equal(0, window.PaintedSurfaces.Count);
    }

    static void DisposeDuringResize()
    {
        using var cx = TestAppContext.New();
        using var source = SurfaceSource.Create(cx.App);
        source.Resized += (surface, _) => surface.Dispose();
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Surface(source).Size(16))).Window;
        Assert.Equal(SurfaceStatus.Disposed, source.Status);
        Assert.Equal(0, window.PaintedSurfaces.Count);
    }

    static void NativeRecovery()
    {
        using var cx = TestAppContext.New();
        using var source = SurfaceSource.Create(cx.App);
        int resizes = 0;
        void Acquire(SurfaceSource surface)
        {
            if (surface.TryCreateNativeTarget(out _) is { } target) Assert.True(surface.PresentNative(target));
        }
        source.Resized += (surface, _) => { resizes++; Acquire(surface); };
        source.NativeHostChanged += Acquire;
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Surface(source).Size(16))).Window;
        var platform = cx.PlatformWindow(window);
        var original = source.NativeTarget!;
        Assert.True(original.IsValid);
        platform.SupportsSurfaces = false;
        window.RefreshPaint();
        cx.RunUntilParked();
        Assert.False(original.IsValid);
        Assert.Equal(SurfaceStatus.Unsupported, source.Status);
        platform.SupportsSurfaces = true;
        window.RefreshPaint();
        cx.RunUntilParked();
        Assert.Equal(1, resizes);
        Assert.Equal(SurfaceStatus.Active, source.Status);
        Assert.True(source.NativeTarget is { IsValid: true });
        Assert.Equal(1, platform.NativeTargetCount);
        Assert.Equal(2, platform.NativePresents);
    }
}
